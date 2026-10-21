namespace HeadlessTextBox.Positioning;

public static class VisualGlyphQuery
{
    public static int GetIndexAt(Document document, float x, float y)
    {
        var enumerator = document.SliceEnumerateLineVisualGlyphs(y, out var lineStart, out _);
        if (!enumerator.MoveNext())
            return lineStart;

        var currentIndex = lineStart;
        var prevGlyph = enumerator.Current;

        while (enumerator.MoveNext())
        {
            var nextGlyph = enumerator.Current;
            var midX = (prevGlyph.X + nextGlyph.X) * 0.5f;
            if (x <= midX)
                return currentIndex;

            currentIndex++;
            prevGlyph = nextGlyph;
        }

        var lastMidX = (prevGlyph.X + enumerator.CurrentLineWidth) * 0.5f;
        return x <= lastMidX ? currentIndex : currentIndex + 1;
    }

    public static TextRect GetCharRect(Document document, int charIndex)
    {
        var enumerator = document.SliceEnumerateLineVisualGlyphs(charIndex, out var lineStart, out var topY);
        var inLineIndex = charIndex - lineStart;
        var lineHeight = enumerator.CurrentLineHeight;

        var i = 0;
        while (enumerator.MoveNext())
        {
            var glyph = enumerator.Current;
            if (i == inLineIndex)
            {
                var nextX = enumerator.MoveNext() ? enumerator.Current.X : enumerator.CurrentLineWidth;
                return new TextRect(glyph.X, topY, nextX - glyph.X, lineHeight);
            }
            i++;
        }

        if (i == inLineIndex)
            return new TextRect(enumerator.CurrentLineWidth, topY, 0f, lineHeight);

        throw new ArgumentOutOfRangeException(nameof(charIndex));
    }
}
