using System.Collections.Concurrent;
using HeadlessTextBox.Compositing.Contracts;
using HeadlessTextBox.Editing;
using HeadlessTextBox.Formatting;
using HeadlessTextBox.Positioning;
using HeadlessTextBox.Positioning.LineManaging;
using HeadlessTextBox.Serialization;
using HeadlessTextBox.Tests.Fixtures;
using HeadlessTextBox.Utils;
using Icu;
using Xunit;

namespace HeadlessTextBox.Tests;

[Collection("ICU Collection")]
public class GraphemeEditingTests
{
    private static readonly TestMeasurableFormat DefaultFormat = new(charWidth: 10f);
    private static readonly TestMeasurableFormat AltFormat = new(charWidth: 16f);

    private static TextManager CreateManager(string text, IFormat? format = null, float width = 400f, Locale? locale = null)
    {
        var fmt = format ?? DefaultFormat;
        var tree = text.Length == 0
            ? FormatTree.Empty
            : new FormatTree(new FormatPiece(fmt, text.Length));
        return new TextManager(text, tree, width, locale: locale ?? new Locale("en_US"));
    }

    public static IEnumerable<object[]> GraphemeSequenceCases()
    {
        // Each case: prefix "a", multi-char grapheme, suffix "b"
        yield return new object[] { "a\r\nb", new[] { 0, 1, 3, 4 } };
        yield return new object[] { "a😀b", new[] { 0, 1, 3, 4 } };
        yield return new object[] { "a👍🏽b", new[] { 0, 1, 5, 6 } };
        yield return new object[] { "a👨‍👩‍👧b", new[] { 0, 1, 9, 10 } };
        yield return new object[] { "ae\u0301b", new[] { 0, 1, 3, 4 } };
        yield return new object[] { "a🇺🇸b", new[] { 0, 1, 5, 6 } };
    }

    [Theory]
    [MemberData(nameof(GraphemeSequenceCases))]
    public void NavigationAndSelection_StepByExtendedGraphemeCluster(
        string text,
        int[] expectedBoundaries)
    {
        var manager = CreateManager(text);

        // MoveCaretRight from 0 visits exact grapheme boundaries.
        manager.UpdateCaret(0, 0, toLeft: false);
        var forwardStops = new List<int> { manager.Caret.Start };
        for (var i = 0; i < expectedBoundaries.Length - 1; i++)
        {
            manager.MoveCaretRight();
            forwardStops.Add(manager.Caret.Start);
        }
        // Moving right at end is a no-op.
        manager.MoveCaretRight();
        Assert.Equal(expectedBoundaries, forwardStops);
        Assert.Equal(expectedBoundaries[^1], manager.Caret.Start);

        // MoveCaretLeft from end visits exact grapheme boundaries in reverse.
        var backwardStops = new List<int> { manager.Caret.Start };
        for (var i = 0; i < expectedBoundaries.Length - 1; i++)
        {
            manager.MoveCaretLeft();
            backwardStops.Add(manager.Caret.Start);
        }
        manager.MoveCaretLeft();
        backwardStops.Reverse();
        Assert.Equal(expectedBoundaries, backwardStops);
        Assert.Equal(0, manager.Caret.Start);

        // ExtendCaretRight from 0 extends selection by grapheme.
        for (var i = 1; i < expectedBoundaries.Length; i++)
        {
            manager.ExtendCaretRight();
            Assert.Equal(new Caret(0, expectedBoundaries[i]), manager.Caret);
        }

        // ExtendCaretLeft shrinks selection back by grapheme.
        for (var i = expectedBoundaries.Length - 2; i >= 0; i--)
        {
            manager.ExtendCaretLeft();
            Assert.Equal(new Caret(0, expectedBoundaries[i]), manager.Caret);
        }

        // ExtendCaretLeft from end extends backward (Selection < 0) by grapheme.
        manager.UpdateCaret(text.Length, 0, toLeft: false);
        for (var i = expectedBoundaries.Length - 2; i >= 0; i--)
        {
            manager.ExtendCaretLeft();
            Assert.Equal(new Caret(text.Length, expectedBoundaries[i] - text.Length), manager.Caret);
        }
    }

