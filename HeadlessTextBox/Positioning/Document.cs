using System.Diagnostics;
using HeadlessTextBox.Compositing.Contracts;
using HeadlessTextBox.Positioning.SpanEnumerating;
using HeadlessTextBox.Storage.WeightedTree;
using HeadlessTextBox.Utils;
using Icu;
using JetBrains.Annotations;

namespace HeadlessTextBox.Positioning;

// Changing locale and width is effectively the same as calculating a new Document,
// therefore not implemented
public class Document : Node<Paragraph>
{
    private readonly float _width;

    private readonly Locale? _locale;

    
    private int _subTreeScaledHeight;

    /// <summary>
    /// To distinguish with <see cref="Node{T}.SubTreeHeight"/>: <br/>
    /// <see cref="SubTreeHeightY"/>: positional height in Y <br/>
    /// <see cref="Node{T}.SubTreeHeight"/>: node tree "depth"
    /// </summary>
    public float SubTreeHeightY => LayoutScale.ToFloat(_subTreeScaledHeight);
    public int Length => SubTreeLength;
    

    private Document(
        Paragraph branch,
        float width,
        Locale? locale,
        Document? leftSubNode = null,
        Document? rightSubNode = null)
        : base(branch, leftSubNode, rightSubNode)
    {
        _width = width;
        _locale = locale;
        
        CalculateHeight();
    }

    public static Document Build(
        float width,
        SourceBuffer doc,
        Locale? locale = null)
    {
        FloatValidation.ThrowIfNegativeOrNotFinite(width, nameof(width));
        ArgumentNullException.ThrowIfNull(doc);

        var docRef = doc[..];
        using var paragraphs = new RentedList<Paragraph>(16);
        foreach (var slice in docRef.GetTextSpan().EnumerateNewLines())
            paragraphs.Add(Paragraph.Build(width, docRef.Slice(slice), locale));

        AssertException.ThrowIf(
            paragraphs.Count == 0,
            "Document.Build expected at least one paragraph.");

        return BuildBalanced(paragraphs.AsSpan(), width, locale);
    }

    private static Document BuildBalanced(
        ReadOnlySpan<Paragraph> paragraphs,
        float width,
        Locale? locale)
    {
        Debug.Assert(paragraphs.Length > 0);
        var mid = paragraphs.Length / 2;
        var left = mid > 0
            ? BuildBalanced(paragraphs[..mid], width, locale)
            : null;
        var right = mid + 1 < paragraphs.Length
            ? BuildBalanced(paragraphs[(mid + 1)..], width, locale)
            : null;
        return new Document(paragraphs[mid], width, locale, left, right);
    }


    public DocumentGlyphEnumerable SliceEnumerateVisualGlyphs(float startHeight, float spanHeight)
        => new(this, startHeight, spanHeight);

    internal VisualLineEnumerator EnumerateLines(int start, int length)
        => new(this, start, length);

    private static void ValidateVisualGlyphRange(Document document, float startHeight, float spanHeight)
    {
        ArgumentNullException.ThrowIfNull(document);
        if (!(startHeight >= 0f))
            throw new ArgumentOutOfRangeException(nameof(startHeight));
        if (!(spanHeight >= 0f))
            throw new ArgumentOutOfRangeException(nameof(spanHeight));
    }

    public VisualLine FindLineWithHeight(float y)
    {
        // Negated range check rejects NaN in addition to negative and > SubTreeHeightY values.
        if (!(y >= 0f && y <= SubTreeHeightY))
            throw new ArgumentOutOfRangeException(nameof(y));

        var scaledY = LayoutScale.ToScaledClamped(y, _subTreeScaledHeight);
        var (paraStart, paraTopScaledY, paragraph) = FindParagraphWithHeight(scaledY);
        var line = paragraph.FindLineWithScaledHeight(scaledY - paraTopScaledY);
        return line with
        {
            StartIndex = paraStart + line.StartIndex,
            ScaledTopY = paraTopScaledY + line.ScaledTopY
        };
    }

