using System.Collections.Concurrent;
using HeadlessTextBox.Compositing.Contracts;
using HeadlessTextBox.Editing;
using HeadlessTextBox.Editing.Recording;
using HeadlessTextBox.Formatting;
using HeadlessTextBox.Positioning;
using HeadlessTextBox.Serialization;
using HeadlessTextBox.Tests.Fixtures;
using HeadlessTextBox.TextSegmentation;
using HeadlessTextBox.Utils;
using Icu;
using Xunit;
using UndoRecord = HeadlessTextBox.Editing.Recording.Record;

namespace HeadlessTextBox.Tests;

[Collection("ICU Collection")]
public class TextFormattingTests
{
    private static readonly TestMeasurableFormat DefaultFormat = new(charWidth: 10f);
    private static readonly TestMeasurableFormat HighlightFormat = new(charWidth: 16f);
    private static readonly TestMeasurableFormat AccentFormat = new(charWidth: 22f);
    private static readonly TestMeasurableFormat TallFormat = new(charWidth: 10f, ascender: 24f, descender: -4f, lineGap: 2f);

    private static (SourceBuffer Buffer, TextManager Manager) CreateManager(
        string text,
        IFormat? initialFormat = null,
        Locale? locale = null)
    {
        var fmt = initialFormat ?? DefaultFormat;
        var tree = text.Length == 0
            ? FormatTree.Empty
            : new FormatTree(new FormatPiece(fmt, text.Length));
        var buffer = new SourceBuffer(text, tree);
        var manager = new TextManager(buffer, locale: locale);
        return (buffer, manager);
    }

    private static TextBox CreateBox(string text, IFormat? initialFormat = null, Locale? locale = null, float width = 400f)
    {
        var fmt = initialFormat ?? DefaultFormat;
        var tree = text.Length == 0
            ? FormatTree.Empty
            : new FormatTree(new FormatPiece(fmt, text.Length));
        return new TextBox(0f, 0f, width, 400f, text, tree, locale: locale);
    }

    private static List<FormatPiece> CollectFormatRuns(in SourceRef content)
    {
        var runs = new List<FormatPiece>();
        using var enumerator = content.EnumerateFormatPieces();
        while (enumerator.MoveNext())
        {
            var piece = enumerator.Current;
            if (runs.Count > 0 && runs[^1].Format.Equals(piece.Format))
                runs[^1] = runs[^1] with { Length = runs[^1].Length + piece.Length };
            else
                runs.Add(piece);
        }
        return runs;
    }

    private static string ExtractCharsWithFormat(in SourceRef content, IFormat target)
    {
        var text = content.GetTextSpan();
        var chars = new List<char>();
        var pos = 0;
        using var enumerator = content.EnumerateFormatPieces();
        while (enumerator.MoveNext())
        {
            var piece = enumerator.Current;
            if (piece.Format.Equals(target))
            {
                for (var i = 0; i < piece.Length; i++)
                    chars.Add(text[pos + i]);
            }
            pos += piece.Length;
        }
        return new string(chars.ToArray());
    }

    private static List<TextRect> CollectSelectionRects(TextBox box)
    {
        var rects = new List<TextRect>();
        foreach (var rect in box.GetSelectionRects())
            rects.Add(rect);
        return rects;
    }

    private static void AssertFormattedSubstring(
        string text,
        int caretIndex,
        string expectedFormatted,
        bool useClause,
        bool preferLeft = true,
        Locale? locale = null,
        bool snapToGrapheme = true)
    {
        var (buffer, manager) = CreateManager(text, DefaultFormat, locale ?? new Locale("en_US"));
        manager.UpdateCaret(caretIndex, 0, toLeft: false, snapToGrapheme: snapToGrapheme);

        if (useClause)
            manager.FormatSelectionOrClause(HighlightFormat);
        else
            manager.FormatSelectionOrWord(HighlightFormat, preferLeft);

        Assert.Equal(expectedFormatted, ExtractCharsWithFormat(buffer[..], HighlightFormat));
    }

    [Fact]
    public void FormatSelection_NullAndCollapsedCaret_ThrowsOrNoOpsWithoutBreakingCoalescingOrRedo()
    {
        var (emptyBuf, empty) = CreateManager(string.Empty);
        var nullEmpty = Assert.Throws<ArgumentNullException>(() => empty.Format(null!));
        Assert.Equal("format", nullEmpty.ParamName);

        var (buffer, manager) = CreateManager(string.Empty);
        manager.Insert('A', DefaultFormat);
        Assert.Throws<ArgumentNullException>(() => manager.Format(null!));

        // Collapsed caret Format is a no-op and must keep insert coalescing intact.
        manager.Format(HighlightFormat);
        manager.Insert('B', DefaultFormat);
        Assert.Equal("AB", TextSerializer.Serialize(buffer));
        Assert.Equal(new[] { new FormatPiece(DefaultFormat, 2) }, CollectFormatRuns(buffer[..]));

        // Add another edit, undo it, then ensure collapsed Format does not clear the redo stack.
        manager.UpdateCaret(2, 0, toLeft: false);
        manager.Insert('C', DefaultFormat);
        manager.Undo();
        Assert.Equal("AB", TextSerializer.Serialize(buffer));

        manager.Format(HighlightFormat);
        manager.Redo();
        Assert.Equal("ABC", TextSerializer.Serialize(buffer));

        // Undo 'C', then single Undo reverts coalesced "AB" -> "".
        manager.Undo();
        manager.Undo();
        Assert.Equal(string.Empty, TextSerializer.Serialize(buffer));
    }

