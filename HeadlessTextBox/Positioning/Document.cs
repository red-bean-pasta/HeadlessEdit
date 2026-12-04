using HeadlessTextBox.Compositing.Contracts;
using HeadlessTextBox.Positioning.SpanEnumerating;
using HeadlessTextBox.Storage.Avl;
using HeadlessTextBox.Storage.WeightedTree;
using HeadlessTextBox.Utils;
using Icu;
using JetBrains.Annotations;

namespace HeadlessTextBox.Positioning;

// Internal AVL node summary used by Document's balanced paragraph tree and white-box tests.
internal readonly record struct ParagraphSummary(int Length, int ScaledHeight) : IWeighted;

// Changing locale and width is effectively the same as calculating a new Document,
// therefore not implemented
public class Document
{
    private static readonly SummarizeNode<Paragraph, ParagraphSummary> SummarizeParagraph =
        static (paragraph, left, right) => new ParagraphSummary(
            paragraph.Length + left.Length + right.Length,
            paragraph.ScaledHeight + left.ScaledHeight + right.ScaledHeight);

    private static readonly WeightedNodeUpdater<Paragraph, InLineUpdateState, int> UpdateParagraphInLineDelegate =
        UpdateParagraphInLine;

    private AvlNode<Paragraph, ParagraphSummary> _root;
    private readonly float _width;
    private readonly Locale? _locale;

    // White-box test seam exposing the internal paragraph AVL tree root.
    internal AvlNode<Paragraph, ParagraphSummary> Root => _root;
    private int TotalScaledHeight => _root.Summary.ScaledHeight;

    public float SubTreeHeightY => LayoutScale.ToFloat(TotalScaledHeight);
    public int Length => _root.Summary.Length;

    private Document(
        AvlNode<Paragraph, ParagraphSummary> root,
        float width,
        Locale? locale)
    {
        _root = root;
        _width = width;
        _locale = locale;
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

        var root = AvlNode<Paragraph, ParagraphSummary>.BuildBalanced(paragraphs.AsSpan(), SummarizeParagraph);
        AssertException.ThrowIf(
            root is null,
            "Document.Build expected at least one paragraph.");

        return new Document(root!, width, locale);
    }

    public DocumentGlyphEnumerable SliceEnumerateVisualGlyphs(float startHeight, float spanHeight)
        => new(this, startHeight, spanHeight);

    [MustDisposeResource]
    public DocumentGlyphEnumerator CreateVisualGlyphEnumerator(float startHeight, float spanHeight)
    {
        ValidateVisualGlyphRange(startHeight, spanHeight);

        if (startHeight > SubTreeHeightY)
            return default;

        var scaledStart = LayoutScale.ToScaledClamped(startHeight, TotalScaledHeight);
        var scaledEnd = LayoutScale.ToScaledClamped((double)startHeight + spanHeight, TotalScaledHeight);
        var (startIndex, startParaTopScaledY, _) = FindParagraphWithHeight(_root, scaledStart);
        var (endIndex, _, endParagraph) = FindParagraphWithHeight(_root, scaledEnd);
        var length = endIndex + endParagraph.Length - startIndex;

        return CreateParagraphGlyphEnumerator(new Slice(startIndex, length), startParaTopScaledY);
    }

    /// <summary>Enumerates whole paragraphs with Y measured from the first paragraph's top.</summary>
    [MustDisposeResource]
    public DocumentGlyphEnumerator CreateParagraphGlyphEnumerator(Slice range)
        => CreateParagraphGlyphEnumerator(range, 0);

    private DocumentGlyphEnumerator CreateParagraphGlyphEnumerator(Slice range, int startScaledY)
    {
        WeightedTreeBounds.ValidateRange(range.Start, range.Length, Length, nameof(range), nameof(range));
        if (range.Length == 0)
            return default;

        var cursor = WeightedAvl.SeekCursor(_root, range.Start, out var startOffset);
        if (startOffset != 0)
        {
            cursor.Dispose();
            throw new ArgumentException("Expected a paragraph boundary.", nameof(range));
        }

        return new DocumentGlyphEnumerator(cursor, startScaledY, range.Length);
    }

    [MustDisposeResource]
    public VisualLineEnumerator EnumerateLines(int start, int length) => EnumerateLines(start, length, null);