    [Theory]
    [MemberData(nameof(GraphemeSequenceCases))]
    public void BackspaceAndDelete_RemoveFullGraphemeCluster_AndUndoRedoCleanly(
        string text,
        int[] expectedBoundaries)
    {
        // Backspace from the end removes 'b', then the full multi-char grapheme, then 'a',
        // coalesced cleanly and restored by Undo/Redo.
        var backspaceManager = CreateManager(text);
        backspaceManager.UpdateCaret(text.Length, 0, toLeft: false);

        backspaceManager.Backspace(); // removes 'b'
        Assert.Equal(text[..expectedBoundaries[2]], TextSerializer.Serialize(backspaceManager));
        Assert.Equal(new Caret(expectedBoundaries[2], 0), backspaceManager.Caret);

        backspaceManager.Backspace(); // removes full grapheme
        Assert.Equal("a", TextSerializer.Serialize(backspaceManager));
        Assert.Equal(new Caret(1, 0), backspaceManager.Caret);

        backspaceManager.Backspace(); // removes 'a'
        Assert.Equal(string.Empty, TextSerializer.Serialize(backspaceManager));
        Assert.Equal(new Caret(0, 0), backspaceManager.Caret);

        backspaceManager.Undo();
        Assert.Equal(text, TextSerializer.Serialize(backspaceManager));
        Assert.Equal(new Caret(text.Length, 0), backspaceManager.Caret);

        backspaceManager.Redo();
        Assert.Equal(string.Empty, TextSerializer.Serialize(backspaceManager));
        Assert.Equal(new Caret(0, 0), backspaceManager.Caret);

        // Delete from index 0 removes 'a', then the full multi-char grapheme, then 'b'.
        var deleteManager = CreateManager(text);
        deleteManager.UpdateCaret(0, 0, toLeft: false);

        deleteManager.Delete(); // removes 'a'
        Assert.Equal(text[1..], TextSerializer.Serialize(deleteManager));
        Assert.Equal(new Caret(0, 0), deleteManager.Caret);

        deleteManager.Delete(); // removes full grapheme
        Assert.Equal("b", TextSerializer.Serialize(deleteManager));
        Assert.Equal(new Caret(0, 0), deleteManager.Caret);

        deleteManager.Delete(); // removes 'b'
        Assert.Equal(string.Empty, TextSerializer.Serialize(deleteManager));

        deleteManager.Undo();
        Assert.Equal(text, TextSerializer.Serialize(deleteManager));
        Assert.Equal(new Caret(0, 0), deleteManager.Caret);

        deleteManager.Redo();
        Assert.Equal(string.Empty, TextSerializer.Serialize(deleteManager));
        Assert.Equal(new Caret(0, 0), deleteManager.Caret);
    }

    [Fact]
    public void BackspaceAndDelete_MultiFormatGrapheme_RemovesAllPiecesAndRestoresFormatsOnUndo()
    {
        // Combining mark with split formats: 'e' in DefaultFormat, '\u0301' in AltFormat.
        var manager = CreateManager(string.Empty);
        manager.Insert("e".AsSpan(), DefaultFormat);
        manager.Insert("\u0301".AsSpan(), AltFormat);
        manager.Insert("\r".AsSpan(), DefaultFormat);
        manager.Insert("\n".AsSpan(), AltFormat);
        Assert.Equal("e\u0301\r\n", TextSerializer.Serialize(manager));

        // Backspace at end deletes "\r\n" spanning two formats.
        manager.Backspace();
        Assert.Equal("e\u0301", TextSerializer.Serialize(manager));
        Assert.Equal(new Caret(2, 0), manager.Caret);

        // Backspace again deletes "e\u0301" spanning two formats.
        manager.Backspace();
        Assert.Equal(string.Empty, TextSerializer.Serialize(manager));
        Assert.Equal(new Caret(0, 0), manager.Caret);

        manager.Undo();
        Assert.Equal("e\u0301\r\n", TextSerializer.Serialize(manager));
        Assert.Equal(10f, manager.GetCharRect(0).Width);
        Assert.Equal(16f, manager.GetCharRect(1).Width);

        // Delete from 0 removes "e\u0301" in one step.
        manager.UpdateCaret(0, 0, toLeft: false);
        manager.Delete();
        Assert.Equal("\r\n", TextSerializer.Serialize(manager));
        Assert.Equal(new Caret(0, 0), manager.Caret);
    }

