using HeadlessTextBox.Compositing.Contracts;
using HeadlessTextBox.Positioning.SpanEnumerating;
using HeadlessTextBox.Storage.Avl;
using HeadlessTextBox.Storage.WeightedTree;
using HeadlessTextBox.Utils;
using Icu;
using JetBrains.Annotations;

namespace HeadlessTextBox.Positioning;

/// <summary>Tracks the source buffer's paragraph boundaries and lays paragraphs out on demand.</summary>
/// <remarks>Call the corresponding update method after each source text or format mutation.</remarks>
public class Document
{
    private static readonly SummarizeNode<Paragraph, LengthSummary> SummarizeParagraph =
        static (paragraph, left, right) => new LengthSummary(paragraph.Length + left.Length + right.Length);

    private static readonly WeightedNodeUpdater<Paragraph, (Document Document, int Start, int DeltaLength), int>
        UpdateParagraphInLineDelegate = UpdateParagraphInLine;

    private readonly SourceBuffer _source;
    private readonly ParagraphLayoutCache _layouts;
    private AvlNode<Paragraph, LengthSummary> _root;
    private float _width;
    private Locale? _locale;

    // White-box test seam exposing the internal paragraph AVL tree root.
    internal AvlNode<Paragraph, LengthSummary> Root => _root;

    public int Length => _root.Summary.Length;

    public float Width
    {
        get => _width;
        set
        {
            FloatValidation.ThrowIfNegativeOrNotFinite(value, nameof(value));
            if (_width == value)
                return;

            _width = value;
            _layouts.Clear();
        }
    }

    public Locale? Locale
    {
        get => _locale;
        set
        {
            if (Equals(_locale, value))
                return;

            _locale = value;
            _layouts.Clear();
        }
    }

    private Document(
        AvlNode<Paragraph, LengthSummary> root, SourceBuffer source, float width, Locale? locale,
        ParagraphLayoutCache layouts)
    {
        _root = root;
        _source = source;
        _width = width;
        _locale = locale;
        _layouts = layouts;
    }

    /// <summary>Builds a lazy document that retains at most <paramref name="maxCachedParagraphs"/> layouts.</summary>
    public static Document Build(float width, SourceBuffer doc, Locale? locale = null, int maxCachedParagraphs = 256)
    {
        FloatValidation.ThrowIfNegativeOrNotFinite(width, nameof(width));
        ArgumentNullException.ThrowIfNull(doc);
        if (maxCachedParagraphs < 1)
            throw new ArgumentOutOfRangeException(nameof(maxCachedParagraphs));

        using var paragraphs = new RentedList<Paragraph>(16);
        foreach (var slice in doc[..].GetTextSpan().EnumerateNewLines())
            paragraphs.Add(new Paragraph(slice.Length));

        var root = AvlNode<Paragraph, LengthSummary>.BuildBalanced(paragraphs.AsSpan(), SummarizeParagraph);
        AssertException.ThrowIf(root is null, "Document.Build expected at least one paragraph.");

        return new Document(root!, doc, width, locale, new ParagraphLayoutCache(maxCachedParagraphs));
    }

    private void EnsureLayout(Paragraph paragraph, int start)
    {
        if (paragraph.HasLayout)
        {
            _layouts.Touch(paragraph);
            return;
        }

        paragraph.Update(Width, _source.Slice(start, paragraph.Length), 0, Locale);
        _layouts.Add(paragraph);
    }

    /// <summary>
    /// Enumerates lines in top-to-bottom order from −<paramref name="heightAbove"/> (inclusive)
    /// to <paramref name="heightBelow"/> (exclusive). The line containing <paramref name="charIndex"/>
    /// starts at Y = 0. The first line in the window is always yielded, even when
    /// <paramref name="heightBelow"/> is zero. At the beginning of the document this is the
    /// containing line, regardless of <paramref name="heightAbove"/>.
    /// </summary>
    /// <remarks>Complete enumeration before editing the source or changing the width or locale.</remarks>
    [MustDisposeResource]
    public VisualLineEnumerator EnumerateLines(int charIndex, double heightBelow, double heightAbove = 0)
        => new(this, charIndex, heightBelow, heightAbove);

