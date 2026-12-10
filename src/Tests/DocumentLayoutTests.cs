using System.Globalization;
using HeadlessEdit.Compositing.Contracts;
using HeadlessEdit.Formatting;
using HeadlessEdit.Formatting.Measuring;
using HeadlessEdit.Positioning;
using HeadlessEdit.Storage.WeightedTree;
using HeadlessEdit.Tests.Fixtures;
using Xunit;

namespace HeadlessEdit.Tests;

[Collection("ICU Collection")]
public class DocumentLayoutTests
{
    private static readonly TestMeasurableFormat DefaultFormat = new();

    [Theory]
    [InlineData("ja-JP")]
    [InlineData("")]
    public void Constructor_OmittedLocaleKeepsTheCultureAtConstruction(string cultureName)
    {
        var originalCulture = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = cultureName.Length == 0
                ? CultureInfo.InvariantCulture
                : CultureInfo.GetCultureInfo(cultureName);
            var document = new Document(100f, CreateSource("a"));
            Assert.Equal(cultureName, document.Locale);

            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("fr-FR");
            Assert.Equal(cultureName, document.Locale);
        }
        finally
        {
            CultureInfo.CurrentCulture = originalCulture;
        }
    }

    [Fact]
    public void LocaleSetter_RejectsNullAndPreservesExistingLayout()
    {
        var document = new Document(100f, CreateSource("a"), locale: "ja_JP");
        ReadLines(document, 0, 0);

        Assert.Throws<ArgumentNullException>("value", () => document.Locale = null!);
        Assert.Equal("ja_JP", document.Locale);
        Assert.True(document.Root.Value.HasLayout);
    }

    [Fact]
    public void EnumerateLines_UsesTheContainingLineAsOriginAcrossWrapsAndParagraphs()
    {
        var document = new Document(20f, CreateSource("abcd\nEFGH\nij\nkl"));

        Assert.Equal(new[] { (7, 0f), (10, 20f) }, ReadLines(document, 8, 40));
        Assert.Equal(new[] { (2, -40f), (5, -20f), (7, 0f), (10, 20f) }, ReadLines(document, 8, 40, 40));
        Assert.Equal(new[] { (0, -60f), (2, -40f), (5, -20f) }, ReadLines(document, 8, 0, 40.25));
        Assert.Equal(new[] { (5, -20f) }, ReadLines(document, 8, 0, 20));
        Assert.Equal(new[] { (7, 0f) }, ReadLines(document, 8, 0));
        Assert.Equal(new[] { (0, 0f) }, ReadLines(document, 0, 0, 100));
    }

    [Theory]
    [InlineData("", 0, 0f)]
    [InlineData("a", 0, 20f)]
    [InlineData("a\n", 2, 20f)]
    [InlineData("a\r\n", 3, 20f)]
    public void EnumerateLines_FindsTheLineAtEndOfDocument(string text, int start, float height)
    {
        var document = new Document(100f, CreateSource(text));

        using var lines = document.EnumerateLines(text.Length, double.MaxValue);
        Assert.True(lines.MoveNext());
        Assert.Equal((start, text.Length, 0f, height),
            (lines.Current.StartIndex, lines.Current.EndIndex, lines.Current.TopY, lines.Current.Height));
        Assert.False(lines.MoveNext());
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(double.NaN)]
    [InlineData(double.NegativeInfinity)]
    [InlineData(double.PositiveInfinity)]
    public void EnumerateLines_RejectsInvalidHeights(double height)
    {
        var document = new Document(100f, CreateSource("a"));

        Assert.Throws<ArgumentOutOfRangeException>("heightBelow", () =>
        {
            using var lines = document.EnumerateLines(0, height);
        });
        Assert.Throws<ArgumentOutOfRangeException>("heightAbove", () =>
        {
            using var lines = document.EnumerateLines(0, 0, height);
        });
        Assert.False(document.Root.Value.HasLayout);
    }

    [Fact]
    public void EnumerateLines_RejectsInvalidIndicesAndNullDocument()
    {
        var document = new Document(100f, CreateSource("a"));

        Assert.Throws<ArgumentOutOfRangeException>("charIndex", () =>
        {
            using var lines = document.EnumerateLines(-1, 0);
        });
        Assert.Throws<ArgumentOutOfRangeException>("charIndex", () =>
        {
            using var lines = document.EnumerateLines(2, 0);
        });
        Assert.Throws<ArgumentNullException>("document", () =>
        {
            using var lines = new Document.VisualLineEnumerator(null!, 0, 0);
        });
    }

    [Fact]
    public void EnumerateLines_LaysOutOnlyParagraphsReachedAndReflowsAfterWidthOrLocaleChanges()
    {
        var document = new Document(100f, CreateSource("abcd\nEFGH\nij\nkl\nmn"));
        var first = WeightedAvl.Find(document.Root, 0).Value;
        var previous = WeightedAvl.Find(document.Root, 5).Value;
        var anchor = WeightedAvl.Find(document.Root, 10).Value;
        var next = WeightedAvl.Find(document.Root, 13).Value;
        var last = WeightedAvl.Find(document.Root, 16).Value;
        var paragraphs = new[] { first, previous, anchor, next, last };

        Assert.All(paragraphs, paragraph => Assert.False(paragraph.HasLayout));
        using (var lines = document.EnumerateLines(10, 40, 20))
        {
            Assert.True(lines.MoveNext());
            Assert.Equal(5, lines.Current.StartIndex);
            Assert.True(previous.HasLayout);
            Assert.True(anchor.HasLayout);
            Assert.False(next.HasLayout);

            Assert.True(lines.MoveNext());
            Assert.Equal(10, lines.Current.StartIndex);
            Assert.True(lines.MoveNext());
            Assert.Equal(13, lines.Current.StartIndex);
            Assert.True(next.HasLayout);
            Assert.False(lines.MoveNext());
        }
        Assert.False(first.HasLayout);
        Assert.False(last.HasLayout);

        Assert.Throws<ArgumentOutOfRangeException>("value", () => document.Width = float.NaN);
        Assert.Equal(100f, document.Width);
        Assert.True(previous.HasLayout);
        document.Width = 20f;
        Assert.All(paragraphs, paragraph => Assert.False(paragraph.HasLayout));
        Assert.Equal(new[] { (5, 0f), (7, 20f) }, ReadLines(document, 5, 40));
        Assert.True(previous.HasLayout);

        var locale = "ja_JP";
        document.Locale = locale;
        Assert.Equal(locale, document.Locale);
        Assert.All(paragraphs, paragraph => Assert.False(paragraph.HasLayout));
        Assert.Equal(new[] { (7, 0f) }, ReadLines(document, 8, 0));

        document.Locale = new string(locale.AsSpan());
        Assert.True(previous.HasLayout);

        document.Locale = "";
        Assert.Equal("", document.Locale);
        Assert.All(paragraphs, paragraph => Assert.False(paragraph.HasLayout));
    }

    [Fact]
    public void Constructor_RejectsNonPositiveCacheCapacity()
        => Assert.Throws<ArgumentOutOfRangeException>("maxCachedParagraphs",
            () => new Document(100f, CreateSource("a"), maxCachedParagraphs: 0));

    [Fact]
    public void EnumerateLines_RetainsOneLayoutDuringALongWalkAboveAndBelowTheAnchor()
    {
        const int paragraphCount = 100;
        var source = CreateSource(string.Join("\n", Enumerable.Repeat("a", paragraphCount)));
        var document = new Document(100f, source, maxCachedParagraphs: 1);
        var paragraphs = Enumerable.Range(0, paragraphCount)
            .Select(i => WeightedAvl.Find(document.Root, i * 2).Value).ToArray();

        using var lines = document.EnumerateLines(100, double.MaxValue, double.MaxValue);
        for (var i = 0; i < paragraphs.Length; i++)
        {
            Assert.True(lines.MoveNext());
            Assert.Equal((i * 2, (i - 50) * 20f), (lines.Current.StartIndex, lines.Current.TopY));
            Assert.Same(paragraphs[i], Assert.Single(paragraphs, paragraph => paragraph.HasLayout));
        }

        Assert.False(lines.MoveNext());
    }

    [Fact]
    public void EnumerateLines_RefreshesTheLayoutOnAHit()
    {
        var document = new Document(100f, CreateSource("aa\nbb\ncc"), maxCachedParagraphs: 2);
        var first = WeightedAvl.Find(document.Root, 0).Value;
        var second = WeightedAvl.Find(document.Root, 3).Value;
        var third = WeightedAvl.Find(document.Root, 6).Value;

        ReadLines(document, 0, 0);
        ReadLines(document, 3, 0);
        ReadLines(document, 0, 0);
        ReadLines(document, 6, 0);

        Assert.True(first.HasLayout);
        Assert.False(second.HasLayout);
        Assert.True(third.HasLayout);
    }

    [Theory]
    [InlineData("eviction", false)]
    [InlineData("eviction", true)]
    [InlineData("width", false)]
    [InlineData("width", true)]
    [InlineData("edit", false)]
    [InlineData("edit", true)]
    public void EnumerateLines_ThrowsWhenItsCurrentLayoutIsInvalidated(string change, bool advance)
    {
        var source = CreateSource("xx\nabcd\nZZ");
        var document = new Document(20f, source, maxCachedParagraphs: 1);
        using var lines = document.EnumerateLines(3, double.MaxValue);
        Assert.True(lines.MoveNext());
        var firstLine = lines.Current;

        switch (change)
        {
            case "eviction":
                ReadLines(document, 0, 0);
                break;
            case "width":
                document.Width = 40f;
                break;
            case "edit":
                source.Insert(5, "x".AsSpan(), DefaultFormat);
                document.Insert(5, 1);
                break;
        }

        // The ref struct cannot be captured in an Assert.Throws delegate.
        InvalidOperationException? failure = null;
        try
        {
            if (advance)
                lines.MoveNext();
            else
                _ = lines.Current;
        }
        catch (InvalidOperationException exception)
        {
            failure = exception;
        }

        Assert.NotNull(failure);
        Assert.Equal(3, firstLine.StartIndex);
        Assert.Equal((uint)'a', firstLine.Glyphs[0].Id);
    }

    [Fact]
    public void InlineEdits_CoalesceAtTheEarliestChangeAndReuseTheUnchangedLines()
    {
        const string text = "abcdefghijklmnopqrstuv";
        var format = new TrackingFormat();
        var source = new SourceBuffer(text, new FormatTree(new FormatPiece(format, text.Length)));
        var document = new Document(20f, source);
        var paragraph = document.Root.Value;
        ReadLines(document, 0, double.MaxValue);
        format.ShapedCharacters.Clear();

        source.Insert(16, "X".AsSpan(), format);
        document.Insert(16, 1);
        Assert.False(paragraph.HasLayout);
        Assert.Equal(text.Length + 1, document.Length);
        Assert.Throws<InvalidOperationException>(() => _ = paragraph.LineCount);

        source.Remove(9, 2);
        document.Remove(9, 2);
        Assert.Equal(text.Length - 1, paragraph.Length);
        Assert.Equal(source.Length, document.Length);

        var tall = new TestMeasurableFormat(ascender: 24f, descender: -6f, lineGap: 0f);
        source.ChangeFormat(12, 1, tall);
        document.UpdateFormat(12, 1);
        Assert.Empty(format.ShapedCharacters);
        Assert.False(paragraph.HasLayout);

        var fresh = new Document(document.Width, source);
        using var actualLines = document.EnumerateLines(0, double.MaxValue);
        Assert.True(paragraph.HasLayout);
        // Index 9 was on the line starting at 8. Rewrapping starts one line earlier, at 6.
        Assert.Equal('g', format.ShapedCharacters[0]);
        using var expectedLines = fresh.EnumerateLines(0, double.MaxValue);
        while (expectedLines.MoveNext())
        {
            Assert.True(actualLines.MoveNext());
            var expected = expectedLines.Current;
            var actual = actualLines.Current;
            Assert.Equal((expected.StartIndex, expected.EndIndex, expected.TopY, expected.BaselineY, expected.Height, expected.Width),
                (actual.StartIndex, actual.EndIndex, actual.TopY, actual.BaselineY, actual.Height, actual.Width));
            Assert.Equal(expected.Glyphs.ToArray(), actual.Glyphs.ToArray());
        }
        Assert.False(actualLines.MoveNext());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DirtyLayout_IsReleasedWhenEvictedOrCleared(bool changeWidth)
    {
        const string text = "abcdefghijklmnop\nz";
        var format = new TrackingFormat();
        var source = new SourceBuffer(text, new FormatTree(new FormatPiece(format, text.Length)));
        var document = new Document(20f, source, maxCachedParagraphs: 1);
        var first = WeightedAvl.Find(document.Root, 0).Value;
        ReadLines(document, 0, 0);
        format.ShapedCharacters.Clear();

        source.Insert(10, "X".AsSpan(), format);
        document.Insert(10, 1);
        if (changeWidth)
            document.Width = 30f;
        else
            ReadLines(document, source.Length - 1, 0);

        Assert.False(first.HasLayout);
        Assert.DoesNotContain('X', format.ShapedCharacters);
        format.ShapedCharacters.Clear();
        ReadLines(document, 0, 0);
        Assert.Equal("abcdefghijXklmnop", new string(format.ShapedCharacters.ToArray()));
    }

    [Fact]
    public void InlineEdits_UpdateTheLengthOfAnUnmaterializedParagraph()
    {
        var source = CreateSource("ab\ncd");
        var document = new Document(20f, source);
        var first = WeightedAvl.Find(document.Root, 0).Value;
        var second = WeightedAvl.Find(document.Root, 3).Value;

        source.Insert(1, "X".AsSpan(), DefaultFormat);
        document.Insert(1, 1);
        source.Remove(2, 1);
        document.Remove(2, 1);

        Assert.False(first.HasLayout);
        Assert.Equal(3, first.Length);
        Assert.Equal(5, document.Length);
        Assert.Same(second, WeightedAvl.Find(document.Root, 3).Value);
        Assert.Equal(new[] { (0, 0f), (3, 20f) }, ReadLines(document, 0, double.MaxValue));
    }

    [Fact]
    public void ParagraphUpdate_ReshapesFromScratchAfterAFailedIncrementalUpdate()
    {
        const string text = "abcdefghijklmnop";
        var format = new TrackingFormat();
        var source = new SourceBuffer(text, new FormatTree(new FormatPiece(format, text.Length)));
        var document = new Document(20f, source);
        var paragraph = document.Root.Value;
        ReadLines(document, 0, 0);

        source.Insert(10, "X".AsSpan(), format);
        document.Insert(10, 1);
        format.ShapedCharacters.Clear();
        format.ThrowOnCharacter = 'X';

        Assert.Throws<InvalidOperationException>(() => paragraph.Update(20f, source[..], null));
        Assert.False(paragraph.HasLayout);

        format.ThrowOnCharacter = null;
        format.ShapedCharacters.Clear();
        Assert.Equal((10, 0f), Assert.Single(ReadLines(document, 10, 0)));
        Assert.Equal("abcdefghijXklmnop", new string(format.ShapedCharacters.ToArray()));
        Assert.Equal((uint)'X', paragraph.GetLine(5).Glyphs[0].Id);
    }

    [Fact]
    public void ParagraphUpdate_RewrapsCleanLayoutAndValidatesWidthBeforeMutating()
    {
        const string text = "abcdefghijklmnop";
        var format = new TrackingFormat();
        var source = new SourceBuffer(text, new FormatTree(new FormatPiece(format, text.Length)));
        var paragraph = new Paragraph(text.Length);
        paragraph.Update(20f, source[..], null);
        Assert.True(paragraph.LineCount > 1);

        // Updating a clean paragraph rewraps at the new width rather than returning early.
        paragraph.Update(200f, source[..], null);
        Assert.Equal(1, paragraph.LineCount);

        // Invalid width throws loudly without clearing a clean layout.
        Assert.Throws<ArgumentOutOfRangeException>("lineWidth", () => paragraph.Update(-1f, source[..], null));
        Assert.Throws<ArgumentOutOfRangeException>("lineWidth", () => paragraph.Update(float.NaN, source[..], null));
        Assert.True(paragraph.HasLayout);
        Assert.Equal(1, paragraph.LineCount);

        // Invalid width on a dirty paragraph throws before truncating retained lines.
        paragraph.Update(20f, source[..], null);
        source.Insert(10, "X".AsSpan(), format);
        paragraph.Invalidate(source.Length, 10);
        format.ShapedCharacters.Clear();
        Assert.Throws<ArgumentOutOfRangeException>("lineWidth", () => paragraph.Update(-1f, source[..], null));
        paragraph.Update(20f, source[..], null);
        Assert.Equal('i', format.ShapedCharacters[0]);
    }

    [Fact]
    public void Remove_WhenParagraphsMerge_ReleasesTheRemovedCacheEntry()
    {
        var source = CreateSource("aa\nbb\ncc\ndd");
        var document = new Document(100f, source, maxCachedParagraphs: 3);
        var removed = WeightedAvl.Find(document.Root, 0).Value;
        var third = WeightedAvl.Find(document.Root, 6).Value;
        var fourth = WeightedAvl.Find(document.Root, 9).Value;
        ReadLines(document, 6, 0);
        ReadLines(document, 9, 0);
        ReadLines(document, 0, 0);

        source.ChangeFormat(0, 1, new TestMeasurableFormat(charWidth: 12f));
        document.UpdateFormat(0, 1);
        source.Remove(2, 1);
        document.Remove(2, 1);
        Assert.False(removed.HasLayout);
        Assert.Equal(new[] { (0, 0f) }, ReadLines(document, 0, 0));
        Assert.True(third.HasLayout);
        Assert.True(fourth.HasLayout);
    }

    [Fact]
    public void Insert_SegmentsTextAcrossSourceBufferChunksAndNewlines()
    {
        var source = CreateSource("AB");
        var document = new Document(float.MaxValue, source);
        Assert.Equal(new[] { (0, 0f) }, ReadLines(document, 0, double.MaxValue));

        var withoutNewline = new string('x', 70_000);
        source.Insert(1, withoutNewline.AsSpan(), DefaultFormat);
        document.Insert(1, withoutNewline.Length);
        Assert.Equal(70_002, document.Length);
        Assert.Equal(new[] { (0, 0f) }, ReadLines(document, 0, double.MaxValue));

        var withNewline = new string('y', 35_000) + "\n" + new string('z', 35_000);
        source.Insert(35_001, withNewline.AsSpan(), DefaultFormat);
        document.Insert(35_001, withNewline.Length);
        Assert.Equal(70_002 + withNewline.Length, document.Length);
        Assert.Equal(new[] { (0, 0f), (70_002, 20f) }, ReadLines(document, 0, double.MaxValue));
    }

    [Fact]
    public void UpdateFormat_RefreshesTheMaterializedTrailingEmptyLine()
    {
        const string text = "AA\nBB\nCC\n";
        var source = CreateSource(text);
        var document = new Document(300f, source);
        Assert.Equal(new[] { (0, 0f), (3, 20f), (6, 40f), (9, 60f) }, ReadLines(document, 0, double.MaxValue));

        var tall = new TestMeasurableFormat(ascender: 24f, descender: -6f, lineGap: 0f);
        source.ChangeFormat(3, text.Length - 3, tall);
        document.UpdateFormat(3, text.Length - 3);

        Assert.True(WeightedAvl.Find(document.Root, 0).Value.HasLayout);
        foreach (var index in new[] { 3, 6, text.Length })
        {
            var paragraph = WeightedAvl.Find(document.Root, index).Value;
            Assert.False(paragraph.HasLayout);
            Assert.Throws<InvalidOperationException>(() => _ = paragraph.ScaledHeight);
        }

        Assert.Equal(new[] { (0, 0f), (3, 20f), (6, 50f), (9, 80f) }, ReadLines(document, 0, double.MaxValue));
        using var lines = document.EnumerateLines(text.Length, 0);
        Assert.True(lines.MoveNext());
        Assert.Equal(30f, lines.Current.Height);
    }

    private static SourceBuffer CreateSource(string text) => new(text,
        text.Length == 0 ? FormatTree.Empty : new FormatTree(new FormatPiece(DefaultFormat, text.Length)));

    private static List<(int Start, float Top)> ReadLines(
        Document document, int charIndex, double heightBelow, double heightAbove = 0)
    {
        var result = new List<(int, float)>();
        using var lines = document.EnumerateLines(charIndex, heightBelow, heightAbove);
        while (lines.MoveNext())
            result.Add((lines.Current.StartIndex, lines.Current.TopY));
        return result;
    }

    private class TrackingFormat : IMeasurableFormat
    {
        public List<char> ShapedCharacters { get; } = new();
        public char? ThrowOnCharacter { get; set; }

        public uint GetGlyphId(char character)
        {
            if (ThrowOnCharacter == character)
                throw new InvalidOperationException("Simulated shaping failure.");

            ShapedCharacters.Add(character);
            return DefaultFormat.GetGlyphId(character);
        }

        public GlyphMetrics GetGlyphMetrics(char character) => DefaultFormat.GetGlyphMetrics(character);
        public FormatExtents GetFontExtents() => DefaultFormat.GetFontExtents();
        public bool Equals(IMeasurableFormat? other) => ReferenceEquals(this, other);
        public bool Equals(IFormat? other) => ReferenceEquals(this, other);
    }
}
