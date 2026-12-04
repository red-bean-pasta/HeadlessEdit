using HeadlessTextBox.Compositing.Contracts;
using HeadlessTextBox.Formatting;
using HeadlessTextBox.Positioning;
using HeadlessTextBox.Serialization;
using HeadlessTextBox.Storage.WeightedTree;
using HeadlessTextBox.Tests.Fixtures;
using HeadlessTextBox.TextSegmentation;
using Icu;
using Xunit;

namespace HeadlessTextBox.Tests;

[Collection("ICU Collection")]
public class OwnershipAndSegmentationTests
{
    private static readonly TestMeasurableFormat DefaultFormat = new(charWidth: 10f);
    private static readonly TestMeasurableFormat AltFormat = new(charWidth: 16f);

    [Fact]
    public void SourceBuffer_Events_FireInOrderAndSuppressNoOps()
    {
        var buffer = new SourceBuffer();

        var events = new List<string>();
        buffer.TextInserted += (start, length) =>
            events.Add($"Insert({start},{length}):len={buffer.Length}");
        buffer.TextRemoved += (start, length) =>
            events.Add($"Remove({start},{length}):len={buffer.Length}");
        buffer.FormatChanged += (start, length) =>
            events.Add($"Format({start},{length}):len={buffer.Length}");

        // Empty operations never emit events.
        buffer.Insert(0, ReadOnlySpan<char>.Empty, DefaultFormat);
        buffer.Insert(0, ReadOnlySpan<char>.Empty, ReadOnlySpan<FormatPiece>.Empty);
        buffer.Remove(0, 0);
        buffer.ChangeFormat(0, 0, DefaultFormat);
        Assert.Empty(events);

        // Primitive inserts across piece splits
        buffer.Insert(0, "Hello".AsSpan(), DefaultFormat);
        buffer.Insert(5, " World".AsSpan());
        buffer.Insert(5, ",".AsSpan(), new FormatPiece[] { new(AltFormat, 1) }.AsSpan());
        Assert.Equal("Hello, World", TextSerializer.Serialize(buffer));
        Assert.Equal("Hello, World", TextSerializer.Serialize(buffer[..]));

        // ChangeFormat & Remove
        buffer.ChangeFormat(0, 5, AltFormat);
        buffer.Remove(5, 2); // removes ", " -> "HelloWorld"
        Assert.Equal("HelloWorld", TextSerializer.Serialize(buffer));

        // Replace emits TextRemoved in post-remove pre-insert state, then TextInserted.
        buffer.Replace(5, 5, "!".AsSpan(), new FormatPiece[] { new(DefaultFormat, 1) });
        Assert.Equal("Hello!", TextSerializer.Serialize(buffer));

        // Invalid Replace fails before mutating or emitting any events.
        var countBeforeError = events.Count;
        Assert.Throws<Utils.AssertException.AssertFailedException>(() =>
            buffer.Replace(0, 2, "AB".AsSpan(), new FormatPiece[] { new(DefaultFormat, 1) }));
        Assert.Equal(countBeforeError, events.Count);
        Assert.Equal("Hello!", TextSerializer.Serialize(buffer));

        Assert.Equal(
            new[]
            {
                "Insert(0,5):len=5",
                "Insert(5,6):len=11",
                "Insert(5,1):len=12",
                "Format(0,5):len=12",
                "Remove(5,2):len=10",
                "Remove(5,5):len=5",
                "Insert(5,1):len=6"
            },
            events);
    }