    /// <summary>Uses the document top as the Y origin unless an origin character is supplied.</summary>
    [MustDisposeResource]
    public VisualLineEnumerator EnumerateLines(int start, int length, int? originIndex)
    {
        WeightedTreeBounds.ValidateRange(start, length, Length, nameof(start), nameof(length));

        if (length == 0)
            return default;

        var (startPara, inParaIndex, paraTopScaledY) = originIndex is { } origin
            ? FindParagraphRelativeTo(origin, start)
            : FindParagraphWithIndex(_root, start);
        var paraStart = start - inParaIndex;
        var (startLineIndex, inLineIndex, lineTopInParaScaledY) = startPara.FindLineLocationWithIndex(inParaIndex);
        var endIndex = start + length;

        var nextParaStart = paraStart + startPara.Length;
        AvlCursor<Paragraph, ParagraphSummary> cursor;
        if (nextParaStart < endIndex)
        {
            cursor = WeightedAvl.SeekCursor(_root, nextParaStart, out var startOffset);
            AssertException.ThrowIf(startOffset != 0, "VisualLineEnumerator must seek to a paragraph boundary.");
        }
        else
        {
            cursor = default;
        }

        return new VisualLineEnumerator(
            startPara,
            startLineIndex,
            start - inLineIndex,
            paraTopScaledY + lineTopInParaScaledY,
            endIndex,
            cursor);
    }

    private static void ValidateVisualGlyphRange(float startHeight, float spanHeight)
    {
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

        var scaledY = LayoutScale.ToScaledClamped(y, TotalScaledHeight);
        var (paraStart, paraTopScaledY, paragraph) = FindParagraphWithHeight(_root, scaledY);
        var line = paragraph.FindLineWithScaledHeight(scaledY - paraTopScaledY);
        return line with
        {
            StartIndex = paraStart + line.StartIndex,
            ScaledTopY = paraTopScaledY + line.ScaledTopY
        };
    }

    public VisualLine FindLineWithIndex(int charIndex)
    {
        if (charIndex < 0 || charIndex > Length)
            throw new ArgumentOutOfRangeException(nameof(charIndex));

        var (paragraph, inParaIndex, paraTopScaledY) = FindParagraphWithIndex(_root, charIndex);
        var line = paragraph.FindLineWithIndex(inParaIndex);
        return line with
        {
            StartIndex = (charIndex - inParaIndex) + line.StartIndex,
            ScaledTopY = paraTopScaledY + line.ScaledTopY
        };
    }

    public Document Insert(int start, int length, SourceBuffer doc)
    {
        ArgumentNullException.ThrowIfNull(doc);
        WeightedTreeBounds.ValidateIndex(start, Length, nameof(start));
        if (length < 0)
            throw new ArgumentOutOfRangeException(nameof(length));
        AssertException.ThrowIf(
            length > doc.Length || doc.Length - length != Length,
            "SourceBuffer length does not match post-insert Document length.");

        if (length == 0)
            return this;

        if (SplitsCrLf(start, start + length, doc) || HasNewLine(doc, start, length))
            return RebuildParagraphRange(start, removedLength: 0, insertedLength: length, doc);

        return UpdateParagraphInLine(start, length, doc);
    }

    public Document Remove(
        int start,
        int length,
        SourceBuffer doc)
    {
        ArgumentNullException.ThrowIfNull(doc);
        WeightedTreeBounds.ValidateRange(start, length, Length, nameof(start), nameof(length));
        AssertException.ThrowIf(
            doc.Length != Length - length,
            "SourceBuffer length does not match post-remove Document length.");

        if (length == 0)
            return this;

        if (!CanUpdateRemoveInLine(start, length, doc))
            return RebuildParagraphRange(start, removedLength: length, insertedLength: 0, doc);

        return UpdateParagraphInLine(start, -length, doc);
    }

    private bool CanUpdateRemoveInLine(int start, int length, SourceBuffer doc)
    {
        var (para, inParaIndex) = WeightedAvl.Find(_root, start);
        if (inParaIndex + length > para.Length)
            return false;

        if (JoinsCrLf(start, doc))
            return false;

        // Check tree position rather than paraEnd == Length, because a trailing empty
        // paragraph after a final newline has length 0 and shares the same end offset.
        if (IsLastParagraph(para))
            return true;

        var paraStart = start - inParaIndex;
        var newParaEnd = paraStart + para.Length - length;
        if (newParaEnd <= paraStart)
            return false;

        if (newParaEnd < doc.Length)
        {
            Span<char> pair = stackalloc char[2];
            doc.CopyTextTo(newParaEnd - 1, 2, pair);
            return pair[0] == '\n' || (pair[0] == '\r' && pair[1] != '\n');
        }

        var lastChar = PeekChar(doc, newParaEnd - 1);
        return lastChar == '\n' || lastChar == '\r';
    }

