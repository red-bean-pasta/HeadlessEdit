using System.Collections.Concurrent;
using HeadlessEdit.Compositing.Contracts;
using HeadlessEdit.Editing;
using HeadlessEdit.Formatting;
using HeadlessEdit.Positioning;
using HeadlessEdit.Positioning.LineManaging;
using HeadlessEdit.Serialization;
using HeadlessEdit.Tests.Fixtures;
using HeadlessEdit.TextStoring;
using HeadlessEdit.Utils;
using Icu;
using Xunit;

namespace HeadlessEdit.Tests;

[Collection("ICU Collection")]
public class GraphemeEditingTests
{
    private static readonly TestMeasurableFormat DefaultFormat = new(charWidth: 10f);
    private static readonly TestMeasurableFormat AltFormat = new(charWidth: 16f);

    private static (SourceBuffer Buffer, TextManager Manager) CreateManager(
        string text,
        IFormat? format = null,
        Locale? locale = null)
    {
        var fmt = format ?? DefaultFormat;
        var tree = text.Length == 0
            ? FormatTree.Empty
            : new FormatTree(new FormatPiece(fmt, text.Length));
        var buffer = new SourceBuffer(text, tree);
        var manager = new TextManager(buffer, locale: locale ?? new Locale("en_US"));
        return (buffer, manager);
    }

    private static TextBox CreateBox(string text, IFormat? format = null, float width = 400f, Locale? locale = null)
    {
        var fmt = format ?? DefaultFormat;
        var tree = text.Length == 0
            ? FormatTree.Empty
            : new FormatTree(new FormatPiece(fmt, text.Length));
        return new TextBox(0f, 0f, width, 400f, text, tree, locale: locale ?? new Locale("en_US"));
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
        var (buffer, manager) = CreateManager(text);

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
        var (backspaceBuffer, backspaceManager) = CreateManager(text);
        backspaceManager.UpdateCaret(text.Length, 0, toLeft: false);

        backspaceManager.Backspace(); // removes 'b'
        Assert.Equal(text[..expectedBoundaries[2]], TextSerializer.Serialize(backspaceBuffer));
        Assert.Equal(new Caret(expectedBoundaries[2], 0), backspaceManager.Caret);

        backspaceManager.Backspace(); // removes full grapheme
        Assert.Equal("a", TextSerializer.Serialize(backspaceBuffer));
        Assert.Equal(new Caret(1, 0), backspaceManager.Caret);

        backspaceManager.Backspace(); // removes 'a'
        Assert.Equal(string.Empty, TextSerializer.Serialize(backspaceBuffer));
        Assert.Equal(new Caret(0, 0), backspaceManager.Caret);

        backspaceManager.Undo();
        Assert.Equal(text, TextSerializer.Serialize(backspaceBuffer));
        Assert.Equal(new Caret(text.Length, 0), backspaceManager.Caret);

        backspaceManager.Redo();
        Assert.Equal(string.Empty, TextSerializer.Serialize(backspaceBuffer));
        Assert.Equal(new Caret(0, 0), backspaceManager.Caret);

        // Delete from index 0 removes 'a', then the full multi-char grapheme, then 'b'.
        var (deleteBuffer, deleteManager) = CreateManager(text);
        deleteManager.UpdateCaret(0, 0, toLeft: false);

        deleteManager.Delete(); // removes 'a'
        Assert.Equal(text[1..], TextSerializer.Serialize(deleteBuffer));
        Assert.Equal(new Caret(0, 0), deleteManager.Caret);

        deleteManager.Delete(); // removes full grapheme
        Assert.Equal("b", TextSerializer.Serialize(deleteBuffer));
        Assert.Equal(new Caret(0, 0), deleteManager.Caret);

        deleteManager.Delete(); // removes 'b'
        Assert.Equal(string.Empty, TextSerializer.Serialize(deleteBuffer));

        deleteManager.Undo();
        Assert.Equal(text, TextSerializer.Serialize(deleteBuffer));
        Assert.Equal(new Caret(0, 0), deleteManager.Caret);

        deleteManager.Redo();
        Assert.Equal(string.Empty, TextSerializer.Serialize(deleteBuffer));
        Assert.Equal(new Caret(0, 0), deleteManager.Caret);
    }

