using System.Diagnostics;
using HeadlessTextBox.Compositing.Contracts;
using HeadlessTextBox.Positioning.LineManaging;
using HeadlessTextBox.Positioning.SpanEnumerating;
using HeadlessTextBox.Storage.WeightedTree;
using HeadlessTextBox.Utils;
using Icu;

namespace HeadlessTextBox.Positioning;

public class Paragraph : IWeighted
{
    public int CharCount { get; private set; }
    
    private LineManager? _lineManager;

    public Paragraph() => _lineManager = new LineManager();

    public Paragraph(int length)
    {
        if (length < 0)
            throw new ArgumentOutOfRangeException(nameof(length));

        CharCount = length;
    }

    public bool HasLayout => _lineManager is not null;

    private LineManager Layout => _lineManager
        ?? throw new InvalidOperationException("The paragraph needs layout before its geometry can be read.");

    public void ClearLayout() => _lineManager = null;

    public void UpdateSource(float width, in SourceRef source, int changeIndex, Locale? locale)
    {
        if (HasLayout)
            Update(width, source, changeIndex, locale);
        else
            CharCount = source.Length;
    }
    
    
    public int Length => CharCount;

    /// <summary>
    /// Total height of the paragraph in <see cref="LayoutScale.Factor"/> (<c>1/64</c> pixel) fixed-point units.
    /// </summary>
    public int ScaledHeight => Layout.Height;
    public float Height => LayoutScale.ToFloat(ScaledHeight);
    
    
    public static Paragraph Empty => new();
    
    public static Paragraph Build(
        float width,
        in SourceRef paragraph,
        Locale? locale)
    {
        var p = new Paragraph();
        p.Init(width, paragraph, locale);
        return p;
    }
    
    private void Init(
        float width,
        in SourceRef paragraph,
        Locale? locale) 
        => Update(width, paragraph, 0, locale);

    public void Update(
        float lineWidth,
        in SourceRef paragraph,
        int changeIndex,
        Locale? locale)
    {
        var text = paragraph.GetTextSpan();
        Debug.Assert(text[..^text.TrailingNewLineLength()].IndexNewLine() < 0);
        
        var layout = _lineManager ?? new LineManager();
        var updateIndex = InvalidateLinesFromPrevious(layout, changeIndex);
        
        var updateRef = paragraph[updateIndex..];
        LinePositionHelper.ShapeSourceAndAppendToLine(lineWidth, updateRef, layout, locale, LayoutScale.Factor);
        
        _lineManager = layout;
        CharCount = paragraph.Length;
    }

    private static int InvalidateLinesFromPrevious(LineManager layout, int changeIndex)
    {
        if (layout.Lines.Count == 0)
            return 0;

        var (lineIndex, inLineIndex) = layout.FindIndex(changeIndex);
        if (lineIndex == 0)
        {
            layout.RemoveLinesFrom(0);
            return 0;
        }

        // Rewrap to the start of previous line
        var updateIndex = changeIndex - inLineIndex - layout.Lines[lineIndex - 1].CharLength;
        layout.RemoveLinesFrom(lineIndex - 1);
        return updateIndex;
    }
    
    
    public int LineCount => Layout.Lines.Count;

    public LineView GetLine(int lineIndex) => Layout.GetLine(lineIndex);

    /// <summary>
    /// Locates the line containing <paramref name="charIndex"/>, returning its line index,
    /// offset within the line, and top Y in <see cref="LayoutScale.Factor"/> (<c>1/64</c> pixel) units.
    /// </summary>
    public (int LineIndex, int InLineIndex, int TopScaledY) FindLineLocationWithIndex(int charIndex)
        => Layout.FindLineWithIndex(charIndex);

    public VisualGlyphEnumerator GetEnumerator() => new(Layout.LinesAsSpan, Layout.GlyphsAsSpan);

    /// <summary>
    /// Returns a glyph enumerator starting at <paramref name="baseScaledY"/> in
    /// <see cref="LayoutScale.Factor"/> (<c>1/64</c> pixel) units.
    /// </summary>
    public VisualGlyphEnumerator GetEnumerator(int baseScaledY)
        => new(Layout.LinesAsSpan, Layout.GlyphsAsSpan, baseScaledY);