    [Fact]
    public void FormatSelection_LtrAndRtlSelections_PreservesCaretDirectionAndRoundTripsUndoRedo()
    {
        // LTR selection [1, 4) in "ABCDE"
        var ltrBox = CreateBox("ABCDE");
        ltrBox.Buffer.UpdateCaret(1, 3, toLeft: false);
        ltrBox.Buffer.Format(HighlightFormat);

        Assert.Equal("BCD", ExtractCharsWithFormat(ltrBox.Content, HighlightFormat));
        Assert.Equal(
            new[] { new FormatPiece(DefaultFormat, 1), new FormatPiece(HighlightFormat, 3), new FormatPiece(DefaultFormat, 1) },
            CollectFormatRuns(ltrBox.Content));
        Assert.Equal(10f, ltrBox.GetVisibleCharRect(1).X);
        Assert.Equal(16f, ltrBox.GetVisibleCharRect(1).Width);
        Assert.Equal(58f, ltrBox.GetVisibleCharRect(4).X);

        // Selection remains [1, 4) LTR; ExtendCaretRight extends to index 5.
        var selLtr = Assert.Single(CollectSelectionRects(ltrBox));
        Assert.Equal(10f, selLtr.X);
        Assert.Equal(48f, selLtr.Width);
        ltrBox.Buffer.ExtendCaretRight();
        Assert.Equal(58f, Assert.Single(CollectSelectionRects(ltrBox)).Width);

        // RTL selection [4, 1) in "ABCDE"
        var rtlBox = CreateBox("ABCDE");
        rtlBox.Buffer.UpdateCaret(4, 3, toLeft: true);
        rtlBox.Buffer.Format(HighlightFormat);

        rtlBox.Buffer.UpdateCaret(0, 0, toLeft: false);
        rtlBox.Buffer.Undo();
        Assert.Equal(new[] { new FormatPiece(DefaultFormat, 5) }, CollectFormatRuns(rtlBox.Content));
        var restoredRtl = Assert.Single(CollectSelectionRects(rtlBox));
        Assert.Equal(10f, restoredRtl.X);
        Assert.Equal(30f, restoredRtl.Width);

        // Verify RTL direction restored: ExtendCaretRight moves End from 1 -> 2, shrinking width to 20.
        rtlBox.Buffer.ExtendCaretRight();
        var shrunkRtl = Assert.Single(CollectSelectionRects(rtlBox));
        Assert.Equal(20f, shrunkRtl.X);
        Assert.Equal(20f, shrunkRtl.Width);
    }

    [Fact]
    public void Format_RedundantSameFormat_NoOpsWithoutRecordingUndoOrClearingRedo()
    {
        var (buffer, manager) = CreateManager(string.Empty);
        manager.Insert('A', DefaultFormat);
        manager.Insert('B', DefaultFormat);
        manager.UpdateCaret(2, 0, toLeft: false);
        manager.Insert('C', HighlightFormat);

        // Undo 'C' so redo stack is populated.
        manager.Undo();
        Assert.Equal("AB", TextSerializer.Serialize(buffer));

        // Select "AB" and apply an equal-value distinct DefaultFormat instance -> must no-op.
        var equivalentFormat = new TestMeasurableFormat(charWidth: 10f);
        manager.UpdateCaret(0, 2, toLeft: false);
        manager.Format(equivalentFormat);
        manager.Format(0, 2, equivalentFormat);

        // Redo stack must still be intact.
        manager.Redo();
        Assert.Equal("ABC", TextSerializer.Serialize(buffer));
        Assert.Equal("C", ExtractCharsWithFormat(buffer[..], HighlightFormat));
    }

