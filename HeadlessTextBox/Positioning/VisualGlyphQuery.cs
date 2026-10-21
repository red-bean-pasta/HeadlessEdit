namespace HeadlessTextBox.Positioning;

public static class VisualGlyphQuery
{
    public static int GetIndexAt(Document document, float x, float y)
    {
        var line = document.FindLineWithHeight(y);
        var enumerator = line.GetEnumerator();
        if (!enumerator.MoveNext())
            return line.StartIndex;

        var currentIndex = line.StartIndex;
        var clusterStartX = enumerator.Current.X;
        var prevGlyph = enumerator.Current;

        while (enumerator.MoveNext())
        {
            var nextGlyph = enumerator.Current;
            if (prevGlyph.CharCount > 0)
            {
                if (TryMatchInCluster(x, clusterStartX, nextGlyph.X, prevGlyph.CharCount, currentIndex, out var matched))
                    return matched;

                currentIndex += prevGlyph.CharCount;
                clusterStartX = nextGlyph.X;
            }
            prevGlyph = nextGlyph;
        }

        if (prevGlyph.CharCount > 0 && TryMatchInCluster(x, clusterStartX, line.Width, prevGlyph.CharCount, currentIndex, out var lastMatched))
            return lastMatched;

        return currentIndex + prevGlyph.CharCount;
    }

    public static TextRect GetCharRect(Document document, int charIndex)
    {
        var line = document.FindLineWithIndex(charIndex);
        var inLineIndex = charIndex - line.StartIndex;
        var enumerator = line.GetEnumerator();

        if (!enumerator.MoveNext())
        {
            if (inLineIndex == 0)
                return new TextRect(0f, line.TopY, 0f, line.Height);
            throw new ArgumentOutOfRangeException(nameof(charIndex));
        }

        var currentIndex = 0;
        var clusterStartX = enumerator.Current.X;
        var prevGlyph = enumerator.Current;

        while (enumerator.MoveNext())
        {
            var nextGlyph = enumerator.Current;
            if (prevGlyph.CharCount > 0)
            {
                if (inLineIndex < currentIndex + prevGlyph.CharCount)
                    return SliceClusterRect(clusterStartX, nextGlyph.X, line.TopY, line.Height, prevGlyph.CharCount, inLineIndex - currentIndex);

                currentIndex += prevGlyph.CharCount;
                clusterStartX = nextGlyph.X;
            }
            prevGlyph = nextGlyph;
        }

        if (prevGlyph.CharCount > 0 && inLineIndex < currentIndex + prevGlyph.CharCount)
            return SliceClusterRect(clusterStartX, line.Width, line.TopY, line.Height, prevGlyph.CharCount, inLineIndex - currentIndex);

        if (inLineIndex == currentIndex + prevGlyph.CharCount)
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

    public static SelectionRectEnumerator GetSelectionRects(Document document, int start, int length)
    {
        if (length < 0)
            throw new ArgumentOutOfRangeException(nameof(length));

        return new SelectionRectEnumerator(document, start, length);
    }

    public ref struct SelectionRectEnumerator
    {
        private readonly Document _document;
        private readonly int _startIndex;
        private readonly int _endIndex;
        private int _nextCharIndex;

        public TextRect Current { get; private set; }

        public SelectionRectEnumerator(Document document, int start, int length)
        {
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

            var startX = _nextCharIndex > line.StartIndex ? GetCharRect(_document, _nextCharIndex).X : 0f;
            var endX = _endIndex < lineEnd ? GetCharRect(_document, _endIndex).X : line.Width;

            Current = new TextRect(startX, line.TopY, endX - startX, line.Height);
            _nextCharIndex = Math.Min(_endIndex, lineEnd);
            return true;
        }
    }
}
