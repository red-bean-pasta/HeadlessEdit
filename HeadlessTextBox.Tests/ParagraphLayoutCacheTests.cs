using HeadlessTextBox.Compositing.Contracts;
using HeadlessTextBox.Formatting;
using HeadlessTextBox.Positioning;
using HeadlessTextBox.Tests.Fixtures;
using HeadlessTextBox.Utils;
using Xunit;

namespace HeadlessTextBox.Tests;

[Collection("ICU Collection")]
public class ParagraphLayoutCacheTests
{
    [Fact]
    public void Touch_MakesTheParagraphMostRecentlyUsed()
    {
        var cache = new ParagraphLayoutCache(2);
        var first = CreateLayout();
        var second = CreateLayout();
        var third = CreateLayout();
        var fourth = CreateLayout();
        cache.Add(first);
        cache.Add(second);

        cache.Touch(first);
        cache.Add(third);
        Assert.False(second.HasLayout);
        Assert.True(first.HasLayout);
        Assert.True(third.HasLayout);

        cache.Add(fourth);
        Assert.False(first.HasLayout);
        Assert.True(third.HasLayout);
        Assert.True(fourth.HasLayout);
    }

    [Fact]
    public void Add_ReplacesTheOnlyLayoutAtCapacityOne()
    {
        var cache = new ParagraphLayoutCache(1);
        var first = CreateLayout();
        var second = CreateLayout();
        cache.Add(first);
        cache.Touch(first);
        cache.Add(second);

        Assert.False(first.HasLayout);
        Assert.True(second.HasLayout);
    }

    [Fact]
    public void Forget_ReleasesItsSlotAndPreservesTheOrderOfOtherLayouts()
    {
        var cache = new ParagraphLayoutCache(3);
        var first = CreateLayout();
        var middle = CreateLayout();
        var last = CreateLayout();
        cache.Add(first);
        cache.Add(middle);
        cache.Add(last);

        cache.Forget(middle);
        cache.Forget(middle);
        Assert.False(middle.HasLayout);

        cache.Add(CreateLayout());
        Assert.True(first.HasLayout);
        cache.Add(CreateLayout());
        Assert.False(first.HasLayout);
        Assert.True(last.HasLayout);
    }

    [Fact]
    public void Clear_ReleasesAllLayoutsAndAllowsReuse()
    {
        var cache = new ParagraphLayoutCache(2);
        var first = CreateLayout();
        var second = CreateLayout();
        cache.Add(first);
        cache.Add(second);

        cache.Clear();
        Assert.False(first.HasLayout);
        Assert.False(second.HasLayout);

        var third = CreateLayout();
        cache.Add(third);
        cache.Touch(third);
        Assert.True(third.HasLayout);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void Constructor_RejectsInvalidCapacity(int capacity)
        => Assert.Throws<ArgumentOutOfRangeException>("capacity", () => new ParagraphLayoutCache(capacity));

    [Fact]
    public void InvalidParagraphs_AreRejectedBeforeChangingTheCache()
    {
        var cache = new ParagraphLayoutCache(1);
        var cached = CreateLayout();
        var cold = new Paragraph(1);
        var uncached = CreateLayout();
        cache.Add(cached);

        Assert.Throws<ArgumentNullException>("paragraph", () => cache.Add(null!));
        Assert.Throws<ArgumentNullException>("paragraph", () => cache.Touch(null!));
        Assert.Throws<ArgumentNullException>("paragraph", () => cache.Forget(null!));
        Assert.Throws<AssertException.AssertFailedException>(() => cache.Add(cold));
        Assert.Throws<AssertException.AssertFailedException>(() => cache.Add(cached));
        Assert.Throws<AssertException.AssertFailedException>(() => cache.Touch(cold));
        Assert.Throws<KeyNotFoundException>(() => cache.Touch(uncached));
        Assert.Throws<AssertException.AssertFailedException>(() => cache.Forget(uncached));
        Assert.True(cached.HasLayout);
        Assert.True(uncached.HasLayout);
    }

    private static Paragraph CreateLayout()
    {
        var source = new SourceBuffer("a", new FormatTree(new FormatPiece(new TestMeasurableFormat(), 1)));
        var paragraph = new Paragraph(1);
        paragraph.Update(100f, source[..], 0, null);
        return paragraph;
    }
}