    [Fact]
    public void UpdateCaret_SnapsToGraphemeByDefault_AndRespectsSnapToGraphemeFalse()
    {
        var manager = CreateManager("a👍🏽b\r\nc");
        // Layout: 'a' [0,1), '👍🏽' [1,5), 'b' [5,6), '\r\n' [6,8), 'c' [8,9)

        // Collapsed mid-emoji (both trail surrogate 2 and modifier boundary 3) and mid-CRLF snap backward to grapheme start.
        manager.UpdateCaret(2, 0, toLeft: false);
        Assert.Equal(new Caret(1, 0), manager.Caret);

        manager.UpdateCaret(3, 0, toLeft: false);
        Assert.Equal(new Caret(1, 0), manager.Caret);

        manager.UpdateCaret(7, 0, toLeft: false);
        Assert.Equal(new Caret(6, 0), manager.Caret);

        // Forward selection spanning inside emoji expands outward to [1, 5).
        manager.UpdateCaret(2, 2, toLeft: false);
        Assert.Equal(new Caret(1, 4), manager.Caret);

        // Backward selection spanning inside emoji and CRLF expands outward while preserving RTL direction.
        manager.UpdateCaret(7, 4, toLeft: true); // raw [3, 7) -> [1, 8) -> Caret(8, -7)
        Assert.Equal(new Caret(8, -7), manager.Caret);

        // Explicit snapToGrapheme: false permits exact mid-cluster and mid-CRLF indices,
        // and MoveCaretLeft from an unsnapped trail-surrogate index steps to the enclosing grapheme start.
        manager.UpdateCaret(2, 0, toLeft: false, snapToGrapheme: false);
        Assert.Equal(new Caret(2, 0), manager.Caret);
        manager.MoveCaretLeft();
        Assert.Equal(new Caret(1, 0), manager.Caret);

        manager.UpdateCaret(3, 0, toLeft: false, snapToGrapheme: false);
        Assert.Equal(new Caret(3, 0), manager.Caret);

        manager.UpdateCaret(7, 0, toLeft: false, snapToGrapheme: false);
        Assert.Equal(new Caret(7, 0), manager.Caret);
    }

    [Fact]
    public void HitTesting_GetIndexAt_SnapsToGraphemesForMeasurableFormat_AndSplitsLigaturesForFontFormat()
    {
        // MeasurableFormat: "a👍🏽b" -> 'a' [0,1) width 10, '👍🏽' [1,5) width 40 (x: 10..50), 'b' [5,6) width 10 (x: 50..60)
        var measurable = CreateManager("a👍🏽b");
        Assert.Equal(0, measurable.GetIndexAt(2f, 5f));
        Assert.Equal(1, measurable.GetIndexAt(8f, 5f));
        Assert.Equal(1, measurable.GetIndexAt(25f, 5f)); // left half of emoji (midX = 30)
        Assert.Equal(5, measurable.GetIndexAt(35f, 5f)); // right half of emoji -> skips mid-cluster indices 2,3,4
        Assert.Equal(6, measurable.GetIndexAt(58f, 5f));

        // MeasurableFormat ZWJ: "x👨‍👩‍👧y" -> 'x' [0,1), '👨‍👩‍👧' [1,9) width 80 (x: 10..90, midX=50), 'y' [9,10)
        var zwj = CreateManager("x👨‍👩‍👧y");
        Assert.Equal(1, zwj.GetIndexAt(30f, 5f));
        Assert.Equal(9, zwj.GetIndexAt(65f, 5f));

        // FontFormat with LiberationSans-Regular.ttf: "fi" keeps 'f' and 'i' as 2 graphemes for caret & hit-testing,
        // while combining marks "a\u0301e\u0301" keep each base+mark pair atomic during hit-testing.
        using var fontFormat = new TestFontFormat(fontSize: 20);
        var fontManager = CreateManager("fi", fontFormat);

        var fEndX = fontManager.GetCharRect(1).X;
        var fiEndX = fontManager.GetCharRect(2).X;
        Assert.True(fEndX > 0f && fiEndX > fEndX);
        Assert.Equal(0, fontManager.GetIndexAt(0.1f, 5f));
        Assert.Equal(1, fontManager.GetIndexAt(fEndX, 5f));
        Assert.Equal(2, fontManager.GetIndexAt(fiEndX - 0.1f, 5f));

        fontManager.UpdateCaret(0, 0, toLeft: false);
        fontManager.MoveCaretRight();
        Assert.Equal(new Caret(1, 0), fontManager.Caret);

        fontManager.Backspace();
        Assert.Equal("i", TextSerializer.Serialize(fontManager));

        var combiningFont = CreateManager("a\u0301e\u0301", fontFormat);
        var firstClusterEndX = combiningFont.GetCharRect(2).X;
        var totalFontWidth = combiningFont.GetCharRect(4).X;
        Assert.Equal(0, combiningFont.GetIndexAt(0.1f, 5f));
        Assert.Equal(2, combiningFont.GetIndexAt(firstClusterEndX, 5f));
        Assert.Equal(4, combiningFont.GetIndexAt(totalFontWidth - 0.1f, 5f));
    }

