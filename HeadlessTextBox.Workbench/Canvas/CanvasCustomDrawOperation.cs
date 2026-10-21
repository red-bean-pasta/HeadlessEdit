using Avalonia;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Rendering.SceneGraph;
using Avalonia.Skia;
using HeadlessTextBox.Workbench.Adapters;

namespace HeadlessTextBox.Workbench.Canvas;

public sealed class CanvasCustomDrawOperation : ICustomDrawOperation
{
    private readonly TextBox _box;
    private readonly SkiaFontFormat _fontFormat;
    private readonly CanvasInteractionManager _interaction;
    private readonly CanvasRenderer _renderer;
    private readonly bool _isFocused;
    private readonly bool _showCaret;

    public Rect Bounds { get; }

    public CanvasCustomDrawOperation(
        Rect bounds,
        TextBox box,
        SkiaFontFormat fontFormat,
        CanvasInteractionManager interaction,
        CanvasRenderer renderer,
        bool isFocused,
        bool showCaret)
    {
        Bounds = bounds;
        _box = box;
        _fontFormat = fontFormat;
        _interaction = interaction;
        _renderer = renderer;
        _isFocused = isFocused;
        _showCaret = showCaret;
    }

    public void Render(ImmediateDrawingContext context)
    {
        var leaseFeature = context.TryGetFeature<ISkiaSharpApiLeaseFeature>();
        if (leaseFeature is null)
            return;

        using var lease = leaseFeature.Lease();
        var canvas = lease.SkCanvas;

        _renderer.Render(canvas, _box, _fontFormat, _interaction, _isFocused, _showCaret);
    }

    public void Dispose() { }
    public bool Equals(ICustomDrawOperation? other) => false;
    public bool HitTest(Point p) => Bounds.Contains(p);
}
