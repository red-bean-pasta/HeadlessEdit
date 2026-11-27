using HeadlessTextBox.Formatting;
using HeadlessTextBox.Tests.Fixtures;
using Xunit;

namespace HeadlessTextBox.Tests;

[Collection("ICU Collection")]
public class TextBoxLayoutTests
{
    private static TextBox CreateTextBox(
        string text,
        float width = 200f,
        float height = 100f,
        float x = 10f,
        float y = 20f)
    {
        var format = new TestMeasurableFormat(charWidth: 10f);
        var formatTree = new FormatTree(new FormatPiece(format, text.Length), null, null);
        return new TextBox(x, y, width, height, text, formatTree);
    }

    [Fact]
    public void ChangePosition_ShiftsVisualGlyphCoordinates()
    {
        var box = CreateTextBox("Hello World", width: 300f, height: 100f, x: 0f, y: 0f);

        using (var initialEnum = box.EnumerateInScope())
        {
            Assert.True(initialEnum.MoveNext());
            Assert.Equal(0f, initialEnum.Current.X);
        }

        box.ChangePosition(50f, 100f);

        using (var shiftedEnum = box.EnumerateInScope())
        {
            Assert.True(shiftedEnum.MoveNext());
            Assert.Equal(50f, shiftedEnum.Current.X);
        }
    }

    [Fact]
    public void ChangeSize_WrapsText_AndChangesHeight()
    {
        // 20 characters: at 10px per char, width 250px fits in 1 line
        // at width 120px, it wraps into multiple lines
        var text = "Hello World Testing Wrapping";
        var box = CreateTextBox(text, width: 350f, height: 200f);
        var singleLineHeight = box.Buffer.Height;

        box.ChangeSize(120f, 200f);
        var wrappedHeight = box.Buffer.Height;

        Assert.True(wrappedHeight > singleLineHeight,
            $"Expected wrapped height ({wrappedHeight}) to exceed single-line height ({singleLineHeight}).");
    }

    [Fact]
    public void Scroll_ShiftsVisibleGlyphs()
    {
        var text = "Line 1\nLine 2\nLine 3\nLine 4\nLine 5\nLine 6";
        var box = CreateTextBox(text, width: 200f, height: 40f, x: 0f, y: 0f);

        float initialY;
        using (var initialEnum = box.EnumerateInScope())
        {
            Assert.True(initialEnum.MoveNext());
            initialY = initialEnum.Current.Y;
        }

        // Scroll half a line down: Line 1's first glyph shifts upward by 10px.
        box.Scroll(10f);

        float halfScrolledY;
        using (var halfScrolledEnum = box.EnumerateInScope())
        {
            Assert.True(halfScrolledEnum.MoveNext());
            halfScrolledY = halfScrolledEnum.Current.Y;
        }

        Assert.Equal(initialY - 10f, halfScrolledY);

        // Scroll another 10px (20px total = 1 line height): Line 2 moves to the top of the viewport.
        box.Scroll(10f);

        float lineScrolledY;
        using (var scrolledEnum = box.EnumerateInScope())
        {
            Assert.True(scrolledEnum.MoveNext());
            lineScrolledY = scrolledEnum.Current.Y;
        }

        Assert.Equal(initialY, lineScrolledY);
        Assert.Equal(-20f, box.GetCharRect(0).Y);
        Assert.Equal(0f, box.GetCharRect(7).Y);
        Assert.Equal(7, box.GetIndexAt(2f, 5f));

        foreach (var selRect in box.GetSelectionRects(0, 1))
            Assert.Equal(-20f, selRect.Y);
    }

    [Fact]
    public void Scroll_ContentShorterThanViewport_ClampsToZeroWithoutThrowing()
    {
        var box = CreateTextBox("Single line", width: 200f, height: 100f, x: 0f, y: 0f);
        Assert.True(box.Buffer.Height < box.Height);

        box.Scroll(10f);
        Assert.Equal(0f, box.Scrolled);

        box.Scroll(-10f);
        Assert.Equal(0f, box.Scrolled);
    }

    [Fact]
    public void ChangeSize_WhenViewportGrowsToFitContent_ClampsScrolledToZero()
    {
        var text = "Line 1\nLine 2\nLine 3\nLine 4\nLine 5\nLine 6";
        var box = CreateTextBox(text, width: 200f, height: 40f, x: 0f, y: 0f);

        box.Scroll(60f);
        Assert.Equal(60f, box.Scrolled);

        box.ChangeSize(200f, 200f);
        Assert.Equal(0f, box.Scrolled);
    }

