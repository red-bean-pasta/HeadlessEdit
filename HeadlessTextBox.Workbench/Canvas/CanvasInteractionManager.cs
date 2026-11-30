using System.Numerics;
using Avalonia;
using Avalonia.Input;

namespace HeadlessTextBox.Workbench.Canvas;

public sealed class CanvasInteractionManager : IDisposable
{
    private const float HandleSize = 10f;
    private const float HeaderHeight = 24f;
    private const float MinDimension = 30f;

    private readonly Dictionary<StandardCursorType, Cursor> _cursorCache = new();
    private bool _disposed;
    private DragTarget _activeDrag = DragTarget.None;
    private Vector2 _dragStartMouse = Vector2.Zero;
    private Vector2 _dragStartBoxPos = Vector2.Zero;
    private Vector2 _dragStartBoxSize = Vector2.Zero;

    public DragTarget ActiveDrag => _activeDrag;
    public float CurrentHeaderHeight => HeaderHeight;
    public float CurrentHandleSize => HandleSize;

    public DragTarget HitTest(TextBox box, Vector2 point)
    {
        var handle = HitTestHandles(box, point);
        if (handle != DragTarget.None)
            return handle;

        if (HitTestHeader(box, point))
            return DragTarget.Header;

        if (HitTestContent(box, point))
            return DragTarget.TextSelection;

        return DragTarget.None;
    }

    public Cursor GetCursorForTarget(DragTarget target)
    {
        if (_disposed)
            throw new ObjectDisposedException(nameof(CanvasInteractionManager));

        var cursorType = MapCursorType(target);
        if (!_cursorCache.TryGetValue(cursorType, out var cursor))
        {
            cursor = new Cursor(cursorType);
            _cursorCache[cursorType] = cursor;
        }

        return cursor;
    }

    private static StandardCursorType MapCursorType(DragTarget target) => target switch
    {
        DragTarget.None => StandardCursorType.Arrow,
        DragTarget.Header => StandardCursorType.SizeAll,
        DragTarget.TopLeft or DragTarget.BottomRight => StandardCursorType.TopLeftCorner,
        DragTarget.TopRight or DragTarget.BottomLeft => StandardCursorType.TopRightCorner,
        DragTarget.Top or DragTarget.Bottom => StandardCursorType.SizeNorthSouth,
        DragTarget.Left or DragTarget.Right => StandardCursorType.SizeWestEast,
        DragTarget.TextSelection => StandardCursorType.Ibeam,
        _ => throw new ArgumentOutOfRangeException(nameof(target), target, "Unknown drag target.")
    };

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        foreach (var cursor in _cursorCache.Values)
            cursor.Dispose();
        _cursorCache.Clear();
    }

    public void StartDrag(DragTarget target, TextBox box, Vector2 mousePosition)
    {
        _activeDrag = target;
        _dragStartMouse = mousePosition;
        _dragStartBoxPos = new Vector2(box.X, box.Y);
        _dragStartBoxSize = new Vector2(box.Width, box.Height);

        if (target == DragTarget.TextSelection)
            box.UpdateCaret(mousePosition);
    }

    public bool UpdateDrag(TextBox box, Vector2 mousePosition)
    {
        if (_activeDrag == DragTarget.None)
            return false;

        var delta = mousePosition - _dragStartMouse;

        if (_activeDrag == DragTarget.Header)
        {
            ApplyMove(box, delta);
            return true;
        }

        if (_activeDrag == DragTarget.TextSelection)
        {
            ApplySelection(box, mousePosition);
            return true;
        }

        ApplyResize(box, delta);
        return true;
    }

    public void EndDrag()
    {
        _activeDrag = DragTarget.None;
    }

    private void ApplyMove(TextBox box, Vector2 delta)
    {
        var newX = _dragStartBoxPos.X + delta.X;
        var newY = _dragStartBoxPos.Y + delta.Y;
        box.ChangePosition(newX, newY);
    }

    private void ApplySelection(TextBox box, Vector2 mousePosition)
    {
        box.ExtendCaret(mousePosition);
    }

    private void ApplyResize(TextBox box, Vector2 delta)
    {
        var movesLeft = _activeDrag is DragTarget.Left or DragTarget.TopLeft or DragTarget.BottomLeft;
        var movesRight = _activeDrag is DragTarget.Right or DragTarget.TopRight or DragTarget.BottomRight;
        var movesTop = _activeDrag is DragTarget.Top or DragTarget.TopLeft or DragTarget.TopRight;
        var movesBottom = _activeDrag is DragTarget.Bottom or DragTarget.BottomLeft or DragTarget.BottomRight;

        if (!movesLeft && !movesRight && !movesTop && !movesBottom)
            throw new InvalidOperationException($"Cannot apply resize for drag target '{_activeDrag}'.");

        var posX = _dragStartBoxPos.X;
        var posY = _dragStartBoxPos.Y;
        var width = _dragStartBoxSize.X;
        var height = _dragStartBoxSize.Y;

        if (movesLeft)
        {
            width = Math.Max(MinDimension, _dragStartBoxSize.X - delta.X);
            posX = _dragStartBoxPos.X + _dragStartBoxSize.X - width;
        }
        else if (movesRight)
        {
            width = Math.Max(MinDimension, _dragStartBoxSize.X + delta.X);
        }

        if (movesTop)
        {
            height = Math.Max(MinDimension, _dragStartBoxSize.Y - delta.Y);
            posY = _dragStartBoxPos.Y + _dragStartBoxSize.Y - height;
        }
        else if (movesBottom)
        {
            height = Math.Max(MinDimension, _dragStartBoxSize.Y + delta.Y);
        }

        box.ChangePosition(posX, posY);
        box.ChangeSize(width, height);
    }

    private bool HitTestHeader(TextBox box, Vector2 point)
    {
        return point.X >= box.X && point.X <= box.X + box.Width &&
               point.Y >= box.Y - HeaderHeight && point.Y < box.Y;
    }

    private bool HitTestContent(TextBox box, Vector2 point)
    {
        return point.X >= box.X && point.X <= box.X + box.Width &&
               point.Y >= box.Y && point.Y <= box.Y + box.Height;
    }

    private DragTarget HitTestHandles(TextBox box, Vector2 point)
    {
        var half = HandleSize / 2f;
        var left = box.X;
        var midX = box.X + box.Width / 2f;
        var right = box.X + box.Width;

        var top = box.Y;
        var midY = box.Y + box.Height / 2f;
        var bottom = box.Y + box.Height;

        if (IsPointInHandle(point, left, top, half)) return DragTarget.TopLeft;
        if (IsPointInHandle(point, midX, top, half)) return DragTarget.Top;
        if (IsPointInHandle(point, right, top, half)) return DragTarget.TopRight;
        if (IsPointInHandle(point, right, midY, half)) return DragTarget.Right;
        if (IsPointInHandle(point, right, bottom, half)) return DragTarget.BottomRight;
        if (IsPointInHandle(point, midX, bottom, half)) return DragTarget.Bottom;
        if (IsPointInHandle(point, left, bottom, half)) return DragTarget.BottomLeft;
        if (IsPointInHandle(point, left, midY, half)) return DragTarget.Left;

        return DragTarget.None;
    }

    private static bool IsPointInHandle(Vector2 point, float hX, float hY, float half)
    {
        return point.X >= hX - half && point.X <= hX + half &&
               point.Y >= hY - half && point.Y <= hY + half;
    }
}
