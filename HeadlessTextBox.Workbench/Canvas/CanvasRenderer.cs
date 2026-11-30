using HeadlessTextBox.Utils;
using HeadlessTextBox.Workbench.Adapters;
using SkiaSharp;

namespace HeadlessTextBox.Workbench.Canvas;

public sealed class CanvasRenderer : IDisposable
{
    private const float EmptyLineSelectionWidth = 6f;

    private readonly SKPaint _backgroundPaint = new()
    {
        Color = new SKColor(30, 30, 30),
        Style = SKPaintStyle.Fill
    };

    private readonly SKPaint _headerPaint = new()
    {
        Color = new SKColor(45, 45, 48),
        Style = SKPaintStyle.Fill
    };

    private readonly SKPaint _headerTextPaint = new()
    {
        Color = SKColors.LightGray,
        IsAntialias = true
    };

    private readonly SKFont _headerFont = new(SKTypeface.Default, 11);

    private readonly SKPaint _borderPaint = new()
    {
        Color = new SKColor(0, 122, 204),
        Style = SKPaintStyle.Stroke,
        StrokeWidth = 1.5f,
        IsAntialias = true
    };

    private readonly SKPaint _handlePaint = new()
    {
        Color = SKColors.White,
        Style = SKPaintStyle.Fill,
        IsAntialias = true
    };

    private readonly SKPaint _handleBorderPaint = new()
    {
        Color = new SKColor(0, 122, 204),
        Style = SKPaintStyle.Stroke,
        StrokeWidth = 1f,
        IsAntialias = true
    };

    private readonly SKPaint _selectionPaint = new()
    {
        Color = new SKColor(38, 79, 120, 160),
        Style = SKPaintStyle.Fill
    };

    private readonly SKPaint _glyphPaint = new()
    {
        Color = SKColors.WhiteSmoke,
        IsAntialias = true
    };

    private readonly SKPaint _caretPaint = new()
    {
        Color = SKColors.Orange,
        Style = SKPaintStyle.Fill
    };

    public void Render(
        SKCanvas canvas,
        TextBox box,
        SkiaFontFormat fontFormat,
        CanvasInteractionManager interaction,
        bool isFocused,
        bool showCaret)
    {
        DrawBoxFrame(canvas, box);
        DrawHeader(canvas, box, interaction.CurrentHeaderHeight);

        canvas.Save();
        canvas.ClipRect(new SKRect(box.X, box.Y, box.X + box.Width, box.Y + box.Height));

        DrawSelectionAndCaret(canvas, box, isFocused, showCaret);
        DrawGlyphs(canvas, box, fontFormat);

        canvas.Restore();

        DrawResizeHandles(canvas, box, interaction.CurrentHandleSize);
    }

    private void DrawBoxFrame(SKCanvas canvas, TextBox box)
    {
        var rect = new SKRect(box.X, box.Y, box.X + box.Width, box.Y + box.Height);
        canvas.DrawRect(rect, _backgroundPaint);
        canvas.DrawRect(rect, _borderPaint);
    }

    private void DrawHeader(SKCanvas canvas, TextBox box, float headerHeight)
    {
        var headerRect = new SKRect(box.X, box.Y - headerHeight, box.X + box.Width, box.Y);
        canvas.DrawRect(headerRect, _headerPaint);
        canvas.DrawRect(headerRect, _borderPaint);

        var title = $"TextBox [{box.Width:F0} × {box.Height:F0}] (Scrolled: {box.Scrolled:F0})";
        canvas.DrawText(title, box.X + 8f, box.Y - 7f, _headerFont, _headerTextPaint);
    }

    private void DrawSelectionAndCaret(SKCanvas canvas, TextBox box, bool isFocused, bool showCaret)
    {
        if (box.Caret.Length > 0)
        {
            foreach (var rect in box.GetSelectionRects())
            {
                var width = rect.Width > 0f ? rect.Width : EmptyLineSelectionWidth;
                var skRect = new SKRect(rect.X, rect.Y, rect.X + width, rect.Y + rect.Height);
                canvas.DrawRect(skRect, _selectionPaint);
            }

            return;
        }

        if (isFocused && showCaret)
        {
            var caretRect = box.GetCharRect(box.Caret.End);
            var caretWidth = 2f;
            var caretHeight = Math.Max(caretRect.Height, 16f);
            var skRect = new SKRect(caretRect.X, caretRect.Y, caretRect.X + caretWidth, caretRect.Y + caretHeight);
            canvas.DrawRect(skRect, _caretPaint);
        }
    }

    private void DrawGlyphs(SKCanvas canvas, TextBox box, SkiaFontFormat fontFormat)
    {
        using var glyphs = new RentedList<ushort>(256);
        using var positions = new RentedList<SKPoint>(256);

        foreach (var glyph in box.EnumerateInScope())
        {
            glyphs.Add((ushort)glyph.Id);
            positions.Add(new SKPoint(glyph.X + glyph.XOffset, glyph.Y + glyph.YOffset));
        }

        if (glyphs.Count == 0)
            return;

        using var builder = new SKTextBlobBuilder();
        var run = builder.AllocatePositionedRun(fontFormat.SkFont, glyphs.Count);
        glyphs.AsSpan().CopyTo(run.GetGlyphSpan());
        positions.AsSpan().CopyTo(run.GetPositionSpan());

        using var blob = builder.Build();
        if (blob is not null)
            canvas.DrawText(blob, 0, 0, _glyphPaint);
    }

    private void DrawResizeHandles(SKCanvas canvas, TextBox box, float handleSize)
    {
        var half = handleSize / 2f;
        var left = box.X;
        var midX = box.X + box.Width / 2f;
        var right = box.X + box.Width;

        var top = box.Y;
        var midY = box.Y + box.Height / 2f;
        var bottom = box.Y + box.Height;

        DrawHandle(canvas, left, top, half);
        DrawHandle(canvas, midX, top, half);
        DrawHandle(canvas, right, top, half);
        DrawHandle(canvas, right, midY, half);
        DrawHandle(canvas, right, bottom, half);
        DrawHandle(canvas, midX, bottom, half);
        DrawHandle(canvas, left, bottom, half);
        DrawHandle(canvas, left, midY, half);
    }

    private void DrawHandle(SKCanvas canvas, float x, float y, float half)
    {
        var rect = new SKRect(x - half, y - half, x + half, y + half);
        canvas.DrawRect(rect, _handlePaint);
        canvas.DrawRect(rect, _handleBorderPaint);
    }

    public void Dispose()
    {
        _backgroundPaint.Dispose();
        _headerPaint.Dispose();
        _headerTextPaint.Dispose();
        _headerFont.Dispose();
        _borderPaint.Dispose();
        _handlePaint.Dispose();
        _handleBorderPaint.Dispose();
        _selectionPaint.Dispose();
        _glyphPaint.Dispose();
        _caretPaint.Dispose();
    }
}