    [Fact]
    public void HitTesting_GetIndexInLine_SplitsMultiGraphemeLigatureCluster_AndStraddlingGroups()
    {
        var locale = new Locale("en_US");
        const int scale = LayoutScale.Factor;

        // Single HarfBuzz ligature cluster [0, 2) spanning 2 graphemes ("fi"): splits evenly at midpoints 5f and 15f.
        var fiBuffer = new SourceBuffer("fi", new FormatTree(new FormatPiece(DefaultFormat, 2)));
        ReadOnlySpan<LineGlyph> fiGlyphs = new[] { new LineGlyph(1, 0, 0, 0, 0) };
        Assert.Equal(0, VisualGlyphQuery.GetIndexInLine(fiGlyphs, 2, 20f, scale, 0, fiBuffer, locale, 4.9f));
        Assert.Equal(1, VisualGlyphQuery.GetIndexInLine(fiGlyphs, 2, 20f, scale, 0, fiBuffer, locale, 5.1f));
        Assert.Equal(1, VisualGlyphQuery.GetIndexInLine(fiGlyphs, 2, 20f, scale, 0, fiBuffer, locale, 14.9f));
        Assert.Equal(2, VisualGlyphQuery.GetIndexInLine(fiGlyphs, 2, 20f, scale, 0, fiBuffer, locale, 15.1f));

        // Single cluster [0, 3) spanning "f" + "i\u0301": splits between the 2 graphemes without returning mid-mark index 2.
        var fiCombiningBuffer = new SourceBuffer("fi\u0301", new FormatTree(new FormatPiece(DefaultFormat, 3)));
        ReadOnlySpan<LineGlyph> fiCombiningGlyphs = new[] { new LineGlyph(1, 0, 0, 0, 0) };
        Assert.Equal(0, VisualGlyphQuery.GetIndexInLine(fiCombiningGlyphs, 3, 30f, scale, 0, fiCombiningBuffer, locale, 7f));
        Assert.Equal(1, VisualGlyphQuery.GetIndexInLine(fiCombiningGlyphs, 3, 30f, scale, 0, fiCombiningBuffer, locale, 15f));
        Assert.Equal(3, VisualGlyphQuery.GetIndexInLine(fiCombiningGlyphs, 3, 30f, scale, 0, fiCombiningBuffer, locale, 25f));

        // Straddling group: grapheme "e\u0301" [0, 2) + "x" [2, 3) vs clusters [0, 1) (0..10) + [1, 3) (10..30).
        // Merging aligns the full [0, 3) span across both clusters into 2 graphemes ("e\u0301" and "x") at midpoints 7.5f and 22.5f.
        var straddleBuffer = new SourceBuffer("e\u0301x", new FormatTree(new FormatPiece(DefaultFormat, 3)));
        ReadOnlySpan<LineGlyph> straddleGlyphs = new[]
        {
            new LineGlyph(1, 0, 0, 0, 0),
            new LineGlyph(2, 1, 10 * scale, 0, 0)
        };
        Assert.Equal(0, VisualGlyphQuery.GetIndexInLine(straddleGlyphs, 3, 30f, scale, 0, straddleBuffer, locale, 7.4f));
        Assert.Equal(2, VisualGlyphQuery.GetIndexInLine(straddleGlyphs, 3, 30f, scale, 0, straddleBuffer, locale, 7.6f));
        Assert.Equal(2, VisualGlyphQuery.GetIndexInLine(straddleGlyphs, 3, 30f, scale, 0, straddleBuffer, locale, 22.4f));
        Assert.Equal(3, VisualGlyphQuery.GetIndexInLine(straddleGlyphs, 3, 30f, scale, 0, straddleBuffer, locale, 22.6f));

        // Leading zero-glyph cluster [0, 1) before first glyph at cluster 1 (x = 5..15): hits <= 5 snap to 0, > 5 hit cluster [1, 2).
        var leadingZeroGlyphBuffer = new SourceBuffer("ab", new FormatTree(new FormatPiece(DefaultFormat, 2)));
        ReadOnlySpan<LineGlyph> leadingZeroGlyphs = new[] { new LineGlyph(1, 1, 5 * scale, 0, 0) };
        Assert.Equal(0, VisualGlyphQuery.GetIndexInLine(leadingZeroGlyphs, 2, 15f, scale, 0, leadingZeroGlyphBuffer, locale, 0f));
        Assert.Equal(0, VisualGlyphQuery.GetIndexInLine(leadingZeroGlyphs, 2, 15f, scale, 0, leadingZeroGlyphBuffer, locale, 5f));
        Assert.Equal(1, VisualGlyphQuery.GetIndexInLine(leadingZeroGlyphs, 2, 15f, scale, 0, leadingZeroGlyphBuffer, locale, 9.9f));
        Assert.Equal(2, VisualGlyphQuery.GetIndexInLine(leadingZeroGlyphs, 2, 15f, scale, 0, leadingZeroGlyphBuffer, locale, 10.1f));

        // Zero-width cluster [1, 2) at x = 10 surrounded by [0, 1) (0..10) and [2, 3) (10..20).
        var zeroWidthBuffer = new SourceBuffer("abc", new FormatTree(new FormatPiece(DefaultFormat, 3)));
        ReadOnlySpan<LineGlyph> zeroWidthGlyphs = new[]
        {
            new LineGlyph(1, 0, 0, 0, 0),
            new LineGlyph(2, 1, 10 * scale, 0, 0),
            new LineGlyph(3, 2, 10 * scale, 0, 0)
        };
        Assert.Equal(0, VisualGlyphQuery.GetIndexInLine(zeroWidthGlyphs, 3, 20f, scale, 0, zeroWidthBuffer, locale, -5f));
        Assert.Equal(1, VisualGlyphQuery.GetIndexInLine(zeroWidthGlyphs, 3, 20f, scale, 0, zeroWidthBuffer, locale, 10f));
        Assert.Equal(3, VisualGlyphQuery.GetIndexInLine(zeroWidthGlyphs, 3, 20f, scale, 0, zeroWidthBuffer, locale, 25f));
    }

