using System.Buffers;
using HeadlessTextBox.Compositing.Contracts;
using HeadlessTextBox.Positioning.WordBreaking;
using HeadlessTextBox.Utils;
using Icu;
using JetBrains.Annotations;

namespace HeadlessTextBox.Positioning;

public static class VisualGlyphQuery
{
    // White-box test seam with strict partition invariants shared with MatchGraphemeIndex.
    internal readonly record struct ClusterSpan(int Start, int End, float StartX, float EndX);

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
        if (line.Glyphs.Count == 0 || line.VisibleCharLength == 0)
            return line.StartIndex;

        using var clusters = CollectClusters(in line);
        if (clusters.Count == 0)
            return line.StartIndex;

        using var graphemes = CollectGraphemes(in line, storage, locale);
        return line.StartIndex + MatchGraphemeIndex(x, line.VisibleCharLength, graphemes.AsSpan(), clusters.AsSpan());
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

    [MustDisposeResource]
    private static unsafe RentedList<Slice> CollectGraphemes(in VisualLine line, SourceBuffer storage, Locale? locale)
    {
        var graphemes = new RentedList<Slice>(Math.Min(line.VisibleCharLength, 64));
        var rented = ArrayPool<char>.Shared.Rent(line.VisibleCharLength);
        try
        {
            var lineText = rented.AsSpan(0, line.VisibleCharLength);
            storage.CopyTextTo(line.StartIndex, line.VisibleCharLength, lineText);
            fixed (char* ptr = lineText)
            {
                foreach (var slice in CharacterBreakerManager.Enumerate(locale, ptr, lineText.Length))
                    graphemes.Add(slice);
            }
            return graphemes;
        }
        finally
        {
            ArrayPool<char>.Shared.Return(rented, clearArray: true);
        }
    }

    [MustDisposeResource]
    private static RentedList<ClusterSpan> CollectClusters(in VisualLine line)
    {
        var glyphs = line.Glyphs;
        var clusters = new RentedList<ClusterSpan>(Math.Min(glyphs.Count + 1, 64));
        var scale = (float)line.Scale;
        var firstCluster = (int)glyphs[0].Cluster;
        var firstClusterX = glyphs[0].X / scale;

        if (firstCluster > 0)
            clusters.Add(new ClusterSpan(0, Math.Min(firstCluster, line.VisibleCharLength), firstClusterX, firstClusterX));

        var clusterStart = firstCluster;
        var clusterStartX = firstClusterX;

        for (var i = 1; i < glyphs.Count; i++)
        {
            var nextCluster = (int)glyphs[i].Cluster;
            if (nextCluster > clusterStart)
            {
                var nextX = glyphs[i].X / scale;
                clusters.Add(new ClusterSpan(clusterStart, nextCluster, clusterStartX, nextX));
                clusterStart = nextCluster;
                clusterStartX = nextX;
            }
        }

        if (line.VisibleCharLength > clusterStart)
            clusters.Add(new ClusterSpan(clusterStart, line.VisibleCharLength, clusterStartX, line.Width));

        return clusters;
    }

    // White-box test seam; assumes graphemes and clusters both strictly partition [0, visibleCharLength).
    internal static int MatchGraphemeIndex(
        float x,
        int visibleCharLength,
        ReadOnlySpan<Slice> graphemes,
        ReadOnlySpan<ClusterSpan> clusters)
    {
        AssertException.ThrowIf(graphemes.IsEmpty || clusters.IsEmpty, "Visible line missing graphemes or glyph clusters.");
        AssertException.ThrowIf(graphemes[0].Start != 0 || graphemes[^1].End != visibleCharLength, "Graphemes must partition visible line length.");
        AssertException.ThrowIf(clusters[0].Start != 0 || clusters[^1].End != visibleCharLength, "Glyph clusters must partition visible line length.");

        var gIdx = 0;
        var cIdx = 0;
        while (gIdx < graphemes.Length && cIdx < clusters.Length)
        {
            var groupStart = graphemes[gIdx].Start;
            AssertException.ThrowIf(groupStart != clusters[cIdx].Start, "Grapheme and glyph cluster partitions diverged.");

            var groupStartX = clusters[cIdx].StartX;
            var gEnd = graphemes[gIdx].End;
            var cEnd = clusters[cIdx].End;
            var groupEndX = clusters[cIdx].EndX;
            var groupFirstG = gIdx;

            while (gEnd != cEnd)
            {
                if (gEnd < cEnd)
                {
                    gIdx++;
                    AssertException.ThrowIf(gIdx >= graphemes.Length, "Grapheme sequence ended before glyph cluster end.");
                    gEnd = graphemes[gIdx].End;
                }
                else
                {
                    cIdx++;
                    AssertException.ThrowIf(cIdx >= clusters.Length, "Glyph cluster sequence ended before grapheme end.");
                    cEnd = clusters[cIdx].End;
                    groupEndX = clusters[cIdx].EndX;
                }
            }

            var graphemeCount = gIdx - groupFirstG + 1;
            var subWidth = (groupEndX - groupStartX) / graphemeCount;
            for (var j = 0; j < graphemeCount; j++)
            {
                var midX = groupStartX + (j + 0.5f) * subWidth;
                if (x <= midX)
                    return graphemes[groupFirstG + j].Start;
            }

            gIdx++;
            cIdx++;
        }

        return visibleCharLength;
    }

