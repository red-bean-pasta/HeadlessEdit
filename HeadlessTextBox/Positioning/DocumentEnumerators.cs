using HeadlessTextBox.Storage.Avl;
using HeadlessTextBox.Utils;
using JetBrains.Annotations;

namespace HeadlessTextBox.Positioning;

public readonly struct DocumentGlyphEnumerable
{
    private readonly Document _document;
    private readonly float _startHeight;
    private readonly float _spanHeight;
    private readonly Slice? _paragraphRange;

    public DocumentGlyphEnumerable(Document document, float startHeight, float spanHeight)
    {
        ArgumentNullException.ThrowIfNull(document);
        if (!(startHeight >= 0f))
            throw new ArgumentOutOfRangeException(nameof(startHeight));
        if (!(spanHeight >= 0f))
            throw new ArgumentOutOfRangeException(nameof(spanHeight));

        _document = document;
        _startHeight = startHeight;
        _spanHeight = spanHeight;
        _paragraphRange = null;
    }

    /// <summary>Enumerates whole paragraphs from a range beginning at a paragraph boundary.</summary>
    public DocumentGlyphEnumerable(Document document, Slice paragraphRange)
    {
        ArgumentNullException.ThrowIfNull(document);
        _document = document;
        _paragraphRange = paragraphRange;
        _startHeight = _spanHeight = 0;
    }

    [MustDisposeResource]
    public DocumentGlyphEnumerator GetEnumerator()
    {
        if (_document is null)
            throw new InvalidOperationException("Cannot iterate an uninitialized DocumentGlyphEnumerable.");

        return _paragraphRange is { } range
            ? _document.CreateParagraphGlyphEnumerator(range)
            : _document.CreateVisualGlyphEnumerator(_startHeight, _spanHeight);
    }
}

[MustDisposeResource]
public ref struct DocumentGlyphEnumerator
{
    private int _paraTopScaledY;
    private int _currentParaScaledHeight;
    private int _remainingLength;
    private AvlCursor<Paragraph, ParagraphSummary> _cursor;
    private Paragraph.VisualGlyphEnumerator _paraGlyphEnumerator;

    public VisualGlyph Current => _paraGlyphEnumerator.Current;

    // Minimal visibility callable by Document; transfers pooled AvlCursor ownership from Document.
    // External callers use Document.SliceEnumerateVisualGlyphs or Document.CreateVisualGlyphEnumerator.
    internal DocumentGlyphEnumerator(
        AvlCursor<Paragraph, ParagraphSummary> cursor,
        int startParaTopScaledY,
        int remainingLength)
    {
        AssertException.ThrowIf(remainingLength <= 0, "DocumentGlyphEnumerator requires a positive remaining length.");

        _paraTopScaledY = startParaTopScaledY;
        _currentParaScaledHeight = 0;
        _remainingLength = remainingLength;
        _cursor = cursor;
        _paraGlyphEnumerator = default;
    }

    // Intentionally omit GetEnumerator() => this: foreach copies value-type enumerators
    // and disposes the copy, risking double-return of the underlying pooled AvlCursor buffer.
    public bool MoveNext()
    {
        while (!_paraGlyphEnumerator.MoveNext())
        {
            if (_remainingLength <= 0)
            {
                _cursor.Reset();
                return false;
            }

            var moved = _cursor.MoveNext();
            AssertException.ThrowIf(!moved, "Document glyph enumeration ended before reaching range end.");

            _paraTopScaledY += _currentParaScaledHeight;
            var current = _cursor.Current;
            _remainingLength -= current.Length;
            _currentParaScaledHeight = current.ScaledHeight;
            _paraGlyphEnumerator = current.GetEnumerator(_paraTopScaledY);
        }

        return true;
    }

    public void Dispose()
    {
        _remainingLength = 0;
        _paraGlyphEnumerator = default;
        _cursor.Dispose();
    }
}

[MustDisposeResource]
public ref struct VisualLineEnumerator
{
    private Paragraph? _currentParagraph;
    private int _lineIndex;
    private int _lineStartIndex;
    private int _lineTopScaledY;
    private readonly int _endIndex;
    private bool _started;
    private AvlCursor<Paragraph, ParagraphSummary> _cursor;

    public VisualLine Current
    {
        get
        {
            if (!_started || _currentParagraph is null)
                throw new InvalidOperationException("Enumerator is not positioned on a valid element.");

            return new VisualLine(
                _currentParagraph.GetLine(_lineIndex),
                _lineStartIndex,
                _lineTopScaledY,
                LayoutScale.Factor);
        }
    }

    // Minimal visibility callable by Document.EnumerateLines; transfers ParagraphSummary and pooled AvlCursor ownership.
    internal VisualLineEnumerator(
        Paragraph startParagraph,
        int startLineIndex,
        int lineStartIndex,
        int lineTopScaledY,
        int endIndex,
        AvlCursor<Paragraph, ParagraphSummary> cursor)
    {
        ArgumentNullException.ThrowIfNull(startParagraph);
        AssertException.ThrowIf(
            startLineIndex < 0 || startLineIndex >= startParagraph.LineCount,
            "VisualLineEnumerator startLineIndex is out of range.");
        AssertException.ThrowIf(
            endIndex <= lineStartIndex,
            "VisualLineEnumerator endIndex must exceed lineStartIndex.");

        _currentParagraph = startParagraph;
        _lineIndex = startLineIndex;
        _lineStartIndex = lineStartIndex;
        _lineTopScaledY = lineTopScaledY;
        _endIndex = endIndex;
        _started = false;
        _cursor = cursor;
    }

    // Intentionally omit GetEnumerator() => this: foreach copies value-type enumerators
    // and disposes the copy, risking double-return of the underlying pooled AvlCursor buffer.
    public bool MoveNext()
    {
        if (_currentParagraph is null)
            return false;

        if (!_started)
        {
            _started = true;
            return true;
        }

        var currentLine = _currentParagraph.GetLine(_lineIndex);
        AssertException.ThrowIf(
            currentLine.CharLength <= 0,
            "Document line enumeration encountered a zero-length line mid-range.");

        _lineStartIndex += currentLine.CharLength;
        _lineTopScaledY += currentLine.Height;

        if (_lineStartIndex >= _endIndex)
        {
            _currentParagraph = null;
            return false;
        }

        _lineIndex++;
        if (_lineIndex < _currentParagraph.LineCount)
            return true;

        var moved = _cursor.MoveNext();
        AssertException.ThrowIf(!moved, "Document line enumeration ended before reaching range end.");
        var nextPara = _cursor.Current;
        AssertException.ThrowIf(nextPara.LineCount == 0, "Document paragraph contains no visual lines.");
        _currentParagraph = nextPara;
        _lineIndex = 0;
        return true;
    }

    public void Dispose()
    {
        _currentParagraph = null;
        _cursor.Dispose();
    }
}
