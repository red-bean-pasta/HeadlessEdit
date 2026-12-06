using HeadlessEdit.Compositing.Contracts;
using HeadlessEdit.Compositing.Storage;
using HeadlessEdit.Formatting;
using HeadlessEdit.Serialization;
using HeadlessEdit.Tests.Fixtures;
using HeadlessEdit.TextStoring;
using HeadlessEdit.Utils;
using Xunit;

namespace HeadlessEdit.Tests;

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

    [Fact]
    public void TryGetContiguousText_AndCopyTextTo_HandleSinglePieceFragmentedChunksAndBounds()
    {
        var f = new TestMeasurableFormat(10f);
        var buffer = new SourceBuffer("HelloWorld", new FormatTree(new FormatPiece(f, 10)));

        // Single Original piece is contiguous.
        Assert.True(buffer.TryGetContiguousText(0, 0, out var empty));
        Assert.True(empty.IsEmpty);
        Assert.True(buffer.TryGetContiguousText(2, 5, out var originalSlice));
        Assert.Equal("lloWo", originalSlice.ToString());
        Assert.True(buffer.Slice(2, 5).GetTextSpan() == originalSlice);

        // Inserting into the middle splits Original into Original + Add + Original.
        buffer.Insert(5, "___".AsSpan(), f);
        Assert.True(buffer.TryGetContiguousText(0, 5, out var leftOriginal));
        Assert.Equal("Hello", leftOriginal.ToString());
        Assert.True(buffer.TryGetContiguousText(5, 3, out var addSlice));
        Assert.Equal("___", addSlice.ToString());
        Assert.True(buffer.Slice(5, 3).GetTextSpan() == addSlice);
        Assert.False(buffer.TryGetContiguousText(4, 3, out _));
        Assert.Equal("o__", buffer.Slice(4, 3).GetTextSpan().ToString());

        // CopyTextTo preserves exact output for both contiguous and fragmented slices, and validates destination length first.
        Span<char> dest = stackalloc char[6];
        buffer.CopyTextTo(3, 6, dest);
        Assert.Equal("lo___W", dest.ToString());
        Assert.Throws<ArgumentException>("destination", () => buffer.CopyTextTo(0, 2, new char[1]));

        // Fill the rest of the first Add chunk after the three underscores.
        buffer.Insert(buffer.Length, new string('a', TextAddBuffer.DefaultChunkSize - 3).AsSpan(), f);
        var boundaryOffset = buffer.Length;
        buffer.Insert(boundaryOffset, "TAIL_CHUNK".AsSpan(), f);
        Assert.False(buffer.TryGetContiguousText(boundaryOffset - 2, 4, out _));
        Assert.Equal("aaTA", buffer.Slice(boundaryOffset - 2, 4).GetTextSpan().ToString());
        Assert.True(buffer.TryGetContiguousText(boundaryOffset, 10, out var tailChunk));
        Assert.Equal("TAIL_CHUNK", tailChunk.ToString());

        Assert.Throws<ArgumentOutOfRangeException>("start", () => buffer.TryGetContiguousText(-1, 1, out _));
        Assert.Throws<ArgumentOutOfRangeException>("length", () => buffer.TryGetContiguousText(0, buffer.Length + 1, out _));
    }

    [Theory]
    [InlineData(-1, 0)]
    [InlineData(0, -1)]
    [InlineData(4, 0)]
    [InlineData(2, 2)]
    [InlineData(int.MaxValue, 1)]
    public void SourceRef_WithInvalidRangeOrShorterFormat_Throws(int offset, int length)
    {
        var text = new TextStorage("abc");
        var format = new FormatStorage(new FormatTree(new FormatPiece(new TestMeasurableFormat(10f), 3)));

        Assert.Throws<ArgumentOutOfRangeException>("offset", () =>
        {
            _ = new SourceRef(offset, length, text, format);
        });
    }

    [Fact]
    public void SourceRef_WhenFormatIsShorterThanSlice_Throws()
    {
        var text = new TextStorage("abc");
        var shorterFormat = new FormatStorage(new FormatTree(new FormatPiece(new TestMeasurableFormat(10f), 2)));

        Assert.Throws<ArgumentOutOfRangeException>("offset", () =>
        {
            _ = new SourceRef(0, 3, text, shorterFormat);
        });
    }
}
