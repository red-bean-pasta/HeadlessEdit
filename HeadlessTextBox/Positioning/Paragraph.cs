using System.Diagnostics;
using HeadlessTextBox.Compositing.Contracts;
using HeadlessTextBox.Positioning.LineManaging;
using HeadlessTextBox.Positioning.SpanEnumerating;
using HeadlessTextBox.Storage.WeightedTree;
using Icu;

namespace HeadlessTextBox.Positioning;

public class Paragraph : IWeighted
{
    public int CharCount { get; private set; }
    
    private readonly LineManager _lineManager = new();
    
    
    public int Length => CharCount;

    /// <summary>
    /// Total height of the paragraph in <see cref="LayoutScale.Factor"/> (<c>1/64</c> pixel) fixed-point units.
    /// </summary>
    public int ScaledHeight => _lineManager.Height;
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
        
        var updateIndex = InvalidateLinesFromPrevious(changeIndex);
        
        var updateRef = paragraph[updateIndex..];
        LinePositionHelper.ShapeSourceAndAppendToLine(lineWidth, updateRef, _lineManager, locale, LayoutScale.Factor);
        
        CharCount = paragraph.Length;
    }

    private int InvalidateLinesFromPrevious(int changeIndex)
    {
        if (_lineManager.Lines.Count == 0)
            return 0;

        var (lineIndex, inLineIndex) = _lineManager.FindIndex(changeIndex);
        if (lineIndex == 0)
        {
            _lineManager.InvalidateAndRemoveLines(0);
            return 0;
        }

        // Rewrap to the start of previous line
        var updateIndex = changeIndex - inLineIndex - _lineManager.Lines[lineIndex - 1].CharLength;
        _lineManager.InvalidateAndRemoveLines(lineIndex - 1);
        return updateIndex;
    }
    
    
    /// <summary>
    /// Span over the paragraph's laid-out lines. The span is invalidated by subsequent <see cref="Update"/> calls.
    /// </summary>
    public ReadOnlySpan<Line> Lines => _lineManager.LinesAsSpan;

    /// <summary>
    /// Locates the line containing <paramref name="charIndex"/>, returning its line index,
    /// offset within the line, and top Y in <see cref="LayoutScale.Factor"/> (<c>1/64</c> pixel) units.
    /// </summary>
    public (int LineIndex, int InLineIndex, int TopScaledY) FindLineLocationWithIndex(int charIndex)
        => _lineManager.FindLineWithIndex(charIndex);

    public VisualGlyphEnumerator GetEnumerator() => new(_lineManager.LinesAsSpan);

    /// <summary>
    /// Returns a glyph enumerator starting at <paramref name="baseScaledY"/> in
    /// <see cref="LayoutScale.Factor"/> (<c>1/64</c> pixel) units.
    /// </summary>
    public VisualGlyphEnumerator GetEnumerator(int baseScaledY) => new(_lineManager.LinesAsSpan, baseScaledY);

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
        var (lineIndex, startIndex, rawTopY) = _lineManager.FindLineWithHeight(scaledY);
        return new VisualLine(_lineManager.LinesAsSpan.Slice(lineIndex, 1), startIndex, rawTopY, LayoutScale.Factor);
    }

    public VisualLine FindLineWithIndex(int charIndex)
    {
        var (lineIndex, inLineIndex, rawTopY) = _lineManager.FindLineWithIndex(charIndex);
        return new VisualLine(_lineManager.LinesAsSpan.Slice(lineIndex, 1), charIndex - inLineIndex, rawTopY, LayoutScale.Factor);
    }
    
    
    public ref struct VisualGlyphEnumerator
    {
        private int _y;
        
        private int _lineIndex = 0;
        private int _glyphIndex = -1;
        private readonly ReadOnlySpan<Line> _lines;

        
        private Line CurrentLine => _lines[_lineIndex];
        private LineGlyph CurrentGlyph => CurrentLine.Glyphs[_glyphIndex];
        
        public VisualGlyph Current => GetCurrentValue();
        
        
        public VisualGlyphEnumerator(ReadOnlySpan<Line> lines, int baseScaledY = 0)
        {
            _lines = lines;
            _lineIndex = 0;
            _glyphIndex = -1;
            _y = baseScaledY + (_lines.Length > 0 ? _lines[_lineIndex].AboveBaseline : 0);
        }

        public VisualGlyphEnumerator(List<Line> lines) : this(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(lines))
        { }

        public VisualGlyphEnumerator GetEnumerator() => this;

        
        public bool MoveNext()
        {
            while (_lineIndex < _lines.Length)
            {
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

        private VisualGlyph GetCurrentValue()
        {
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