    [Fact]
    public void HitTesting_GetIndexAt_HandlesCombiningMarksCrLfFlagsFragmentedPiecesChunksAndLongLines()
    {
        var locale = new Locale("en_US");

        // 1. ASCII char adjacent to combining mark ('a' + "e\u0301" + 'b') and format-split 'e' + '\u0301'.
        var markManager = CreateManager("ae\u0301b");
        Assert.Equal(0, markManager.GetIndexAt(4f, 5f));
        Assert.Equal(1, markManager.GetIndexAt(6f, 5f));  // right half of 'a' -> boundary 1
        Assert.Equal(1, markManager.GetIndexAt(19f, 5f)); // left half of "e\u0301" [1,3) -> 1
        Assert.Equal(3, markManager.GetIndexAt(21f, 5f)); // right half of "e\u0301" -> 3
        Assert.Equal(3, markManager.GetIndexAt(34f, 5f)); // left half of 'b' -> 3
        Assert.Equal(4, markManager.GetIndexAt(36f, 5f)); // right half of 'b' -> 4

        var splitMarkManager = CreateManager(string.Empty);
        splitMarkManager.Insert("e".AsSpan(), DefaultFormat);
        splitMarkManager.Insert("\u0301".AsSpan(), AltFormat);
        // 'e' width 10 + '\u0301' width 16 = 26, midpoint 13.
        Assert.Equal(0, splitMarkManager.GetIndexAt(12.9f, 5f));
        Assert.Equal(2, splitMarkManager.GetIndexAt(13.1f, 5f));

        // 2. "\r\n", standalone "\r", and "\n" line breaks keep VisibleCharLength intact and hit-test cleanly.
        var crlfManager = CreateManager("ab\r\ncd\ref\ngh");
        Assert.Equal(0, crlfManager.GetIndexAt(-10f, 5f));
        Assert.Equal(2, crlfManager.GetIndexAt(100f, 5f));
        Assert.Equal(4, crlfManager.GetIndexAt(-10f, 25f));
        Assert.Equal(6, crlfManager.GetIndexAt(100f, 25f));
        Assert.Equal(7, crlfManager.GetIndexAt(-10f, 45f));
        Assert.Equal(9, crlfManager.GetIndexAt(100f, 45f));
        Assert.Equal(10, crlfManager.GetIndexAt(-10f, 65f));
        Assert.Equal(12, crlfManager.GetIndexAt(100f, 65f));

        // 3. Regional Indicator parity: "🇺🇸🇺🇸🇺🇸" (three 4-char flags = 12 chars) must preserve pair grouping.
        var flagsManager = CreateManager("🇺🇸🇺🇸🇺🇸");
        Assert.Equal(0, flagsManager.GetIndexAt(19f, 5f));
        Assert.Equal(4, flagsManager.GetIndexAt(21f, 5f));
        Assert.Equal(4, flagsManager.GetIndexAt(59f, 5f));
        Assert.Equal(8, flagsManager.GetIndexAt(61f, 5f));
        Assert.Equal(8, flagsManager.GetIndexAt(99f, 5f));
        Assert.Equal(12, flagsManager.GetIndexAt(101f, 5f));

        // Also test synthetic "\r\n" inside GetIndexInLine directly so UAX #29 GB3 (CR x LF) is exercised inside VisibleCharLength.
        var syntheticCrlfBuffer = new SourceBuffer("a\r\nb", new FormatTree(new FormatPiece(DefaultFormat, 4)));
        ReadOnlySpan<LineGlyph> syntheticCrlfGlyphs = new[]
        {
            new LineGlyph(1, 0, 0, 0, 0),
            new LineGlyph(2, 1, 10 * LayoutScale.Factor, 0, 0),
            new LineGlyph(3, 2, 20 * LayoutScale.Factor, 0, 0),
            new LineGlyph(4, 3, 30 * LayoutScale.Factor, 0, 0)
        };
        Assert.Equal(1, VisualGlyphQuery.GetIndexInLine(syntheticCrlfGlyphs, 4, 40f, LayoutScale.Factor, 0, syntheticCrlfBuffer, locale, 19.9f));
        Assert.Equal(3, VisualGlyphQuery.GetIndexInLine(syntheticCrlfGlyphs, 4, 40f, LayoutScale.Factor, 0, syntheticCrlfBuffer, locale, 20.1f));

        // 4. Piece-table fragmented document (> 256 chars, non-contiguous pieces) exercising both ASCII fast path and ArrayPool slow path.
        var fragmented = CreateManager(new string('x', 300), width: 10_000f);
        fragmented.UpdateCaret(150, 0, toLeft: false);
        fragmented.Insert("e\u0301".AsSpan(), DefaultFormat); // splits original piece into Original + Add + Original on one 302-char visual line
        Assert.Equal(0, fragmented.GetIndexAt(1f, 5f));
        Assert.Equal(149, fragmented.GetIndexAt(1494f, 5f));
        Assert.Equal(150, fragmented.GetIndexAt(1509f, 5f)); // left half of "e\u0301" [150, 152) (x: 1500..1520)
        Assert.Equal(152, fragmented.GetIndexAt(1511f, 5f)); // right half of "e\u0301" -> skips 151
        Assert.Equal(153, fragmented.GetIndexAt(1526f, 5f));

        // 5. Cross 65,536-char TextAddBuffer chunk boundary on a single visual line (both ASCII and non-ASCII hits).
        var chunkManager = CreateManager(string.Empty, width: 1_000_000f);
        chunkManager.Paste(new string('a', 65_530).AsSpan(), DefaultFormat);
        chunkManager.Paste("bcde\u0301fg".AsSpan(), DefaultFormat); // forces new chunk starting at 65,530
        var lastLineStart = 65_530;
        Assert.Equal(lastLineStart + 1, chunkManager.GetIndexAt((lastLineStart + 1) * 10f - 1f, 5f));
        Assert.Equal(lastLineStart + 3, chunkManager.GetIndexAt((lastLineStart + 4) * 10f, 5f)); // midpoint of "e\u0301" [3,5) -> left half
        Assert.Equal(lastLineStart + 5, chunkManager.GetIndexAt((lastLineStart + 4) * 10f + 1f, 5f)); // right half

        // 6. Mismatched SourceBuffer bounds fail loudly.
        var markDoc = Document.Build(400f, markManager.Storage, locale);
        var shortBuffer = new SourceBuffer("hi", new FormatTree(new FormatPiece(DefaultFormat, 2)));
        Assert.Throws<ArgumentOutOfRangeException>("storage", () =>
            VisualGlyphQuery.GetIndexAt(markDoc, shortBuffer, locale, 5f, 5f));
    }