    // Visit preceding paragraphs right-to-left. Subtrees past the origin are skipped, so a
    // long backward walk costs one tree descent plus the paragraphs it actually crosses.
    private (Paragraph Paragraph, int Start)? FindParagraphAbove(
        AvlNode<Paragraph, LengthSummary> node, int subtreeStart, int before, double y, ref long top)
    {
        var paragraph = node.Value;
        var start = subtreeStart + WeightedAvl.LeftLength(node);
        var rightStart = start + paragraph.Length;
        if (rightStart < before && node.Right is { } right &&
            FindParagraphAbove(right, rightStart, before, y, ref top) is { } found)
        {
            return found;
        }

        if (start < before)
        {
            EnsureLayout(paragraph, start);
            top -= paragraph.ScaledHeight;
            if (top / (double)LayoutScale.Factor <= y || start == 0)
                return (paragraph, start);
        }

        return node.Left is { } left
            ? FindParagraphAbove(left, subtreeStart, before, y, ref top)
            : null;
    }

    public void Insert(int start, int length)
    {
        WeightedTreeBounds.ValidateIndex(start, Length, nameof(start));
        if (length < 0)
            throw new ArgumentOutOfRangeException(nameof(length));
        AssertException.ThrowIf(
            length > _source.Length || _source.Length - length != Length,
            "SourceBuffer length does not match post-insert Document length.");

        if (length == 0)
            return;

        if (SplitsCrLf(start, start + length, _source) || HasNewLine(_source, start, length))
            RebuildParagraphRange(start, removedLength: 0, insertedLength: length);
        else
            UpdateParagraphInLine(start, length);
    }

    public void Remove(int start, int length)
    {
        WeightedTreeBounds.ValidateRange(start, length, Length, nameof(start), nameof(length));
        AssertException.ThrowIf(
            _source.Length != Length - length,
            "SourceBuffer length does not match post-remove Document length.");

        if (length == 0)
            return;

        if (!CanUpdateRemoveInLine(start, length))
            RebuildParagraphRange(start, removedLength: length, insertedLength: 0);
        else
            UpdateParagraphInLine(start, -length);
    }

    private bool CanUpdateRemoveInLine(int start, int length)
    {
        var (para, inParaIndex) = WeightedAvl.Find(_root, start);
        if (inParaIndex + length > para.Length)
            return false;

        if (JoinsCrLf(start, _source))
            return false;

        // Check tree position rather than paraEnd == Length, because a trailing empty
        // paragraph after a final newline has length 0 and shares the same end offset.
        if (IsLastParagraph(para))
            return true;

        var paraStart = start - inParaIndex;
        var newParaEnd = paraStart + para.Length - length;
        if (newParaEnd <= paraStart)
            return false;

        if (newParaEnd < _source.Length)
        {
            Span<char> pair = stackalloc char[2];
            _source.CopyTextTo(newParaEnd - 1, 2, pair);
            return pair[0] == '\n' || (pair[0] == '\r' && pair[1] != '\n');
        }

        var lastChar = PeekChar(_source, newParaEnd - 1);
        return lastChar == '\n' || lastChar == '\r';
    }

    private bool IsLastParagraph(Paragraph paragraph)
    {
        var node = _root;
        while (node.Right is not null)
            node = node.Right;
        return ReferenceEquals(node.Value, paragraph);
    }

    public void UpdateFormat(int start, int length)
    {
        WeightedTreeBounds.ValidateRange(start, length, Length, nameof(start), nameof(length));
        AssertException.ThrowIf(_source.Length != Length, "Document length does not match SourceBuffer length.");

        if (length == 0)
            return;

        UpdateFormatRange(_root, start, length, nodeDocOffset: 0);

        if (start + length == Length)
            RefreshTrailingEmptyParagraph();
    }

    private void UpdateParagraphInLine(int start, int deltaLength)
        => WeightedAvl.UpdateAt(_root, start, (this, start, deltaLength), UpdateParagraphInLineDelegate, SummarizeParagraph);

    private static (Paragraph Updated, int Result) UpdateParagraphInLine(
        Paragraph paragraph,
        int inParagraphIndex,
        (Document Document, int Start, int DeltaLength) state)
    {
        var document = state.Document;
        var paraStart = state.Start - inParagraphIndex;
        var paraLength = paragraph.Length + state.DeltaLength;
        var source = document._source.Slice(paraStart, paraLength);
        paragraph.UpdateSource(document.Width, source, inParagraphIndex, document.Locale);
        return (paragraph, 0);
    }

