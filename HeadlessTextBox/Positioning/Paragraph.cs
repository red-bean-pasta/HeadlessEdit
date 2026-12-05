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
    
    private LineManager? _lineManager;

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

    public (int LineIndex, int StartCharIndex, int TopScaledY) FindLineLocationWithHeight(int scaledY)
        => Layout.FindLineWithHeight(scaledY);
}