    [Fact]
    public void FormatSelection_MultiPieceStandaloneBetweenInserts_RestoresExactPreviousPieces()
    {
        var box = CreateBox(string.Empty);
        box.Buffer.Insert("A", DefaultFormat);
        box.Buffer.UpdateCaret(1, 0, toLeft: false);
        box.Buffer.Insert("BC", HighlightFormat);
        box.Buffer.UpdateCaret(3, 0, toLeft: false);
        box.Buffer.Insert("D", DefaultFormat);

        // Format "AB" [0, 2) with AccentFormat across DefaultFormat + HighlightFormat.
        box.Buffer.UpdateCaret(0, 2, toLeft: false);
        box.Buffer.Format(AccentFormat);

        box.Buffer.UpdateCaret(4, 0, toLeft: false);
        box.Buffer.Insert("E", DefaultFormat);

        Assert.Equal(
            new[]
            {
                new FormatPiece(AccentFormat, 2),
                new FormatPiece(HighlightFormat, 1),
                new FormatPiece(DefaultFormat, 2)
            },
            CollectFormatRuns(box.Content));

        box.Buffer.Undo(); // undoes "E"
        Assert.Equal("ABCD", TextSerializer.Serialize(box.Content));

        box.Buffer.Undo(); // undoes AccentFormat on "AB"
        Assert.Equal(
            new[]
            {
                new FormatPiece(DefaultFormat, 1),
                new FormatPiece(HighlightFormat, 2),
                new FormatPiece(DefaultFormat, 1)
            },
            CollectFormatRuns(box.Content));
        var restoredSel = Assert.Single(CollectSelectionRects(box));
        Assert.Equal(0f, restoredSel.X);
        Assert.Equal(26f, restoredSel.Width);

        box.Buffer.Redo(); // reapplies AccentFormat on "AB"
        Assert.Equal(
            new[]
            {
                new FormatPiece(AccentFormat, 2),
                new FormatPiece(HighlightFormat, 1),
                new FormatPiece(DefaultFormat, 1)
            },
            CollectFormatRuns(box.Content));
    }

    [Fact]
    public void Format_TrailingNewlineDocument_UpdatesTrailingEmptyParagraphHeightAcrossFormatUndoRedo()
    {
        var box = CreateBox("a\n", DefaultFormat);
        Assert.Equal(40f, box.MeasureContentHeight());
        var initialTrailingRect = box.GetVisibleCharRect(2);
        Assert.Equal(20f, initialTrailingRect.Y);
        Assert.Equal(20f, initialTrailingRect.Height);

        // Caret-free range format of just the trailing '\n' [1, 2).
        box.Buffer.UpdateCaret(0, 0, toLeft: false);
        box.Buffer.Format(1, 1, TallFormat);

        Assert.Equal(60f, box.MeasureContentHeight());
        var tallTrailingRect = box.GetVisibleCharRect(2);
        Assert.Equal(30f, tallTrailingRect.Y);
        Assert.Equal(30f, tallTrailingRect.Height);

        box.Buffer.Undo();
        Assert.Equal(40f, box.MeasureContentHeight());
        var revertedRect = box.GetVisibleCharRect(2);
        Assert.Equal(20f, revertedRect.Y);
        Assert.Equal(20f, revertedRect.Height);

        box.Buffer.Redo();
        Assert.Equal(60f, box.MeasureContentHeight());
        var redoneRect = box.GetVisibleCharRect(2);
        Assert.Equal(30f, redoneRect.Y);
        Assert.Equal(30f, redoneRect.Height);

        // Also test via selection Format(IFormat) across "a\n".
        var selBox = CreateBox("a\n", DefaultFormat);
        selBox.Buffer.UpdateCaret(0, 2, toLeft: false);
        selBox.Buffer.Format(TallFormat);
        Assert.Equal(60f, selBox.MeasureContentHeight());
        Assert.Equal(30f, selBox.GetVisibleCharRect(2).Height);

        selBox.Buffer.Undo();
        Assert.Equal(40f, selBox.MeasureContentHeight());
        Assert.Equal(20f, selBox.GetVisibleCharRect(2).Height);
    }

    [Fact]
    public void Format_MultiParagraphRange_UpdatesAllTouchedParagraphsAndRoundTrips()
    {
        var box = CreateBox("AB\nCD\nEF", DefaultFormat);
        box.Buffer.UpdateCaret(1, 6, toLeft: false); // "B\nCD\nE"
        box.Buffer.Format(HighlightFormat);

        Assert.Equal("B\nCD\nE", ExtractCharsWithFormat(box.Content, HighlightFormat));
        Assert.Equal(10f, box.GetVisibleCharRect(1).X);
        Assert.Equal(16f, box.GetVisibleCharRect(1).Width);
        Assert.Equal(0f, box.GetVisibleCharRect(3).X);
        Assert.Equal(16f, box.GetVisibleCharRect(4).X);
        Assert.Equal(0f, box.GetVisibleCharRect(6).X);
        Assert.Equal(16f, box.GetVisibleCharRect(7).X);

        box.Buffer.Undo();
        Assert.Equal(new[] { new FormatPiece(DefaultFormat, 8) }, CollectFormatRuns(box.Content));
        Assert.Equal(10f, box.GetVisibleCharRect(4).X);
        Assert.Equal(10f, box.GetVisibleCharRect(7).X);

        box.Buffer.Redo();
        Assert.Equal("B\nCD\nE", ExtractCharsWithFormat(box.Content, HighlightFormat));
        Assert.Equal(16f, box.GetVisibleCharRect(4).X);
        Assert.Equal(16f, box.GetVisibleCharRect(7).X);
    }