    public VisualLine FindLineWithIndex(int charIndex)
    {
        if (charIndex < 0 || charIndex > SubTreeLength)
            throw new ArgumentOutOfRangeException(nameof(charIndex));

        var (paragraph, inParaIndex, paraTopScaledY) = FindParagraphWithIndex(charIndex);
        var line = paragraph.FindLineWithIndex(inParaIndex);
        return line with
        {
            StartIndex = (charIndex - inParaIndex) + line.StartIndex,
            ScaledTopY = paraTopScaledY + line.ScaledTopY
        };
    }


    /// <summary>
    /// 
    /// </summary>
    /// <param name="start"></param>
    /// <param name="length"></param>
    /// <param name="doc">Result doc after inserting</param>
    /// <returns></returns>
    public Document Insert(int start, int length, SourceBuffer doc)
    {
        ArgumentNullException.ThrowIfNull(doc);
        WeightedTreeBounds.ValidateIndex(start, SubTreeLength, nameof(start));
        if (length < 0)
            throw new ArgumentOutOfRangeException(nameof(length));
        AssertException.ThrowIf(
            length > doc.Length || doc.Length - length != SubTreeLength,
            "SourceBuffer length does not match post-insert Document length.");

        if (length == 0)
            return this;

        if (SplitsCrLf(start, start + length, doc) || HasNewLine(doc, start, length))
            return RebuildParagraphRange(start, removedLength: 0, insertedLength: length, doc);

        return InsertInLine(start, length, doc);
    }

    private Document InsertInLine(int start, int length, SourceBuffer doc)
    {
        var (paragraph, index) = Find(start);
        var paraStart = start - index;
        var paraLength = length + paragraph.Length;
        var updatedParagraph = doc.Slice(paraStart, paraLength);

        paragraph.Update(_width, updatedParagraph, index, _locale);

        return (Document)ReplaceAndBalance(paragraph, paraStart);
    }

    public Document Remove(
        int start,
        ReadOnlySpan<char> removed,
        SourceBuffer doc)
    {
        ArgumentNullException.ThrowIfNull(doc);
        WeightedTreeBounds.ValidateRange(start, removed.Length, SubTreeLength, nameof(start), nameof(removed));
        AssertException.ThrowIf(
            doc.Length != SubTreeLength - removed.Length,
            "SourceBuffer length does not match post-remove Document length.");

        if (removed.IsEmpty)
            return this;

        if (HasNewLine(removed) || JoinsCrLf(start, doc))
            return RebuildParagraphRange(start, removedLength: removed.Length, insertedLength: 0, doc);

        return RemoveInLine(start, removed, doc);
    }

    public Document UpdateFormat(int start, int length, SourceBuffer doc)
    {
        ArgumentNullException.ThrowIfNull(doc);
        AssertException.ThrowIf(
            doc.Length != SubTreeLength,
            "Document length does not match SourceBuffer length.");
        WeightedTreeBounds.ValidateRange(start, length, SubTreeLength, nameof(start), nameof(length));

        if (length == 0)
            return this;

        UpdateFormatRange(start, length, nodeDocOffset: 0, doc);

        if (start + length == SubTreeLength)
            RefreshTrailingEmptyParagraph(doc);

        return this;
    }

    private void UpdateFormatRange(int start, int length, int nodeDocOffset, SourceBuffer doc)
    {
        var (leftSlice, middleSlice, rightSlice) = DivideRange(start, length);

        if (leftSlice.Length > 0)
        {
            Debug.Assert(LeftSubNode is not null);
            ((Document)LeftSubNode).UpdateFormatRange(leftSlice.Start, leftSlice.Length, nodeDocOffset, doc);
        }

        if (middleSlice.Length > 0)
        {
            var paraStart = nodeDocOffset + LeftLength;
            var inParaIndex = middleSlice.Start - LeftLength;
            var previousLength = Value.Length;
            Value.Update(_width, doc.Slice(paraStart, Value.Length), inParaIndex, _locale);
            AssertException.ThrowIf(
                Value.Length != previousLength,
                "Document.UpdateFormat must not change paragraph length.");
        }

        if (rightSlice.Length > 0)
        {
            Debug.Assert(RightSubNode is not null);
            ((Document)RightSubNode).UpdateFormatRange(
                rightSlice.Start - BeforeRightLength,
                rightSlice.Length,
                nodeDocOffset + BeforeRightLength,
                doc);
        }

        CalculateHeight();
    }