    [Fact]
    public void DocumentRemove_AllLineBreakAndParagraphBoundaries_MatchFreshBuild()
    {
        var cases = new (string Initial, int Start, int Length)[]
        {
            ("abc\ndef", 1, 1),       // in-line remove inside first paragraph
            ("abc\ndef", 3, 1),       // delete '\n'
            ("abc\rdef", 3, 1),       // delete '\r'
            ("abc\r\ndef", 3, 2),     // delete '\r\n'
            ("abc\r\ndef", 3, 1),     // delete '\r' half of '\r\n'
            ("abc\r\ndef", 4, 1),     // delete '\n' half of '\r\n'
            ("abc\rX\ndef", 4, 1),    // join '\r' and '\n' across removal
            ("abc\ndef\nghi", 2, 7),  // span across 3 paragraphs
            ("abc\ndef", 5, 1),       // in-line remove in last paragraph
            ("abc\n", 1, 1),          // in-line remove in penultimate paragraph before trailing empty
            ("abc\n", 3, 1),          // delete trailing '\n'
            ("abc\r\n", 4, 1),        // delete '\n' of trailing '\r\n'
            ("abc\n", 0, 4),          // delete entire document with trailing '\n'
        };

        foreach (var (initial, start, length) in cases)
        {
            var buffer = new SourceBuffer(initial, new FormatTree(new FormatPiece(DefaultFormat, initial.Length)));
            var doc = Document.Build(50f, buffer);

            Assert.Same(doc, doc.Remove(0, 0, buffer, 50f, null));

            buffer.Remove(start, length);
            doc = doc.Remove(start, length, buffer, 50f, null);

            var expectedText = TextSerializer.Serialize(buffer);
            var fresh = Document.Build(
                50f,
                new SourceBuffer(expectedText, expectedText.Length == 0
                    ? FormatTree.Empty
                    : new FormatTree(new FormatPiece(DefaultFormat, expectedText.Length))));

            Assert.Equal(fresh.Length, doc.Length);
            Assert.Equal(fresh.SubTreeHeightY, doc.SubTreeHeightY);
            for (var i = 0; i <= expectedText.Length; i++)
                Assert.Equal(VisualGlyphQuery.GetCharRect(fresh, i), VisualGlyphQuery.GetCharRect(doc, i));
        }

        // Fail loudly on invalid bounds or drifted SourceBuffer length.
        var checkBuffer = new SourceBuffer("abc", new FormatTree(new FormatPiece(DefaultFormat, 3)));
        var checkDoc = Document.Build(100f, checkBuffer);
        Assert.Throws<ArgumentNullException>("doc", () => checkDoc.Remove(0, 1, null!, 100f, null));
        Assert.Throws<ArgumentOutOfRangeException>("start", () => checkDoc.Remove(-1, 1, checkBuffer, 100f, null));
        Assert.Throws<ArgumentOutOfRangeException>("length", () => checkDoc.Remove(1, 3, checkBuffer, 100f, null));
        Assert.Throws<Utils.AssertException.AssertFailedException>(() => checkDoc.Remove(0, 1, checkBuffer, 100f, null));
    }

    [Fact]
    public void GraphemeBoundaryHelper_LongRunsCombiningMarksZwjAndRegionalIndicators_AreExact()
    {
        var locale = new Locale("en_US");

        // Long combining-mark run (> 64 chars) surrounded by ASCII
        var longCombining = "a" + "e" + new string('\u0301', 80) + "b";
        AssertGraphemeBoundariesMatchIcu(longCombining, locale);

        // Long Regional Indicator run (> 64 chars = 40 flag pairs = 160 chars)
        var longFlags = "x" + string.Concat(Enumerable.Repeat("🇺🇸", 40)) + "y";
        AssertGraphemeBoundariesMatchIcu(longFlags, locale);

        // Long ZWJ sequence chain (> 64 chars) + CRLF + Prepend
        var longZwj = "a" + string.Concat(Enumerable.Repeat("👩\u200D", 25)) + "🔬b";
        AssertGraphemeBoundariesMatchIcu(longZwj, locale);

        // CRLF + Prepend (\u0600) + ASCII fast path
        AssertGraphemeBoundariesMatchIcu("ab\r\n\u06001cd", locale);

        // Fragmented multi-piece SourceBuffer across all paths
        var fragmented = new SourceBuffer();
        fragmented.Insert(0, "ab".AsSpan(), DefaultFormat);
        fragmented.Insert(1, string.Concat(Enumerable.Repeat("🇺🇸", 20)).AsSpan(), AltFormat);
        fragmented.Insert(1, "\r\n".AsSpan(), DefaultFormat);
        AssertGraphemeBoundariesMatchBuffer(fragmented, locale);

        static void AssertGraphemeBoundariesMatchIcu(string text, Locale loc)
        {
            var buffer = new SourceBuffer(text, new FormatTree(new FormatPiece(DefaultFormat, text.Length)));
            AssertGraphemeBoundariesMatchBuffer(buffer, loc);
        }

        static unsafe void AssertGraphemeBoundariesMatchBuffer(SourceBuffer buffer, Locale loc)
        {
            var text = TextSerializer.Serialize(buffer);
            var expected = new List<int> { 0 };
            fixed (char* ptr = text)
            {
                foreach (var slice in CharacterBreakerManager.Enumerate(loc, ptr, text.Length))
                    expected.Add(slice.End);
            }

            var forward = new List<int> { 0 };
            var pos = 0;
            while (pos < buffer.Length)
            {
                pos = GraphemeBoundaryHelper.FindNextBoundary(buffer, pos, loc);
                forward.Add(pos);
            }
            Assert.Equal(expected, forward);

            var backward = new List<int> { buffer.Length };
            pos = buffer.Length;
            while (pos > 0)
            {
                pos = GraphemeBoundaryHelper.FindPreviousBoundary(buffer, pos, loc);
                backward.Add(pos);
            }
            backward.Reverse();
            Assert.Equal(expected, backward);

            // Every interior index snaps to its enclosing grapheme start/end.
            for (var i = 0; i < expected.Count - 1; i++)
            {
                var start = expected[i];
                var end = expected[i + 1];
                Assert.Equal(start, GraphemeBoundaryHelper.SnapToBoundary(buffer, start, loc, toEnd: false));
                Assert.Equal(start, GraphemeBoundaryHelper.SnapToBoundary(buffer, start, loc, toEnd: true));
                for (var inner = start + 1; inner < end; inner++)
                {
                    Assert.Equal(start, GraphemeBoundaryHelper.SnapToBoundary(buffer, inner, loc, toEnd: false));
                    Assert.Equal(end, GraphemeBoundaryHelper.SnapToBoundary(buffer, inner, loc, toEnd: true));
                }
            }
        }
    }

