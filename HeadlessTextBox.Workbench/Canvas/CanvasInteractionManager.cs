using System.Numerics;
using Avalonia;
using Avalonia.Input;

namespace HeadlessTextBox.Workbench.Canvas;

public sealed class CanvasInteractionManager
{
    private const float HandleSize = 10f;
    private const float HeaderHeight = 24f;
    private const float MinDimension = 30f;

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

    public Cursor GetCursorForTarget(DragTarget target) => target switch
    {
        DragTarget.Header => new Cursor(StandardCursorType.SizeAll),
        DragTarget.TopLeft or DragTarget.BottomRight => new Cursor(StandardCursorType.TopLeftCorner),
        DragTarget.TopRight or DragTarget.BottomLeft => new Cursor(StandardCursorType.TopRightCorner),
        DragTarget.Top or DragTarget.Bottom => new Cursor(StandardCursorType.SizeNorthSouth),
        DragTarget.Left or DragTarget.Right => new Cursor(StandardCursorType.SizeWestEast),
        DragTarget.TextSelection => new Cursor(StandardCursorType.Ibeam),
        _ => new Cursor(StandardCursorType.Arrow)
    };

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
        var posX = _dragStartBoxPos.X;
        var posY = _dragStartBoxPos.Y;
        var width = _dragStartBoxSize.X;
        var height = _dragStartBoxSize.Y;

        switch (_activeDrag)
        {
            case DragTarget.Right:
                width += delta.X;
                break;
            case DragTarget.Bottom:
                height += delta.Y;
                break;
            case DragTarget.BottomRight:
                width += delta.X;
                height += delta.Y;
                break;
            case DragTarget.Left:
                width -= delta.X;
                posX += delta.X;
                break;
            case DragTarget.Top:
                height -= delta.Y;
                posY += delta.Y;
                break;
            case DragTarget.TopLeft:
                width -= delta.X;
                posX += delta.X;
                height -= delta.Y;
                posY += delta.Y;
                break;
            case DragTarget.TopRight:
                width += delta.X;
                height -= delta.Y;
                posY += delta.Y;
                break;
            case DragTarget.BottomLeft:
                width -= delta.X;
                posX += delta.X;
                height += delta.Y;
                break;
        }

        if (width < MinDimension)
            width = MinDimension;
        if (height < MinDimension)
            height = MinDimension;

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
