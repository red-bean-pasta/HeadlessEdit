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
    private int _dirtyFrom = int.MaxValue;

    public Paragraph(int length)
    {
        if (length < 0)
            throw new ArgumentOutOfRangeException(nameof(length));

        CharCount = length;
    }

    /// <summary>Whether the paragraph has up-to-date geometry available to read.</summary>
    public bool HasLayout => _lineManager is not null && _dirtyFrom == int.MaxValue;

    private LineManager Layout => HasLayout
        ? _lineManager!
        : throw new InvalidOperationException("The paragraph needs layout before its geometry can be read.");

    public void ClearLayout()
    {
        _lineManager = null;
        _dirtyFrom = int.MaxValue;
    }

    /// <summary>Records the new length and the start of the changed suffix.</summary>
    public void Invalidate(int newLength, int changeIndex)
    {
        if (newLength < 0)
            throw new ArgumentOutOfRangeException(nameof(newLength));
        if (changeIndex < 0 || changeIndex > Math.Min(CharCount, newLength))
            throw new ArgumentOutOfRangeException(nameof(changeIndex));

        // The prefix before the earliest change is still valid in the retained layout.
        if (_lineManager is not null)
            _dirtyFrom = Math.Min(_dirtyFrom, changeIndex);

        CharCount = newLength;
    }
    
    
    public int Length => CharCount;

    /// <summary>
    /// Total height of the paragraph in <see cref="LayoutScale.Factor"/> (<c>1/64</c> pixel) fixed-point units.
    /// </summary>
    public int ScaledHeight => Layout.Height;

    public void Update(float lineWidth, in SourceRef paragraph, Locale? locale)
    {
        FloatValidation.ThrowIfNegativeOrNotFinite(lineWidth, nameof(lineWidth));
        if (paragraph.Length != CharCount)
            throw new ArgumentException("Source length must match the paragraph length.", nameof(paragraph));

        var text = paragraph.GetTextSpan();
        Debug.Assert(text[..^text.TrailingNewLineLength()].IndexNewLine() < 0);
        
        var changeIndex = HasLayout || _lineManager is null ? 0 : _dirtyFrom;
        var layout = _lineManager ?? new LineManager();
        try
        {
            var updateIndex = InvalidateLinesFromPrevious(layout, changeIndex);
            LinePositionHelper.ShapeSourceAndAppendToLine(lineWidth, paragraph[updateIndex..], layout, locale, LayoutScale.Factor);
        }
        catch
        {
            // A failed reshape may have truncated or partially rewritten the retained layout.
            ClearLayout();
            throw;
        }

        _lineManager = layout;
        _dirtyFrom = int.MaxValue;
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