    private void RefreshTrailingEmptyParagraph(SourceBuffer doc)
    {
        // A trailing empty paragraph after a final newline has length 0, so UpdateFormatRange stops
        // before visiting it; refresh it because its line height comes from TryGetFormatAt(Length).
        if (RightSubNode is not null)
        {
            ((Document)RightSubNode).RefreshTrailingEmptyParagraph(doc);
            CalculateHeight();
            return;
        }

        if (Value.Length == 0)
        {
            Value.Update(_width, doc.Slice(doc.Length, 0), 0, _locale);
            CalculateHeight();
        }
    }

    internal Slice FindParagraphRange(int charIndex)
    {
        WeightedTreeBounds.ValidateIndex(charIndex, SubTreeLength, nameof(charIndex));
        var (paragraph, inParaIndex) = Find(charIndex);
        return new Slice(charIndex - inParaIndex, paragraph.Length);
    }

    private Document RemoveInLine(int start, ReadOnlySpan<char> removed, SourceBuffer doc)
    {
        var (paragraph, relativeIndex) = Find(start);
        var paraStart = start - relativeIndex;
        var paraLength = paragraph.Length - removed.Length;
        var updatedParagraph = doc.Slice(paraStart, paraLength);

        paragraph.Update(_width, updatedParagraph, relativeIndex, _locale);

        return (Document)ReplaceAndBalance(paragraph, paraStart);
    }

    private Document RebuildParagraphRange(int editStart, int removedLength, int insertedLength, SourceBuffer doc)
    {
        var (remaining, rangeStart, rangeEndNew) = PopAffectedParagraphSpan(editStart, removedLength, insertedLength, doc);
        return InsertRebuiltParagraphs(remaining, rangeStart, rangeEndNew, doc);
    }

    private (Document? Remaining, int RangeStart, int RangeEndNew) PopAffectedParagraphSpan(
        int editStart,
        int removedLength,
        int insertedLength,
        SourceBuffer doc)
    {
        Document? document = this;
        var (_, inFirstParaIndex) = document.Find(editStart);
        var rangeStart = editStart - inFirstParaIndex;
        var rangeEndOld = rangeStart;

        // An edit at the start of a paragraph preceded by '\r' can split or form a "\r\n" break across the boundary.
        if (inFirstParaIndex == 0 && rangeStart > 0 && ReadCharAt(doc, rangeStart - 1) == '\r')
        {
            var (_, prevInIndex) = document.Find(rangeStart - 1);
            var prevStart = (rangeStart - 1) - prevInIndex;
            var poppedPrev = TryPopParagraphAt(ref document, prevStart, out var prevLength);
            AssertException.ThrowIf(!poppedPrev, "Expected preceding paragraph ending with '\\r'.");
            AssertException.ThrowIf(prevStart + prevLength != rangeStart, "Preceding paragraph length mismatch.");
            rangeStart = prevStart;
        }

        var editEndOld = editStart + removedLength;
        var poppedAny = rangeEndOld > rangeStart;
        while (rangeEndOld < editEndOld || (!poppedAny && rangeEndOld <= editStart))
        {
            if (!TryPopParagraphAt(ref document, rangeStart, out var poppedLength))
                break;

            rangeEndOld += poppedLength;
            poppedAny = true;
            if (poppedLength == 0)
                break;
        }

        var rangeEndNew = rangeEndOld - removedLength + insertedLength;
        // Expand rightward if the rebuilt tail lacks a valid paragraph terminator before the following paragraph
        // (e.g., merging after newline deletion or pairing a trailing '\r' with an adjacent '\n').
        while (rangeEndNew < doc.Length && rangeEndNew > rangeStart)
        {
            var lastChar = ReadCharAt(doc, rangeEndNew - 1);
            var endsWithCleanBreak = lastChar == '\n'
                || (lastChar == '\r' && ReadCharAt(doc, rangeEndNew) != '\n');
            if (endsWithCleanBreak)
                break;

            var poppedNext = TryPopParagraphAt(ref document, rangeStart, out var poppedLength);
            AssertException.ThrowIf(!poppedNext, "Expected a following paragraph before end of document.");
            rangeEndOld += poppedLength;
            rangeEndNew += poppedLength;
        }

        if (rangeEndNew == doc.Length)
            TryPopParagraphAt(ref document, rangeStart, out _);

        return (document, rangeStart, rangeEndNew);
    }