    [Fact]
    public void FormatRange_ValidationAndZeroLength_ThrowsExactParamNamesWithoutMutating()
    {
        var (emptyBuf, empty) = CreateManager(string.Empty);
        Assert.Throws<ArgumentNullException>("format", () => empty.Format(0, 0, null!));

        var box = CreateBox("ABCD");
        box.Buffer.UpdateCaret(1, 2, toLeft: false);
        box.Buffer.Insert("XY", HighlightFormat); // "AXYD" -> undo stack populated, then undo to populate redo stack
        box.Buffer.Undo();
        Assert.Equal("ABCD", TextSerializer.Serialize(box.Content));

        box.Buffer.UpdateCaret(1, 2, toLeft: false);

        Assert.Throws<ArgumentNullException>("format", () => box.Buffer.Format(0, 0, null!));
        Assert.Throws<ArgumentOutOfRangeException>("start", () => box.Buffer.Format(-1, 0, HighlightFormat));
        Assert.Throws<ArgumentOutOfRangeException>("start", () => box.Buffer.Format(5, 0, HighlightFormat));
        Assert.Throws<ArgumentOutOfRangeException>("start", () => box.Buffer.Format(int.MinValue, 0, HighlightFormat));
        Assert.Throws<ArgumentOutOfRangeException>("start", () => box.Buffer.Format(int.MaxValue, 0, HighlightFormat));

        Assert.Throws<ArgumentOutOfRangeException>("length", () => box.Buffer.Format(1, -1, HighlightFormat));
        Assert.Throws<ArgumentOutOfRangeException>("length", () => box.Buffer.Format(1, int.MinValue, HighlightFormat));
        Assert.Throws<ArgumentOutOfRangeException>("length", () => box.Buffer.Format(1, 4, HighlightFormat));
        Assert.Throws<ArgumentOutOfRangeException>("length", () => box.Buffer.Format(4, 1, HighlightFormat));
        Assert.Throws<ArgumentOutOfRangeException>("length", () => box.Buffer.Format(2, int.MaxValue, HighlightFormat));

        // Zero-length valid calls must no-op and preserve redo stack and selection.
        box.Buffer.Format(0, 0, HighlightFormat);
        box.Buffer.Format(4, 0, HighlightFormat);

        var sel = Assert.Single(CollectSelectionRects(box));
        Assert.Equal(10f, sel.X);
        Assert.Equal(20f, sel.Width);

        box.Buffer.Redo();
        Assert.Equal("AXYD", TextSerializer.Serialize(box.Content));
    }

    [Fact]
    public void FormatRange_CaretFreeUndoRedo_NeverSnapsCaretAndInterleavesCleanlyWithTextEdits()
    {
        var box = CreateBox("ABCDEF");
        box.Buffer.UpdateCaret(5, 0, toLeft: false);

        // Caret-free format on [0, 3) ("ABC") while caret is at 5.
        box.Buffer.Format(0, 3, HighlightFormat);
        Assert.Equal("ABC", ExtractCharsWithFormat(box.Content, HighlightFormat));
        var caretAfterFormat = Assert.Single(CollectSelectionRects(box));
        Assert.Equal(68f, caretAfterFormat.X); // 3 * 16 + 2 * 10
        Assert.Equal(0f, caretAfterFormat.Width);

        // Move caret to an RTL selection [4, 2) before Undo: Undo must keep [4, 2) RTL.
        box.Buffer.UpdateCaret(4, 2, toLeft: true);
        box.Buffer.Undo();
        Assert.Equal(new[] { new FormatPiece(DefaultFormat, 6) }, CollectFormatRuns(box.Content));
        var caretAfterUndo = Assert.Single(CollectSelectionRects(box));
        Assert.Equal(20f, caretAfterUndo.X);
        Assert.Equal(20f, caretAfterUndo.Width);

        // Verify RTL selection still extends at Left (= 2).
        box.Buffer.ExtendCaretLeft();
        var extendedAfterUndo = Assert.Single(CollectSelectionRects(box));
        Assert.Equal(10f, extendedAfterUndo.X);
        Assert.Equal(30f, extendedAfterUndo.Width);

        // Collapse caret to 1 before Redo: Redo must keep collapsed caret at 1.
        box.Buffer.UpdateCaret(1, 0, toLeft: false);
        box.Buffer.Redo();
        Assert.Equal("ABC", ExtractCharsWithFormat(box.Content, HighlightFormat));
        var caretAfterRedo = Assert.Single(CollectSelectionRects(box));
        Assert.Equal(16f, caretAfterRedo.X);
        Assert.Equal(0f, caretAfterRedo.Width);

        // Interleave text edit after caret-free format and round-trip undo/redo.
        box.Buffer.UpdateCaret(6, 0, toLeft: false);
        box.Buffer.Insert("Z", AccentFormat);
        Assert.Equal("ABCDEFZ", TextSerializer.Serialize(box.Content));

        box.Buffer.Undo(); // undoes "Z", restores caret to 6
        Assert.Equal("ABCDEF", TextSerializer.Serialize(box.Content));
        Assert.Equal(78f, Assert.Single(CollectSelectionRects(box)).X);

        box.Buffer.UpdateCaret(4, 0, toLeft: false);
        box.Buffer.Undo(); // undoes caret-free format, keeps caret at 4
        Assert.Equal(new[] { new FormatPiece(DefaultFormat, 6) }, CollectFormatRuns(box.Content));
        Assert.Equal(40f, Assert.Single(CollectSelectionRects(box)).X);
    }

