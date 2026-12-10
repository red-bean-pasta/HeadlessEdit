using System.Globalization;
using HarfBuzzSharp;
using HeadlessEdit.Compositing.Contracts;
using HeadlessEdit.Formatting;
using HeadlessEdit.Formatting.Measuring;
using HeadlessEdit.Positioning;
using HeadlessEdit.Positioning.LineManaging;
using HeadlessEdit.Positioning.PositionCalculating;
using HeadlessEdit.Serialization;
using HeadlessEdit.Tests.Fixtures;
using Xunit;

namespace HeadlessEdit.Tests;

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

    [Theory]
    [InlineData("ja-JP")]
    [InlineData("")]
    public void OmittedLocale_UsesCurrentCulture(string cultureName)
    {
        var originalCulture = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = cultureName.Length == 0
                ? CultureInfo.InvariantCulture
                : CultureInfo.GetCultureInfo(cultureName);

            Assert.Equal(cultureName, new TextManager().Locale);
            Assert.Equal(cultureName, new TextBox(0f, 0f, 100f, 100f).Locale);
        }
        finally
        {
            CultureInfo.CurrentCulture = originalCulture;
        }
    }

    [Fact]
    public void ChangeLocale_ToRootReportsChangeAndInvalidatesTextBoxLayout()
    {
        const string text = "sample text";
        var format = new CountingMeasurableFormat();
        var formats = new FormatTree(new FormatPiece(format, text.Length));
        var box = new TextBox(0f, 0f, 100f, 100f, text, formats, locale: "ja-JP");
        var changes = new List<TextManagerChange>();
        box.Buffer.Changed += changes.Add;

        box.GetVisibleCharRect(0);
        var glyphRequests = format.GlyphRequests;

        box.Buffer.ChangeLocale("");

        Assert.Equal(new TextManagerChange(Locale: ""), Assert.Single(changes));
        Assert.Equal("", box.Buffer.Locale);
        Assert.Equal("", box.Locale);
        var rootRect = box.GetVisibleCharRect(0);
        Assert.True(format.GlyphRequests > glyphRequests);

        var rootBox = new TextBox(0f, 0f, 100f, 100f, text, formats, locale: "");
        Assert.Equal("", rootBox.Locale);
        Assert.Equal(rootBox.GetVisibleCharRect(0), rootRect);
    }

    [Fact]
    public void BufferCompact_PreservesVisibleGlyphsAndAllowsFurtherEdits()
    {
        var box = CreateTextBox("abc\ndef");
        var format = new TestMeasurableFormat(charWidth: 15f);
        var originalGlyphs = SnapshotGlyphs(box);
        box.Buffer.UpdateCaret(1, 0, toLeft: false);
        box.Buffer.Paste("X\nY", format);
        var editedGlyphs = SnapshotGlyphs(box);
        Assert.Equal("aX\nYbc\ndef", TextSerializer.Serialize(box.Content));

        box.Buffer.Compact();
        Assert.Equal(editedGlyphs, SnapshotGlyphs(box));
        box.Buffer.Undo();
        Assert.Equal("abc\ndef", TextSerializer.Serialize(box.Content));
        Assert.Equal(originalGlyphs, SnapshotGlyphs(box));
        box.Buffer.Redo();
        Assert.Equal("aX\nYbc\ndef", TextSerializer.Serialize(box.Content));
        Assert.Equal(editedGlyphs, SnapshotGlyphs(box));

        box.Buffer.Insert('!', format);
        Assert.Equal("aX\nY!bc\ndef", TextSerializer.Serialize(box.Content));
        Assert.Equal(editedGlyphs.Count + 1, SnapshotGlyphs(box).Count);

        static List<VisualGlyph> SnapshotGlyphs(TextBox textBox)
        {
            var glyphs = new List<VisualGlyph>();
            foreach (var glyph in textBox.EnumerateInScope())
                glyphs.Add(glyph);
            return glyphs;
        }
    }

    [Fact]
    public void ChangePosition_ShiftsVisualGlyphCoordinates()
    {
        var box = CreateTextBox("Hello World", width: 300f, height: 100f, x: 0f, y: 0f);

        Assert.True(TryGetFirstGlyph(box, out var initialGlyph));
        Assert.Equal(0f, initialGlyph.X);

        box.ChangePosition(50f, 100f);

        Assert.True(TryGetFirstGlyph(box, out var shiftedGlyph));
        Assert.Equal(50f, shiftedGlyph.X);
    }

    [Fact]
    public void ChangeSize_WrapsText_AndChangesHeight()
    {
        // The text fits at 350px and wraps at 120px.
        var text = "Hello World Testing Wrapping";
        var box = CreateTextBox(text, width: 350f, height: 200f);
        var singleLineHeight = box.MeasureVisibleContentHeight();

        box.ChangeSize(120f, 200f);
        var wrappedHeight = box.MeasureVisibleContentHeight();

        Assert.True(wrappedHeight > singleLineHeight,
            $"Expected wrapped height ({wrappedHeight}) to exceed single-line height ({singleLineHeight}).");
    }

    [Fact]
    public void Scroll_ShiftsVisibleGlyphs()
    {
        var text = "Line 1\nLine 2\nLine 3\nLine 4\nLine 5\nLine 6";
        var box = CreateTextBox(text, width: 200f, height: 40f, x: 0f, y: 0f);

        Assert.True(TryGetFirstGlyph(box, out var initialGlyph));
        var initialY = initialGlyph.Y;

        // Scroll half a line down: Line 1's first glyph shifts upward by 10px.
        box.Scroll(10f);

        Assert.True(TryGetFirstGlyph(box, out var halfScrolledGlyph));
        var halfScrolledY = halfScrolledGlyph.Y;

        Assert.Equal(initialY - 10f, halfScrolledY);

        // Scroll another 10px (20px total = 1 line height): Line 2 moves to the top of the viewport.
        box.Scroll(10f);

        Assert.True(TryGetFirstGlyph(box, out var scrolledGlyph));
        var lineScrolledY = scrolledGlyph.Y;

        Assert.Equal(initialY, lineScrolledY);
        Assert.False(box.TryGetCharRect(0, out _));
        Assert.False(box.TryGetCharRect(21, out _));
        Assert.Equal(0f, box.GetVisibleCharRect(7).Y);
        Assert.Equal(7, box.GetIndexAt(2f, 5f));

        Assert.Empty(CollectSelectionRects(box, 0, 1));
        Assert.Empty(CollectSelectionRects(box, 21, 0));

        box.Scroll(5f);
        var visibleSelection = CollectSelectionRects(box, 0, text.Length);
        Assert.Equal(new[] { 0f, 15f, 35f }, visibleSelection.Select(rect => rect.Y));
        Assert.Equal(new[] { 15f, 20f, 5f }, visibleSelection.Select(rect => rect.Height));

        box.ChangeSize(box.Width, 0f);
        Assert.False(box.TryGetCharRect(7, out _));
        Assert.Empty(CollectSelectionRects(box, 0, text.Length));
    }

    [Fact]
    public void Scroll_ContentShorterThanViewport_ClampsToZeroWithoutThrowing()
    {
        var box = CreateTextBox("Single line", width: 200f, height: 100f, x: 0f, y: 0f);
        Assert.True(box.MeasureVisibleContentHeight() < box.Height);

        box.Scroll(10f);
        Assert.Equal(box.Y, box.GetVisibleCharRect(0).Y);

        box.Scroll(-10f);
        Assert.Equal(box.Y, box.GetVisibleCharRect(0).Y);
    }

    [Fact]
    public void ChangeSize_WhenViewportGrowsToFitContent_ReturnsToDocumentStart()
    {
        var text = "Line 1\nLine 2\nLine 3\nLine 4\nLine 5\nLine 6";
        var box = CreateTextBox(text, width: 200f, height: 40f, x: 0f, y: 0f);

        box.Scroll(60f);
        Assert.Equal(21, box.GetIndexAt(box.X, box.Y));
        Assert.False(box.TryGetCharRect(0, out _));

        box.ChangeSize(200f, 200f);
        Assert.Equal(box.Y, box.GetVisibleCharRect(0).Y);

        box.ChangeSize(200f, 40f);
        Assert.Equal(box.Y, box.GetVisibleCharRect(0).Y);
    }

    [Fact]
    public void ScrolledViewport_ReadsAgreeAcrossParagraphsAtNonzeroOrigin()
    {
        var box = CreateTextBox("aa\nbb\ncc", height: 25f, x: 8f, y: 12f);
        box.Scroll(30f);

        Assert.Equal(6, box.GetIndexAt(box.X, box.Y + 10f));
        var bounds = box.GetVisibleCharRect(6);
        Assert.Equal(box.Y + 10f, bounds.Y);
        var selection = Assert.Single(CollectSelectionRects(box, 6, 1));
        Assert.Equal(bounds.Y, selection.Y);
        Assert.Equal(15f, selection.Height);

        var found = false;
        foreach (var glyph in box.EnumerateInScope())
        {
            if (glyph.Id == 'c')
            {
                Assert.Equal(bounds.Y + 15f, glyph.Y);
                found = true;
            }
        }

        Assert.True(found);
    }

    [Theory]
    [InlineData("a", 0)]
    [InlineData("a\n", 2)]
    public void Scroll_PastDocumentEnd_FillsFromTheLastVisualLine(string text, int expectedTop)
    {
        var box = CreateTextBox(text, height: 20f);

        box.Scroll(100f);

        Assert.Equal(expectedTop, box.GetIndexAt(box.X, box.Y));
    }

    [Fact]
    public void Scroll_AcrossMoreThan256Paragraphs_RetainsRecentLayouts()
    {
        const int paragraphCount = 300;
        var text = string.Join("\n", Enumerable.Repeat("a", paragraphCount));
        var format = new CountingMeasurableFormat();
        var box = new TextBox(0, 0, 100, 20, text, new FormatTree(new FormatPiece(format, text.Length)));
        Assert.Equal(0, box.GetIndexAt(0, 0));

        for (var i = 1; i < paragraphCount; i++)
        {
            box.Scroll(20);
            Assert.Equal(i * 2, box.GetIndexAt(0, 0));
        }

        var glyphRequests = format.GlyphRequests;
        box.Scroll(-20);
        Assert.Equal((paragraphCount - 2) * 2, box.GetIndexAt(0, 0));

        const int oldestRetainedIndex = (paragraphCount - 256) * 2;
        box.ScrollToCharacter(oldestRetainedIndex);
        Assert.Equal(oldestRetainedIndex, box.GetIndexAt(0, 0));
        Assert.Equal(glyphRequests, format.GlyphRequests);

        box.ScrollToCharacter(oldestRetainedIndex - 2);
        Assert.Equal(oldestRetainedIndex - 2, box.GetIndexAt(0, 0));
        Assert.True(format.GlyphRequests > glyphRequests);
    }

    [Fact]
    public void ChangeSize_WhenFinalParagraphBecomesShorter_FillsViewportFromEarlierText()
    {
        var box = CreateTextBox("ab\ncd\nef", width: 10f, height: 40f);
        box.ScrollToCharacter(6);
        Assert.Equal(6, box.GetIndexAt(box.X, box.Y));

        box.ChangeSize(100f, box.Height);

        Assert.Equal(3, box.GetIndexAt(box.X, box.Y));
        Assert.Equal(box.Y + 20f, box.GetVisibleCharRect(6).Y);
    }

    [Fact]
    public void ChangeSize_BurstDefersLayoutUntilReadAndClampsToEnd()
    {
        const string text = "ab\ncd\nef";
        var format = new CountingMeasurableFormat();
        var box = new TextBox(0, 0, 10, 40, text, new FormatTree(new FormatPiece(format, text.Length)));
        box.ScrollToCharacter(6);
        Assert.Equal(6, box.GetIndexAt(0, 0));
        var glyphRequests = format.GlyphRequests;

        box.ChangeSize(20, 20);
        box.ChangeSize(100, 40);

        Assert.Equal(glyphRequests, format.GlyphRequests);
        Assert.Equal(3, box.GetIndexAt(0, 0));
        Assert.Equal(20f, box.GetVisibleCharRect(6).Y);
        Assert.True(format.GlyphRequests > glyphRequests);
    }

    [Fact]
    public void ChangeSize_SameDimensionsDoesNotScheduleViewportLayout()
    {
        const string text = "abc\ndef";
        var format = new CountingMeasurableFormat();
        var box = new TextBox(0, 0, 100, 40, text, new FormatTree(new FormatPiece(format, text.Length)));

        box.ChangeSize(box.Width, box.Height);

        Assert.Equal(0, format.GlyphRequests);
        Assert.Equal(0, box.GetIndexAt(0, 0));
        Assert.Equal(3, format.GlyphRequests); // The hit test only needs the first paragraph.
    }

    [Fact]
    public void ChangeSize_WhenEarlierParagraphsRewrap_PreservesAnchoredLine()
    {
        const string text = "ABCD\nEFGH\nIJKL\nMNOP";
        var box = CreateTextBox(text, width: 100f, height: 20f, x: 8f, y: 12f);
        box.Scroll(25.5f);

        box.ChangeSize(20f, box.Height);

        Assert.Equal(5, box.GetIndexAt(box.X, box.Y));
        Assert.Equal(box.Y - 5.5f, box.GetVisibleCharRect(5).Y);
        var count = 0;
        foreach (var rect in box.GetSelectionRects(5, 1))
        {
            Assert.Equal(box.Y, rect.Y);
            Assert.Equal(14.5f, rect.Height);
            count++;
        }
        Assert.Equal(1, count);
    }

    [Fact]
    public void ChangeSize_WhenAnchorMovesInsideLine_RoundTripRecoversOriginalLine()
    {
        var box = CreateTextBox("ABCDEFGHIJKL", width: 30f, height: 20f);
        box.Scroll(29f);
        Assert.Equal(3, box.GetIndexAt(box.X, box.Y));

        box.ChangeSize(20f, box.Height);
        Assert.Equal(2, box.GetIndexAt(box.X, box.Y));
        Assert.Equal(box.Y - 9f, box.GetVisibleCharRect(3).Y);

        box.Scroll(0f);
        box.Buffer.ChangeLocale("ja_JP");
        box.ChangeSize(30f, box.Height);
        Assert.Equal(3, box.GetIndexAt(box.X, box.Y));
        Assert.Equal(box.Y - 9f, box.GetVisibleCharRect(3).Y);
    }

    [Fact]
    public void ChangeSize_WhenRewrappedAnchorLineIsShort_CarriesRemainingOffset()
    {
        const string text = "ABCDEFGHIJKL";
        var shortFormat = new TestMeasurableFormat(ascender: 3f, descender: -1f, lineGap: 0f);
        var tallFormat = new TestMeasurableFormat();
        var formats = new FormatTree(new FormatPiece(shortFormat, text.Length));
        var box = new TextBox(0f, 0f, 30f, 8f, text, formats);
        box.Buffer.Format(4, 1, tallFormat);
        box.Scroll(13f);
        Assert.Equal(3, box.GetIndexAt(box.X, box.Y));

        box.ChangeSize(20f, box.Height);
        Assert.Equal(4, box.GetIndexAt(box.X, box.Y));
        Assert.Equal(box.Y - 5f, box.GetVisibleCharRect(4).Y);

        box.ChangeSize(30f, box.Height);
        Assert.Equal(box.Y - 5f, box.GetVisibleCharRect(4).Y);
    }

    [Fact]
    public void Insert_AtDocumentStart_FollowsOriginalAnchorLine()
    {
        var box = CreateTextBox("aa\nbb\ncc", height: 20f);
        box.Buffer.UpdateCaret(0, 0, toLeft: false);

        box.Buffer.Insert("xx\n", new TestMeasurableFormat());

        Assert.Equal(3, box.GetIndexAt(box.X, box.Y));
        Assert.Equal(box.Y, box.GetVisibleCharRect(3).Y);
    }

    [Fact]
    public void Format_HeightChangesAboveAndAtAnchor_PreserveAndConsumeOffset()
    {
        var box = CreateTextBox("aa\nbb\ncc\ndd", height: 20f);
        box.Scroll(29f);

        box.Buffer.Format(0, 3, new TestMeasurableFormat(ascender: 18f));
        Assert.Equal(box.Y - 9f, box.GetVisibleCharRect(3).Y);

        box.Buffer.Format(3, 3, new TestMeasurableFormat(ascender: 3f, descender: -1f, lineGap: 0f));
        Assert.Equal(box.Y - 5f, box.GetVisibleCharRect(6).Y);
        Assert.Equal(6, box.GetIndexAt(box.X, box.Y));
        Assert.False(box.TryGetCharRect(3, out _));
    }

    [Fact]
    public void Delete_AnchorInsideWrap_TracksTheStartOfTheDeletedRange()
    {
        var box = CreateTextBox("abcdefghijklmn\nopqrst\nuvwxyz", width: 70f, height: 20f);
        box.Scroll(29f);
        Assert.Equal(7, box.GetIndexAt(box.X, box.Y));

        box.Buffer.UpdateCaret(5, 4, toLeft: false);
        box.Buffer.Delete();

        Assert.Equal(0, box.GetIndexAt(box.X, box.Y));
        Assert.Equal(box.Y - 9f, box.GetVisibleCharRect(5).Y);

        // Rewrap so the tracked character starts a line of its own.
        box.ChangeSize(50f, box.Height);
        Assert.Equal(5, box.GetIndexAt(box.X, box.Y));
        Assert.Equal(box.Y - 9f, box.GetVisibleCharRect(5).Y);
    }

    [Fact]
    public void Replace_AnchorDeletedAndSurvivingTextStartsMidLine_FollowsSurvivingText()
    {
        var box = CreateTextBox("abcdefghijklmn\nopqrst\nuvwxyz", width: 70f, height: 20f);
        box.Scroll(29f);
        Assert.Equal(7, box.GetIndexAt(box.X, box.Y));

        box.Buffer.UpdateCaret(5, 4, toLeft: false);
        box.Buffer.Insert("X", new TestMeasurableFormat());
        Assert.Equal(0, box.GetIndexAt(box.X, box.Y));
        Assert.Equal(box.Y - 9f, box.GetVisibleCharRect(6).Y);

        box.Buffer.Undo();
        Assert.Equal(7, box.GetIndexAt(box.X, box.Y));
        Assert.Equal(box.Y - 9f, box.GetVisibleCharRect(9).Y);

        box.Buffer.Redo();
        Assert.Equal(0, box.GetIndexAt(box.X, box.Y));
        Assert.Equal(box.Y - 9f, box.GetVisibleCharRect(6).Y);

        box.ChangeSize(60f, box.Height);
        Assert.Equal(6, box.GetIndexAt(box.X, box.Y));
        Assert.Equal(box.Y - 9f, box.GetVisibleCharRect(6).Y);
    }

    [Fact]
    public void Delete_FromAboveThroughAnchor_CarriesOffsetPastShortReplacementLine()
    {
        var box = CreateTextBox("aa\nbb\ncc\ndd\nee", height: 20f);
        box.Buffer.Format(6, 3, new TestMeasurableFormat(ascender: 3f, descender: -1f, lineGap: 0f));
        box.Scroll(29f);
        box.Buffer.UpdateCaret(0, 6, toLeft: false);
        box.Buffer.Delete();

        Assert.Equal(3, box.GetIndexAt(box.X, box.Y));
        Assert.Equal(box.Y - 5f, box.GetVisibleCharRect(3).Y);
    }

    [Theory]
    [InlineData(nameof(TextBox.EnumerateInScope))]
    [InlineData(nameof(TextBox.GetIndexAt))]
    [InlineData(nameof(TextBox.TryGetCharRect))]
    [InlineData(nameof(TextBox.GetSelectionRects))]
    public void EditBurst_DefersLayoutAndClampsOnFirstViewportRead(string read)
    {
        const string text = "aa\nbb\ncc\ndd\nee";
        var format = new CountingMeasurableFormat();
        var box = new TextBox(0, 0, 100, 40, text, new FormatTree(new FormatPiece(format, text.Length)));
        box.ScrollToCharacter(9);
        var glyphRequests = format.GlyphRequests;

        box.Buffer.UpdateCaret(7, 0, toLeft: false);
        box.Buffer.Paste("x", format);
        box.Buffer.Undo();
        box.Buffer.Redo();
        box.Buffer.Undo();
        box.Buffer.UpdateCaret(8, text.Length - 8, toLeft: false);
        box.Buffer.Delete();

        Assert.Equal(8, box.Content.Length);
        Assert.Equal(glyphRequests, format.GlyphRequests);

        // After deleting the last two lines, the viewport starts at "bb" so it still ends at EOF.
        switch (read)
        {
            case nameof(TextBox.EnumerateInScope):
                Assert.True(TryGetFirstGlyph(box, out var glyph));
                Assert.Equal((uint)'b', glyph.Id);
                break;
            case nameof(TextBox.GetIndexAt):
                Assert.Equal(3, box.GetIndexAt(0, 0));
                break;
            case nameof(TextBox.TryGetCharRect):
                Assert.True(box.TryGetCharRect(3, out var bounds));
                Assert.Equal(0f, bounds.Y);
                break;
            case nameof(TextBox.GetSelectionRects):
                Assert.Equal(0f, Assert.Single(CollectSelectionRects(box, 3, 1)).Y);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(read), read, null);
        }

        Assert.True(format.GlyphRequests > glyphRequests);
    }

    [Fact]
    public void Scroll_AfterDeletingLastLines_ClampsBeforeApplyingOffset()
    {
        const string text = "aa\nbb\ncc\ndd\nee";
        var box = CreateTextBox(text, height: 40f);
        box.ScrollToCharacter(9);
        box.Buffer.UpdateCaret(8, text.Length - 8, toLeft: false);
        box.Buffer.Delete();

        box.Scroll(-20f);

        Assert.Equal(0, box.GetIndexAt(box.X, box.Y));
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

        var rect0 = box.GetVisibleCharRect(0);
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

        Assert.Equal(60f, box.MeasureVisibleContentHeight());

        var glyphCount = 0;
        foreach (var _ in box.EnumerateInScope())
            glyphCount++;

        Assert.Equal(10, glyphCount);

        var blankLineRect = box.GetVisibleCharRect(7);
        Assert.Equal(0f, blankLineRect.X);
        Assert.Equal(20f, blankLineRect.Y);
        Assert.Equal(0f, blankLineRect.Width);
        Assert.Equal(20f, blankLineRect.Height);

        for (var i = 8; i <= 12; i++)
        {
            var bodyRect = box.GetVisibleCharRect(i);
            Assert.Equal(40f, bodyRect.Y);
            Assert.Equal(20f, bodyRect.Height);
            Assert.Equal((i - 8) * 10f, bodyRect.X);
        }
    }

    [Fact]
    public void CrlfParagraphs_HandleBreakIndices_AndHitTestBeforeBreak()
    {
        var box = CreateTextBox("Line 1\r\n\r\nLine 2", width: 200f, height: 100f, x: 0f, y: 0f);

        Assert.Equal(60f, box.MeasureVisibleContentHeight());

        var crRect = box.GetVisibleCharRect(6);
        Assert.Equal(60f, crRect.X);
        Assert.Equal(0f, crRect.Y);
        Assert.Equal(0f, crRect.Width);

        var lfRect = box.GetVisibleCharRect(7);
        Assert.Equal(60f, lfRect.X);
        Assert.Equal(0f, lfRect.Y);
        Assert.Equal(0f, lfRect.Width);

        foreach (var blankIndex in new[] { 8, 9 })
        {
            var blankRect = box.GetVisibleCharRect(blankIndex);
            Assert.Equal(0f, blankRect.X);
            Assert.Equal(20f, blankRect.Y);
            Assert.Equal(0f, blankRect.Width);
            Assert.Equal(20f, blankRect.Height);
        }

        for (var i = 10; i <= 16; i++)
        {
            var line2Rect = box.GetVisibleCharRect(i);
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

        Assert.Equal(40f, singleBox.MeasureVisibleContentHeight());
        var singleEndRect = singleBox.GetVisibleCharRect(singleNewLine.Length);
        Assert.Equal(0f, singleEndRect.X);
        Assert.Equal(20f, singleEndRect.Y);
        Assert.True(singleEndRect.Height > 0f);
        Assert.Equal(singleNewLine.Length, singleBox.GetIndexAt(50f, 25f));

        const string multiNewLine = "Line 1\nLine 2\n";
        var multiBox = CreateTextBox(multiNewLine, width: 200f, height: 100f, x: 0f, y: 0f);

        Assert.Equal(60f, multiBox.MeasureVisibleContentHeight());
        var glyphCount = 0;
        foreach (var _ in multiBox.EnumerateInScope())
            glyphCount++;

        Assert.Equal(12, glyphCount);
        var multiEndRect = multiBox.GetVisibleCharRect(multiNewLine.Length);
        Assert.Equal(0f, multiEndRect.X);
        Assert.Equal(40f, multiEndRect.Y);
        Assert.True(multiEndRect.Height > 0f);
        Assert.Equal(multiNewLine.Length, multiBox.GetIndexAt(50f, 45f));
    }

    [Fact]
    public void EmptyAndWhitespaceOnlyDocuments_SupportLayoutAndQueries()
    {
        var emptyBox = CreateTextBox(string.Empty, width: 200f, height: 100f, x: 0f, y: 0f);
        Assert.Equal(0f, emptyBox.MeasureVisibleContentHeight());
        Assert.False(TryGetFirstGlyph(emptyBox, out _));

        var emptyRect = emptyBox.GetVisibleCharRect(0);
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
        Assert.Equal(0f, defaultEmptyBox.MeasureVisibleContentHeight());
        Assert.Equal(0f, defaultEmptyBox.GetVisibleCharRect(0).Height);

        var spaceBox = CreateTextBox("   ", width: 200f, height: 100f, x: 0f, y: 0f);
        var spaceGlyphCount = 0;
        foreach (var _ in spaceBox.EnumerateInScope())
            spaceGlyphCount++;
        Assert.Equal(3, spaceGlyphCount);
        Assert.True(spaceBox.GetVisibleCharRect(0).Width > 0f);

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
        foreach (var glyph in box.EnumerateInScope())
            ys.Add(glyph.Y);

        Assert.Equal(2, ys.Count);
        Assert.Equal(40f, ys[1] - ys[0]);

    }

    [Fact]
    public void GetIndexAt_AndCaretPointerAPIs_ClampFiniteOutOfBoundsY()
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
    }

    [Theory]
    [InlineData(float.NaN)]
    [InlineData(float.NegativeInfinity)]
    [InlineData(float.PositiveInfinity)]
    public void GetIndexAt_RejectsNonFiniteCoordinates(float coordinate)
    {
        var box = CreateTextBox("First\nSecond");
        Assert.Throws<ArgumentOutOfRangeException>("x", () => box.GetIndexAt(coordinate, box.Y));
        Assert.Throws<ArgumentOutOfRangeException>("y", () => box.GetIndexAt(box.X, coordinate));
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

        static void AssertStartOutOfRange(TextBox target, int start, int length)
        {
            var boxEx = Assert.Throws<ArgumentOutOfRangeException>(() =>
            {
                _ = target.GetSelectionRects(start, length);
            });
            Assert.Equal("start", boxEx.ParamName);
        }

        static void AssertLengthOutOfRange(TextBox target, int start, int length)
        {
            var boxEx = Assert.Throws<ArgumentOutOfRangeException>(() =>
            {
                _ = target.GetSelectionRects(start, length);
            });
            Assert.Equal("length", boxEx.ParamName);
        }

    }

    private static List<TextRect> CollectSelectionRects(TextBox box, int start, int length)
    {
        var rects = new List<TextRect>();
        foreach (var rect in box.GetSelectionRects(start, length))
            rects.Add(rect);
        return rects;
    }

    private static bool TryGetFirstGlyph(TextBox box, out VisualGlyph firstGlyph)
    {
        foreach (var glyph in box.EnumerateInScope())
        {
            firstGlyph = glyph;
            return true;
        }

        firstGlyph = default;
        return false;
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
        using var workingFont = new Font(fontFormat.Face);
        var fontExtents = FontFormatHelper.CalculateFontExtents(new FontedFormat(fontFormat, workingFont), LayoutScale.Factor);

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
        var leadingZeroManager = new LineManager();
        leadingZeroManager.AddNewLine();
        leadingZeroManager.Append(FormatPieceExtent.Build(
            measurableExtents,
            Array.Empty<GlyphInfo>(),
            Array.Empty<GlyphPosition>(),
            measurable,
            LayoutScale.Factor,
            "xy".AsSpan()));
        leadingZeroManager.Append(MeasurableFormatHelper.Calculate("Z".AsSpan(), measurable, LayoutScale.Factor));

        var visualLine = new VisualLine(
            leadingZeroManager.GetLine(0),
            startIndex: 0,
            scaledTopY: 0,
            scale: LayoutScale.Factor);
        Assert.Equal(3, visualLine.CharLength);
        Assert.Equal(1, visualLine.Glyphs.Length);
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
        var endRect = zeroRoomBox.GetVisibleCharRect(zeroWidthText.Length);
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
        var rect0 = leadBox.GetVisibleCharRect(0);
        var rect1 = leadBox.GetVisibleCharRect(1);
        var rect2 = leadBox.GetVisibleCharRect(2);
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
            Assert.Throws<ArgumentOutOfRangeException>("width", () => new TextBox(0f, 0f, invalid, 100f));
            Assert.Throws<ArgumentOutOfRangeException>("width", () => new TextBox(0f, 0f, invalid, 100f, "AB", tree));
            Assert.Throws<ArgumentOutOfRangeException>("height", () => new TextBox(0f, 0f, 100f, invalid));
            Assert.Throws<ArgumentOutOfRangeException>("height", () => new TextBox(0f, 0f, 100f, invalid, "AB", tree));
            Assert.Throws<ArgumentOutOfRangeException>("width", () => new Document(invalid, new SourceBuffer("AB", tree)));
        }

        foreach (var nonFinite in new[] { float.NaN, float.PositiveInfinity, float.NegativeInfinity })
        {
            Assert.Throws<ArgumentOutOfRangeException>("x", () => new TextBox(nonFinite, 0f, 100f, 100f));
            Assert.Throws<ArgumentOutOfRangeException>("y", () => new TextBox(0f, nonFinite, 100f, 100f));
        }

        Assert.Throws<ArgumentNullException>("doc", () => new Document(100f, null!));

        var box = new TextBox(0f, 0f, 100f, 50f, "AB", tree);
        foreach (var invalid in invalidFloats)
        {
            Assert.Throws<ArgumentOutOfRangeException>("newWidth", () => box.ChangeSize(invalid, 50f));
        }

        Assert.Throws<ArgumentNullException>("newLocale", () => box.Buffer.ChangeLocale(null!));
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
        Assert.False(box.TryGetCharRect(0, out _));
        box.ChangeSize(0f, 50f);
        Assert.Equal(20f, box.GetVisibleCharRect(1).Y - box.GetVisibleCharRect(0).Y);

        // Large finite width (float.MaxValue) must saturate scaled width without int overflow.
        var wideText = "hello world";
        var wideBox = new TextBox(
            0f,
            0f,
            width: float.MaxValue,
            height: 100f,
            wideText,
            new FormatTree(new FormatPiece(format, wideText.Length)));
        Assert.Equal(20f, wideBox.MeasureVisibleContentHeight());
        Assert.Equal(100f, wideBox.GetVisibleCharRect(10).X);
    }

    [Fact]
    public void LineManager_IncrementalHeight_TracksAppendAndInvalidateAndValidatesBounds()
    {
        var small = new TestMeasurableFormat(charWidth: 10f, ascender: 8f, descender: 2f, lineGap: 0f);
        var tall = new TestMeasurableFormat(charWidth: 10f, ascender: 14f, descender: 6f, lineGap: 0f);
        var huge = new TestMeasurableFormat(charWidth: 10f, ascender: 20f, descender: 10f, lineGap: 0f);

        var manager = new LineManager();
        manager.AddNewLine();
        manager.Append(MeasurableFormatHelper.Calculate("ab".AsSpan(), small, LayoutScale.Factor));
        Assert.Equal(SumHeights(manager), manager.Height);

        // Appending a taller extent on the same line increases Height by the delta only.
        manager.Append(MeasurableFormatHelper.Calculate("cd".AsSpan(), tall, LayoutScale.Factor));
        Assert.Equal(SumHeights(manager), manager.Height);

        manager.Append(1, MeasurableFormatHelper.CalculateFontExtents(huge, LayoutScale.Factor));
        Assert.Equal(SumHeights(manager), manager.Height);

        // Add lines 1, 2, 3 with distinct heights.
        manager.AddNewLine();
        manager.Append(MeasurableFormatHelper.Calculate("ef".AsSpan(), small, LayoutScale.Factor));
        manager.Append(1, MeasurableFormatHelper.CalculateFontExtents(small, LayoutScale.Factor));

        manager.AddNewLine();
        manager.Append(MeasurableFormatHelper.Calculate("gh".AsSpan(), huge, LayoutScale.Factor));
        manager.Append(1, MeasurableFormatHelper.CalculateFontExtents(huge, LayoutScale.Factor));

        manager.AddNewLine();
        manager.Append(MeasurableFormatHelper.Calculate("ij".AsSpan(), tall, LayoutScale.Factor));
        Assert.Equal(SumHeights(manager), manager.Height);

        // Removing at the end is a no-op and preserves Height, Lines, and Glyphs.
        var countBeforeNoOp = manager.Lines.Count;
        var glyphsBeforeNoOp = manager.Glyphs.Count;
        var heightBeforeNoOp = manager.Height;
        manager.RemoveLinesFrom(countBeforeNoOp);
        Assert.Equal(countBeforeNoOp, manager.Lines.Count);
        Assert.Equal(glyphsBeforeNoOp, manager.Glyphs.Count);
        Assert.Equal(heightBeforeNoOp, manager.Height);

        // Out-of-bounds validation does not mutate Height, Lines, or Glyphs
        Assert.Throws<ArgumentOutOfRangeException>("lineIndex", () => manager.RemoveLinesFrom(-1));
        Assert.Throws<ArgumentOutOfRangeException>("lineIndex", () => manager.RemoveLinesFrom(countBeforeNoOp + 1));
        Assert.Equal(countBeforeNoOp, manager.Lines.Count);
        Assert.Equal(glyphsBeforeNoOp, manager.Glyphs.Count);
        Assert.Equal(heightBeforeNoOp, manager.Height);

        // Tail and full removal shrink both Lines and Glyphs
        manager.RemoveLinesFrom(2);
        Assert.Equal(2, manager.Lines.Count);
        Assert.Equal(6, manager.Glyphs.Count);
        Assert.Equal(SumHeights(manager), manager.Height);

        manager.RemoveLinesFrom(1);
        Assert.Single(manager.Lines);
        Assert.Equal(4, manager.Glyphs.Count);
        Assert.Equal(SumHeights(manager), manager.Height);

        manager.RemoveLinesFrom(0);
        Assert.Empty(manager.Lines);
        Assert.Empty(manager.Glyphs);
        Assert.Equal(0, manager.Height);

        static int SumHeights(LineManager lm)
        {
            var sum = 0;
            for (var i = 0; i < lm.Lines.Count; i++)
                sum += lm.Lines[i].Height;
            return sum;
        }
    }

    [Fact]
    public void SelectionRectAndGlyphEnumerables_SupportReiterationEarlyBreakAndMatchGetCharRect()
    {
        var cases = new[]
        {
            ("SingleLine", 200f, 0, 10),
            ("WrappedParagraphAcrossThreeLines", 50f, 3, 25),
            ("Line 1\n\nLine 2\r\nLine 3\n", 45f, 2, 18),
            ("CollapsedAtMiddle", 200f, 4, 0),
            (string.Empty, 200f, 0, 0)
        };

        foreach (var (text, width, start, length) in cases)
        {
            var box = CreateTextBox(text, width: width, height: 100f, x: 5f, y: 15f);
            var boxRectsEnumerable = box.GetSelectionRects(start, length);
            var boxPass1 = new List<TextRect>();
            foreach (var rect in boxRectsEnumerable)
                boxPass1.Add(rect);
            var boxPass2 = new List<TextRect>();
            foreach (var rect in boxRectsEnumerable)
                boxPass2.Add(rect);
            Assert.Equal(boxPass1, boxPass2);

            foreach (var _ in boxRectsEnumerable)
                break;

            var startBounds = box.GetVisibleCharRect(start);
            if (length == 0)
                Assert.Equal(startBounds with { Width = 0f }, Assert.Single(boxPass1));
            else
            {
                Assert.NotEmpty(boxPass1);
                Assert.Equal((startBounds.X, startBounds.Y), (boxPass1[0].X, boxPass1[0].Y));
            }

            var boxGlyphsEnumerable = box.EnumerateInScope();
            var glyphs1 = new List<VisualGlyph>();
            foreach (var glyph in boxGlyphsEnumerable)
                glyphs1.Add(glyph);
            var glyphs2 = new List<VisualGlyph>();
            foreach (var glyph in boxGlyphsEnumerable)
                glyphs2.Add(glyph);
            Assert.Equal(glyphs1, glyphs2);
            foreach (var _ in boxGlyphsEnumerable)
                break;
        }
    }

    [Fact]
    public void LayoutScale_ToScaledClamped_ValidatesBoundsAndClampsLargeFiniteOrInfiniteValues()
    {
        Assert.Equal(0, LayoutScale.ToScaledClamped(0d, 100));
        Assert.Equal(96, LayoutScale.ToScaledClamped(1.5d, 200));
        Assert.Equal(200, LayoutScale.ToScaledClamped(double.MaxValue, 200));
        Assert.Equal(200, LayoutScale.ToScaledClamped(double.PositiveInfinity, 200));

        Assert.Throws<ArgumentOutOfRangeException>("value", () => LayoutScale.ToScaledClamped(double.NaN, 100));
        Assert.Throws<ArgumentOutOfRangeException>("value", () => LayoutScale.ToScaledClamped(-0.01d, 100));
        Assert.Throws<ArgumentOutOfRangeException>("scale", () => LayoutScale.ToScaledClamped(1d, 0, 100));
        Assert.Throws<ArgumentOutOfRangeException>("scale", () => LayoutScale.ToScaledClamped(1d, -64, 100));
        Assert.Throws<ArgumentOutOfRangeException>("maxScaled", () => LayoutScale.ToScaledClamped(1d, 64, -1));
    }

    [Fact]
    public void LineManager_ContiguousGlyphStorage_SlicesEachLineAndValidatesBounds()
    {
        var measurable = new TestMeasurableFormat(charWidth: 10f, ascender: 10f, descender: -2f, lineGap: 0f);
        var extents = MeasurableFormatHelper.CalculateFontExtents(measurable, LayoutScale.Factor);

        var manager = new LineManager();
        manager.AddNewLine();
        manager.Append(MeasurableFormatHelper.Calculate("ab".AsSpan(), measurable, LayoutScale.Factor));
        manager.Append(1, extents);

        manager.AddNewLine();
        manager.Append(1, extents); // zero-glyph line in the middle

        manager.AddNewLine();
        manager.Append(MeasurableFormatHelper.Calculate("cde".AsSpan(), measurable, LayoutScale.Factor));

        Assert.Equal(3, manager.Lines.Count);
        Assert.Equal(5, manager.Glyphs.Count);

        var expectedStart = 0;
        for (var i = 0; i < manager.Lines.Count; i++)
        {
            var line = manager.GetLine(i);
            Assert.Equal(expectedStart, line.GlyphStart);
            Assert.Equal(
                manager.GlyphsAsSpan.Slice(line.GlyphStart, line.GlyphLength).ToArray(),
                line.Glyphs.ToArray());
            expectedStart += line.GlyphLength;
        }

        Assert.Equal(expectedStart, manager.Glyphs.Count);
        Assert.Throws<ArgumentOutOfRangeException>("lineIndex", () => manager.GetLine(-1));
        Assert.Throws<ArgumentOutOfRangeException>("lineIndex", () => manager.GetLine(3));
        Assert.Throws<ArgumentOutOfRangeException>("minimumCapacity", () => manager.EnsureGlyphCapacity(-1));
    }

    [Fact]
    public void LineManager_RemoveLinesFrom_SupportsZeroGlyphTailTruncationAndReappend()
    {
        var measurable = new TestMeasurableFormat(charWidth: 10f, ascender: 10f, descender: -2f, lineGap: 0f);
        var extents = MeasurableFormatHelper.CalculateFontExtents(measurable, LayoutScale.Factor);

        var manager = new LineManager();
        manager.AddNewLine();
        manager.Append(MeasurableFormatHelper.Calculate("ab".AsSpan(), measurable, LayoutScale.Factor));
        manager.Append(1, extents);

        manager.AddNewLine();
        manager.Append(1, extents); // zero-glyph line at index 1

        manager.AddNewLine();
        manager.Append(MeasurableFormatHelper.Calculate("xyz".AsSpan(), measurable, LayoutScale.Factor));

        // Truncate starting at the zero-glyph line; only line 0 glyphs should remain.
        manager.RemoveLinesFrom(1);
        Assert.Single(manager.Lines);
        Assert.Equal(2, manager.Glyphs.Count);
        Assert.Equal((0, 2), (manager.Lines[0].GlyphStart, manager.Lines[0].GlyphLength));

        // Re-append new lines and glyphs after truncation.
        manager.AddNewLine();
        manager.Append(MeasurableFormatHelper.Calculate("q".AsSpan(), measurable, LayoutScale.Factor));
        Assert.Equal(2, manager.Lines.Count);
        Assert.Equal(3, manager.Glyphs.Count);
        Assert.Equal((2, 1), (manager.Lines[1].GlyphStart, manager.Lines[1].GlyphLength));

        Assert.Equal((uint)'q', manager.GetLine(1).Glyphs[0].Id);
    }

    [Fact]
    public void VisualLine_ValidatesScaleAndLineViewValidatesGlyphLength()
    {
        var measurable = new TestMeasurableFormat(charWidth: 10f);
        var manager = new LineManager();
        manager.AddNewLine();
        manager.Append(MeasurableFormatHelper.Calculate("ab".AsSpan(), measurable, LayoutScale.Factor));

        var line = manager.Lines[0];
        var glyphs = manager.GetLine(0).Glyphs.ToArray();

        Assert.Throws<ArgumentOutOfRangeException>("scale", () =>
            new VisualLine(manager.GetLine(0), startIndex: 0, scaledTopY: 0, scale: 0));
        Assert.Throws<ArgumentOutOfRangeException>("scale", () =>
            new VisualLine(manager.GetLine(0), startIndex: 0, scaledTopY: 0, scale: -1));
        Assert.Throws<ArgumentException>("glyphs", () =>
            new LineView(line, glyphs.AsSpan(0, 1)));
    }

    private class CountingMeasurableFormat : IMeasurableFormat
    {
        private readonly TestMeasurableFormat _format = new();

        public int GlyphRequests { get; private set; }

        public uint GetGlyphId(char character)
        {
            GlyphRequests++;
            return _format.GetGlyphId(character);
        }

        public GlyphMetrics GetGlyphMetrics(char character) => _format.GetGlyphMetrics(character);

        public FormatExtents GetFontExtents() => _format.GetFontExtents();

        public bool Equals(IMeasurableFormat? other) => ReferenceEquals(this, other);

        public bool Equals(IFormat? other) => ReferenceEquals(this, other);
    }
}

internal static class TextBoxTestGeometry
{
    public static TextRect GetVisibleCharRect(this TextBox box, int index)
    {
        Assert.True(box.TryGetCharRect(index, out var rect), $"Character {index} is outside the viewport.");
        return rect;
    }

    public static float MeasureVisibleContentHeight(this TextBox box)
    {
        var top = box.GetVisibleCharRect(0);
        var end = box.GetVisibleCharRect(box.Content.Length);
        return end.Y + end.Height - top.Y;
    }
}
