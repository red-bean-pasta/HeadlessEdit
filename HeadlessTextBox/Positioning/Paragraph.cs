using System.Diagnostics;
using HeadlessTextBox.Compositing.Contracts;
using HeadlessTextBox.Positioning.LineManaging;
using HeadlessTextBox.Storage.WeightedTree;
using Icu;

namespace HeadlessTextBox.Positioning;

public class Paragraph: IBranch<Paragraph>
{
    private const int OptimizeScale = 64;
    
    public int CharCount { get; private set; }
    
    private readonly LineManager _lineManager = new();
    
    
    public int Length => CharCount;
    public float Height => (float)_lineManager.TotalHeight / OptimizeScale;
    
    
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
        Debug.Assert(!paragraph.GetTextSpan().IsWhiteSpace());
        
        var updateIndex = InvalidateLinesFromPrevious(changeIndex);
        
        var updateRef = paragraph[updateIndex..];
        if (updateRef.Length == 0) 
            return;
        LinePositionHelper.ShapeSourceAndAppendToLine(lineWidth, updateRef, _lineManager, locale, OptimizeScale);
        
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
    
    
    public VisualGlyphEnumerator GetEnumerator() => new(_lineManager.LinesAsSpan);

    public VisualGlyphEnumerator SliceEnumerateLineVisualGlyphs(float y, out int startIndex, out float topY)
    {
        var lineIndex = _lineManager.FindLineByHeight((int)(y * OptimizeScale), out startIndex, out var rawTopY);
        topY = (float)rawTopY / OptimizeScale;
        return new VisualGlyphEnumerator(_lineManager.LinesAsSpan.Slice(lineIndex, 1));
    }

    public VisualGlyphEnumerator SliceEnumerateLineVisualGlyphs(int charIndex, out int startIndex, out float topY)
    {
        var (lineIndex, inLineIndex) = _lineManager.FindIndex(charIndex, out var rawTopY);
        startIndex = charIndex - inLineIndex;
        topY = (float)rawTopY / OptimizeScale;
        return new VisualGlyphEnumerator(_lineManager.LinesAsSpan.Slice(lineIndex, 1));
    }


    [Obsolete("Splitting without SourceRef results in incorrect position")]
    public (Paragraph, Paragraph) Split(int index) => throw new NotImplementedException();
    
    
    public ref struct VisualGlyphEnumerator
    {
        private int _y;
        
        private int _lineIndex = 0;
        private int _glyphIndex = -1;
        private readonly ReadOnlySpan<Line> _lines;

        
        private Line CurrentLine => _lines[_lineIndex];
        private LineGlyph CurrentGlyph => CurrentLine.Glyphs[_glyphIndex];
        
        public int CurrentLineCharLength => CurrentLine.CharLength;
        public float CurrentLineWidth => (float)CurrentLine.Width / OptimizeScale;
        public float CurrentLineHeight => (float)CurrentLine.Height / OptimizeScale;
        public VisualGlyph Current => GetCurrentValue();
        
        
        public VisualGlyphEnumerator(ReadOnlySpan<Line> lines)
        {
            _lines = lines;
            _lineIndex = 0;
            _glyphIndex = -1;
            _y = _lines.Length > 0 ? _lines[_lineIndex].AboveBaseline : 0;
        }

        public VisualGlyphEnumerator(List<Line> lines) : this(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(lines))
        { }

        public VisualGlyphEnumerator GetEnumerator() => this;

        
        public bool MoveNext()
        {
            if (_lineIndex >= _lines.Length)
                return false;
            
            _glyphIndex++;
            if (_glyphIndex < CurrentLine.GlyphLength)
                return true;
        
            if (_lineIndex + 1 >= _lines.Length)
                return false;
            
            _y += CurrentLine.BelowBaseline;
            _lineIndex++;
            _y += CurrentLine.AboveBaseline;
            _glyphIndex = 0;
            return true;
        }

        private VisualGlyph GetCurrentValue()
        {
            const float scale = OptimizeScale;
            var (id, charCount, x, xOffset, yOffset) = CurrentGlyph;
            return new VisualGlyph(
                id,
                charCount,
                x / scale,
                _y / scale,
                xOffset / scale,
                yOffset / scale
            );
        }
    }
}