    private bool IsLastParagraph(Paragraph paragraph)
    {
        var node = _root;
        while (node.Right is not null)
            node = node.Right;
        return ReferenceEquals(node.Value, paragraph);
    }

    public Document UpdateFormat(int start, int length, SourceBuffer doc)
    {
        ArgumentNullException.ThrowIfNull(doc);
        AssertException.ThrowIf(
            doc.Length != Length,
            "Document length does not match SourceBuffer length.");
        WeightedTreeBounds.ValidateRange(start, length, Length, nameof(start), nameof(length));

        if (length == 0)
            return this;

        UpdateFormatRange(_root, start, length, nodeDocOffset: 0, doc);

        if (start + length == Length)
            RefreshTrailingEmptyParagraph(_root, doc);

        return this;
    }

    public Slice FindParagraphRange(int charIndex)
    {
        WeightedTreeBounds.ValidateIndex(charIndex, Length, nameof(charIndex));
        var (paragraph, offset) = WeightedAvl.Find(_root, charIndex);
        return new Slice(charIndex - offset, paragraph.Length);
    }

    private (Paragraph Paragraph, int Offset, int Top) FindParagraphRelativeTo(int originIndex, int charIndex)
    {
        WeightedTreeBounds.ValidateIndex(charIndex, Length, nameof(charIndex));
        var (paragraph, offset) = WeightedAvl.Find(_root, charIndex);
        return (paragraph, offset, GetRelativeParagraphTop(originIndex, charIndex - offset));
    }

    /// <summary>Finds the containing line with Y measured from the origin character's line top.</summary>
    public VisualLine FindLineRelativeTo(int originIndex, int charIndex)
    {
        var (paragraph, offset, top) = FindParagraphRelativeTo(originIndex, charIndex);
        var line = paragraph.FindLineWithIndex(offset);
        return line with
        {
            StartIndex = charIndex - offset + line.StartIndex,
            ScaledTopY = checked(top + line.ScaledTopY)
        };
    }

    private int GetRelativeParagraphTop(int originIndex, int targetParagraphStart)
    {
        var (paragraph, offset) = WeightedAvl.Find(_root, originIndex);
        var start = originIndex - offset;
        var top = -paragraph.FindLineWithIndex(offset).ScaledTopY;

        while (start < targetParagraphStart)
        {
            top = checked(top + paragraph.ScaledHeight);
            start += paragraph.Length;
            (paragraph, _) = WeightedAvl.Find(_root, start);
        }

        while (start > targetParagraphStart)
        {
            var previous = start - 1;
            (paragraph, offset) = WeightedAvl.Find(_root, previous);
            start = previous - offset;
            top = checked(top - paragraph.ScaledHeight);
        }

        return top;
    }

    /// <summary>Finds the containing line with Y measured from its paragraph top.</summary>
    public VisualLine FindLineInParagraph(int charIndex)
    {
        WeightedTreeBounds.ValidateIndex(charIndex, Length, nameof(charIndex));
        var (paragraph, offset) = WeightedAvl.Find(_root, charIndex);
        var line = paragraph.FindLineWithIndex(offset);
        return line with { StartIndex = charIndex - offset + line.StartIndex };
    }

    /// <summary>
    /// Walks a pixel distance from the containing line's top, clamping at the document ends.
    /// Returns the reached line's start index, the inset in that line, and whether the distance passed the end.
    /// </summary>
    public (int LineStart, float OffsetInLine, bool PastEnd) FindLineAtOffset(int charIndex, double distance)
    {
        if (!double.IsFinite(distance))
            throw new ArgumentOutOfRangeException(nameof(distance));

        var (paragraph, start, hasNext) = FindParagraphForWalk(charIndex);
        var line = paragraph.FindLineWithIndex(charIndex - start);
        var y = line.ScaledTopY + distance * LayoutScale.Factor;

        while (y < 0 && start > 0)
        {
            (paragraph, start, hasNext) = FindParagraphForWalk(start - 1);
            y += paragraph.ScaledHeight;
        }

        while (y >= paragraph.ScaledHeight && hasNext)
        {
            y -= paragraph.ScaledHeight;
            (paragraph, start, hasNext) = FindParagraphForWalk(start + paragraph.Length);
        }

        var pastEnd = y > paragraph.ScaledHeight;
        y = Math.Clamp(y, 0, paragraph.ScaledHeight);
        line = paragraph.FindLineWithScaledHeight((int)y);
        return (start + line.StartIndex,
            (float)((y - line.ScaledTopY) / LayoutScale.Factor), pastEnd);
    }