    [Fact]
    public void WordAndCharacterBreakers_InterleavedSameThreadAndConcurrentThreads_StayIsolated()
    {
        // Regression test ensuring CharacterBreakerManager and WordBreakerManager use distinct IcuThreadCache slots.
        var manager = CreateManager("hello 👍🏽 world");
        manager.UpdateCaret(2, 0, toLeft: false);
        manager.FormatSelectionOrWord(AltFormat);
        Assert.Equal("hello", ExtractCharsWithFormat(manager, AltFormat));

        manager.UpdateCaret(6, 0, toLeft: false);
        manager.MoveCaretRight();
        Assert.Equal(new Caret(10, 0), manager.Caret);

        manager.UpdateCaret(12, 0, toLeft: false);
        manager.FormatSelectionOrWord(AltFormat);
        Assert.Equal("helloworld", ExtractCharsWithFormat(manager, AltFormat));

        manager.UpdateCaret(10, 0, toLeft: false);
        manager.Backspace();
        Assert.Equal("hello  world", TextSerializer.Serialize(manager));

        // Multi-threaded concurrent stress across both breakers.
        const int threadCount = 6;
        using var barrier = new Barrier(threadCount);
        var failures = new ConcurrentQueue<Exception>();
        var threads = new Thread[threadCount];

        for (var i = 0; i < threadCount; i++)
        {
            threads[i] = new Thread(() =>
            {
                try
                {
                    barrier.SignalAndWait();
                    for (var iter = 0; iter < 50; iter++)
                    {
                        var m = CreateManager("alpha 👨‍👩‍👧 beta");
                        m.UpdateCaret(2, 0, toLeft: false);
                        m.FormatSelectionOrWord(AltFormat);
                        Assert.Equal("alpha", ExtractCharsWithFormat(m, AltFormat));

                        m.UpdateCaret(6, 0, toLeft: false);
                        m.MoveCaretRight();
                        Assert.Equal(14, m.Caret.Start);
                        m.Backspace();
                        Assert.Equal("alpha  beta", TextSerializer.Serialize(m));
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

    private static string ExtractCharsWithFormat(TextManager manager, IFormat target)
    {
        var text = TextSerializer.Serialize(manager);
        var chars = new List<char>();
        var pos = 0;
        using var enumerator = manager.Storage.SliceEnumerateFormatPieces(0, manager.Storage.Length);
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
}