    private Document InsertRebuiltParagraphs(Document? document, int rangeStart, int rangeEndNew, SourceBuffer doc)
    {
        var rebuiltLength = rangeEndNew - rangeStart;
        var isAtEndOfDocument = rangeEndNew == doc.Length;

        if (rebuiltLength > 0 || isAtEndOfDocument)
        {
            var insertOffset = rangeStart;
            var rebuiltRef = doc.Slice(rangeStart, rebuiltLength);
            foreach (var slice in rebuiltRef.GetTextSpan().EnumerateNewLines())
            {
                if (!isAtEndOfDocument && slice.Length == 0)
                    continue;

                var paragraph = Paragraph.Build(_width, rebuiltRef.Slice(slice), _locale);
                document = document is null
                    ? new Document(paragraph, _width, _locale)
                    : (Document)document.InsertAndBalance(insertOffset, paragraph);
                insertOffset += slice.Length;
            }
        }

        AssertException.ThrowIf(
            document is null || document.SubTreeLength != doc.Length,
            "Document length drifted from SourceBuffer after rebuilding paragraph range.");
        return document!;
    }

    private static bool TryPopParagraphAt(ref Document? document, int index, out int poppedLength)
    {
        if (document is null || index > document.SubTreeLength)
        {
            poppedLength = 0;
            return false;
        }

        var (paragraph, relIndex) = document.Find(index);
        if (relIndex != 0)
        {
            poppedLength = 0;
            return false;
        }

        poppedLength = paragraph.Length;
        document = (Document?)document.PopAndBalance(index);
        return true;
    }

    private static bool SplitsCrLf(int insertStart, int insertEnd, SourceBuffer postInsertDoc)
        => insertStart > 0
           && insertEnd < postInsertDoc.Length
           && ReadCharAt(postInsertDoc, insertStart - 1) == '\r'
           && ReadCharAt(postInsertDoc, insertEnd) == '\n';

    private static bool JoinsCrLf(int removeStart, SourceBuffer postRemoveDoc)
        => removeStart > 0
           && removeStart < postRemoveDoc.Length
           && ReadCharAt(postRemoveDoc, removeStart - 1) == '\r'
           && ReadCharAt(postRemoveDoc, removeStart) == '\n';

    private static char ReadCharAt(SourceBuffer doc, int index)
    {
        Span<char> buffer = stackalloc char[1];
        doc.CopyTextTo(index, 1, buffer);
        return buffer[0];
    }


    protected override Node<Paragraph> BuildChildNode(
        Paragraph value,
        Node<Paragraph>? leftSubNode = null,
        Node<Paragraph>? rightSubNode = null)
    {
        return new Document(value, _width, _locale, (Document?)leftSubNode, (Document?)rightSubNode);
    }

    protected override void InsertToCurrentT(Paragraph value, int splitIndex)
    {
        RightSubNode = InsertToSubNode(RightSubNode, value, 0);
    }

    protected override void Recalculate()
    {
        base.Recalculate();
        CalculateHeight();
    }

    private void CalculateHeight()
    {
        _subTreeScaledHeight =
            Value.ScaledHeight
            + (((Document?)LeftSubNode)?._subTreeScaledHeight ?? 0)
            + (((Document?)RightSubNode)?._subTreeScaledHeight ?? 0);
    }
    

    private static bool HasNewLine(ReadOnlySpan<char> text) => text.IndexNewLine() >= 0;