    [Fact]
    public void GetIndexAt_ReturnsExpectedCharacterIndex()
    {
        var box = CreateTextBox("Hello", width: 200f, height: 100f, x: 10f, y: 20f);

        // At x = 10 (start of 'H'), index should be 0
        var index0 = box.GetIndexAt(12f, 25f);
        Assert.Equal(0, index0);

        // At x = 35 (charWidth is 10, so roughly 2-3 chars in)
        var index2 = box.GetIndexAt(35f, 25f);
        Assert.True(index2 >= 2 && index2 <= 3);
    }

    [Fact]
    public void GetCharRect_ReturnsValidBounds()
    {
        var box = CreateTextBox("Hello", width: 200f, height: 100f, x: 10f, y: 20f);

        var rect0 = box.GetCharRect(0);
        Assert.True(rect0.X >= 10f);
        Assert.True(rect0.Width > 0f);
        Assert.True(rect0.Height > 0f);
    }

    [Fact]
    public void GetSelectionRects_WhenCollapsed_ReturnsZeroWidthCaret()
    {
        var box = CreateTextBox("Hello", width: 200f, height: 100f, x: 0f, y: 0f);
        box.UpdateCaret(0f, 0f);

        var rectCount = 0;
        var foundZeroWidth = false;

        foreach (var rect in box.GetSelectionRects())
        {
            rectCount++;
            if (rect.Width == 0f)
                foundZeroWidth = true;
        }

        Assert.Equal(1, rectCount);
        Assert.True(foundZeroWidth);
    }

    [Fact]
    public void GetSelectionRects_WhenSelected_ReturnsNonEmptyRects()
    {
        var box = CreateTextBox("Hello World", width: 200f, height: 100f, x: 0f, y: 0f);
        box.UpdateCaret(0f, 0f, 50f, 0f); // Select first ~5 characters

        var rectCount = 0;
        foreach (var rect in box.GetSelectionRects())
        {
            rectCount++;
            Assert.True(rect.Width > 0f);
        }

        Assert.True(rectCount >= 1);
    }

    [Fact]
    public void BlankParagraph_PreservesLineHeight_AndEnumeratesSurroundingGlyphs()
    {
        var box = CreateTextBox("Header\n\nBody", width: 200f, height: 100f, x: 0f, y: 0f);

        Assert.Equal(60f, box.Buffer.Height);

        var glyphCount = 0;
        using (var enumerator = box.EnumerateInScope())
        {
            while (enumerator.MoveNext())
                glyphCount++;
        }

        Assert.Equal(10, glyphCount);

        var blankLineRect = box.GetCharRect(7);
        Assert.Equal(0f, blankLineRect.X);
        Assert.Equal(20f, blankLineRect.Y);
        Assert.Equal(0f, blankLineRect.Width);
        Assert.Equal(20f, blankLineRect.Height);

        for (var i = 8; i <= 12; i++)
        {
            var bodyRect = box.GetCharRect(i);
            Assert.Equal(40f, bodyRect.Y);
            Assert.Equal(20f, bodyRect.Height);
            Assert.Equal((i - 8) * 10f, bodyRect.X);
        }
    }

    [Fact]
    public void CrlfParagraphs_HandleBreakIndices_AndHitTestBeforeBreak()
    {
        var box = CreateTextBox("Line 1\r\n\r\nLine 2", width: 200f, height: 100f, x: 0f, y: 0f);

        Assert.Equal(60f, box.Buffer.Height);

        var crRect = box.GetCharRect(6);
        Assert.Equal(60f, crRect.X);
        Assert.Equal(0f, crRect.Y);
        Assert.Equal(0f, crRect.Width);

        var lfRect = box.GetCharRect(7);
        Assert.Equal(60f, lfRect.X);
        Assert.Equal(0f, lfRect.Y);
        Assert.Equal(0f, lfRect.Width);

        foreach (var blankIndex in new[] { 8, 9 })
        {
            var blankRect = box.GetCharRect(blankIndex);
            Assert.Equal(0f, blankRect.X);
            Assert.Equal(20f, blankRect.Y);
            Assert.Equal(0f, blankRect.Width);
            Assert.Equal(20f, blankRect.Height);
        }

        for (var i = 10; i <= 16; i++)
        {
            var line2Rect = box.GetCharRect(i);
            Assert.Equal(40f, line2Rect.Y);
            Assert.Equal((i - 10) * 10f, line2Rect.X);
        }

        Assert.Equal(6, box.GetIndexAt(150f, 10f));
    }

