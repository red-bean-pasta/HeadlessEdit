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

        box.Scroll(20f);

        float scrolledY;
        using (var scrolledEnum = box.EnumerateInScope())
        {
            Assert.True(scrolledEnum.MoveNext());
            scrolledY = scrolledEnum.Current.Y;
        }

        Assert.NotEqual(initialY, scrolledY);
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
}
