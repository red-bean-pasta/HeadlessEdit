using HeadlessTextBox.Compositing.Contracts;
using HeadlessTextBox.Formatting;
using HeadlessTextBox.Positioning;
using HeadlessTextBox.Storage.WeightedTree;
using HeadlessTextBox.Tests.Fixtures;
using Icu;
using Xunit;

namespace HeadlessTextBox.Tests;

[Collection("ICU Collection")]
public class DocumentLayoutTests
{
    private static readonly TestMeasurableFormat DefaultFormat = new();

    [Fact]
    public void EnumerateLines_UsesTheContainingLineAsOriginAcrossWrapsAndParagraphs()
    {
        var document = Document.Build(20f, CreateSource("abcd\nEFGH\nij\nkl"));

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
        var document = Document.Build(100f, CreateSource(text));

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
        var document = Document.Build(100f, CreateSource("a"));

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
        var document = Document.Build(100f, CreateSource("a"));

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
        var document = Document.Build(100f, CreateSource("abcd\nEFGH\nij\nkl\nmn"));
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

        var locale = new Locale("ja_JP");
        document.Locale = locale;
        Assert.Same(locale, document.Locale);
        Assert.All(paragraphs, paragraph => Assert.False(paragraph.HasLayout));
        Assert.Equal(new[] { (7, 0f) }, ReadLines(document, 8, 0));
    }

    [Fact]
    public void Insert_SegmentsTextAcrossSourceBufferChunksAndNewlines()
    {
        var source = CreateSource("AB");
        var document = Document.Build(float.MaxValue, source);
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
        var document = Document.Build(300f, source);
        Assert.Equal(new[] { (0, 0f), (3, 20f), (6, 40f), (9, 60f) }, ReadLines(document, 0, double.MaxValue));

        var tall = new TestMeasurableFormat(ascender: 24f, descender: -6f, lineGap: 0f);
        source.ChangeFormat(3, text.Length - 3, tall);
        document.UpdateFormat(3, text.Length - 3);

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
}