    private (Paragraph Paragraph, int Start, bool HasNext) FindParagraphForWalk(int charIndex)
    {
        WeightedTreeBounds.ValidateIndex(charIndex, Length, nameof(charIndex));
        var (paragraph, offset) = WeightedAvl.Find(_root, charIndex);
        var start = charIndex - offset;

        // A final newline can leave an empty paragraph at the same end index.
        var hasNext = start + paragraph.Length < Length
            || (paragraph.Length > 0 && !IsLastParagraph(paragraph));
        return (paragraph, start, hasNext);
    }

    private Document UpdateParagraphInLine(int start, int deltaLength, SourceBuffer doc)
    {
        WeightedAvl.UpdateAt(
            _root,
            start,
            new InLineUpdateState(_width, start, deltaLength, doc, _locale),
            UpdateParagraphInLineDelegate,
            SummarizeParagraph);
        return this;
    }

    private static (Paragraph Updated, int Result) UpdateParagraphInLine(
        Paragraph paragraph,
        int inParagraphIndex,
        InLineUpdateState state)
    {
        var paraStart = state.Start - inParagraphIndex;
        var paraLength = paragraph.Length + state.DeltaLength;
        var updatedParagraph = state.Doc.Slice(paraStart, paraLength);
        paragraph.Update(state.Width, updatedParagraph, inParagraphIndex, state.Locale);
        return (paragraph, 0);
    }

    private void UpdateFormatRange(
        AvlNode<Paragraph, ParagraphSummary> node,
        int start,
        int length,
        int nodeDocOffset,
        SourceBuffer doc)
    {
        var (leftSlice, middleSlice, rightSlice) = WeightedAvl.DivideRange(node, start, length);
        var leftLength = WeightedAvl.LeftLength(node);
        var beforeRightLength = leftLength + node.Value.Length;

        if (leftSlice.Length > 0)
        {
            AssertException.ThrowIf(node.Left is null, "UpdateFormatRange expected non-null left child.");
            UpdateFormatRange(node.Left!, leftSlice.Start, leftSlice.Length, nodeDocOffset, doc);
        }

        if (middleSlice.Length > 0)
        {
            var paraStart = nodeDocOffset + leftLength;
            var inParaIndex = middleSlice.Start - leftLength;
            var previousLength = node.Value.Length;
            node.Value.Update(_width, doc.Slice(paraStart, node.Value.Length), inParaIndex, _locale);
            AssertException.ThrowIf(
                node.Value.Length != previousLength,
                "Document.UpdateFormat must not change paragraph length.");
        }

        if (rightSlice.Length > 0)
        {
            AssertException.ThrowIf(node.Right is null, "UpdateFormatRange expected non-null right child.");
            UpdateFormatRange(
                node.Right!,
                rightSlice.Start - beforeRightLength,
                rightSlice.Length,
                nodeDocOffset + beforeRightLength,
                doc);
        }

        node.Recalculate(SummarizeParagraph);
    }

    private void RefreshTrailingEmptyParagraph(
        AvlNode<Paragraph, ParagraphSummary> node,
        SourceBuffer doc)
    {
        // A trailing empty paragraph after a final newline has length 0, so UpdateFormatRange stops
        // before visiting it; refresh it because its line height comes from TryGetFormatAt(Length).
        if (node.Right is not null)
        {
            RefreshTrailingEmptyParagraph(node.Right, doc);
            node.Recalculate(SummarizeParagraph);
            return;
        }

        if (node.Value.Length == 0)
        {
            node.Value.Update(_width, doc.Slice(doc.Length, 0), 0, _locale);
            node.Recalculate(SummarizeParagraph);
        }
    }