    [Fact]
    public void BackspaceAndDelete_MultiFormatGrapheme_RemovesAllPiecesAndRestoresFormatsOnUndo()
    {
        // Combining mark with split formats: 'e' in DefaultFormat, '\u0301' in AltFormat.
        var box = CreateBox(string.Empty);
        box.Buffer.Insert("e".AsSpan(), DefaultFormat);
        box.Buffer.Insert("\u0301".AsSpan(), AltFormat);
        box.Buffer.Insert("\r".AsSpan(), DefaultFormat);
        box.Buffer.Insert("\n".AsSpan(), AltFormat);
        Assert.Equal("e\u0301\r\n", TextSerializer.Serialize(box.Content));

        // Backspace at end deletes "\r\n" spanning two formats.
        box.Buffer.Backspace();
        Assert.Equal("e\u0301", TextSerializer.Serialize(box.Content));
        Assert.Equal(new Caret(2, 0), box.Caret);

        // Backspace again deletes "e\u0301" spanning two formats.
        box.Buffer.Backspace();
        Assert.Equal(string.Empty, TextSerializer.Serialize(box.Content));
        Assert.Equal(new Caret(0, 0), box.Caret);

        box.Buffer.Undo();
        Assert.Equal("e\u0301\r\n", TextSerializer.Serialize(box.Content));
        Assert.Equal(10f, box.GetVisibleCharRect(0).Width);
        Assert.Equal(16f, box.GetVisibleCharRect(1).Width);

        // Delete from 0 removes "e\u0301" in one step.
        box.Buffer.UpdateCaret(0, 0, toLeft: false);
        box.Buffer.Delete();
        Assert.Equal("\r\n", TextSerializer.Serialize(box.Content));
        Assert.Equal(new Caret(0, 0), box.Caret);
    }