    private void UpdateFormatRange(
        AvlNode<Paragraph, LengthSummary> node,
        int start,
        int length,
        int nodeDocOffset)
    {
        var (leftSlice, middleSlice, rightSlice) = WeightedAvl.DivideRange(node, start, length);
        var leftLength = WeightedAvl.LeftLength(node);
        var beforeRightLength = leftLength + node.Value.Length;

        if (leftSlice.Length > 0)
        {
            AssertException.ThrowIf(node.Left is null, "UpdateFormatRange expected non-null left child.");
            UpdateFormatRange(node.Left!, leftSlice.Start, leftSlice.Length, nodeDocOffset);
        }

        if (middleSlice.Length > 0)
        {
            var paraStart = nodeDocOffset + leftLength;
            var inParaIndex = middleSlice.Start - leftLength;
            var previousLength = node.Value.Length;
            node.Value.UpdateSource(Width, _source.Slice(paraStart, previousLength), inParaIndex, Locale);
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
                nodeDocOffset + beforeRightLength);
        }
    }

    private void RefreshTrailingEmptyParagraph()
    {
        // A trailing empty paragraph has length 0, but its line height comes from the format at EOF.
        var (paragraph, _) = WeightedAvl.Find(_root, Length);
        if (paragraph.Length == 0)
            paragraph.UpdateSource(Width, _source.Slice(Length, 0), 0, Locale);
    }

    private void RebuildParagraphRange(int editStart, int removedLength, int insertedLength)
    {
        AvlNode<Paragraph, LengthSummary>? root = _root;
        var (rangeStart, rangeEndNew) = PopAffectedParagraphSpan(ref root, editStart, removedLength, insertedLength);
        InsertRebuiltParagraphs(ref root, rangeStart, rangeEndNew);

        AssertException.ThrowIf(
            root is null || root.Summary.Length != _source.Length,
            "Document length drifted from SourceBuffer after rebuilding paragraph range.");

        _root = root!;
    }

    private (int RangeStart, int RangeEndNew) PopAffectedParagraphSpan(
        ref AvlNode<Paragraph, LengthSummary>? root,
        int editStart,
        int removedLength,
        int insertedLength)
    {
        AssertException.ThrowIf(root is null, "PopAffectedParagraphSpan expected non-null Document root.");

        var (_, inFirstParaIndex) = WeightedAvl.Find(root!, editStart);
        var rangeStart = editStart - inFirstParaIndex;
        var rangeEndOld = rangeStart;

        // An edit at the start of a paragraph preceded by '\r' can split or form a "\r\n" break across the boundary.
        if (inFirstParaIndex == 0 && rangeStart > 0 && PeekChar(_source, rangeStart - 1) == '\r')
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
        while (rangeEndNew < _source.Length && rangeEndNew > rangeStart)
        {
            _source.CopyTextTo(rangeEndNew - 1, 2, boundaryPair);
            var endsWithCleanBreak = boundaryPair[0] == '\n'
                || (boundaryPair[0] == '\r' && boundaryPair[1] != '\n');
            if (endsWithCleanBreak)
                break;

            var poppedNext = TryPopParagraphAt(ref root, rangeStart, out var poppedLength);
            AssertException.ThrowIf(!poppedNext, "Expected a following paragraph before end of document.");
            rangeEndOld += poppedLength;
            rangeEndNew += poppedLength;
        }

        if (rangeEndNew == _source.Length)
            TryPopParagraphAt(ref root, rangeStart, out _);

        return (rangeStart, rangeEndNew);
    }

    private void InsertRebuiltParagraphs(
        ref AvlNode<Paragraph, LengthSummary>? root,
        int rangeStart,
        int rangeEndNew)
    {
        var rebuiltLength = rangeEndNew - rangeStart;
        var isAtEndOfDocument = rangeEndNew == _source.Length;

        if (rebuiltLength <= 0 && !isAtEndOfDocument)
            return;

        var insertOffset = rangeStart;
        var rebuiltRef = _source.Slice(rangeStart, rebuiltLength);
        foreach (var slice in rebuiltRef.GetTextSpan().EnumerateNewLines())
        {
            if (!isAtEndOfDocument && slice.Length == 0)
                continue;

            var paragraph = new Paragraph(slice.Length);
            root = root is null
                ? new AvlNode<Paragraph, LengthSummary>(paragraph, SummarizeParagraph)
                : WeightedAvl.InsertAtBoundary(root, insertOffset, paragraph, SummarizeParagraph);
            insertOffset += slice.Length;
        }
    }

    private bool TryPopParagraphAt(
        ref AvlNode<Paragraph, LengthSummary>? root,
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
        _layouts.Forget(paragraph);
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

    [MustDisposeResource]
    public ref struct VisualLineEnumerator
    {
        private readonly Document _document;
        private readonly double _heightBelow;
        private AvlCursor<Paragraph, LengthSummary> _cursor;
        private bool _cursorStarted;

        private Paragraph? _paragraph;
        private int _paragraphStart;
        private int _lineIndex;
        private int _lineStart;
        private long _lineTop;
        private bool _started;

        public VisualLine Current
        {
            get
            {
                if (!_started || _paragraph is null)
                    throw new InvalidOperationException("Enumerator is not positioned on a valid element.");

                RestoreLayout(_paragraph);
                return new VisualLine(_paragraph.GetLine(_lineIndex), _lineStart, _lineTop, LayoutScale.Factor);
            }
        }

        /// <inheritdoc cref="Document.EnumerateLines(int, double, double)"/>
        public VisualLineEnumerator(Document document, int charIndex, double heightBelow, double heightAbove = 0)
        {
            ArgumentNullException.ThrowIfNull(document);
            WeightedTreeBounds.ValidateIndex(charIndex, document.Length, nameof(charIndex));
            if (!double.IsFinite(heightBelow) || heightBelow < 0)
                throw new ArgumentOutOfRangeException(nameof(heightBelow));
            if (!double.IsFinite(heightAbove) || heightAbove < 0)
                throw new ArgumentOutOfRangeException(nameof(heightAbove));
            AssertException.ThrowIf(document._source.Length != document.Length,
                "Document length does not match SourceBuffer length.");

            _document = document;
            _heightBelow = heightBelow;
            _cursor = default;
            _cursorStarted = false;
            _started = false;

            var (paragraph, offset) = WeightedAvl.Find(document._root, charIndex);
            var paragraphStart = charIndex - offset;
            document.EnsureLayout(paragraph, paragraphStart);

            var (lineIndex, inLineIndex, lineTop) = paragraph.FindLineLocationWithIndex(offset);
            if (heightAbove == 0)
            {
                _paragraphStart = paragraphStart;
                (_paragraph, _lineIndex, _lineStart, _lineTop) = (paragraph, lineIndex, charIndex - inLineIndex, 0);
                return;
            }

            long paragraphTop = -lineTop;
            if (-heightAbove < paragraphTop / (double)LayoutScale.Factor && paragraphStart > 0)
            {
                var earlier = document.FindParagraphAbove(document._root, 0, paragraphStart, -heightAbove, ref paragraphTop);
                AssertException.ThrowIf(earlier is null, "Expected a preceding paragraph.");
                (paragraph, paragraphStart) = earlier!.Value;
            }

            var y = Math.Max(0, -heightAbove - paragraphTop / (double)LayoutScale.Factor);
            var (firstLine, startInParagraph, topInParagraph) =
                paragraph.FindLineLocationWithHeight(LayoutScale.ToScaledClamped(y, paragraph.ScaledHeight));
            _paragraphStart = paragraphStart;
            (_paragraph, _lineIndex, _lineStart, _lineTop) =
                (paragraph, firstLine, paragraphStart + startInParagraph, paragraphTop + topInParagraph);
        }

        // Use using and MoveNext directly. Foreach over this value would copy the pooled cursor.
        public bool MoveNext()
        {
            if (_paragraph is null)
                return false;

            if (!_started)
            {
                _started = true;
                return true;
            }

            RestoreLayout(_paragraph);
            var line = _paragraph.GetLine(_lineIndex);
            _lineStart += line.CharLength;
            _lineTop += line.Height;
            _lineIndex++;

            if (_lineTop / (double)LayoutScale.Factor >= _heightBelow)
            {
                _paragraph = null;
                return false;
            }

            return _lineIndex < _paragraph.LineCount || MoveToNextParagraph(_paragraph);
        }

        private void RestoreLayout(Paragraph paragraph)
        {
            // A second line query can evict this paragraph while the enumerator is paused.
            if (!paragraph.HasLayout)
                _document.EnsureLayout(paragraph, _paragraphStart);
        }

        private bool MoveToNextParagraph(Paragraph paragraph)
        {
            // The ending paragraph can be empty, and a weighted seek requires a character.
            if (paragraph.Length == 0)
            {
                _paragraph = null;
                return false;
            }

            // A caller can stop at the first line even when its query window spans multiple paragraphs.
            if (!_cursorStarted)
            {
                _cursor = WeightedAvl.SeekCursor(_document._root, _paragraphStart, out _);
                AssertException.ThrowIf(!_cursor.MoveNext(), "Expected the current paragraph after seeking.");
                _cursorStarted = true;
            }

            if (!_cursor.MoveNext())
            {
                _paragraph = null;
                return false;
            }

            _paragraph = _cursor.Current;
            _paragraphStart = _lineStart;
            _document.EnsureLayout(_paragraph, _paragraphStart);
            _lineIndex = 0;
            return true;
        }

        public void Dispose()
        {
            _paragraph = null;
            _cursor.Dispose();
        }
    }
}