    [Fact]
    public void TrailingNewLine_MaintainsEmptyFinalLine()
    {
        const string singleNewLine = "Line 1\n";
        var singleBox = CreateTextBox(singleNewLine, width: 200f, height: 100f, x: 0f, y: 0f);

        Assert.Equal(40f, singleBox.Buffer.Height);
        var singleEndRect = singleBox.GetCharRect(singleNewLine.Length);
        Assert.Equal(0f, singleEndRect.X);
        Assert.Equal(20f, singleEndRect.Y);
        Assert.True(singleEndRect.Height > 0f);
        Assert.Equal(singleNewLine.Length, singleBox.GetIndexAt(50f, 25f));

        const string multiNewLine = "Line 1\nLine 2\n";
        var multiBox = CreateTextBox(multiNewLine, width: 200f, height: 100f, x: 0f, y: 0f);

        Assert.Equal(60f, multiBox.Buffer.Height);
        var glyphCount = 0;
        using (var enumerator = multiBox.EnumerateInScope())
        {
            while (enumerator.MoveNext())
                glyphCount++;
        }

        Assert.Equal(12, glyphCount);
        var multiEndRect = multiBox.GetCharRect(multiNewLine.Length);
        Assert.Equal(0f, multiEndRect.X);
        Assert.Equal(40f, multiEndRect.Y);
        Assert.True(multiEndRect.Height > 0f);
        Assert.Equal(multiNewLine.Length, multiBox.GetIndexAt(50f, 45f));
    }

    [Fact]
    public void EmptyAndWhitespaceOnlyDocuments_SupportLayoutAndQueries()
    {
        var emptyBox = CreateTextBox(string.Empty, width: 200f, height: 100f, x: 0f, y: 0f);
        Assert.Equal(0f, emptyBox.Buffer.Height);
        using (var emptyEnum = emptyBox.EnumerateInScope())
        {
            Assert.False(emptyEnum.MoveNext());
        }

        var emptyRect = emptyBox.GetCharRect(0);
        Assert.Equal(0f, emptyRect.X);
        Assert.Equal(0f, emptyRect.Y);

        var emptySelectionCount = 0;
        foreach (var rect in emptyBox.GetSelectionRects())
        {
            emptySelectionCount++;
            Assert.Equal(0f, rect.Width);
        }
        Assert.Equal(1, emptySelectionCount);

        var defaultEmptyBox = new TextBox(0f, 0f, 200f, 100f);
        Assert.Equal(0f, defaultEmptyBox.Buffer.Height);
        Assert.Equal(0f, defaultEmptyBox.GetCharRect(0).Height);

        var spaceBox = CreateTextBox("   ", width: 200f, height: 100f, x: 0f, y: 0f);
        var spaceGlyphCount = 0;
        using (var spaceEnum = spaceBox.EnumerateInScope())
        {
            while (spaceEnum.MoveNext())
                spaceGlyphCount++;
        }
        Assert.Equal(3, spaceGlyphCount);
        Assert.True(spaceBox.GetCharRect(0).Width > 0f);

        var spaceSelectionCount = 0;
        foreach (var _ in spaceBox.GetSelectionRects(0, 3))
            spaceSelectionCount++;
        Assert.Equal(1, spaceSelectionCount);
    }

    [Fact]
    public void GetSelectionRects_AcrossNewLinesAndSoftWraps_TerminatesWithExpectedRectCount()
    {
        const string blankMiddle = "Line 1\n\nLine 2";
        var blankMiddleBox = CreateTextBox(blankMiddle, width: 200f, height: 100f, x: 0f, y: 0f);
        Assert.Equal(3, CountSelectionRects(blankMiddleBox, 0, blankMiddle.Length));

        const string crlfText = "Line 1\r\nLine 2";
        var crlfBox = CreateTextBox(crlfText, width: 200f, height: 100f, x: 0f, y: 0f);
        Assert.Equal(2, CountSelectionRects(crlfBox, 0, crlfText.Length));

        const string wrappedText = "Hello World Testing";
        var wrappedBox = CreateTextBox(wrappedText, width: 100f, height: 100f, x: 0f, y: 0f);
        Assert.True(CountSelectionRects(wrappedBox, 0, wrappedText.Length) >= 2);
    }

    [Fact]
    public void EnumerateInScope_AcrossMultipleParagraphs_AddsCumulativeParagraphY()
    {
        var box = CreateTextBox("A\n\nB", width: 200f, height: 100f, x: 0f, y: 0f);

        var ys = new List<float>();
        using (var enumerator = box.EnumerateInScope())
        {
            while (enumerator.MoveNext())
                ys.Add(enumerator.Current.Y);
        }

        Assert.Equal(2, ys.Count);
        Assert.Equal(40f, ys[1] - ys[0]);

        // Starting enumeration mid-document preserves the starting paragraph's document Y offset.
        using var sliceEnum = box.Buffer.EnumerateVisualGlyphs(startHeight: 40f, spanHeight: 20f);
        Assert.True(sliceEnum.MoveNext());
        Assert.Equal(ys[1], sliceEnum.Current.Y);
    }

    private static int CountSelectionRects(TextBox box, int start, int length)
    {
        var count = 0;
        foreach (var _ in box.GetSelectionRects(start, length))
            count++;
        return count;
    }
}