    [Fact]
    public void UpdateCaret_SnapsToGraphemeByDefault_AndRespectsSnapToGraphemeFalse()
    {
        var (buffer, manager) = CreateManager("a👍🏽b\r\nc");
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
        var measurable = CreateBox("a👍🏽b");
        Assert.Equal(0, measurable.GetIndexAt(2f, 5f));
        Assert.Equal(1, measurable.GetIndexAt(8f, 5f));
        Assert.Equal(1, measurable.GetIndexAt(25f, 5f)); // left half of emoji (midX = 30)
        Assert.Equal(5, measurable.GetIndexAt(35f, 5f)); // right half of emoji -> skips mid-cluster indices 2,3,4
        Assert.Equal(6, measurable.GetIndexAt(58f, 5f));

        // MeasurableFormat ZWJ: "x👨‍👩‍👧y" -> 'x' [0,1), '👨‍👩‍👧' [1,9) width 80 (x: 10..90, midX=50), 'y' [9,10)
        var zwj = CreateBox("x👨‍👩‍👧y");
        Assert.Equal(1, zwj.GetIndexAt(30f, 5f));
        Assert.Equal(9, zwj.GetIndexAt(65f, 5f));

        // FontFormat with LiberationSans-Regular.ttf: "fi" keeps 'f' and 'i' as 2 graphemes for caret & hit-testing,
        // while combining marks "a\u0301e\u0301" keep each base+mark pair atomic during hit-testing.
        using var fontFormat = new TestFontFormat(fontSize: 20);
        var fontBox = CreateBox("fi", fontFormat);

        var fEndX = fontBox.GetVisibleCharRect(1).X;
        var fiEndX = fontBox.GetVisibleCharRect(2).X;
        Assert.True(fEndX > 0f && fiEndX > fEndX);
        Assert.Equal(0, fontBox.GetIndexAt(0.1f, 5f));
        Assert.Equal(1, fontBox.GetIndexAt(fEndX, 5f));
        Assert.Equal(2, fontBox.GetIndexAt(fiEndX - 0.1f, 5f));

        fontBox.Buffer.UpdateCaret(0, 0, toLeft: false);
        fontBox.Buffer.MoveCaretRight();
        Assert.Equal(new Caret(1, 0), fontBox.Caret);

        fontBox.Buffer.Backspace();
        Assert.Equal("i", TextSerializer.Serialize(fontBox.Content));

        var combiningFont = CreateBox("a\u0301e\u0301", fontFormat);
        var firstClusterEndX = combiningFont.GetVisibleCharRect(2).X;
        var totalFontWidth = combiningFont.GetVisibleCharRect(4).X;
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
        var markBox = CreateBox("ae\u0301b");
        Assert.Equal(0, markBox.GetIndexAt(4f, 5f));
        Assert.Equal(1, markBox.GetIndexAt(6f, 5f));  // right half of 'a' -> boundary 1
        Assert.Equal(1, markBox.GetIndexAt(19f, 5f)); // left half of "e\u0301" [1,3) -> 1
        Assert.Equal(3, markBox.GetIndexAt(21f, 5f)); // right half of "e\u0301" -> 3
        Assert.Equal(3, markBox.GetIndexAt(34f, 5f)); // left half of 'b' -> 3
        Assert.Equal(4, markBox.GetIndexAt(36f, 5f)); // right half of 'b' -> 4

        var splitMarkBox = CreateBox(string.Empty);
        splitMarkBox.Buffer.Insert("e".AsSpan(), DefaultFormat);
        splitMarkBox.Buffer.Insert("\u0301".AsSpan(), AltFormat);
        // 'e' width 10 + '\u0301' width 16 = 26, midpoint 13.
        Assert.Equal(0, splitMarkBox.GetIndexAt(12.9f, 5f));
        Assert.Equal(2, splitMarkBox.GetIndexAt(13.1f, 5f));

        // 2. "\r\n", standalone "\r", and "\n" line breaks keep VisibleCharLength intact and hit-test cleanly.
        var crlfBox = CreateBox("ab\r\ncd\ref\ngh");
        Assert.Equal(0, crlfBox.GetIndexAt(-10f, 5f));
        Assert.Equal(2, crlfBox.GetIndexAt(100f, 5f));
        Assert.Equal(4, crlfBox.GetIndexAt(-10f, 25f));
        Assert.Equal(6, crlfBox.GetIndexAt(100f, 25f));
        Assert.Equal(7, crlfBox.GetIndexAt(-10f, 45f));
        Assert.Equal(9, crlfBox.GetIndexAt(100f, 45f));
        Assert.Equal(10, crlfBox.GetIndexAt(-10f, 65f));
        Assert.Equal(12, crlfBox.GetIndexAt(100f, 65f));

        // 3. Regional Indicator parity: "🇺🇸🇺🇸🇺🇸" (three 4-char flags = 12 chars) must preserve pair grouping.
        var flagsBox = CreateBox("🇺🇸🇺🇸🇺🇸");
        Assert.Equal(0, flagsBox.GetIndexAt(19f, 5f));
        Assert.Equal(4, flagsBox.GetIndexAt(21f, 5f));
        Assert.Equal(4, flagsBox.GetIndexAt(59f, 5f));
        Assert.Equal(8, flagsBox.GetIndexAt(61f, 5f));
        Assert.Equal(8, flagsBox.GetIndexAt(99f, 5f));
        Assert.Equal(12, flagsBox.GetIndexAt(101f, 5f));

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
        var fragmented = CreateBox(new string('x', 300), width: 10_000f);
        fragmented.Buffer.UpdateCaret(150, 0, toLeft: false);
        fragmented.Buffer.Insert("e\u0301".AsSpan(), DefaultFormat); // splits original piece into Original + Add + Original on one 302-char visual line
        Assert.Equal(0, fragmented.GetIndexAt(1f, 5f));
        Assert.Equal(149, fragmented.GetIndexAt(1494f, 5f));
        Assert.Equal(150, fragmented.GetIndexAt(1509f, 5f)); // left half of "e\u0301" [150, 152) (x: 1500..1520)
        Assert.Equal(152, fragmented.GetIndexAt(1511f, 5f)); // right half of "e\u0301" -> skips 151
        Assert.Equal(153, fragmented.GetIndexAt(1526f, 5f));

        // 5. Cross a TextAddBuffer chunk boundary on a single visual line (both ASCII and non-ASCII hits).
        var chunkBox = CreateBox(string.Empty, width: 1_000_000f);
        const int lastLineStart = TextAddBuffer.DefaultChunkSize - 6;
        chunkBox.Buffer.Paste(new string('a', lastLineStart).AsSpan(), DefaultFormat);
        chunkBox.Buffer.Paste("bcde\u0301fg".AsSpan(), DefaultFormat); // too long for the six slots left in the first chunk
        Assert.Equal(lastLineStart + 1, chunkBox.GetIndexAt((lastLineStart + 1) * 10f - 1f, 5f));
        Assert.Equal(lastLineStart + 3, chunkBox.GetIndexAt((lastLineStart + 4) * 10f, 5f)); // midpoint of "e\u0301" [3,5) -> left half
        Assert.Equal(lastLineStart + 5, chunkBox.GetIndexAt((lastLineStart + 4) * 10f + 1f, 5f)); // right half

        // 6. Mismatched SourceBuffer bounds fail loudly.
        var markDoc = new Document(400f, new SourceBuffer("ae\u0301b", new FormatTree(new FormatPiece(DefaultFormat, 4))), locale);
        var shortBuffer = new SourceBuffer("hi", new FormatTree(new FormatPiece(DefaultFormat, 2)));
        Assert.Throws<ArgumentOutOfRangeException>("storage", () =>
        {
            using var lines = markDoc.EnumerateLines(0, 0);
            Assert.True(lines.MoveNext());
            VisualGlyphQuery.GetIndexAt(lines.Current, shortBuffer, locale, 5f);
        });
    }