    public VisualLine FindLineWithHeight(float y)
    {
        // Reject NaN and out-of-range values before scaling; raw (int)(y * scale) truncation
        // would otherwise silently accept (-1/64, 0) and (Height, Height + 1/64).
        if (!(y >= 0f && y <= Height))
            throw new ArgumentOutOfRangeException(nameof(y));

        return FindLineWithScaledHeight(LayoutScale.ToScaledClamped(y, ScaledHeight));
    }

    /// <summary>
    /// Finds the line at <paramref name="scaledY"/>, where <paramref name="scaledY"/> is in
    /// <see cref="LayoutScale.Factor"/> (<c>1/64</c> pixel) units.
    /// </summary>
    public VisualLine FindLineWithScaledHeight(int scaledY)
    {
        var (lineIndex, startIndex, rawTopY) = FindLineLocationWithHeight(scaledY);
        return new VisualLine(
            Layout.GetLine(lineIndex),
            startIndex,
            rawTopY,
            LayoutScale.Factor);
    }

    public (int LineIndex, int StartCharIndex, int TopScaledY) FindLineLocationWithHeight(int scaledY)
        => Layout.FindLineWithHeight(scaledY);

    public VisualLine FindLineWithIndex(int charIndex)
    {
        var (lineIndex, inLineIndex, rawTopY) = Layout.FindLineWithIndex(charIndex);
        return new VisualLine(
            Layout.GetLine(lineIndex),
            charIndex - inLineIndex,
            rawTopY,
            LayoutScale.Factor);
    }
    
    
    public ref struct VisualGlyphEnumerator
    {
        private int _y;
        
        private int _lineIndex = 0;
        private int _glyphIndex = -1;
        private readonly ReadOnlySpan<Line> _lines;
        private readonly ReadOnlySpan<LineGlyph> _glyphs;

        
        private ref readonly Line CurrentLine => ref _lines[_lineIndex];
        private LineGlyph CurrentGlyph => _glyphs[CurrentLine.GlyphStart + _glyphIndex];
        
        public VisualGlyph Current => GetCurrentValue();
        
        
        public VisualGlyphEnumerator(ReadOnlySpan<Line> lines, ReadOnlySpan<LineGlyph> glyphs, int baseScaledY = 0)
        {
            _lines = lines;
            _glyphs = glyphs;
            _lineIndex = 0;
            _glyphIndex = -1;
            _y = baseScaledY + (_lines.Length > 0 ? _lines[_lineIndex].AboveBaseline : 0);
        }

        public VisualGlyphEnumerator GetEnumerator() => this;

        
        public bool MoveNext()
        {
            while (_lineIndex < _lines.Length)
            {
                if (_glyphIndex == -1)
                    ValidateCurrentLineGlyphRange();

                _glyphIndex++;
                if (_glyphIndex < CurrentLine.GlyphLength)
                    return true;

                if (_lineIndex + 1 >= _lines.Length)
                    return false;

                _y += CurrentLine.BelowBaseline;
                _lineIndex++;
                _y += CurrentLine.AboveBaseline;
                _glyphIndex = -1;
            }

            return false;
        }

        private void ValidateCurrentLineGlyphRange()
        {
            ref readonly var line = ref CurrentLine;
            AssertException.ThrowIf(
                (uint)line.GlyphStart > (uint)_glyphs.Length ||
                (uint)line.GlyphLength > (uint)(_glyphs.Length - line.GlyphStart),
                "Line glyph range exceeds glyph buffer bounds.");
        }

        private VisualGlyph GetCurrentValue()
        {
            if ((uint)_lineIndex >= (uint)_lines.Length || (uint)_glyphIndex >= (uint)CurrentLine.GlyphLength)
                throw new InvalidOperationException("Enumerator is not positioned on a valid element.");

            const float scale = LayoutScale.Factor;
            var (id, cluster, x, xOffset, yOffset) = CurrentGlyph;
            return new VisualGlyph(
                id,
                x / scale,
                _y / scale,
                xOffset / scale,
                yOffset / scale
            );
        }
    }
}