using System.Text;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;

namespace HeadlessEdit.Benchmarks.Infrastructure;

/// <summary>
/// Minimal paragraph-cached Avalonia <see cref="TextLayout"/> baseline for fair incremental
/// editing comparisons: edits rebuild only the dirty paragraph, and width resizes lazily
/// re-layout only the paragraphs visible inside the viewport.
/// </summary>
public class AvaloniaParagraphCache : IDisposable
{
    private readonly StringBuilder[] _paragraphs;
    private readonly TextLayout?[] _layouts;
    private readonly Typeface _typeface;
    private readonly double _fontSize;
    private readonly double _viewportHeight;
    private double _layoutWidth;
    private int _viewportFirstParagraph;

    public AvaloniaParagraphCache(
        string initialText,
        Typeface typeface,
        double fontSize,
        double layoutWidth,
        double viewportHeight)
    {
        ArgumentNullException.ThrowIfNull(initialText);
        if (fontSize <= 0)
            throw new ArgumentOutOfRangeException(nameof(fontSize));
        if (layoutWidth <= 0)
            throw new ArgumentOutOfRangeException(nameof(layoutWidth));
        if (viewportHeight <= 0)
            throw new ArgumentOutOfRangeException(nameof(viewportHeight));

        var rawParagraphs = initialText.Split('\n');
        _paragraphs = new StringBuilder[rawParagraphs.Length];
        for (var i = 0; i < rawParagraphs.Length; i++)
            _paragraphs[i] = new StringBuilder(rawParagraphs[i]);

        _layouts = new TextLayout?[rawParagraphs.Length];
        _typeface = typeface;
        _fontSize = fontSize;
        _layoutWidth = layoutWidth;
        _viewportHeight = viewportHeight;
    }

    public int ParagraphCount => _paragraphs.Length;

    public (int ParagraphIndex, int LocalOffset) LocateCharacter(int globalOffset)
    {
        if (globalOffset < 0)
            throw new ArgumentOutOfRangeException(nameof(globalOffset));

        var remaining = globalOffset;
        for (var i = 0; i < _paragraphs.Length; i++)
        {
            var len = _paragraphs[i].Length;
            if (remaining <= len)
                return (i, remaining);

            // Account for the '\n' delimiter removed by Split('\n').
            remaining -= len + 1;
        }

        throw new ArgumentOutOfRangeException(
            nameof(globalOffset),
            globalOffset,
            "Global character offset exceeds document length.");
    }

    public void CenterViewportOnParagraph(int targetParagraphIndex)
    {
        if (targetParagraphIndex < 0 || targetParagraphIndex >= _paragraphs.Length)
            throw new ArgumentOutOfRangeException(nameof(targetParagraphIndex));

        var first = targetParagraphIndex;
        var accumulatedHeight = 0.0;
        var halfViewport = _viewportHeight * 0.5;

        while (first > 0 && accumulatedHeight < halfViewport)
        {
            var prevLayout = GetOrBuildLayout(first - 1);
            if (accumulatedHeight + prevLayout.Height > halfViewport && first < targetParagraphIndex)
                break;

            accumulatedHeight += prevLayout.Height;
            first--;
        }

        _viewportFirstParagraph = first;

        // Warm the visible viewport layouts and verify the target paragraph is visible.
        var y = 0.0;
        var targetVisible = false;
        for (var i = _viewportFirstParagraph; i < _paragraphs.Length && y < _viewportHeight; i++)
        {
            if (i == targetParagraphIndex)
                targetVisible = true;

            y += GetOrBuildLayout(i).Height;
        }

        if (!targetVisible)
            throw new InvalidOperationException("Target paragraph is outside the cached Avalonia viewport.");
    }

    public void InsertChar(int paragraphIndex, int localOffset, char c)
    {
        _paragraphs[paragraphIndex].Insert(localOffset, c);
        InvalidateParagraph(paragraphIndex);
    }

    public void RemoveChar(int paragraphIndex, int localOffset)
    {
        _paragraphs[paragraphIndex].Remove(localOffset, 1);
        InvalidateParagraph(paragraphIndex);
    }

    public void ChangeWidth(double newWidth)
    {
        if (newWidth <= 0)
            throw new ArgumentOutOfRangeException(nameof(newWidth));

        _layoutWidth = newWidth;
        for (var i = 0; i < _layouts.Length; i++)
            InvalidateParagraph(i);
    }

    public float EnumerateViewportGlyphs()
    {
        var sum = 0.0;
        var y = 0.0;

        for (var p = _viewportFirstParagraph; p < _paragraphs.Length && y < _viewportHeight; p++)
        {
            var layout = GetOrBuildLayout(p);
            var lines = layout.TextLines;
            for (var l = 0; l < lines.Count && y < _viewportHeight; l++)
            {
                var line = lines[l];
                var x = line.Start;
                var runs = line.TextRuns;

                for (var r = 0; r < runs.Count; r++)
                {
                    if (runs[r] is not ShapedTextRun shapedRun)
                        continue;

                    var glyphs = shapedRun.ShapedBuffer;
                    for (var g = 0; g < glyphs.Length; g++)
                    {
                        var glyph = glyphs[g];
                        sum += x + y;
                        x += glyph.GlyphAdvance;
                    }
                }

                y += line.Height;
            }
        }

        return (float)sum;
    }

    public void Dispose()
    {
        for (var i = 0; i < _layouts.Length; i++)
            InvalidateParagraph(i);
    }

    private TextLayout GetOrBuildLayout(int paragraphIndex)
    {
        var layout = _layouts[paragraphIndex];
        if (layout is not null)
            return layout;

        layout = new TextLayout(
            _paragraphs[paragraphIndex].ToString(),
            _typeface,
            _fontSize,
            foreground: null,
            TextAlignment.Left,
            TextWrapping.Wrap,
            maxWidth: _layoutWidth);
        _layouts[paragraphIndex] = layout;
        return layout;
    }

    private void InvalidateParagraph(int paragraphIndex)
    {
        _layouts[paragraphIndex]?.Dispose();
        _layouts[paragraphIndex] = null;
    }
}
