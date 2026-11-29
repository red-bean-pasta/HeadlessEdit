using HarfBuzzSharp;
using HeadlessTextBox.Compositing.Contracts;
using HeadlessTextBox.Formatting;
using HeadlessTextBox.Positioning;
using HeadlessTextBox.Positioning.LineManaging;
using HeadlessTextBox.Positioning.PositionCalculating;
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
        var formatTree = new FormatTree(new FormatPiece(format, text.Length));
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

    [Fact]
    public void GetIndexAt_AndCaretPointerAPIs_ClampOutOfBoundsY_AndRejectNaN()
    {
        var defaultEmptyBox = new TextBox(0f, 0f, 200f, 100f);
        Assert.Equal(0, defaultEmptyBox.GetIndexAt(25f, -20f));
        Assert.Equal(0, defaultEmptyBox.GetIndexAt(25f, 150f));
        defaultEmptyBox.UpdateCaret(25f, -20f);
        defaultEmptyBox.ExtendCaret(25f, 150f);

        var formattedEmptyBox = CreateTextBox(string.Empty, width: 200f, height: 100f, x: 0f, y: 0f);
        Assert.Equal(0, formattedEmptyBox.GetIndexAt(25f, -20f));
        Assert.Equal(0, formattedEmptyBox.GetIndexAt(25f, 150f));
        formattedEmptyBox.UpdateCaret(25f, -20f);
        formattedEmptyBox.ExtendCaret(25f, 150f);

        var singleLineBox = CreateTextBox("Hello", width: 200f, height: 100f, x: 10f, y: 20f);
        Assert.Equal(singleLineBox.GetIndexAt(35f, 25f), singleLineBox.GetIndexAt(35f, -10f));
        Assert.Equal(singleLineBox.GetIndexAt(35f, 25f), singleLineBox.GetIndexAt(35f, 150f));

        const string multiText = "First\nSecond\nThird";
        var multiBox = CreateTextBox(multiText, width: 200f, height: 100f, x: 0f, y: 0f);
        Assert.Equal(2, multiBox.GetIndexAt(25f, -50f));
        Assert.Equal(15, multiBox.GetIndexAt(25f, 200f));

        multiBox.UpdateCaret(25f, -50f);
        multiBox.ExtendCaret(25f, 200f);
        Assert.Equal(3, CountSelectionRects(multiBox, 2, 13));

        var actualRects = new List<TextRect>();
        foreach (var rect in multiBox.GetSelectionRects())
            actualRects.Add(rect);
        Assert.Equal(3, actualRects.Count);

        Assert.Throws<ArgumentOutOfRangeException>(() => multiBox.GetIndexAt(float.NaN, 0f));
        Assert.Throws<ArgumentOutOfRangeException>(() => multiBox.GetIndexAt(0f, float.NaN));
    }

    [Fact]
    public void DocumentAndParagraphFindLineWithHeight_UseExactScaledArithmetic_AndRemainStrict()
    {
        var fracFormat = new TestMeasurableFormat(charWidth: 10f, ascender: 14.046875f, descender: -4f, lineGap: 2f);
        var paragraphs = Enumerable.Range(0, 40).Select(i => $"P{i:D2}");
        var multiText = string.Join('\n', paragraphs);
        var multiBuffer = new SourceBuffer(multiText, new FormatTree(new FormatPiece(fracFormat, multiText.Length)));
        var multiDoc = Document.Build(200f, multiBuffer);

        var line0 = multiDoc.FindLineWithHeight(0f);
        Assert.Equal(0, line0.StartIndex);
        Assert.Equal(0f, line0.TopY);
        Assert.Equal(20.046875f, line0.Height);

        var lastLine = multiDoc.FindLineWithHeight(multiDoc.SubTreeHeightY);
        var expectedLastTopY = (float)(39 * 1283) / 64f;
        Assert.Equal(multiText.Length - 3, lastLine.StartIndex);
        Assert.Equal(expectedLastTopY, lastLine.TopY);

        // Interior paragraph boundary: exact TopY lands on paragraph 25; 1 ULP below lands on paragraph 24;
        // fractional offset inside paragraph 25 produces exact TopY without float cancellation drift.
        var para25TopY = (float)(25 * 1283) / 64f;
        var para25Line = multiDoc.FindLineWithHeight(para25TopY);
        Assert.Equal(25 * 4, para25Line.StartIndex);
        Assert.Equal(para25TopY, para25Line.TopY);

        var justBeforePara25 = BitConverter.Int32BitsToSingle(BitConverter.SingleToInt32Bits(para25TopY) - 1);
        var para24Line = multiDoc.FindLineWithHeight(justBeforePara25);
        Assert.Equal(24 * 4, para24Line.StartIndex);
        Assert.Equal((float)(24 * 1283) / 64f, para24Line.TopY);

        var midPara25Line = multiDoc.FindLineWithHeight(para25TopY + 0.3f);
        Assert.Equal(25 * 4, midPara25Line.StartIndex);
        Assert.Equal(para25TopY, midPara25Line.TopY);

        // Above 2^24 scaled units, float conversion rounds SubTreeHeightY upward (16_778_499 -> 16_778_500).
        // FindLineWithHeight(SubTreeHeightY) must clamp cleanly without overshooting LineManager bounds.
        var tallFormat = new TestMeasurableFormat(charWidth: 10f, ascender: 262144f, descender: 0f, lineGap: 0f);
        var highScaleTree = new FormatTree(new FormatPiece(tallFormat, 2))
            .Append(new FormatPiece(fracFormat, 1));
        var highScaleDoc = Document.Build(200f, new SourceBuffer("A\nB", highScaleTree));
        Assert.Equal(262164.0625f, highScaleDoc.SubTreeHeightY);
        var highScaleLast = highScaleDoc.FindLineWithHeight(highScaleDoc.SubTreeHeightY);
        Assert.Equal(2, highScaleLast.StartIndex);
        Assert.Equal(262144f, highScaleLast.TopY);

        // Strict Document.FindLineWithHeight contract
        var justAboveDoc = BitConverter.Int32BitsToSingle(BitConverter.SingleToInt32Bits(multiDoc.SubTreeHeightY) + 1);
        Assert.Throws<ArgumentOutOfRangeException>(() => multiDoc.FindLineWithHeight(-0.001f));
        Assert.Throws<ArgumentOutOfRangeException>(() => multiDoc.FindLineWithHeight(-1f));
        Assert.Throws<ArgumentOutOfRangeException>(() => multiDoc.FindLineWithHeight(justAboveDoc));
        Assert.Throws<ArgumentOutOfRangeException>(() => multiDoc.FindLineWithHeight(multiDoc.SubTreeHeightY + 1f));
        Assert.Throws<ArgumentOutOfRangeException>(() => multiDoc.FindLineWithHeight(float.NaN));
        Assert.Throws<ArgumentOutOfRangeException>(() => multiDoc.FindLineWithHeight(float.NegativeInfinity));
        Assert.Throws<ArgumentOutOfRangeException>(() => multiDoc.FindLineWithHeight(float.PositiveInfinity));

        // Strict Paragraph.FindLineWithHeight contract (including (-1/64, 0) and (Height, Height + 1/64))
        var singleParaBuffer = new SourceBuffer("Hello", new FormatTree(new FormatPiece(fracFormat, 5)));
        var para = Paragraph.Build(200f, singleParaBuffer[..], null);
        Assert.Throws<ArgumentOutOfRangeException>(() => para.FindLineWithHeight(-0.001f));
        Assert.Throws<ArgumentOutOfRangeException>(() => para.FindLineWithHeight(para.Height + 0.001f));
        Assert.Throws<ArgumentOutOfRangeException>(() => para.FindLineWithHeight(float.NaN));
    }

    [Fact]
    public void EnumerateVisualGlyphs_HandlesFractionalStarts_OutOfBoundsStarts_LargeSpans_AndInvalidArgs()
    {
        var box = CreateTextBox("A\n\nB", width: 200f, height: 100f, x: 0f, y: 0f);

        float exactY;
        using (var exactEnum = box.Buffer.EnumerateVisualGlyphs(startHeight: 40f, spanHeight: 20f))
        {
            Assert.True(exactEnum.MoveNext());
            exactY = exactEnum.Current.Y;
        }

        using (var fractionalEnum = box.Buffer.EnumerateVisualGlyphs(startHeight: 40.3f, spanHeight: 20f))
        {
            Assert.True(fractionalEnum.MoveNext());
            Assert.Equal(exactY, fractionalEnum.Current.Y);
        }

        using (var pastEndEnum = box.Buffer.EnumerateVisualGlyphs(startHeight: box.Buffer.Height + 10f, spanHeight: 20f))
        {
            Assert.False(pastEndEnum.MoveNext());
        }

        Assert.Equal(2, CountVisualGlyphs(box.Buffer, 0f, float.MaxValue));
        Assert.Equal(2, CountVisualGlyphs(box.Buffer, 0f, float.PositiveInfinity));

        Assert.Throws<ArgumentOutOfRangeException>(() =>
        {
            using var _ = box.Buffer.EnumerateVisualGlyphs(startHeight: -1f, spanHeight: 10f);
        });
        Assert.Throws<ArgumentOutOfRangeException>(() =>
        {
            using var _ = box.Buffer.EnumerateVisualGlyphs(startHeight: 0f, spanHeight: -1f);
        });
        Assert.Throws<ArgumentOutOfRangeException>(() =>
        {
            using var _ = box.Buffer.EnumerateVisualGlyphs(startHeight: float.NaN, spanHeight: 10f);
        });
        Assert.Throws<ArgumentOutOfRangeException>(() =>
        {
            using var _ = box.Buffer.EnumerateVisualGlyphs(startHeight: 0f, spanHeight: float.NaN);
        });
    }

    [Fact]
    public void GetSelectionRects_ValidBoundaryRanges_ReturnExpectedRectsAndTerminate()
    {
        var box = CreateTextBox("Hello", width: 200f, height: 100f, x: 0f, y: 0f);

        var startCollapsed = Assert.Single(CollectSelectionRects(box, 0, 0));
        Assert.Equal(0f, startCollapsed.X);
        Assert.Equal(0f, startCollapsed.Width);

        var endCollapsed = Assert.Single(CollectSelectionRects(box, 5, 0));
        Assert.Equal(50f, endCollapsed.X);
        Assert.Equal(0f, endCollapsed.Width);

        var fullRange = Assert.Single(CollectSelectionRects(box, 0, 5));
        Assert.Equal(0f, fullRange.X);
        Assert.Equal(50f, fullRange.Width);

        var tailRange = Assert.Single(CollectSelectionRects(box, 2, 3));
        Assert.Equal(20f, tailRange.X);
        Assert.Equal(30f, tailRange.Width);

        var trailingBox = CreateTextBox("a\n", width: 200f, height: 100f, x: 0f, y: 0f);

        var trailingFull = Assert.Single(CollectSelectionRects(trailingBox, 0, 2));
        Assert.Equal(0f, trailingFull.X);
        Assert.Equal(10f, trailingFull.Width);

        var newlineOnly = Assert.Single(CollectSelectionRects(trailingBox, 1, 1));
        Assert.Equal(10f, newlineOnly.X);
        Assert.Equal(0f, newlineOnly.Width);

        var trailingLineStart = Assert.Single(CollectSelectionRects(trailingBox, 2, 0));
        Assert.Equal(0f, trailingLineStart.X);
        Assert.Equal(20f, trailingLineStart.Y);
        Assert.Equal(0f, trailingLineStart.Width);

        var emptyBox = new TextBox(0f, 0f, 200f, 100f);
        var emptyCollapsed = Assert.Single(CollectSelectionRects(emptyBox, 0, 0));
        Assert.Equal(0f, emptyCollapsed.X);
        Assert.Equal(0f, emptyCollapsed.Width);
    }

    [Fact]
    public void GetSelectionRects_InvalidArguments_ThrowEagerlyWithParamName()
    {
        var nullQueryEx = Assert.Throws<ArgumentNullException>(() =>
        {
            _ = VisualGlyphQuery.GetSelectionRects(null!, 0, 0);
        });
        Assert.Equal("document", nullQueryEx.ParamName);

        var nullEnumEx = Assert.Throws<ArgumentNullException>(() =>
        {
            _ = new VisualGlyphQuery.SelectionRectEnumerator(null!, 0, 0);
        });
        Assert.Equal("document", nullEnumEx.ParamName);

        var box = CreateTextBox("Hello", width: 200f, height: 100f, x: 0f, y: 0f);

        AssertStartOutOfRange(box, -1, 0);
        AssertStartOutOfRange(box, 6, 0);
        AssertStartOutOfRange(box, int.MinValue, 0);
        AssertStartOutOfRange(box, int.MaxValue, 0);
        AssertStartOutOfRange(box, -1, -1);

        AssertLengthOutOfRange(box, 0, -1);
        AssertLengthOutOfRange(box, 2, -1);
        AssertLengthOutOfRange(box, 2, int.MinValue);
        AssertLengthOutOfRange(box, 0, 6);
        AssertLengthOutOfRange(box, 5, 1);
        AssertLengthOutOfRange(box, 3, 3);
        AssertLengthOutOfRange(box, 0, int.MaxValue);
        AssertLengthOutOfRange(box, 5, int.MaxValue);

        var emptyBox = new TextBox(0f, 0f, 200f, 100f);
        AssertStartOutOfRange(emptyBox, -1, 0);
        AssertStartOutOfRange(emptyBox, 1, 0);
        AssertLengthOutOfRange(emptyBox, 0, 1);
        AssertLengthOutOfRange(emptyBox, 0, -1);
        AssertLengthOutOfRange(emptyBox, 0, int.MaxValue);
        AssertLengthOutOfRange(emptyBox, 0, int.MinValue);

        var doc = Document.Build(
            200f,
            new SourceBuffer("Hello", new FormatTree(new FormatPiece(new TestMeasurableFormat(10f), 5))));

        var directStartEx = Assert.Throws<ArgumentOutOfRangeException>(() =>
        {
            _ = new VisualGlyphQuery.SelectionRectEnumerator(doc, -1, 0);
        });
        Assert.Equal("start", directStartEx.ParamName);

        AssertDirectLengthOutOfRange(doc, 0, -1);
        AssertDirectLengthOutOfRange(doc, 0, 6);
        AssertDirectLengthOutOfRange(doc, 5, int.MaxValue);

        static void AssertStartOutOfRange(TextBox target, int start, int length)
        {
            var boxEx = Assert.Throws<ArgumentOutOfRangeException>(() =>
            {
                _ = target.GetSelectionRects(start, length);
            });
            Assert.Equal("start", boxEx.ParamName);

            var managerEx = Assert.Throws<ArgumentOutOfRangeException>(() =>
            {
                _ = target.Buffer.GetSelectionRects(start, length);
            });
            Assert.Equal("start", managerEx.ParamName);
        }

        static void AssertLengthOutOfRange(TextBox target, int start, int length)
        {
            var boxEx = Assert.Throws<ArgumentOutOfRangeException>(() =>
            {
                _ = target.GetSelectionRects(start, length);
            });
            Assert.Equal("length", boxEx.ParamName);

            var managerEx = Assert.Throws<ArgumentOutOfRangeException>(() =>
            {
                _ = target.Buffer.GetSelectionRects(start, length);
            });
            Assert.Equal("length", managerEx.ParamName);
        }

        static void AssertDirectLengthOutOfRange(Document target, int start, int length)
        {
            var ex = Assert.Throws<ArgumentOutOfRangeException>(() =>
            {
                _ = new VisualGlyphQuery.SelectionRectEnumerator(target, start, length);
            });
            Assert.Equal("length", ex.ParamName);
        }
    }

    private static List<TextRect> CollectSelectionRects(TextBox box, int start, int length)
    {
        var rects = new List<TextRect>();
        foreach (var rect in box.GetSelectionRects(start, length))
            rects.Add(rect);
        return rects;
    }

    private static int CountVisualGlyphs(TextManager manager, float startHeight, float spanHeight)
    {
        var count = 0;
        using var enumerator = manager.EnumerateVisualGlyphs(startHeight, spanHeight);
        while (enumerator.MoveNext())
            count++;
        return count;
    }

    private static int CountSelectionRects(TextBox box, int start, int length)
    {
        var count = 0;
        foreach (var _ in box.GetSelectionRects(start, length))
            count++;
        return count;
    }

    [Fact]
    public void LineManagerAndVisualGlyphQuery_ZeroGlyphNonEmptyExtents_PreserveCharLengthAndRects()
    {
        var measurable = new TestMeasurableFormat(charWidth: 10f, ascender: 12f, descender: -4f, lineGap: 2f);
        var measurableExtents = MeasurableFormatHelper.CalculateFontExtents(measurable, LayoutScale.Factor);

        using var fontFormat = new TestFontFormat(fontSize: 16);
        var fontExtents = FontFormatHelper.CalculateFontExtents(fontFormat, LayoutScale.Factor);

        // Case 1: Empty line receives a 0-glyph non-empty extent (IFontFormat),
        // followed by a glyph-bearing extent.
        var lineManager = new LineManager();
        lineManager.AddNewLine();
        var zeroGlyphFontExtent = FormatPieceExtent.Build(
            fontExtents,
            Array.Empty<GlyphInfo>(),
            Array.Empty<GlyphPosition>(),
            fontFormat,
            LayoutScale.Factor,
            "ab".AsSpan());
        lineManager.Append(zeroGlyphFontExtent);

        Assert.Equal(2, lineManager.Lines[0].CharLength);
        Assert.Equal(0, lineManager.Lines[0].GlyphLength);
        Assert.True(lineManager.Height > 0);
        Assert.Equal((0, 1, 0), lineManager.FindLineWithIndex(1));

        var glyphExtent = MeasurableFormatHelper.Calculate("CD".AsSpan(), measurable, LayoutScale.Factor);
        lineManager.Append(glyphExtent);
        Assert.Equal(4, lineManager.Lines[0].CharLength);
        Assert.Equal(2, lineManager.Lines[0].GlyphLength);
        Assert.Equal((0, 3, 0), lineManager.FindLineWithIndex(3));

        // Case 2: Leading zero-glyph extent followed by normal glyph extent preserves cluster offsets.
        var leadingZeroLine = new Line();
        leadingZeroLine.Append(FormatPieceExtent.Build(
            measurableExtents,
            Array.Empty<GlyphInfo>(),
            Array.Empty<GlyphPosition>(),
            measurable,
            LayoutScale.Factor,
            "xy".AsSpan()));
        leadingZeroLine.Append(MeasurableFormatHelper.Calculate("Z".AsSpan(), measurable, LayoutScale.Factor));

        var visualLine = new VisualLine(
            new[] { leadingZeroLine }.AsSpan(),
            startIndex: 0,
            scaledTopY: 0,
            scale: LayoutScale.Factor);
        Assert.Equal(3, visualLine.CharLength);
        Assert.Equal(1, visualLine.Glyphs.Count);
        Assert.Equal(2u, visualLine.Glyphs[0].Cluster);

        // Case 3: End-to-end TextBox layout with 0-width ignorable chars + width 0f (negative room after wide glyph).
        var zeroWidthText = "W\u200B";
        var zeroRoomBox = new TextBox(
            0f,
            0f,
            width: 0f,
            height: 100f,
            zeroWidthText,
            new FormatTree(new FormatPiece(fontFormat, zeroWidthText.Length)));
        var endRect = zeroRoomBox.GetCharRect(zeroWidthText.Length);
        Assert.True(endRect.X >= 0f);
        var selRects = CollectSelectionRects(zeroRoomBox, 0, zeroWidthText.Length);
        Assert.NotEmpty(selRects);
        Assert.All(selRects, r => Assert.True(r.X >= 0f && r.Width >= 0f));

        // Case 4: Leading 0-glyph extent in front of visible glyph via Document & VisualGlyphQuery.GetCharRect.
        var leadIgnorable = "\u200B\u200BA";
        var leadBox = new TextBox(
            0f,
            0f,
            width: 200f,
            height: 100f,
            leadIgnorable,
            new FormatTree(new FormatPiece(fontFormat, leadIgnorable.Length)));
        var rect0 = leadBox.GetCharRect(0);
        var rect1 = leadBox.GetCharRect(1);
        var rect2 = leadBox.GetCharRect(2);
        Assert.True(rect0.X >= 0f);
        Assert.True(rect1.X >= 0f);
        Assert.True(rect2.Width > 0f);
    }

    [Fact]
    public void LayoutApis_ValidateNumericAndLocaleArguments_AllowZeroAndPreventWidthOverflow()
    {
        var format = new TestMeasurableFormat(charWidth: 10f);
        var tree = new FormatTree(new FormatPiece(format, 2));
        var invalidFloats = new[] { float.NaN, float.PositiveInfinity, float.NegativeInfinity, -0.01f, -100f };

        foreach (var invalid in invalidFloats)
        {
            Assert.Throws<ArgumentOutOfRangeException>("width", () => new TextManager(invalid));
            Assert.Throws<ArgumentOutOfRangeException>("width", () => new TextManager("AB", tree, invalid));
            Assert.Throws<ArgumentOutOfRangeException>("width", () => new TextBox(0f, 0f, invalid, 100f));
            Assert.Throws<ArgumentOutOfRangeException>("width", () => new TextBox(0f, 0f, invalid, 100f, "AB", tree));
            Assert.Throws<ArgumentOutOfRangeException>("height", () => new TextBox(0f, 0f, 100f, invalid));
            Assert.Throws<ArgumentOutOfRangeException>("height", () => new TextBox(0f, 0f, 100f, invalid, "AB", tree));
            Assert.Throws<ArgumentOutOfRangeException>("width", () => Document.Build(invalid, new SourceBuffer("AB", tree)));
        }

        foreach (var nonFinite in new[] { float.NaN, float.PositiveInfinity, float.NegativeInfinity })
        {
            Assert.Throws<ArgumentOutOfRangeException>("x", () => new TextBox(nonFinite, 0f, 100f, 100f));
            Assert.Throws<ArgumentOutOfRangeException>("y", () => new TextBox(0f, nonFinite, 100f, 100f));
        }

        Assert.Throws<ArgumentNullException>("doc", () => Document.Build(100f, null!));

        var manager = new TextManager("AB", tree, width: 100f);
        foreach (var invalid in invalidFloats)
        {
            Assert.Throws<ArgumentOutOfRangeException>("newWidth", () => manager.Resize(invalid));
        }

        Assert.Equal(100f, manager.Width);
        Assert.Throws<ArgumentNullException>("newLocale", () => manager.ChangeLocale(null!));

        var box = new TextBox(0f, 0f, 100f, 50f, "AB", tree);
        Assert.Throws<ArgumentOutOfRangeException>("newHeight", () => box.ChangeSize(80f, -1f));
        Assert.Equal(100f, box.Width);
        Assert.Equal(50f, box.Height);

        Assert.Throws<ArgumentOutOfRangeException>("x", () => box.ChangePosition(float.NaN, 10f));
        Assert.Throws<ArgumentOutOfRangeException>("y", () => box.ChangePosition(10f, float.PositiveInfinity));
        Assert.Throws<ArgumentOutOfRangeException>("offset", () => box.Scroll(float.NaN));
        Assert.Throws<ArgumentOutOfRangeException>("offset", () => box.Scroll(float.NegativeInfinity));

        // Allow 0f width/height and negative finite X/Y.
        box.ChangePosition(-15f, -25f);
        Assert.Equal(-15f, box.X);
        Assert.Equal(-25f, box.Y);
        box.ChangeSize(0f, 0f);
        Assert.Equal(0f, box.Width);
        Assert.Equal(0f, box.Height);
        Assert.Equal(40f, box.Buffer.Height); // "A" and "B" wrap onto separate lines at width 0f.

        // Large finite width (float.MaxValue) must saturate scaled width without int overflow.
        var wideText = "hello world";
        var wideManager = new TextManager(
            wideText,
            new FormatTree(new FormatPiece(format, wideText.Length)),
            width: float.MaxValue);
        Assert.Equal(20f, wideManager.Height);
        Assert.Equal(100f, wideManager.GetCharRect(10).X);
    }
}