    private static bool HasNewLine(SourceBuffer doc, int start, int length)
    {
        using var enumerator = doc.SliceEnumerateText(start, length);
        while (enumerator.MoveNext())
        {
            if (enumerator.Current.IndexNewLine() >= 0)
                return true;
        }

        return false;
    }


    private (int Start, int ParaTopScaledY, Paragraph Paragraph) FindParagraphWithHeight(int scaledY)
    {
        Debug.Assert(scaledY >= 0 && scaledY <= _subTreeScaledHeight);

        var left = (Document?)LeftSubNode;
        var leftScaledHeight = left?._subTreeScaledHeight ?? 0;
        if (scaledY < leftScaledHeight)
        {
            Debug.Assert(left is not null);
            return left.FindParagraphWithHeight(scaledY);
        }

        var right = (Document?)RightSubNode;
        var beforeRightScaledHeight = leftScaledHeight + Value.ScaledHeight;
        if (right is not null && scaledY >= beforeRightScaledHeight)
        {
            var (rightStart, rightParaTopScaledY, para) = right.FindParagraphWithHeight(scaledY - beforeRightScaledHeight);
            return (BeforeRightLength + rightStart, beforeRightScaledHeight + rightParaTopScaledY, para);
        }

        return (LeftLength, leftScaledHeight, Value);
    }

    private (Paragraph Paragraph, int RelativeIndex, int ParaTopScaledY) FindParagraphWithIndex(int absoluteIndex)
    {
        var leftScaledHeight = ((Document?)LeftSubNode)?._subTreeScaledHeight ?? 0;
        switch (CheckLeftRight(absoluteIndex))
        {
            case < 0:
                Debug.Assert(LeftSubNode is not null);
                return ((Document)LeftSubNode).FindParagraphWithIndex(absoluteIndex);
            case 0:
                return (Value, absoluteIndex - LeftLength, leftScaledHeight);
            case > 0:
                Debug.Assert(RightSubNode is not null);
                var (para, relIndex, rightParaTopScaledY) = ((Document)RightSubNode).FindParagraphWithIndex(absoluteIndex - BeforeRightLength);
                return (para, relIndex, leftScaledHeight + Value.ScaledHeight + rightParaTopScaledY);
        }
    }


    public readonly struct DocumentGlyphEnumerable
    {
        private readonly Document _document;
        private readonly float _startHeight;
        private readonly float _spanHeight;

        public DocumentGlyphEnumerable(Document document, float startHeight, float spanHeight)
        {
            ValidateVisualGlyphRange(document, startHeight, spanHeight);
            _document = document;
            _startHeight = startHeight;
            _spanHeight = spanHeight;
        }

        [MustDisposeResource]
        public DocumentGlyphEnumerator GetEnumerator() => new(_document, _startHeight, _spanHeight);
    }

    [MustDisposeResource]
    public ref struct DocumentGlyphEnumerator
    {
        private int _paraTopScaledY;
        private int _currentParaScaledHeight;
        private NodeEnumerator _paragraphEnumerator;
        private Paragraph.VisualGlyphEnumerator _paraGlyphEnumerator;
        
        public VisualGlyph Current => _paraGlyphEnumerator.Current;
        
        public DocumentGlyphEnumerator(Document document, float startHeight, float spanHeight)
        {
            ValidateVisualGlyphRange(document, startHeight, spanHeight);

            if (startHeight > document.SubTreeHeightY)
            {
                _paraTopScaledY = 0;
                _currentParaScaledHeight = 0;
                _paragraphEnumerator = default;
                _paraGlyphEnumerator = default;
                return;
            }

            var scaledStart = LayoutScale.ToScaledClamped(startHeight, document._subTreeScaledHeight);
            var scaledEnd = LayoutScale.ToScaledClamped((double)startHeight + spanHeight, document._subTreeScaledHeight);
            var (startIndex, startParaTopScaledY, _) = document.FindParagraphWithHeight(scaledStart);
            var (endIndex, _, endParagraph) = document.FindParagraphWithHeight(scaledEnd);
            var length = endIndex + endParagraph.Length - startIndex;

            _paraTopScaledY = startParaTopScaledY;
            _paragraphEnumerator = document.GetEnumerator(startIndex, length);
            if (_paragraphEnumerator.MoveNext())
            {
                var current = _paragraphEnumerator.Current;
                _currentParaScaledHeight = current.ScaledHeight;
                _paraGlyphEnumerator = current.GetEnumerator(_paraTopScaledY);
            }
            else
            {
                _currentParaScaledHeight = 0;
                _paraGlyphEnumerator = default;
            }
        }

        public bool MoveNext()
        {
            while (!_paraGlyphEnumerator.MoveNext())
            {
                if (!_paragraphEnumerator.MoveNext())
                    return false;

                _paraTopScaledY += _currentParaScaledHeight;
                var current = _paragraphEnumerator.Current;
                _currentParaScaledHeight = current.ScaledHeight;
                _paraGlyphEnumerator = current.GetEnumerator(_paraTopScaledY);
            }

            return true;
        }
        
        public void Dispose() => _paragraphEnumerator.Dispose();
    }

