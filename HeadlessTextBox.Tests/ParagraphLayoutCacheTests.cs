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
    public void Retain_MakesTheParagraphMostRecentlyUsed()
    {
        var cache = new ParagraphLayoutCache(2);
        var first = CreateLayout();
        var second = CreateLayout();
        var third = CreateLayout();
        var fourth = CreateLayout();
        cache.Retain(first);
        cache.Retain(second);

        cache.Retain(first);
        cache.Retain(third);
        Assert.False(second.HasLayout);
        Assert.True(first.HasLayout);
        Assert.True(third.HasLayout);

        cache.Retain(fourth);
        Assert.False(first.HasLayout);
        Assert.True(third.HasLayout);
        Assert.True(fourth.HasLayout);
    }

    [Fact]
    public void Retain_ReplacesTheOnlyLayoutAtCapacityOne()
    {
        var cache = new ParagraphLayoutCache(1);
        var first = CreateLayout();
        var second = CreateLayout();
        cache.Retain(first);
        cache.Retain(first);
        cache.Retain(second);

        Assert.False(first.HasLayout);
        Assert.True(second.HasLayout);
    }

    [Fact]
    public void Retain_AfterUpdatingADirtyParagraphReusesItsSlot()
    {
        var cache = new ParagraphLayoutCache(2);
        var first = CreateLayout();
        var second = CreateLayout();
        var third = CreateLayout();
        cache.Retain(first);
        cache.Retain(second);

        first.Invalidate(1, 0);
        Assert.False(first.HasLayout);
        Assert.Throws<AssertException.AssertFailedException>(() => cache.Retain(first));
        UpdateLayout(first);
        cache.Retain(first);
        Assert.True(second.HasLayout);

        cache.Retain(third);
        Assert.False(second.HasLayout);
        Assert.True(first.HasLayout);
        Assert.True(third.HasLayout);
    }

    [Fact]
    public void Forget_ReleasesItsSlotAndPreservesTheOrderOfOtherLayouts()
    {
        var cache = new ParagraphLayoutCache(3);
        var first = CreateLayout();
        var middle = CreateLayout();
        var last = CreateLayout();
        cache.Retain(first);
        cache.Retain(middle);
        cache.Retain(last);

        middle.Invalidate(1, 0);
        cache.Forget(middle);
        cache.Forget(middle);
        Assert.False(middle.HasLayout);

        cache.Retain(CreateLayout());
        Assert.True(first.HasLayout);
        cache.Retain(CreateLayout());
        Assert.False(first.HasLayout);
        Assert.True(last.HasLayout);
    }

    [Fact]
    public void Clear_ReleasesAllLayoutsAndAllowsReuse()
    {
        var cache = new ParagraphLayoutCache(2);
        var first = CreateLayout();
        var second = CreateLayout();
        cache.Retain(first);
        cache.Retain(second);
        second.Invalidate(1, 0);

        cache.Clear();
        Assert.False(first.HasLayout);
        Assert.False(second.HasLayout);

        var third = CreateLayout();
        cache.Retain(third);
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
        cache.Retain(cached);

        Assert.Throws<ArgumentNullException>("paragraph", () => cache.Retain(null!));
        Assert.Throws<ArgumentNullException>("paragraph", () => cache.Forget(null!));
        Assert.Throws<AssertException.AssertFailedException>(() => cache.Retain(cold));
        Assert.Throws<AssertException.AssertFailedException>(() => cache.Forget(uncached));
        Assert.True(cached.HasLayout);
        Assert.True(uncached.HasLayout);
    }

    private static Paragraph CreateLayout()
    {
        var paragraph = new Paragraph(1);
        UpdateLayout(paragraph);
        return paragraph;
    }

    private static void UpdateLayout(Paragraph paragraph)
    {
        var source = new SourceBuffer("a", new FormatTree(new FormatPiece(new TestMeasurableFormat(), 1)));
        paragraph.Update(100f, source[..], null);
    }
}