    [Fact]
    public void TextBox_BufferEventsAndOwnershipContracts_PreserveScrollAndFailLoudlyOnDrift()
    {
        var lines = string.Join('\n', Enumerable.Range(0, 10).Select(i => $"L{i}"));
        var box = new TextBox(0f, 0f, 200f, 40f, lines, new FormatTree(new FormatPiece(DefaultFormat, lines.Length)));

        // Scroll to 140f (content height 200f, viewport 40f, maxScroll 160f).
        box.Scroll(140f);
        Assert.Equal(21, box.GetIndexAt(box.X, box.Y));
        Assert.False(box.TryGetCharRect(0, out _));

        // Replacing the anchored line carries the viewport to the first surviving
        // line after the replacement. Normalize only once the transaction completes.
        box.Buffer.UpdateCaret(0, 24, toLeft: false);
        box.Buffer.Insert(string.Join('\n', Enumerable.Range(0, 8).Select(i => $"N{i}")) + "\n", DefaultFormat);
        Assert.Equal(200f, box.MeasureContentHeight());
        Assert.Equal(24, box.GetIndexAt(box.X, box.Y));

        box.Buffer.Undo();
        Assert.Equal(24, box.GetIndexAt(box.X, box.Y));

        box.Buffer.Redo();
        Assert.Equal(24, box.GetIndexAt(box.X, box.Y));

        // Moving the first line to the end shifts the surviving anchor back a line.
        box.Buffer.UpdateCaret(0, 3, toLeft: false);
        box.Buffer.Move(box.Content.Length);
        Assert.Equal(21, box.GetIndexAt(box.X, box.Y));

        // Height-only ChangeSize skips Document rebuild and clamps the viewport.
        var docField = typeof(TextBox).GetField("_document", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
        var docBeforeHeightResize = docField.GetValue(box);
        box.ChangeSize(box.Width, 60f);
        Assert.Same(docBeforeHeightResize, docField.GetValue(box));
        Assert.Equal(60f, box.Height);
        Assert.Equal(21, box.GetIndexAt(box.X, box.Y));

        box.ChangeSize(box.Width, 100f);
        Assert.Same(docBeforeHeightResize, docField.GetValue(box));
        Assert.Equal(15, box.GetIndexAt(box.X, box.Y));
        Assert.False(box.TryGetCharRect(0, out _));

        // Width changes discard layout on the existing Document.
        box.ChangeSize(180f, 100f);
        Assert.Same(docBeforeHeightResize, docField.GetValue(box));

        // Shrinking content below current scroll returns the viewport to the document start.
        box.Buffer.UpdateCaret(0, box.Content.Length, toLeft: false);
        box.Buffer.Insert("End".AsSpan(), DefaultFormat);
        Assert.Equal(20f, box.MeasureContentHeight());
        Assert.Equal(box.Y, box.GetVisibleCharRect(0).Y);
        Assert.Equal("End", TextSerializer.Serialize(box.Content));

        // Locale changes invalidate layout on the existing document.
        var docBeforeLocale = docField.GetValue(box);
        box.Buffer.ChangeLocale(new Locale("ja_JP"));
        Assert.Equal("ja_JP", box.Locale.Id);
        Assert.Same(docBeforeLocale, docField.GetValue(box));

        // TextManager(SourceBuffer) rejects null and fails loudly if external mutation drifts caret out of bounds.
        Assert.Throws<ArgumentNullException>("storage", () => new TextManager((SourceBuffer)null!));
        var externalBuffer = new SourceBuffer("Hello", new FormatTree(new FormatPiece(DefaultFormat, 5)));
        var standalone = new TextManager(externalBuffer);

        externalBuffer.Remove(0, 3); // Caret is now at 5, outside [0, 2]
        Assert.Throws<InvalidOperationException>(() => standalone.Insert('a', DefaultFormat));
        Assert.Throws<InvalidOperationException>(() => standalone.Undo());

        // Public API surface checks.
        Assert.NotNull(typeof(TextBox).GetProperty("Buffer"));
        Assert.Null(typeof(TextBox).GetMethod("Insert"));
        Assert.Null(typeof(TextBox).GetMethod("Resize"));
        Assert.Null(typeof(TextBox).GetMethod("EnumerateVisualGlyphs"));
        Assert.False(typeof(IDisposable).IsAssignableFrom(typeof(TextBox)));
        Assert.Null(typeof(SourceBuffer).GetProperty("Item", new[] { typeof(int) }));
        Assert.Null(typeof(SourceRef).GetProperty("IsInitialized", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance));

        // Uninitialized SourceRef fails loudly inside its own accessors.
        Assert.Throws<InvalidOperationException>(() => default(SourceRef).GetTextSpan().Length);
        Assert.Throws<InvalidOperationException>(() => default(SourceRef).Slice(0, 0).Length);
        Assert.Throws<InvalidOperationException>(() => default(SourceRef)[..].Length);
    }
    [Fact]
    public void Document_HeightStaysUnknownUntilTrailingEmptyParagraphIsMeasured()
    {
        const string text = "a\n";
        var source = new SourceBuffer(text, new FormatTree(new FormatPiece(DefaultFormat, text.Length)));
        var document = Document.Build(100, source);
        document.InvalidateLayout();

        Assert.Equal(2, document.Length);
        Assert.Null(document.Root.Summary.ScaledHeight);
        document.PrepareParagraphLayout(0, source, 80, null);
        Assert.Throws<InvalidOperationException>(() => document.SubTreeHeightY);

        document.PrepareParagraphLayout(text.Length, source, 80, null);

        Assert.Equal(40f, document.SubTreeHeightY);
    }

    [Fact]
    public void TextBox_WidthAndLocaleChanges_LayOutOnlyParagraphsReachedFromAnchor()
    {
        const string paragraph = "abcd\n";
        var text = string.Concat(Enumerable.Repeat(paragraph, 999)) + "last";
        var box = new TextBox(0, 0, 100, 30, text, new FormatTree(new FormatPiece(DefaultFormat, text.Length)));
        var field = typeof(TextBox).GetField("_document", System.Reflection.BindingFlags.NonPublic |
            System.Reflection.BindingFlags.Instance)!;
        var document = Assert.IsType<Document>(field.GetValue(box));
        const int anchor = 500 * 5;
        box.ScrollToCharacter(anchor);

        box.ChangeSize(20, box.Height);

        Assert.Same(document, field.GetValue(box));
        Assert.False(WeightedAvl.Find(document.Root, 0).Value.HasLayout);
        Assert.True(WeightedAvl.Find(document.Root, anchor).Value.HasLayout);
        Assert.False(WeightedAvl.Find(document.Root, text.Length).Value.HasLayout);
        Assert.Equal(anchor, box.GetIndexAt(box.X, box.Y));
        Assert.False(box.TryGetCharRect(text.Length, out _));

        using (var glyphs = box.EnumerateInScope().GetEnumerator())
            Assert.True(glyphs.MoveNext());

        box.Buffer.UpdateCaret(text.Length, 0, toLeft: false);
        box.Buffer.Insert('z', DefaultFormat);
        var end = text.Length + 1;
        Assert.False(WeightedAvl.Find(document.Root, end).Value.HasLayout);

        box.ScrollToCharacter(end);

        Assert.True(WeightedAvl.Find(document.Root, end).Value.HasLayout);
        Assert.True(box.TryGetCharRect(end - 1, out _));
        Assert.False(WeightedAvl.Find(document.Root, 0).Value.HasLayout);

        box.Buffer.ChangeLocale(new Locale("ja_JP"));

        Assert.Same(document, field.GetValue(box));
        Assert.False(WeightedAvl.Find(document.Root, anchor).Value.HasLayout);
        Assert.True(box.TryGetCharRect(end - 1, out _));
    }

}