    public static int GetIndexAt(Document document, float x, float y)
    {
        var line = FindLineForHitTest(document, x, y);
        var glyphs = line.Glyphs;
        if (glyphs.Count == 0)
            return line.StartIndex;

        var scale = (float)line.Scale;
        var clusterStart = (int)glyphs[0].Cluster;
        var clusterStartX = glyphs[0].X / scale;

        for (var i = 1; i < glyphs.Count; i++)
        {
            var nextCluster = (int)glyphs[i].Cluster;
            if (nextCluster > clusterStart)
            {
                var nextX = glyphs[i].X / scale;
                var charCount = nextCluster - clusterStart;
                if (TryMatchInCluster(x, clusterStartX, nextX, charCount, line.StartIndex + clusterStart, out var matched))
                    return matched;

                clusterStart = nextCluster;
                clusterStartX = nextX;
            }
        }

        var lastCharCount = line.VisibleCharLength - clusterStart;
        if (lastCharCount > 0 && TryMatchInCluster(x, clusterStartX, line.Width, lastCharCount, line.StartIndex + clusterStart, out var lastMatched))
            return lastMatched;

        return line.StartIndex + line.VisibleCharLength;
    }

    public static TextRect GetCharRect(Document document, int charIndex)
    {
        ArgumentNullException.ThrowIfNull(document);
        return GetCharRectInLine(document.FindLineWithIndex(charIndex), charIndex);
    }

    private static TextRect GetCharRectInLine(in VisualLine line, int charIndex)
    {
        var inLineIndex = charIndex - line.StartIndex;
        var glyphs = line.Glyphs;

        if (glyphs.Count == 0)
        {
            if (inLineIndex >= 0 && inLineIndex <= line.CharLength)
                return new TextRect(0f, line.TopY, 0f, line.Height);
            throw new ArgumentOutOfRangeException(nameof(charIndex));
        }

        var scale = (float)line.Scale;
        var clusterStart = (int)glyphs[0].Cluster;
        var clusterStartX = glyphs[0].X / scale;

        // Characters belonging to a leading zero-glyph extent precede the first glyph cluster;
        // clamp to zero width at the first glyph's X instead of extrapolating a negative offset.
        if (inLineIndex < clusterStart)
            return new TextRect(clusterStartX, line.TopY, 0f, line.Height);

        for (var i = 1; i < glyphs.Count; i++)
        {
            var nextCluster = (int)glyphs[i].Cluster;
            if (nextCluster > clusterStart)
            {
                var nextX = glyphs[i].X / scale;
                if (inLineIndex < nextCluster)
                    return SliceClusterRect(clusterStartX, nextX, line.TopY, line.Height, nextCluster - clusterStart, inLineIndex - clusterStart);

                clusterStart = nextCluster;
                clusterStartX = nextX;
            }
        }

        var lastCharCount = line.VisibleCharLength - clusterStart;
        if (lastCharCount > 0 && inLineIndex < line.VisibleCharLength)
            return SliceClusterRect(clusterStartX, line.Width, line.TopY, line.Height, lastCharCount, inLineIndex - clusterStart);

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
        if (start < 0 || start > document.Length)
            throw new ArgumentOutOfRangeException(nameof(start));
        // Subtract from document.Length rather than adding start + length to avoid int overflow;
        // bounds must be enforced upfront so MoveNext() never stalls on the final line.
        if (length < 0 || length > document.Length - start)
            throw new ArgumentOutOfRangeException(nameof(length));
    }

    public readonly struct SelectionRectEnumerable
    {
        private readonly Document _document;
        private readonly int _start;
        private readonly int _length;

        public SelectionRectEnumerable(Document document, int start, int length)
        {
            ValidateSelectionRange(document, start, length);
            _document = document;
            _start = start;
            _length = length;
        }

        [MustDisposeResource]
        public SelectionRectEnumerator GetEnumerator() => new(_document, _start, _length);
    }

    [MustDisposeResource]
    public ref struct SelectionRectEnumerator
    {
        private readonly Document _document;
        private readonly int _startIndex;
        private readonly int _endIndex;
        private int _nextCharIndex;
        private Document.VisualLineEnumerator _lineEnumerator;

        public TextRect Current { get; private set; }

        public SelectionRectEnumerator(Document document, int start, int length)
        {
            ValidateSelectionRange(document, start, length);

            _document = document;
            _startIndex = start;
            _nextCharIndex = start;
            _endIndex = start + length;
            _lineEnumerator = length > 0 ? document.EnumerateLines(start, length) : default;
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
                Current = GetCharRect(_document, _startIndex) with { Width = 0f };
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
