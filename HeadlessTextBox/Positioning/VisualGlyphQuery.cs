using System.Buffers;
using System.Runtime.CompilerServices;
using HeadlessTextBox.Compositing.Contracts;
using HeadlessTextBox.Positioning.LineManaging;
using HeadlessTextBox.Storage.WeightedTree;
using HeadlessTextBox.TextSegmentation;
using HeadlessTextBox.Utils;
using Icu;
using JetBrains.Annotations;

namespace HeadlessTextBox.Positioning;

public static class VisualGlyphQuery
{
    private const int AsciiCheckStackLimit = 64;

    private readonly record struct ClusterSpan(int Start, int End, float StartX, float EndX);

    private interface IClusterPredicate
    {
        bool Matches(int clusterEnd, float clusterEndX);
    }

    private readonly struct XMatchPredicate : IClusterPredicate
    {
        private readonly float _x;

        public XMatchPredicate(float x) => _x = x;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool Matches(int clusterEnd, float clusterEndX) => _x <= clusterEndX;
    }

    private readonly struct CharIndexMatchPredicate : IClusterPredicate
    {
        private readonly int _target;
        private readonly bool _inclusiveEnd;

        public CharIndexMatchPredicate(int target, bool inclusiveEnd)
        {
            _target = target;
            _inclusiveEnd = inclusiveEnd;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool Matches(int clusterEnd, float clusterEndX)
            => _inclusiveEnd ? _target <= clusterEnd : _target < clusterEnd;
    }

    private readonly ref struct LineClusters
    {
        private readonly ReadOnlySpan<LineGlyph> _glyphs;
        private readonly float _lineWidth;
        private readonly float _scale;

        public int VisibleCharLength { get; }
        public bool IsEmpty => _glyphs.IsEmpty || VisibleCharLength == 0;

        public LineClusters(in VisualLine line)
            : this(line.Glyphs, line.VisibleCharLength, line.Width, line.Scale)
        {
        }

        public LineClusters(
            ReadOnlySpan<LineGlyph> glyphs,
            int visibleCharLength,
            float lineWidth,
            float scale)
        {
            _glyphs = glyphs;
            VisibleCharLength = visibleCharLength;
            _lineWidth = lineWidth;
            _scale = scale;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool TryFindAtX(float x, out ClusterSpan cluster)
            => TryFindFirst(new XMatchPredicate(x), out cluster);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool TryFindForCharIndex(int charIndex, bool inclusiveEnd, out ClusterSpan cluster)
            => TryFindFirst(new CharIndexMatchPredicate(charIndex, inclusiveEnd), out cluster);

        private bool TryFindFirst<TPredicate>(TPredicate predicate, out ClusterSpan matched)
            where TPredicate : struct, IClusterPredicate
        {
            var glyphs = _glyphs;
            var visibleCharLength = VisibleCharLength;
            if (glyphs.IsEmpty || visibleCharLength == 0)
            {
                matched = default;
                return false;
            }

            var scale = _scale;
            var firstCluster = (int)glyphs[0].Cluster;
            AssertException.ThrowIf(
                firstCluster < 0 || firstCluster > visibleCharLength,
                "First glyph cluster is outside visible line bounds.");

            var firstClusterX = glyphs[0].X / scale;
            if (firstCluster > 0)
            {
                var leadingEnd = Math.Min(firstCluster, visibleCharLength);
                if (predicate.Matches(leadingEnd, firstClusterX))
                {
                    matched = new ClusterSpan(0, leadingEnd, firstClusterX, firstClusterX);
                    return true;
                }
            }

            var clusterStart = firstCluster;
            var clusterStartX = firstClusterX;

            for (var i = 1; i < glyphs.Length; i++)
            {
                var nextCluster = (int)glyphs[i].Cluster;
                if (nextCluster > clusterStart)
                {
                    AssertException.ThrowIf(
                        nextCluster > visibleCharLength,
                        "Glyph cluster exceeds visible line length.");
                    var nextX = glyphs[i].X / scale;
                    if (predicate.Matches(nextCluster, nextX))
                    {
                        matched = new ClusterSpan(clusterStart, nextCluster, clusterStartX, nextX);
                        return true;
                    }

                    clusterStart = nextCluster;
                    clusterStartX = nextX;
                }
            }

            var lineWidth = _lineWidth;
            if (visibleCharLength > clusterStart && predicate.Matches(visibleCharLength, lineWidth))
            {
                matched = new ClusterSpan(clusterStart, visibleCharLength, clusterStartX, lineWidth);
                return true;
            }

            matched = default;
            return false;
        }
    }

    public static int GetIndexAt(
        Document document,
        SourceBuffer storage,
        Locale? locale,
        float x,
        float y)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(storage);

        var line = FindLineForHitTest(document, x, y);
        return GetIndexAt(line, storage, locale, x);
    }

    public static int GetIndexAt(in VisualLine line, SourceBuffer storage, Locale? locale, float x)
    {
        ArgumentNullException.ThrowIfNull(storage);
        if (float.IsNaN(x))
            throw new ArgumentOutOfRangeException(nameof(x));

        ValidateLineStorageBounds(storage, line.StartIndex, line.VisibleCharLength);

        var clusters = new LineClusters(in line);
        if (clusters.IsEmpty)
            return line.StartIndex;

        return line.StartIndex + GetIndexInLine(clusters, line.StartIndex, storage, locale, x);
    }

    private static VisualLine FindLineForHitTest(Document document, float x, float y)
    {
        if (float.IsNaN(x))
            throw new ArgumentOutOfRangeException(nameof(x));
        if (float.IsNaN(y))
            throw new ArgumentOutOfRangeException(nameof(y));

        // Pointer hit-testing clamps out-of-bounds y to the first/last line, matching
        // horizontal x clamping while keeping Document.FindLineWithHeight strict.
        var clampedY = Math.Clamp(y, 0f, document.SubTreeHeightY);
        return document.FindLineWithHeight(clampedY);
    }

    private static void ValidateLineStorageBounds(SourceBuffer storage, int lineStartIndex, int visibleCharLength)
    {
        if (visibleCharLength < 0
            || lineStartIndex < 0
            || lineStartIndex > storage.Length
            || visibleCharLength > storage.Length - lineStartIndex)
        {
            throw new ArgumentOutOfRangeException(
                nameof(storage),
                "SourceBuffer does not cover the hit-tested line range.");
        }
    }

    // White-box test seam for grapheme-aligned hit-testing within a single visual line.
    internal static int GetIndexInLine(
        ReadOnlySpan<LineGlyph> glyphs,
        int visibleCharLength,
        float lineWidth,
        float scale,
        int lineStartIndex,
        SourceBuffer storage,
        Locale? locale,
        float x)
    {
        ArgumentNullException.ThrowIfNull(storage);
        if (!(scale > 0f) || float.IsInfinity(scale))
            throw new ArgumentOutOfRangeException(nameof(scale));
        ValidateLineStorageBounds(storage, lineStartIndex, visibleCharLength);

        var clusters = new LineClusters(glyphs, visibleCharLength, lineWidth, scale);
        if (clusters.IsEmpty)
            return 0;

        return GetIndexInLine(clusters, lineStartIndex, storage, locale, x);
    }

    private static int GetIndexInLine(
        LineClusters clusters,
        int lineStartIndex,
        SourceBuffer storage,
        Locale? locale,
        float x)
    {
        if (!clusters.TryFindAtX(x, out var hitCluster))
            return clusters.VisibleCharLength;

        if (IsPureAsciiIsolated(storage, lineStartIndex, clusters.VisibleCharLength, hitCluster.Start, hitCluster.End))
        {
            return TryMatchInCluster(
                x,
                hitCluster.StartX,
                hitCluster.EndX,
                hitCluster.End - hitCluster.Start,
                hitCluster.Start,
                out var matched)
                ? matched
                : hitCluster.End;
        }

        return ResolveNonAsciiHitIndex(clusters, lineStartIndex, storage, locale, x, hitCluster);
    }

    private static bool IsPureAsciiIsolated(
        SourceBuffer storage,
        int lineStartIndex,
        int visibleCharLength,
        int clusterStart,
        int clusterEnd)
    {
        // UAX #29 guarantees every index in [clusterStart, clusterEnd] is a grapheme boundary
        // when the cluster and its 1-char neighbors are all < 0x80 and contain no "\r\n" pair.
        var checkStart = Math.Max(0, clusterStart - 1);
        var checkEnd = Math.Min(visibleCharLength, clusterEnd + 1);
        var checkLength = checkEnd - checkStart;

        if (storage.TryGetContiguousText(lineStartIndex + checkStart, checkLength, out var contiguous))
            return IsAsciiWithoutCrLf(contiguous);

        if (checkLength > AsciiCheckStackLimit)
            return false;

        Span<char> local = stackalloc char[checkLength];
        storage.CopyTextTo(lineStartIndex + checkStart, checkLength, local);
        return IsAsciiWithoutCrLf(local);
    }

    private static bool IsAsciiWithoutCrLf(ReadOnlySpan<char> text)
    {
        for (var i = 0; i < text.Length; i++)
        {
            var ch = text[i];
            if (ch >= 0x80)
                return false;
            if (ch == '\r' && i + 1 < text.Length && text[i + 1] == '\n')
                return false;
        }

        return true;
    }

    private static int ResolveNonAsciiHitIndex(
        LineClusters clusters,
        int lineStartIndex,
        SourceBuffer storage,
        Locale? locale,
        float x,
        ClusterSpan hitCluster)
    {
        // Pin the full visible line rather than a local window so UAX #29 Regional Indicator parity
        // and arbitrarily long grapheme clusters remain exact.
        if (storage.TryGetContiguousText(lineStartIndex, clusters.VisibleCharLength, out var contiguousLine))
            return MatchInPinnedLineText(contiguousLine, clusters, locale, x, hitCluster);

        var rented = ArrayPool<char>.Shared.Rent(clusters.VisibleCharLength);
        try
        {
            var rentedLine = rented.AsSpan(0, clusters.VisibleCharLength);
            storage.CopyTextTo(lineStartIndex, clusters.VisibleCharLength, rentedLine);
            return MatchInPinnedLineText(rentedLine, clusters, locale, x, hitCluster);
        }
        finally
        {
            // Preserve clearArray: true so user text does not linger in shared ArrayPool buffers.
            ArrayPool<char>.Shared.Return(rented, clearArray: true);
        }
    }

    private static unsafe int MatchInPinnedLineText(
        ReadOnlySpan<char> lineText,
        LineClusters clusters,
        Locale? locale,
        float x,
        ClusterSpan hitCluster)
    {
        fixed (char* ptr = lineText)
        {
            var query = CharacterBreakerManager.GetOrCreateForCurrentThread(locale).BeginQuery(ptr, lineText.Length);
            var aligned = AlignToGraphemeBoundaries(clusters, hitCluster, query);
            return MatchInAlignedGroup(aligned, query, x);
        }
    }

    private static ClusterSpan AlignToGraphemeBoundaries(
        LineClusters clusters,
        ClusterSpan hitCluster,
        IcuBreakIterator.BreakQuery query)
    {
        var groupStart = hitCluster.Start;
        var groupStartX = hitCluster.StartX;
        var groupEnd = hitCluster.End;
        var groupEndX = hitCluster.EndX;

        while (groupStart > 0 && !query.IsBoundary(groupStart))
        {
            var target = query.Preceding(groupStart);
            var covering = FindClusterCovering(clusters, target, inclusiveEnd: false);
            AssertException.ThrowIf(covering.Start >= groupStart, "Cluster expansion failed to advance left.");
            groupStart = covering.Start;
            groupStartX = covering.StartX;
        }

        while (groupEnd < clusters.VisibleCharLength && !query.IsBoundary(groupEnd))
        {
            var target = query.Following(groupEnd);
            var covering = FindClusterCovering(clusters, target, inclusiveEnd: true);
            AssertException.ThrowIf(covering.End <= groupEnd, "Cluster expansion failed to advance right.");
            groupEnd = covering.End;
            groupEndX = covering.EndX;
        }

        return new ClusterSpan(groupStart, groupEnd, groupStartX, groupEndX);
    }

    private static int MatchInAlignedGroup(
        ClusterSpan group,
        IcuBreakIterator.BreakQuery query,
        float x)
    {
        var graphemeCount = 0;
        var pos = group.Start;
        while (pos < group.End)
        {
            pos = query.Following(pos);
            graphemeCount++;
        }
        AssertException.ThrowIf(
            pos != group.End || graphemeCount <= 0,
            "Aligned cluster group did not end on an ICU grapheme boundary.");

        if (graphemeCount == 1)
        {
            var midX = group.StartX + 0.5f * (group.EndX - group.StartX);
            return x <= midX ? group.Start : group.End;
        }

        var subWidth = (group.EndX - group.StartX) / graphemeCount;
        pos = group.Start;
        for (var j = 0; j < graphemeCount; j++)
        {
            var midX = group.StartX + (j + 0.5f) * subWidth;
            if (x <= midX)
                return pos;

            if (j + 1 < graphemeCount)
                pos = query.Following(pos);
        }

        return group.End;
    }

    private static ClusterSpan FindClusterCovering(
        LineClusters clusters,
        int targetCharIndex,
        bool inclusiveEnd)
    {
        if (clusters.TryFindForCharIndex(targetCharIndex, inclusiveEnd, out var cluster))
            return cluster;

        throw new AssertException.AssertFailedException(
            "Target character index did not fall inside any visible glyph cluster.");
    }

    public static int GetIndexAt(Document document, float x, float y)
    {
        var line = FindLineForHitTest(document, x, y);
        var clusters = new LineClusters(in line);
        if (clusters.IsEmpty)
            return line.StartIndex;

        if (!clusters.TryFindAtX(x, out var hitCluster))
            return line.StartIndex + line.VisibleCharLength;

        return TryMatchInCluster(
            x,
            hitCluster.StartX,
            hitCluster.EndX,
            hitCluster.End - hitCluster.Start,
            line.StartIndex + hitCluster.Start,
            out var matched)
            ? matched
            : line.StartIndex + hitCluster.End;
    }

    public static TextRect GetCharRect(Document document, int charIndex)
    {
        ArgumentNullException.ThrowIfNull(document);
        return GetCharRectInLine(document.FindLineWithIndex(charIndex), charIndex);
    }

    /// <summary>Gets the bounds of a source character in an already resolved visual line.</summary>
    public static TextRect GetCharRectInLine(in VisualLine line, int charIndex)
    {
        var inLineIndex = charIndex - line.StartIndex;
        if (inLineIndex < 0)
            throw new ArgumentOutOfRangeException(nameof(charIndex));

        if (line.Glyphs.IsEmpty)
        {
            if (inLineIndex <= line.CharLength)
                return new TextRect(0f, line.TopY, 0f, line.Height);
            throw new ArgumentOutOfRangeException(nameof(charIndex));
        }

        var clusters = new LineClusters(in line);
        if (clusters.TryFindForCharIndex(inLineIndex, inclusiveEnd: false, out var cluster))
            return SliceClusterRect(cluster.StartX, cluster.EndX, line.TopY, line.Height, cluster.End - cluster.Start, inLineIndex - cluster.Start);

        if (inLineIndex >= line.VisibleCharLength && inLineIndex <= line.CharLength)
            return new TextRect(line.Width, line.TopY, 0f, line.Height);

        throw new ArgumentOutOfRangeException(nameof(charIndex));
    }

    private static bool TryMatchInCluster(
        float x,
        float startX,
        float endX,
        int charCount,
        int baseCharIndex,
        out int matchedIndex)
    {
        var subWidth = (endX - startX) / charCount;
        for (var k = 0; k < charCount; k++)
        {
            var midX = startX + (k + 0.5f) * subWidth;
            if (x <= midX)
            {
                matchedIndex = baseCharIndex + k;
                return true;
            }
        }

        matchedIndex = default;
        return false;
    }

    private static TextRect SliceClusterRect(
        float startX,
        float endX,
        float topY,
        float height,
        int charCount,
        int offsetInCluster)
    {
        var subWidth = (endX - startX) / charCount;
        return new TextRect(startX + offsetInCluster * subWidth, topY, subWidth, height);
    }

    /// <summary>
    /// Enumerates selection rectangles for <c>[start, start + length)</c> (or a single zero-width
    /// caret rectangle when <paramref name="length"/> is <c>0</c>).
    /// </summary>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="document"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException">
    /// Thrown when <paramref name="start"/> is outside <c>[0, document.Length]</c> or
    /// <paramref name="length"/> is negative or extends past <c>document.Length</c>.
    /// </exception>
    public static SelectionRectEnumerable GetSelectionRects(Document document, int start, int length)
        => new(document, start, length);

    private static void ValidateSelectionRange(Document document, int start, int length)
    {
        ArgumentNullException.ThrowIfNull(document);
        WeightedTreeBounds.ValidateRange(start, length, document.Length, nameof(start), nameof(length));
    }

    public readonly struct SelectionRectEnumerable
    {
        private readonly Document _document;
        private readonly int _start;
        private readonly int _length;
        private readonly int? _originIndex;

        public SelectionRectEnumerable(Document document, int start, int length)
            : this(document, start, length, null) { }

        public SelectionRectEnumerable(Document document, int start, int length, int? originIndex)
        {
            ValidateSelectionRange(document, start, length);
            _document = document;
            _start = start;
            _length = length;
            _originIndex = originIndex;
        }

        [MustDisposeResource]
        public SelectionRectEnumerator GetEnumerator() => new(_document, _start, _length, _originIndex);
    }

    [MustDisposeResource]
    public ref struct SelectionRectEnumerator
    {
        private readonly Document _document;
        private readonly int _startIndex;
        private readonly int _endIndex;
        private int _nextCharIndex;
        private readonly int? _originIndex;
        private VisualLineEnumerator _lineEnumerator;

        public TextRect Current { get; private set; }

        public SelectionRectEnumerator(Document document, int start, int length)
            : this(document, start, length, null) { }

        public SelectionRectEnumerator(Document document, int start, int length, int? originIndex)
        {
            ValidateSelectionRange(document, start, length);

            _document = document;
            _startIndex = start;
            _nextCharIndex = start;
            _endIndex = start + length;
            _originIndex = originIndex;
            _lineEnumerator = length > 0 ? document.EnumerateLines(start, length, originIndex) : default;
            Current = default;
        }

        // Intentionally omit GetEnumerator() => this: foreach copies value-type enumerators
        // and disposes the copy, risking double-return of the underlying pooled NodeEnumerator buffer.
        public bool MoveNext()
        {
            if (_nextCharIndex == _endIndex)
            {
                if (_nextCharIndex != _startIndex)
                    return false;

                _nextCharIndex++;
                var caretLine = _originIndex is { } origin
                    ? _document.FindLineRelativeTo(origin, _startIndex)
                    : _document.FindLineWithIndex(_startIndex);
                Current = GetCharRectInLine(caretLine, _startIndex) with { Width = 0f };
                return true;
            }

            if (_nextCharIndex > _endIndex)
                return false;

            AssertException.ThrowIf(
                !_lineEnumerator.MoveNext(),
                "Selection line enumeration ended before reaching selection end.");

            var line = _lineEnumerator.Current;
            var lineEnd = line.StartIndex + line.CharLength;
            AssertException.ThrowIf(
                lineEnd <= _nextCharIndex,
                "Selection enumeration failed to advance past current line.");

            var startX = _nextCharIndex > line.StartIndex ? GetCharRectInLine(line, _nextCharIndex).X : 0f;
            var endX = _endIndex < lineEnd ? GetCharRectInLine(line, _endIndex).X : line.Width;

            Current = new TextRect(startX, line.TopY, endX - startX, line.Height);
            _nextCharIndex = Math.Min(_endIndex, lineEnd);
            return true;
        }

        public void Dispose() => _lineEnumerator.Dispose();
    }
}
