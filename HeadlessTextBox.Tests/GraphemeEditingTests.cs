using System.Collections.Concurrent;
using HeadlessTextBox.Editing;
using HeadlessTextBox.Formatting;
using HeadlessTextBox.Positioning;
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
    public void HitTesting_MatchGraphemeIndex_SplitsMultiGraphemeLigatureCluster()
    {
        // Single HarfBuzz ligature cluster [0, 2) spanning 2 graphemes ("fi"): splits evenly at midpoints 5f and 15f.
        ReadOnlySpan<Slice> fiGraphemes = new[] { new Slice(0, 1), new Slice(1, 1) };
        ReadOnlySpan<VisualGlyphQuery.ClusterSpan> fiClusters = new[] { new VisualGlyphQuery.ClusterSpan(0, 2, 0f, 20f) };
        Assert.Equal(0, VisualGlyphQuery.MatchGraphemeIndex(4.9f, 2, fiGraphemes, fiClusters));
        Assert.Equal(1, VisualGlyphQuery.MatchGraphemeIndex(5.1f, 2, fiGraphemes, fiClusters));
        Assert.Equal(1, VisualGlyphQuery.MatchGraphemeIndex(14.9f, 2, fiGraphemes, fiClusters));
        Assert.Equal(2, VisualGlyphQuery.MatchGraphemeIndex(15.1f, 2, fiGraphemes, fiClusters));

        // Single cluster [0, 3) spanning "f" + "i\u0301": splits between the 2 graphemes without returning mid-mark index 2.
        ReadOnlySpan<Slice> fiCombiningGraphemes = new[] { new Slice(0, 1), new Slice(1, 2) };
        ReadOnlySpan<VisualGlyphQuery.ClusterSpan> fiCombiningClusters = new[] { new VisualGlyphQuery.ClusterSpan(0, 3, 0f, 30f) };
        Assert.Equal(0, VisualGlyphQuery.MatchGraphemeIndex(7f, 3, fiCombiningGraphemes, fiCombiningClusters));
        Assert.Equal(1, VisualGlyphQuery.MatchGraphemeIndex(15f, 3, fiCombiningGraphemes, fiCombiningClusters));
        Assert.Equal(3, VisualGlyphQuery.MatchGraphemeIndex(25f, 3, fiCombiningGraphemes, fiCombiningClusters));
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