    [Fact]
    public void FormatSelectionOrWord_EnglishCjkNewlinesAndBoundaries_ResolvesExpectedRanges()
    {
        var enUs = new Locale("en_US");
        var zhCn = new Locale("zh_CN");

        var (nullBuf, nullMgr) = CreateManager("abc");
        Assert.Throws<ArgumentNullException>("format", () => nullMgr.FormatSelectionOrWord(null!));

        // Active selection overrides word fallback and formats exact selection.
        var (selBuf, withSel) = CreateManager("abc def", DefaultFormat, enUs);
        withSel.UpdateCaret(1, 4, toLeft: false); // "bc d"
        withSel.FormatSelectionOrWord(HighlightFormat);
        Assert.Equal("bc d", ExtractCharsWithFormat(selBuf[..], HighlightFormat));

        // English positions
        AssertFormattedSubstring("abc efg hij.", caretIndex: 9, expectedFormatted: "hij", useClause: false, locale: enUs);
        AssertFormattedSubstring("abc efg hij.", caretIndex: 8, expectedFormatted: "hij", useClause: false, locale: enUs);
        AssertFormattedSubstring("abc efg hij. klm", caretIndex: 11, expectedFormatted: "hij", useClause: false, locale: enUs);
        AssertFormattedSubstring("abc efg hij. klm", caretIndex: 12, expectedFormatted: "", useClause: false, locale: enUs);
        AssertFormattedSubstring("abc   def", caretIndex: 4, expectedFormatted: "", useClause: false, locale: enUs);
        AssertFormattedSubstring("hij", caretIndex: 0, expectedFormatted: "hij", useClause: false, locale: enUs);
        AssertFormattedSubstring("hij", caretIndex: 3, expectedFormatted: "hij", useClause: false, locale: enUs);
        AssertFormattedSubstring(string.Empty, caretIndex: 0, expectedFormatted: "", useClause: false, locale: enUs);

        // CJK & mixed-script boundaries
        AssertFormattedSubstring("你好 谢谢，再见。", caretIndex: 0, expectedFormatted: "你好", useClause: false, locale: zhCn);
        AssertFormattedSubstring("你好 谢谢，再见。", caretIndex: 3, expectedFormatted: "谢谢", useClause: false, locale: zhCn);
        AssertFormattedSubstring("你好 谢谢，再见。", caretIndex: 5, expectedFormatted: "谢谢", useClause: false, locale: zhCn);
        AssertFormattedSubstring("你好 谢谢，再见。", caretIndex: 6, expectedFormatted: "再见", useClause: false, locale: zhCn);
        AssertFormattedSubstring("你好 谢谢，再见。", caretIndex: 9, expectedFormatted: "", useClause: false, locale: zhCn);
        AssertFormattedSubstring("谢谢再见", caretIndex: 2, expectedFormatted: "谢谢", useClause: false, preferLeft: true, locale: zhCn);
        AssertFormattedSubstring("谢谢再见", caretIndex: 2, expectedFormatted: "再见", useClause: false, preferLeft: false, locale: zhCn);
        AssertFormattedSubstring("abc谢谢", caretIndex: 3, expectedFormatted: "abc", useClause: false, preferLeft: true, locale: zhCn);
        AssertFormattedSubstring("abc谢谢", caretIndex: 3, expectedFormatted: "谢谢", useClause: false, preferLeft: false, locale: zhCn);

        // Newline boundaries & trailing empty paragraph
        AssertFormattedSubstring("abc\ndef", caretIndex: 3, expectedFormatted: "abc", useClause: false, locale: enUs);
        AssertFormattedSubstring("abc\ndef", caretIndex: 4, expectedFormatted: "def", useClause: false, locale: enUs);
        AssertFormattedSubstring("abc\n", caretIndex: 4, expectedFormatted: "", useClause: false, locale: enUs);
        AssertFormattedSubstring("abc\r\ndef", caretIndex: 4, expectedFormatted: "", useClause: false, locale: enUs, snapToGrapheme: false);
        AssertFormattedSubstring("abc\r\ndef", caretIndex: 4, expectedFormatted: "abc", useClause: false, locale: enUs);
    }