    [Fact]
    public void WordAndCharacterBreakers_InterleavedSameThreadAndConcurrentThreads_StayIsolated()
    {
        // Regression test ensuring CharacterBreakerManager and WordBreakerManager use distinct IcuThreadCache slots.
        var (buffer, manager) = CreateManager("hello 👍🏽 world");
        manager.UpdateCaret(2, 0, toLeft: false);
        manager.FormatSelectionOrWord(AltFormat);
        Assert.Equal("hello", ExtractCharsWithFormat(buffer, AltFormat));

        manager.UpdateCaret(6, 0, toLeft: false);
        manager.MoveCaretRight();
        Assert.Equal(new Caret(10, 0), manager.Caret);

        manager.UpdateCaret(12, 0, toLeft: false);
        manager.FormatSelectionOrWord(AltFormat);
        Assert.Equal("helloworld", ExtractCharsWithFormat(buffer, AltFormat));

        manager.UpdateCaret(10, 0, toLeft: false);
        manager.Backspace();
        Assert.Equal("hello  world", TextSerializer.Serialize(buffer));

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
                        var (b, m) = CreateManager("alpha 👨‍👩‍👧 beta");
                        m.UpdateCaret(2, 0, toLeft: false);
                        m.FormatSelectionOrWord(AltFormat);
                        Assert.Equal("alpha", ExtractCharsWithFormat(b, AltFormat));

                        m.UpdateCaret(6, 0, toLeft: false);
                        m.MoveCaretRight();
                        Assert.Equal(14, m.Caret.Start);
                        m.Backspace();
                        Assert.Equal("alpha  beta", TextSerializer.Serialize(b));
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

    private static string ExtractCharsWithFormat(SourceBuffer buffer, IFormat target)
    {
        var text = TextSerializer.Serialize(buffer);
        var chars = new List<char>();
        var pos = 0;
        using var enumerator = buffer.SliceEnumerateFormatPieces(0, buffer.Length);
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
