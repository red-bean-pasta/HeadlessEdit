using HeadlessTextBox.Compositing.Contracts;
using HeadlessTextBox.Formatting;
using HeadlessTextBox.Serialization;
using HeadlessTextBox.Tests.Fixtures;
using HeadlessTextBox.Utils;
using Xunit;

namespace HeadlessTextBox.Tests;

public class SourceBufferTests
{
    [Fact]
    public void FormatTree_Extend_OnEmptyTreeOrOutOfRange_Throws()
    {
        Assert.Throws<InvalidOperationException>(() => FormatTree.Empty.Extend(0, 1));

        var format = new TestMeasurableFormat(10f);
        var tree = FormatTree.Empty.Append(new FormatPiece(format, 3));
        Assert.Throws<ArgumentOutOfRangeException>(() => tree.Extend(-1, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => tree.Extend(4, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => tree.Extend(0, -1));
    }

    [Fact]
    public void SlicedEnumerate_WithAppendedFormatPieces_YieldsAllElementsInOrder()
    {
        var f1 = new TestMeasurableFormat(10f);
        var f2 = new TestMeasurableFormat(20f);
        var formatTree = FormatTree.Empty
            .Append(new FormatPiece(f1, 2))
            .Append(new FormatPiece(f2, 3));
        var buffer = new SourceBuffer("Hello", formatTree);

        var elements = new List<TextElement>();
        using (var enumerator = buffer.SlicedEnumerate(0, buffer.Length))
        {
            while (enumerator.MoveNext())
                elements.Add(enumerator.Current);
        }

        Assert.Equal(5, elements.Count);
        Assert.Equal("Hello", new string(elements.Select(e => e.Char).ToArray()));
        Assert.Same(f1, elements[0].Format);
        Assert.Same(f1, elements[1].Format);
        Assert.Same(f2, elements[2].Format);
        Assert.Same(f2, elements[3].Format);
        Assert.Same(f2, elements[4].Format);
    }

    [Fact]
    public void InsertEnumerable_WithMismatchedLength_ThrowsWithoutMutating()
    {
        var f1 = new TestMeasurableFormat(10f);
        var f2 = new TestMeasurableFormat(20f);
        var buffer = new SourceBuffer("AB", FormatTree.Empty.Append(new FormatPiece(f1, 2)));

        IEnumerable<FormatPiece> shortFormats = new[] { new FormatPiece(f2, 1) };
        Assert.Throws<AssertException.AssertFailedException>(() =>
            buffer.Insert(1, "XY".AsSpan(), shortFormats));

        IEnumerable<FormatPiece> negativeFormats = new[] { new FormatPiece(f2, 3), new FormatPiece(f2, -1) };
        Assert.Throws<AssertException.AssertFailedException>(() =>
            buffer.Insert(1, "XY".AsSpan(), negativeFormats));

        Assert.Equal(2, buffer.Length);
        Assert.Equal("AB", TextSerializer.Serialize(buffer));
    }

    [Fact]
    public void Insert_WithoutFormatOnEmptyBuffer_ThrowsWithoutMutatingText()
    {
        var buffer = new SourceBuffer();

        Assert.Throws<InvalidOperationException>(() => buffer.Insert(0, "AB".AsSpan()));
        Assert.Equal(0, buffer.Length);
        Assert.Equal(string.Empty, TextSerializer.Serialize(buffer));
    }

    [Fact]
    public void InsertAndReplace_WithNullFormatInPiece_ThrowsWithoutMutating()
    {
        var f1 = new TestMeasurableFormat(10f);
        var buffer = new SourceBuffer("AB", FormatTree.Empty.Append(new FormatPiece(f1, 2)));

        Assert.Throws<ArgumentNullException>(() =>
            buffer.Insert(1, "XY".AsSpan(), new FormatPiece[] { new(null!, 2) }.AsSpan()));
        Assert.Throws<ArgumentNullException>(() =>
            buffer.Replace(0, 1, "X".AsSpan(), new FormatPiece[] { new(null!, 1) }.AsSpan()));

        Assert.Equal(2, buffer.Length);
        Assert.Equal("AB", TextSerializer.Serialize(buffer));
    }
}