    [Fact]
    public void FormatSelectionOrWord_UndoRedoRestoresCaret_AndRedundantFormatNoOps()
    {
        var box = CreateBox("hello world", DefaultFormat, new Locale("en_US"));
        box.Buffer.UpdateCaret(2, 0, toLeft: false); // inside "hello"
        box.Buffer.FormatSelectionOrWord(HighlightFormat);

        Assert.Equal("hello", ExtractCharsWithFormat(box.Content, HighlightFormat));
        Assert.Equal(2 * 16f, Assert.Single(CollectSelectionRects(box)).X);

        // Redundant re-format on same word does not create a second undo step.
        box.Buffer.FormatSelectionOrWord(new TestMeasurableFormat(charWidth: 16f));

        box.Buffer.UpdateCaret(9, 0, toLeft: false);
        box.Buffer.Undo();
        Assert.Equal(string.Empty, ExtractCharsWithFormat(box.Content, HighlightFormat));
        Assert.Equal(20f, Assert.Single(CollectSelectionRects(box)).X);

        box.Buffer.UpdateCaret(9, 0, toLeft: false);
        box.Buffer.Redo();
        Assert.Equal("hello", ExtractCharsWithFormat(box.Content, HighlightFormat));
        Assert.Equal(32f, Assert.Single(CollectSelectionRects(box)).X);
    }

    [Fact]
    public void FormatSelectionOrClause_WhitespaceTrimmingWordFusionAndMultilingualPunctuation_ResolvesExpectedRanges()
    {
        var enUs = new Locale("en_US");
        var zhCn = new Locale("zh_CN");
        var jaJp = new Locale("ja_JP");
        var arSa = new Locale("ar_SA");
        var hiIn = new Locale("hi_IN");

        var (nullBuf, nullMgr) = CreateManager("abc");
        Assert.Throws<ArgumentNullException>("format", () => nullMgr.FormatSelectionOrClause(null!));

        // Active selection overrides clause fallback.
        var (selBuf, withSel) = CreateManager("Hello, world.", DefaultFormat, enUs);
        withSel.UpdateCaret(2, 4, toLeft: false); // "llo,"
        withSel.FormatSelectionOrClause(HighlightFormat);
        Assert.Equal("llo,", ExtractCharsWithFormat(selBuf[..], HighlightFormat));

        // Core English trimming & delimiter adjacency rules
        AssertFormattedSubstring("Hello, world.", caretIndex: 10, expectedFormatted: "world", useClause: true, locale: enUs);
        AssertFormattedSubstring("Hello world.", caretIndex: 8, expectedFormatted: "Hello world", useClause: true, locale: enUs);
        AssertFormattedSubstring("Hello, world.", caretIndex: 6, expectedFormatted: "", useClause: true, locale: enUs);
        AssertFormattedSubstring("Hello, world.", caretIndex: 7, expectedFormatted: "world", useClause: true, locale: enUs);
        AssertFormattedSubstring("Hello, world.", caretIndex: 5, expectedFormatted: "Hello", useClause: true, locale: enUs);
        AssertFormattedSubstring("Hello, world.", caretIndex: 13, expectedFormatted: "", useClause: true, locale: enUs);

        // Outer vs internal multi-spaces
        AssertFormattedSubstring("   Hello   world   ", caretIndex: 3, expectedFormatted: "Hello   world", useClause: true, locale: enUs);
        AssertFormattedSubstring("   Hello", caretIndex: 1, expectedFormatted: "", useClause: true, locale: enUs);
        AssertFormattedSubstring("Hello   , world", caretIndex: 8, expectedFormatted: "", useClause: true, locale: enUs);
        AssertFormattedSubstring("Hello   , world", caretIndex: 5, expectedFormatted: "Hello", useClause: true, locale: enUs);

        // ICU word-fused numbers/contractions and non-terminal punctuation
        AssertFormattedSubstring("It costs $1,000.50, ok?", caretIndex: 16, expectedFormatted: "It costs $1,000.50", useClause: true, locale: enUs);
        AssertFormattedSubstring("Don't stop well-known facts; ok!", caretIndex: 17, expectedFormatted: "Don't stop well-known facts", useClause: true, locale: enUs);
        AssertFormattedSubstring("Say \"hello world\", then (go home).", caretIndex: 13, expectedFormatted: "Say \"hello world\"", useClause: true, locale: enUs);
        AssertFormattedSubstring("First — second… third.", caretIndex: 10, expectedFormatted: "First — second… third", useClause: true, locale: enUs);

        // Multilingual Terminal_Punctuation across scripts
        AssertFormattedSubstring("你好 谢谢，再见。", caretIndex: 4, expectedFormatted: "你好 谢谢", useClause: true, locale: zhCn);
        AssertFormattedSubstring("价格是3.14元、共1,000个；太好了！", caretIndex: 6, expectedFormatted: "价格是3.14元", useClause: true, locale: zhCn);
        AssertFormattedSubstring("こんにちは、世界。ボブ・スミスです！", caretIndex: 14, expectedFormatted: "ボブ・スミスです", useClause: true, locale: jaJp);
        AssertFormattedSubstring("مرحبا، عالم؛ كيف حالك؟", caretIndex: 9, expectedFormatted: "عالم", useClause: true, locale: arSa);
        AssertFormattedSubstring("नमस्ते। दुनिया, कैसी हो?", caretIndex: 12, expectedFormatted: "दुनिया", useClause: true, locale: hiIn);

        // Newlines, empty, and delimiter-only spans
        AssertFormattedSubstring("first\nsecond\nthird", caretIndex: 9, expectedFormatted: "second", useClause: true, locale: enUs);
        AssertFormattedSubstring("a\n", caretIndex: 2, expectedFormatted: "", useClause: true, locale: enUs);
        AssertFormattedSubstring("a\r\nb", caretIndex: 2, expectedFormatted: "", useClause: true, locale: enUs, snapToGrapheme: false);
        AssertFormattedSubstring("a\r\nb", caretIndex: 2, expectedFormatted: "a", useClause: true, locale: enUs);
        AssertFormattedSubstring(",.", caretIndex: 1, expectedFormatted: "", useClause: true, locale: enUs);
        AssertFormattedSubstring(string.Empty, caretIndex: 0, expectedFormatted: "", useClause: true, locale: enUs);
    }