    [MustDisposeResource]
    internal ref struct VisualLineEnumerator
    {
        private Paragraph? _currentParagraph;
        private int _lineIndex;
        private int _lineStartIndex;
        private int _lineTopScaledY;
        private readonly int _endIndex;
        private bool _started;
        private NodeEnumerator _paragraphEnumerator;

        public VisualLine Current
        {
            get
            {
                if (!_started || _currentParagraph is null)
                    throw new InvalidOperationException("Enumerator is not positioned on a valid element.");

                return new VisualLine(
                    _currentParagraph.Lines.Slice(_lineIndex, 1),
                    _lineStartIndex,
                    _lineTopScaledY,
                    LayoutScale.Factor);
            }
        }

        public VisualLineEnumerator(Document document, int start, int length)
        {
            ArgumentNullException.ThrowIfNull(document);
            WeightedTreeBounds.ValidateRange(start, length, document.SubTreeLength, nameof(start), nameof(length));

            if (length == 0)
            {
                _currentParagraph = null;
                _lineIndex = 0;
                _lineStartIndex = 0;
                _lineTopScaledY = 0;
                _endIndex = 0;
                _started = false;
                _paragraphEnumerator = default;
                return;
            }

            var (startPara, inParaIndex, paraTopScaledY) = document.FindParagraphWithIndex(start);
            var paraStart = start - inParaIndex;
            var (startLineIndex, inLineIndex, lineTopInParaScaledY) = startPara.FindLineLocationWithIndex(inParaIndex);

            _currentParagraph = startPara;
            _lineIndex = startLineIndex;
            _lineStartIndex = start - inLineIndex;
            _lineTopScaledY = paraTopScaledY + lineTopInParaScaledY;
            _endIndex = start + length;
            _started = false;

            // Start the tree enumerator at the next paragraph boundary through the end of the document
            // so NodeEnumerator never sees a partial paragraph and never invokes Paragraph.Split.
            var nextParaStart = paraStart + startPara.Length;
            _paragraphEnumerator = nextParaStart < _endIndex
                ? document.GetEnumerator(nextParaStart, document.SubTreeLength - nextParaStart)
                : default;
        }

        // Intentionally omit GetEnumerator() => this: foreach copies value-type enumerators
        // and disposes the copy, risking double-return of the underlying pooled NodeEnumerator buffer.
        public bool MoveNext()
        {
            if (_currentParagraph is null)
                return false;

            if (!_started)
            {
                _started = true;
                return true;
            }

            var currentLine = _currentParagraph.Lines[_lineIndex];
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
            if (_lineIndex < _currentParagraph.Lines.Length)
                return true;

            var moved = _paragraphEnumerator.MoveNext();
            AssertException.ThrowIf(!moved, "Document line enumeration ended before reaching range end.");
            var nextPara = _paragraphEnumerator.Current;
            AssertException.ThrowIf(nextPara.Lines.Length == 0, "Document paragraph contains no visual lines.");
            _currentParagraph = nextPara;
            _lineIndex = 0;
            return true;
        }

        public void Dispose()
        {
            _currentParagraph = null;
            _paragraphEnumerator.Dispose();
        }
    }
}