using HeadlessTextBox.Utils;

namespace HeadlessTextBox.Positioning;

public static class VisualGlyphQuery
{
    public static int GetIndexAt(Document document, float x, float y)
    {
        if (float.IsNaN(x))
            throw new ArgumentOutOfRangeException(nameof(x));
        if (float.IsNaN(y))
            throw new ArgumentOutOfRangeException(nameof(y));

        // Pointer hit-testing clamps out-of-bounds y to the first/last line, matching
        // horizontal x clamping while keeping Document.FindLineWithHeight strict.
        var clampedY = Math.Clamp(y, 0f, document.SubTreeHeightY);
        var line = document.FindLineWithHeight(clampedY);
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
        var line = document.FindLineWithIndex(charIndex);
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
    public static SelectionRectEnumerator GetSelectionRects(Document document, int start, int length)
        => new(document, start, length);

    public ref struct SelectionRectEnumerator
    {
        private readonly Document _document;
        private readonly int _startIndex;
        private readonly int _endIndex;
        private int _nextCharIndex;

        public TextRect Current { get; private set; }

        public SelectionRectEnumerator(Document document, int start, int length)
        {
            ArgumentNullException.ThrowIfNull(document);
            if (start < 0 || start > document.Length)
                throw new ArgumentOutOfRangeException(nameof(start));
            // Subtract from document.Length rather than adding start + length to avoid int overflow;
            // bounds must be enforced upfront so MoveNext() never stalls on the final line.
            if (length < 0 || length > document.Length - start)
                throw new ArgumentOutOfRangeException(nameof(length));

            _document = document;
            _startIndex = start;
            _nextCharIndex = start;
            _endIndex = start + length;
            Current = default;
        }

        public SelectionRectEnumerator GetEnumerator() => this;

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

            var line = _document.FindLineWithIndex(_nextCharIndex);
            var lineEnd = line.StartIndex + line.CharLength;
            AssertException.ThrowIf(
                lineEnd <= _nextCharIndex,
                "Selection enumeration failed to advance past current line.");

            var startX = _nextCharIndex > line.StartIndex ? GetCharRect(_document, _nextCharIndex).X : 0f;
            var endX = _endIndex < lineEnd ? GetCharRect(_document, _endIndex).X : line.Width;

            Current = new TextRect(startX, line.TopY, endX - startX, line.Height);
            _nextCharIndex = Math.Min(_endIndex, lineEnd);
            return true;
        }
    }
}