    [Fact]
    public void FormatSelectionOrClause_UndoRedoRestoresCaret_AndRedundantFormatNoOps()
    {
        var box = CreateBox("First, second word.", DefaultFormat, new Locale("en_US"));
        box.Buffer.UpdateCaret(9, 0, toLeft: false); // inside "second"
        box.Buffer.FormatSelectionOrClause(HighlightFormat);

        Assert.Equal("second word", ExtractCharsWithFormat(box.Content, HighlightFormat));
        // "First, " (7 chars * 10) + "se" (2 chars * 16) = 102f
        Assert.Equal(102f, Assert.Single(CollectSelectionRects(box)).X);

        // Redundant re-format is a no-op.
        box.Buffer.FormatSelectionOrClause(new TestMeasurableFormat(charWidth: 16f));

        box.Buffer.UpdateCaret(0, 0, toLeft: false);
        box.Buffer.Undo();
        Assert.Equal(string.Empty, ExtractCharsWithFormat(box.Content, HighlightFormat));
        Assert.Equal(90f, Assert.Single(CollectSelectionRects(box)).X);

        box.Buffer.UpdateCaret(0, 0, toLeft: false);
        box.Buffer.Redo();
        Assert.Equal("second word", ExtractCharsWithFormat(box.Content, HighlightFormat));
        Assert.Equal(102f, Assert.Single(CollectSelectionRects(box)).X);
    }

    [Fact]
    public void BoundaryGuards_SourceBufferDocumentAndUndoRedoHelper_FailLoudlyOnInvalidInputs()
    {
        var buffer = new SourceBuffer("Hello", new FormatTree(new FormatPiece(DefaultFormat, 5)));
        Assert.Throws<ArgumentNullException>("format", () => buffer.ChangeFormat(0, 1, null!));
        Assert.Throws<ArgumentOutOfRangeException>("index", () => buffer.ChangeFormat(-1, 1, HighlightFormat));
        Assert.Throws<ArgumentOutOfRangeException>("index", () => buffer.ChangeFormat(6, 0, HighlightFormat));
        Assert.Throws<ArgumentOutOfRangeException>("length", () => buffer.ChangeFormat(1, -1, HighlightFormat));
        Assert.Throws<ArgumentOutOfRangeException>("length", () => buffer.ChangeFormat(3, int.MaxValue, HighlightFormat));
        buffer.ChangeFormat(5, 0, HighlightFormat); // valid zero-length no-op

        var locale = new Locale("en_US");
        var doc = Document.Build(300f, buffer, locale);
        Assert.Throws<ArgumentNullException>("doc", () => doc.UpdateFormat(0, 1, null!, 300f, locale));

        var mismatchBuffer = new SourceBuffer("Hi", new FormatTree(new FormatPiece(DefaultFormat, 2)));
        Assert.Throws<AssertException.AssertFailedException>(() => doc.UpdateFormat(0, 1, mismatchBuffer, 300f, locale));
        Assert.Throws<ArgumentOutOfRangeException>("start", () => doc.UpdateFormat(-1, 1, buffer, 300f, locale));
        Assert.Throws<ArgumentOutOfRangeException>("length", () => doc.UpdateFormat(doc.Length, 1, buffer, 300f, locale));
        Assert.Throws<ArgumentOutOfRangeException>("length", () => doc.UpdateFormat(2, int.MaxValue, buffer, 300f, locale));
        Assert.Same(doc, doc.UpdateFormat(0, 0, buffer, 300f, locale));

        var textRecorder = new TextRecorder();
        var formatRecorder = new FormatRecorder();
        var (rt, it) = textRecorder.GetNewUnits();
        var (rf, af) = formatRecorder.GetNewUnits();

        var emptyRecord = new UndoRecord(null, rt, rf, it, af, null);
        Assert.Throws<AssertException.AssertFailedException>(() =>
            UndoRedoHelper.Undo(emptyRecord, textRecorder, formatRecorder, buffer));
        Assert.Throws<AssertException.AssertFailedException>(() =>
            UndoRedoHelper.Redo(emptyRecord, textRecorder, formatRecorder, buffer));

        var missingCaretTextRecord = new UndoRecord(
            null,
            new TextUnit(0, 0, 0),
            new FormatUnit(0, 0),
            new TextUnit(0, 1, 1),
            new FormatUnit(0, 1),
            new Caret(1, 0));
        Assert.Throws<AssertException.AssertFailedException>(() =>
            UndoRedoHelper.Undo(missingCaretTextRecord, textRecorder, formatRecorder, buffer));

        var missingCaretAfterTextRecord = new UndoRecord(
            new Caret(0, 0),
            new TextUnit(0, 0, 0),
            new FormatUnit(0, 0),
            new TextUnit(0, 1, 1),
            new FormatUnit(0, 1),
            null);
        Assert.Throws<AssertException.AssertFailedException>(() =>
            UndoRedoHelper.Redo(missingCaretAfterTextRecord, textRecorder, formatRecorder, buffer));
        Assert.Equal("Hello", TextSerializer.Serialize(buffer));

        var recordManager = new RecordManager(8);
        Assert.Throws<ArgumentNullException>("formatApplied", () =>
            recordManager.ChangeFormat(null, null, 0, 1, new FormatPiece[] { new(DefaultFormat, 1) }, null!));
        Assert.Throws<ArgumentOutOfRangeException>("start", () =>
            recordManager.ChangeFormat(null, null, -1, 1, new FormatPiece[] { new(DefaultFormat, 1) }, HighlightFormat));
        Assert.Throws<ArgumentOutOfRangeException>("length", () =>
            recordManager.ChangeFormat(null, null, 0, 0, ReadOnlySpan<FormatPiece>.Empty, HighlightFormat));
        Assert.Throws<AssertException.AssertFailedException>(() =>
            recordManager.ChangeFormat(null, null, 0, 2, new FormatPiece[] { new(DefaultFormat, 1) }, HighlightFormat));
    }