    private Document RebuildParagraphRange(int editStart, int removedLength, int insertedLength, SourceBuffer doc)
    {
        AvlNode<Paragraph, ParagraphSummary>? root = _root;
        var (rangeStart, rangeEndNew) = PopAffectedParagraphSpan(
            ref root,
            editStart,
            removedLength,
            insertedLength,
            doc);
        InsertRebuiltParagraphs(ref root, rangeStart, rangeEndNew, doc);

        AssertException.ThrowIf(
            root is null || root.Summary.Length != doc.Length,
            "Document length drifted from SourceBuffer after rebuilding paragraph range.");

        _root = root!;
        return this;
    }

    private static (int RangeStart, int RangeEndNew) PopAffectedParagraphSpan(
        ref AvlNode<Paragraph, ParagraphSummary>? root,
        int editStart,
        int removedLength,
        int insertedLength,
        SourceBuffer doc)
    {
        AssertException.ThrowIf(root is null, "PopAffectedParagraphSpan expected non-null Document root.");

        var (_, inFirstParaIndex) = WeightedAvl.Find(root!, editStart);
        var rangeStart = editStart - inFirstParaIndex;
        var rangeEndOld = rangeStart;

        // An edit at the start of a paragraph preceded by '\r' can split or form a "\r\n" break across the boundary.
        if (inFirstParaIndex == 0 && rangeStart > 0 && PeekChar(doc, rangeStart - 1) == '\r')
        {
            AssertException.ThrowIf(root is null, "Expected preceding paragraph in Document.");
            var (_, prevInIndex) = WeightedAvl.Find(root!, rangeStart - 1);
            var prevStart = (rangeStart - 1) - prevInIndex;
            var poppedPrev = TryPopParagraphAt(ref root, prevStart, out var prevLength);
            AssertException.ThrowIf(!poppedPrev, "Expected preceding paragraph ending with '\\r'.");
            AssertException.ThrowIf(prevStart + prevLength != rangeStart, "Preceding paragraph length mismatch.");
            rangeStart = prevStart;
        }

        var editEndOld = editStart + removedLength;
        var poppedAny = rangeEndOld > rangeStart;
        while (rangeEndOld < editEndOld || (!poppedAny && rangeEndOld <= editStart))
        {
            if (!TryPopParagraphAt(ref root, rangeStart, out var poppedLength))
                break;

            rangeEndOld += poppedLength;
            poppedAny = true;
            if (poppedLength == 0)
                break;
        }

        var rangeEndNew = rangeEndOld - removedLength + insertedLength;
        // Expand rightward if the rebuilt tail lacks a valid paragraph terminator before the following paragraph
        // (e.g., merging after newline deletion or pairing a trailing '\r' with an adjacent '\n').
        Span<char> boundaryPair = stackalloc char[2];
        while (rangeEndNew < doc.Length && rangeEndNew > rangeStart)
        {
            doc.CopyTextTo(rangeEndNew - 1, 2, boundaryPair);
            var endsWithCleanBreak = boundaryPair[0] == '\n'
                || (boundaryPair[0] == '\r' && boundaryPair[1] != '\n');
            if (endsWithCleanBreak)
                break;

            var poppedNext = TryPopParagraphAt(ref root, rangeStart, out var poppedLength);
            AssertException.ThrowIf(!poppedNext, "Expected a following paragraph before end of document.");
            rangeEndOld += poppedLength;
            rangeEndNew += poppedLength;
        }

        if (rangeEndNew == doc.Length)
            TryPopParagraphAt(ref root, rangeStart, out _);

        return (rangeStart, rangeEndNew);
    }

    private void InsertRebuiltParagraphs(
        ref AvlNode<Paragraph, ParagraphSummary>? root,
        int rangeStart,
        int rangeEndNew,
        SourceBuffer doc)
    {
        var rebuiltLength = rangeEndNew - rangeStart;
        var isAtEndOfDocument = rangeEndNew == doc.Length;

        if (rebuiltLength <= 0 && !isAtEndOfDocument)
            return;

        var insertOffset = rangeStart;
        var rebuiltRef = doc.Slice(rangeStart, rebuiltLength);
        foreach (var slice in rebuiltRef.GetTextSpan().EnumerateNewLines())
        {
            if (!isAtEndOfDocument && slice.Length == 0)
                continue;

            var paragraph = Paragraph.Build(_width, rebuiltRef.Slice(slice), _locale);
            root = root is null
                ? new AvlNode<Paragraph, ParagraphSummary>(paragraph, SummarizeParagraph)
                : WeightedAvl.InsertAtBoundary(root, insertOffset, paragraph, SummarizeParagraph);
            insertOffset += slice.Length;
        }
    }

