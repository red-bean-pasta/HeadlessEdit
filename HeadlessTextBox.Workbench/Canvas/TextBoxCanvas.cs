using System.Numerics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;
using HeadlessTextBox.Workbench.Adapters;
using HeadlessTextBox.Workbench.Telemetry;

namespace HeadlessTextBox.Workbench.Canvas;

public sealed class TextBoxCanvas : Control, IDisposable
{
    private readonly CanvasInteractionManager _interaction = new();
    private readonly CanvasRenderer _renderer = new();
    private readonly DispatcherTimer _caretTimer;
    private bool _showCaret = true;

    public TextBox Box { get; }
    public SkiaFontFormat FontFormat { get; }
    public TelemetryTracker Telemetry { get; }

    public TextBoxCanvas(TextBox box, SkiaFontFormat fontFormat, TelemetryTracker telemetry)
    {
        Box = box ?? throw new ArgumentNullException(nameof(box));
        FontFormat = fontFormat ?? throw new ArgumentNullException(nameof(fontFormat));
        Telemetry = telemetry ?? throw new ArgumentNullException(nameof(telemetry));

        Focusable = true;
        ClipToBounds = true;

        _caretTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(500)
        };
        _caretTimer.Tick += OnCaretTimerTick;
        _caretTimer.Start();
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);

        var bounds = new Rect(0, 0, Bounds.Width, Bounds.Height);
        var op = new CanvasCustomDrawOperation(
            bounds,
            Box,
            FontFormat,
            _interaction,
            _renderer,
            IsFocused,
            _showCaret);

        context.Custom(op);
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        Focus();

        var point = e.GetPosition(this);
        var pos = new Vector2((float)point.X, (float)point.Y);

        var target = _interaction.HitTest(Box, pos);
        if (target == DragTarget.None)
            return;

        Telemetry.Measure($"PointerDown [{target}]", () =>
        {
            _interaction.StartDrag(target, Box, pos);
        });

        e.Pointer.Capture(this);
        e.Handled = true;
        ResetCaretBlink();
        InvalidateVisual();
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);

        var point = e.GetPosition(this);
        var pos = new Vector2((float)point.X, (float)point.Y);

        if (_interaction.ActiveDrag != DragTarget.None)
        {
            Telemetry.Measure($"Drag [{_interaction.ActiveDrag}]", () =>
            {
                _interaction.UpdateDrag(Box, pos);
            });
            InvalidateVisual();
            e.Handled = true;
            return;
        }

        var target = _interaction.HitTest(Box, pos);
        Cursor = _interaction.GetCursorForTarget(target);
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);

        if (_interaction.ActiveDrag != DragTarget.None)
        {
            _interaction.EndDrag();
            e.Pointer.Capture(null);
            e.Handled = true;
            InvalidateVisual();
        }
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);

        var scrollDelta = (float)-e.Delta.Y * 24f;
        Telemetry.Measure("Scroll", () =>
        {
            Box.Scroll(scrollDelta);
        });

        InvalidateVisual();
        e.Handled = true;
    }

    protected override void OnTextInput(TextInputEventArgs e)
    {
        base.OnTextInput(e);
        if (string.IsNullOrEmpty(e.Text))
            return;

        Telemetry.Measure("Insert", () =>
        {
            Box.Buffer.InsertInherit(e.Text.AsSpan(), FontFormat);
        });

        ResetCaretBlink();
        InvalidateVisual();
        e.Handled = true;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        HandleKeyboardAction(e);
    }

    private void HandleKeyboardAction(KeyEventArgs e)
    {
        var shift = e.KeyModifiers.HasFlag(KeyModifiers.Shift);
        var ctrl = e.KeyModifiers.HasFlag(KeyModifiers.Control);

        switch (e.Key)
        {
            case Key.Return:
                Telemetry.Measure("NewLine", () => Box.Buffer.InsertInherit('\n', FontFormat));
                break;
            case Key.Back:
                Telemetry.Measure("Backspace", () => Box.Buffer.Backspace());
                break;
            case Key.Delete:
                Telemetry.Measure("Delete", () => Box.Buffer.Delete());
                break;
            case Key.Left:
                if (shift)
                    Telemetry.Measure("ExtendCaretLeft", () => Box.Buffer.ExtendCaretLeft());
                else
                    Telemetry.Measure("MoveCaretLeft", () => Box.Buffer.MoveCaretLeft());
                break;
            case Key.Right:
                if (shift)
                    Telemetry.Measure("ExtendCaretRight", () => Box.Buffer.ExtendCaretRight());
                else
                    Telemetry.Measure("MoveCaretRight", () => Box.Buffer.MoveCaretRight());
                break;
            case Key.Z when ctrl:
                Telemetry.Measure("Undo", () => Box.Buffer.Undo());
                break;
            case Key.Y when ctrl:
                Telemetry.Measure("Redo", () => Box.Buffer.Redo());
                break;
            default:
                return;
        }

        ResetCaretBlink();
        InvalidateVisual();
        e.Handled = true;
    }

    private void OnCaretTimerTick(object? sender, EventArgs e)
    {
        if (!IsFocused)
            return;

        _showCaret = !_showCaret;
        InvalidateVisual();
    }

    private void ResetCaretBlink()
    {
        _showCaret = true;
        _caretTimer.Stop();
        _caretTimer.Start();
    }

    public void Dispose()
    {
        _caretTimer.Stop();
        _caretTimer.Tick -= OnCaretTimerTick;
        Cursor = null;
        _interaction.Dispose();
        _renderer.Dispose();
    }
}
