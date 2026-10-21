namespace HeadlessTextBox.Positioning;

public static class VisualGlyphQuery
{
    public static int GetIndexAt(Document document, float x, float y)
    {
        var enumerator = document.SliceEnumerateLineVisualGlyphs(y, out var lineStart, out _);
        if (!enumerator.MoveNext())
            return lineStart;

        var currentIndex = lineStart;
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

        if (prevGlyph.CharCount > 0 && TryMatchInCluster(x, clusterStartX, enumerator.CurrentLineWidth, prevGlyph.CharCount, currentIndex, out var lastMatched))
            return lastMatched;

        return currentIndex + prevGlyph.CharCount;
    }

    public static TextRect GetCharRect(Document document, int charIndex)
    {
        var enumerator = document.SliceEnumerateLineVisualGlyphs(charIndex, out var lineStart, out var topY);
        var inLineIndex = charIndex - lineStart;
        var lineHeight = enumerator.CurrentLineHeight;

        if (!enumerator.MoveNext())
        {
            if (inLineIndex == 0)
                return new TextRect(0f, topY, 0f, lineHeight);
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
                    return SliceClusterRect(clusterStartX, nextGlyph.X, topY, lineHeight, prevGlyph.CharCount, inLineIndex - currentIndex);

                currentIndex += prevGlyph.CharCount;
                clusterStartX = nextGlyph.X;
            }
            prevGlyph = nextGlyph;
        }

        if (prevGlyph.CharCount > 0 && inLineIndex < currentIndex + prevGlyph.CharCount)
            return SliceClusterRect(clusterStartX, enumerator.CurrentLineWidth, topY, lineHeight, prevGlyph.CharCount, inLineIndex - currentIndex);

        if (inLineIndex == currentIndex + prevGlyph.CharCount)
            return new TextRect(enumerator.CurrentLineWidth, topY, 0f, lineHeight);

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
}