    private static bool TryPopParagraphAt(
        ref AvlNode<Paragraph, ParagraphSummary>? root,
        int index,
        out int poppedLength)
    {
        if (root is null || index > root.Summary.Length)
        {
            poppedLength = 0;
            return false;
        }

        var (paragraph, relIndex) = WeightedAvl.Find(root, index);
        if (relIndex != 0)
        {
            poppedLength = 0;
            return false;
        }

        poppedLength = paragraph.Length;
        root = WeightedAvl.Pop(root, index, SummarizeParagraph);
        return true;
    }

    private static bool SplitsCrLf(int insertStart, int insertEnd, SourceBuffer postInsertDoc)
        => insertStart > 0
           && insertEnd < postInsertDoc.Length
           && PeekChar(postInsertDoc, insertStart - 1) == '\r'
           && PeekChar(postInsertDoc, insertEnd) == '\n';

    private static bool JoinsCrLf(int removeStart, SourceBuffer postRemoveDoc)
    {
        if (removeStart <= 0 || removeStart >= postRemoveDoc.Length)
            return false;

        Span<char> pair = stackalloc char[2];
        postRemoveDoc.CopyTextTo(removeStart - 1, 2, pair);
        return pair[0] == '\r' && pair[1] == '\n';
    }

    private static char PeekChar(SourceBuffer doc, int index)
    {
        Span<char> buffer = stackalloc char[1];
        doc.CopyTextTo(index, 1, buffer);
        return buffer[0];
    }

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

    private static (int Start, int ParaTopScaledY, Paragraph Paragraph) FindParagraphWithHeight(
        AvlNode<Paragraph, ParagraphSummary> node,
        int scaledY)
    {
        var left = node.Left;
        var leftScaledHeight = left is not null ? left.Summary.ScaledHeight : 0;
        if (scaledY < leftScaledHeight)
        {
            AssertException.ThrowIf(left is null, "FindParagraphWithHeight expected non-null left child.");
            return FindParagraphWithHeight(left!, scaledY);
        }

        var right = node.Right;
        var beforeRightScaledHeight = leftScaledHeight + node.Value.ScaledHeight;
        if (right is not null && scaledY >= beforeRightScaledHeight)
        {
            var (rightStart, rightParaTopScaledY, para) = FindParagraphWithHeight(
                right,
                scaledY - beforeRightScaledHeight);
            return (
                WeightedAvl.BeforeRightLength(node) + rightStart,
                beforeRightScaledHeight + rightParaTopScaledY,
                para);
        }

        return (WeightedAvl.LeftLength(node), leftScaledHeight, node.Value);
    }

    private static (Paragraph Paragraph, int RelativeIndex, int ParaTopScaledY) FindParagraphWithIndex(
        AvlNode<Paragraph, ParagraphSummary> node,
        int absoluteIndex)
    {
        var leftScaledHeight = node.Left is not null ? node.Left.Summary.ScaledHeight : 0;
        switch (WeightedAvl.CheckLeftRight(node, absoluteIndex))
        {
            case < 0:
                AssertException.ThrowIf(node.Left is null, "FindParagraphWithIndex expected non-null left child.");
                return FindParagraphWithIndex(node.Left!, absoluteIndex);
            case 0:
                return (node.Value, absoluteIndex - WeightedAvl.LeftLength(node), leftScaledHeight);
            case > 0:
                AssertException.ThrowIf(node.Right is null, "FindParagraphWithIndex expected non-null right child.");
                var beforeRightLength = WeightedAvl.BeforeRightLength(node);
                var (para, relIndex, rightParaTopScaledY) = FindParagraphWithIndex(
                    node.Right!,
                    absoluteIndex - beforeRightLength);
                return (para, relIndex, leftScaledHeight + node.Value.ScaledHeight + rightParaTopScaledY);
        }
    }

    private readonly struct InLineUpdateState
    {
        public float Width { get; }
        public int Start { get; }
        public int DeltaLength { get; }
        public SourceBuffer Doc { get; }
        public Locale? Locale { get; }

        public InLineUpdateState(float width, int start, int deltaLength, SourceBuffer doc, Locale? locale)
        {
            Width = width;
            Start = start;
            DeltaLength = deltaLength;
            Doc = doc;
            Locale = locale;
        }
    }
}