    [Fact]
    public void ConcurrentWordAndClauseFormatting_SameLocale_ProducesConsistentResults()
    {
        var cases = new (string Text, int Caret, Locale Locale, string ExpectedWord, string ExpectedClause)[]
        {
            ("Alpha beta, gamma delta.", 14, new Locale("en_US"), "gamma", "gamma delta"),
            ("It costs $1,234.56; total?", 12, new Locale("en_US"), "1,234.56", "It costs $1,234.56"),
            ("你好 谢谢，再见。", 4, new Locale("zh_CN"), "谢谢", "你好 谢谢"),
            ("价格是3.14元、共1,000个；太好了！", 12, new Locale("zh_CN"), "1,000", "共1,000个"),
            ("こんにちは、世界。ボブ・スミスです！", 14, new Locale("ja_JP"), "スミス", "ボブ・スミスです"),
            ("Don't stop well-known facts; ok!", 17, new Locale("en_US"), "known", "Don't stop well-known facts"),
            ("First\nSecond clause, third!", 10, new Locale("en_US"), "Second", "Second clause"),
            ("مرحبا، عالم؛ كيف حالك؟", 9, new Locale("ar_SA"), "عالم", "عالم")
        };

        const int iterationsPerThread = 100;
        using var startBarrier = new Barrier(cases.Length);
        var failures = new ConcurrentQueue<Exception>();
        var threads = new Thread[cases.Length];

        for (var i = 0; i < cases.Length; i++)
        {
            var testCase = cases[i];
            threads[i] = new Thread(() =>
            {
                try
                {
                    startBarrier.SignalAndWait();

                    for (var iter = 0; iter < iterationsPerThread; iter++)
                    {
                        var (wordBuf, wordManager) = CreateManager(testCase.Text, DefaultFormat, testCase.Locale);
                        wordManager.UpdateCaret(testCase.Caret, 0, toLeft: false);
                        wordManager.FormatSelectionOrWord(HighlightFormat);
                        Assert.Equal(testCase.ExpectedWord, ExtractCharsWithFormat(wordBuf[..], HighlightFormat));

                        var (clauseBuf, clauseManager) = CreateManager(testCase.Text, DefaultFormat, testCase.Locale);
                        clauseManager.UpdateCaret(testCase.Caret, 0, toLeft: false);
                        clauseManager.FormatSelectionOrClause(HighlightFormat);
                        Assert.Equal(testCase.ExpectedClause, ExtractCharsWithFormat(clauseBuf[..], HighlightFormat));
                    }
                }
                catch (Exception ex)
                {
                    failures.Enqueue(ex);
                }
            });
            threads[i].Start();
        }

        foreach (var thread in threads)
            thread.Join();

        Assert.Empty(failures);
    }
}
