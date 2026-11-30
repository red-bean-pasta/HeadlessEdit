using HeadlessTextBox.Compositing.Contracts;
using HeadlessTextBox.Compositing.Storage;
using HeadlessTextBox.Formatting;
using HeadlessTextBox.Serialization;
using HeadlessTextBox.Storage.WeightedTree;
using HeadlessTextBox.Tests.Fixtures;
using HeadlessTextBox.TextStoring;
using Xunit;

namespace HeadlessTextBox.Tests;

public class WeightedTreeTests
{
    private static List<FormatPiece> CollectPieces(FormatTree tree)
    {
        var pieces = new List<FormatPiece>();
        using var enumerator = tree.GetEnumerator();
        while (enumerator.MoveNext())
            pieces.Add(enumerator.Current);
        return pieces;
    }

    private static List<FormatPiece> CollectSlice(FormatTree tree, int start, int length)
    {
        var pieces = new List<FormatPiece>();
        using var enumerator = tree.SliceEnumerate(start, length);
        while (enumerator.MoveNext())
            pieces.Add(enumerator.Current);
        return pieces;
    }

    private static List<TextPiece> CollectPieces(TextTree tree)
    {
        var pieces = new List<TextPiece>();
        using var enumerator = tree.GetEnumerator();
        while (enumerator.MoveNext())
            pieces.Add(enumerator.Current);
        return pieces;
    }

    private static List<TextPiece> CollectSlice(TextTree tree, int start, int length)
    {
        var pieces = new List<TextPiece>();
        using var enumerator = tree.SlicedEnumerate(start, length);
        while (enumerator.MoveNext())
            pieces.Add(enumerator.Current);
        return pieces;
    }

    [Fact]
    public void FormatTree_ConstructorsAndEmptyImmutability_EnforceInvariants()
    {
        var f1 = new TestMeasurableFormat(10f);

        var defaultEmpty = new FormatTree();
        Assert.Equal(0, defaultEmpty.Length);
        Assert.Empty(CollectPieces(defaultEmpty));

        var zeroLengthEmpty = new FormatTree(new FormatPiece(f1, 0));
        Assert.Equal(0, zeroLengthEmpty.Length);
        Assert.Empty(CollectPieces(zeroLengthEmpty));

        Assert.Throws<ArgumentNullException>(() => new FormatTree(new FormatPiece(null!, 2)));
        Assert.Throws<ArgumentOutOfRangeException>(() => new FormatTree(new FormatPiece(f1, -1)));

        var built = FormatTree.Empty
            .Append(new FormatPiece(f1, 3))
            .Insert(1, new FormatPiece(f1, 2));
        Assert.Equal(5, built.Length);
        Assert.Equal(0, FormatTree.Empty.Length);
        Assert.Empty(CollectPieces(FormatTree.Empty));
    }

    [Fact]
    public void FormatTree_Locate_ThrowsOnEmptyAndOutOfRange_AndPreservesEndOfNonEmptyTree()
    {
        var f1 = new TestMeasurableFormat(10f);
        var f2 = new TestMeasurableFormat(20f);

        Assert.Throws<ArgumentOutOfRangeException>(() => FormatTree.Empty.Locate(0));
        Assert.Throws<ArgumentOutOfRangeException>(() => FormatTree.Empty.Locate(^0));

        var tree = FormatTree.Empty
            .Append(new FormatPiece(f1, 2))
            .Append(new FormatPiece(f2, 3));

        Assert.Throws<ArgumentOutOfRangeException>(() => tree.Locate(-1));
        Assert.Throws<ArgumentOutOfRangeException>(() => tree.Locate(tree.Length + 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => tree.Locate(^(tree.Length + 1)));

        var (endPiece, endOffset) = tree.Locate(tree.Length);
        Assert.Equal(new FormatPiece(f2, 3), endPiece);
        Assert.Equal(3, endOffset);

        var (fromEndPiece, fromEndOffset) = tree.Locate(^0);
        Assert.Equal(new FormatPiece(f2, 3), fromEndPiece);
        Assert.Equal(3, fromEndOffset);

        var emptyStorage = new FormatStorage();
        Assert.False(emptyStorage.TryGetFormatAt(0, out var missingFormat));
        Assert.Null(missingFormat);

        var storage = new FormatStorage(tree);
        Assert.True(storage.TryGetFormatAt(storage.Length, out var trailingFormat));
        Assert.Same(f2, trailingFormat);
    }

    [Fact]
    public void FormatTree_InsertAndAppend_ValidateBoundsAndPieces_AndCoalesceOrSplitCorrectly()
    {
        var f1 = new TestMeasurableFormat(10f);
        var f2 = new TestMeasurableFormat(20f);

        Assert.Throws<ArgumentOutOfRangeException>(() => FormatTree.Empty.Insert(-1, new FormatPiece(f1, 1)));
        Assert.Throws<ArgumentOutOfRangeException>(() => FormatTree.Empty.Insert(1, new FormatPiece(f1, 1)));
        Assert.Throws<ArgumentOutOfRangeException>(() => FormatTree.Empty.Insert(1, new FormatPiece(f1, 0)));
        Assert.Throws<ArgumentOutOfRangeException>(() => FormatTree.Empty.Insert(0, new FormatPiece(f1, -1)));
        Assert.Throws<ArgumentNullException>(() => FormatTree.Empty.Insert(0, new FormatPiece(null!, 1)));

        var emptyNoOp = FormatTree.Empty.Insert(0, new FormatPiece(f1, 0));
        Assert.Equal(0, emptyNoOp.Length);

        var tree = FormatTree.Empty.Append(new FormatPiece(f1, 4));
        Assert.Same(tree, tree.Insert(2, new FormatPiece(f2, 0)));
        Assert.Throws<ArgumentOutOfRangeException>(() => tree.Insert(-1, new FormatPiece(f2, 1)));
        Assert.Throws<ArgumentOutOfRangeException>(() => tree.Insert(5, new FormatPiece(f2, 1)));
        Assert.Throws<ArgumentOutOfRangeException>(() => tree.Insert(5, new FormatPiece(f2, 0)));
        Assert.Throws<ArgumentOutOfRangeException>(() => tree.Insert(0, new FormatPiece(f2, -1)));
        Assert.Throws<ArgumentNullException>(() => tree.Insert(0, new FormatPiece(null!, 2)));

        tree = tree.Append(new FormatPiece(f1, 2)); // coalesces to f1:6
        Assert.Equal(new[] { new FormatPiece(f1, 6) }, CollectPieces(tree));

        tree = tree.Insert(2, new FormatPiece(f2, 3)); // splits into f1:2, f2:3, f1:4
        Assert.Equal(
            new[]
            {
                new FormatPiece(f1, 2),
                new FormatPiece(f2, 3),
                new FormatPiece(f1, 4)
            },
            CollectPieces(tree));
    }

    [Fact]
    public void FormatTree_Remove_HandlesNoOpsFullRemovalAndInvalidRanges()
    {
        var f1 = new TestMeasurableFormat(10f);
        var f2 = new TestMeasurableFormat(20f);

        Assert.Same(FormatTree.Empty, FormatTree.Empty.Remove(0, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => FormatTree.Empty.Remove(-1, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => FormatTree.Empty.Remove(0, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => FormatTree.Empty.Remove(1, 0));

        var tree = FormatTree.Empty
            .Append(new FormatPiece(f1, 3))
            .Append(new FormatPiece(f2, 4));

        Assert.Same(tree, tree.Remove(0, 0));
        Assert.Same(tree, tree.Remove(tree.Length, 0));

        Assert.Throws<ArgumentOutOfRangeException>(() => tree.Remove(-1, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => tree.Remove(0, -1));
        Assert.Throws<ArgumentOutOfRangeException>(() => tree.Remove(tree.Length + 1, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => tree.Remove(5, 3));
        Assert.Throws<ArgumentOutOfRangeException>(() => tree.Remove(1, int.MaxValue));

        var emptied = tree.Remove(0, tree.Length);
        Assert.Equal(0, emptied.Length);
        Assert.Empty(CollectPieces(emptied));
        Assert.Throws<ArgumentOutOfRangeException>(() => emptied.Locate(0));
    }

    [Fact]
    public void FormatTree_Change_ValidatesArguments_AndUpdatesPartialAndMultiNodeRanges()
    {
        var f1 = new TestMeasurableFormat(10f);
        var f2 = new TestMeasurableFormat(20f);
        var f3 = new TestMeasurableFormat(30f);

        Assert.Same(FormatTree.Empty, FormatTree.Empty.Change(0, 0, f1));
        Assert.Throws<ArgumentNullException>(() => FormatTree.Empty.Change(0, 0, null!));
        Assert.Throws<ArgumentOutOfRangeException>(() => FormatTree.Empty.Change(0, 1, f1));

        var tree = FormatTree.Empty
            .Append(new FormatPiece(f1, 3))
            .Append(new FormatPiece(f2, 3));

        Assert.Same(tree, tree.Change(tree.Length, 0, f3));
        Assert.Throws<ArgumentNullException>(() => tree.Change(0, 1, null!));
        Assert.Throws<ArgumentOutOfRangeException>(() => tree.Change(-1, 1, f3));
        Assert.Throws<ArgumentOutOfRangeException>(() => tree.Change(0, -1, f3));
        Assert.Throws<ArgumentOutOfRangeException>(() => tree.Change(4, 3, f3));
        Assert.Throws<ArgumentOutOfRangeException>(() => tree.Change(1, int.MaxValue, f3));

        var updated = tree.Change(1, 4, f3);
        Assert.Equal(6, updated.Length);
        Assert.Equal(
            new[]
            {
                new FormatPiece(f1, 1),
                new FormatPiece(f3, 4),
                new FormatPiece(f2, 1)
            },
            CollectPieces(updated));
    }

    [Fact]
    public void FormatTree_ChangeAndRemove_CoalesceAdjacentEqualFormats()
    {
        var f1 = new TestMeasurableFormat(10f);
        var f2 = new TestMeasurableFormat(20f);
        var f3 = new TestMeasurableFormat(30f);

        // Formatting a subrange to another format and back coalesces to a single piece.
        var initial = new FormatTree(new FormatPiece(f1, 10));
        Assert.Same(initial, initial.Change(2, 4, f1));

        var split = initial.Change(2, 4, f2);
        Assert.Equal(
            new[] { new FormatPiece(f1, 2), new FormatPiece(f2, 4), new FormatPiece(f1, 4) },
            CollectPieces(split));

        var coalesced = split.Change(2, 4, f1);
        Assert.Equal(new[] { new FormatPiece(f1, 10) }, CollectPieces(coalesced));

        // Formatting across multiple distinct pieces coalesces all interior and boundary pieces.
        var multi = FormatTree.Empty
            .Append(new FormatPiece(f1, 3))
            .Append(new FormatPiece(f2, 3))
            .Append(new FormatPiece(f3, 3))
            .Append(new FormatPiece(f1, 3));
        var fullyUnified = multi.Change(1, 10, f1);
        Assert.Equal(new[] { new FormatPiece(f1, 12) }, CollectPieces(fullyUnified));

        // Prefix/suffix formatting to match an adjacent piece coalesces cleanly.
        FormatTree BuildTwoPieces() => FormatTree.Empty
            .Append(new FormatPiece(f1, 4))
            .Append(new FormatPiece(f2, 4));
        Assert.Equal(new[] { new FormatPiece(f2, 8) }, CollectPieces(BuildTwoPieces().Change(0, 4, f2)));
        Assert.Equal(new[] { new FormatPiece(f1, 8) }, CollectPieces(BuildTwoPieces().Change(4, 4, f1)));

        // Remove bridging two equal-format pieces coalesces them into one piece.
        var removedBridge = split.Remove(2, 4);
        Assert.Equal(new[] { new FormatPiece(f1, 6) }, CollectPieces(removedBridge));
    }

    [Fact]
    public void FormatTree_SliceEnumerate_ValidatesBoundsAndEnumeratorLifecycle()
    {
        var f1 = new TestMeasurableFormat(10f);
        var f2 = new TestMeasurableFormat(20f);

        Assert.Empty(CollectSlice(FormatTree.Empty, 0, 0));
        Assert.Empty(CollectSlice(FormatTree.Empty, 0, -1));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
        {
            using var _ = FormatTree.Empty.SliceEnumerate(0, 1);
        });

        var tree = FormatTree.Empty
            .Append(new FormatPiece(f1, 2))
            .Append(new FormatPiece(f2, 3));

        Assert.Empty(CollectSlice(tree, tree.Length, 0));
        Assert.Empty(CollectSlice(tree, tree.Length, -1));
        Assert.Equal(new[] { new FormatPiece(f1, 1), new FormatPiece(f2, 2) }, CollectSlice(tree, 1, 3));

        Assert.Throws<ArgumentOutOfRangeException>(() =>
        {
            using var _ = tree.SliceEnumerate(-1, 1);
        });
        Assert.Throws<ArgumentOutOfRangeException>(() =>
        {
            using var _ = tree.SliceEnumerate(tree.Length + 1, 0);
        });
        Assert.Throws<ArgumentOutOfRangeException>(() =>
        {
            using var _ = tree.SliceEnumerate(0, -2);
        });
        Assert.Throws<ArgumentOutOfRangeException>(() =>
        {
            using var _ = tree.SliceEnumerate(3, 3);
        });
        Assert.Throws<ArgumentOutOfRangeException>(() =>
        {
            using var _ = tree.SliceEnumerate(1, int.MaxValue);
        });

        Assert.Throws<InvalidOperationException>(() =>
        {
            using var e = tree.GetEnumerator();
            _ = e.Current;
        });

        Assert.Throws<InvalidOperationException>(() =>
        {
            using var e = tree.GetEnumerator();
            while (e.MoveNext())
            { }
            Assert.False(e.MoveNext());
            _ = e.Current;
        });

        Assert.Throws<InvalidOperationException>(() =>
        {
            var e = tree.GetEnumerator();
            Assert.True(e.MoveNext());
            e.Dispose();
            e.Dispose();
            _ = e.Current;
        });

        FormatTree.NodeEnumerator defaultEnum = default;
        Assert.False(defaultEnum.MoveNext());
        defaultEnum.Dispose();
    }

    [Fact]
    public void TextTree_BoundsEmptyEdgeCasesAndCoalescing_EnforceInvariants()
    {
        var defaultEmpty = new TextTree();
        Assert.Equal(0, defaultEmpty.Length);
        Assert.Empty(CollectPieces(defaultEmpty));

        var zeroEmpty = new TextTree(new TextPiece(0, 0, TextPiece.SourceType.Original));
        Assert.Equal(0, zeroEmpty.Length);
        Assert.Empty(CollectPieces(zeroEmpty));

        Assert.Throws<ArgumentOutOfRangeException>(() => new TextTree(new TextPiece(-1, 2, TextPiece.SourceType.Original)));
        Assert.Throws<ArgumentOutOfRangeException>(() => new TextTree(new TextPiece(0, -1, TextPiece.SourceType.Original)));

        Assert.Throws<ArgumentOutOfRangeException>(() => TextTree.Empty.Locate(0));
        Assert.Throws<ArgumentOutOfRangeException>(() => TextTree.Empty.Locate(^0));
        Assert.Throws<ArgumentOutOfRangeException>(() => TextTree.Empty.Insert(1, new TextPiece(0, 0, TextPiece.SourceType.Add)));
        Assert.Throws<ArgumentOutOfRangeException>(() => TextTree.Empty.Insert(-1, new TextPiece(0, 1, TextPiece.SourceType.Add)));
        Assert.Throws<ArgumentOutOfRangeException>(() => TextTree.Empty.Insert(0, new TextPiece(-1, 1, TextPiece.SourceType.Add)));
        Assert.Throws<ArgumentOutOfRangeException>(() => TextTree.Empty.Insert(0, new TextPiece(0, -1, TextPiece.SourceType.Add)));
        Assert.Same(TextTree.Empty, TextTree.Empty.Remove(0, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => TextTree.Empty.Remove(0, 1));
        Assert.Empty(CollectSlice(TextTree.Empty, 0, 0));
        Assert.Empty(CollectSlice(TextTree.Empty, 0, -1));

        var tree = TextTree.Empty
            .Insert(0, new TextPiece(0, 2, TextPiece.SourceType.Original))
            .Insert(2, new TextPiece(2, 3, TextPiece.SourceType.Original)); // coalesces to 0..5
        Assert.Equal(0, TextTree.Empty.Length);
        Assert.Equal(new[] { new TextPiece(0, 5, TextPiece.SourceType.Original) }, CollectPieces(tree));

        var (endPiece, endOffset) = tree.Locate(tree.Length);
        Assert.Equal(new TextPiece(0, 5, TextPiece.SourceType.Original), endPiece);
        Assert.Equal(5, endOffset);
        Assert.Throws<ArgumentOutOfRangeException>(() => tree.Locate(-1));
        Assert.Throws<ArgumentOutOfRangeException>(() => tree.Locate(tree.Length + 1));

        Assert.Same(tree, tree.Insert(2, new TextPiece(0, 0, TextPiece.SourceType.Add)));
        Assert.Throws<ArgumentOutOfRangeException>(() => tree.Insert(6, new TextPiece(0, 1, TextPiece.SourceType.Add)));

        Assert.Same(tree, tree.Remove(0, 0));
        Assert.Same(tree, tree.Remove(tree.Length, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => tree.Remove(-1, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => tree.Remove(3, 3));
        Assert.Throws<ArgumentOutOfRangeException>(() => tree.Remove(1, int.MaxValue));

        var emptied = tree.Remove(0, tree.Length);
        Assert.Equal(0, emptied.Length);
        Assert.Throws<ArgumentOutOfRangeException>(() => emptied.Locate(0));

        Assert.Empty(CollectSlice(tree, tree.Length, 0));
        Assert.Empty(CollectSlice(tree, tree.Length, -1));
        Assert.Equal(new[] { new TextPiece(1, 3, TextPiece.SourceType.Original) }, CollectSlice(tree, 1, 3));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
        {
            using var _ = tree.SlicedEnumerate(0, -2);
        });
        Assert.Throws<ArgumentOutOfRangeException>(() =>
        {
            using var _ = tree.SlicedEnumerate(1, int.MaxValue);
        });
    }

    [Fact]
    public void NodeBase_ContractsAndZeroLengthNodeRemoval_BehaveCorrectly()
    {
        var f1 = new TestMeasurableFormat(10f);
        var f2 = new TestMeasurableFormat(20f);

        Assert.Throws<ArgumentOutOfRangeException>(() => new TestNode(new FormatPiece(f1, -1)));

        var zeroRoot = new TestNode(new FormatPiece(f1, 0));
        var (zeroVal, zeroRel) = zeroRoot.Locate(0);
        Assert.Equal(0, zeroVal.Length);
        Assert.Equal(0, zeroRel);
        Assert.Throws<ArgumentOutOfRangeException>(() => zeroRoot.Locate(-1));
        Assert.Throws<ArgumentOutOfRangeException>(() => zeroRoot.Locate(1));

        var replacedZero = zeroRoot.Replace(new FormatPiece(f2, 0), 0);
        Assert.Same(f2, replacedZero.Locate(0).Value.Format);
        Assert.Throws<ArgumentOutOfRangeException>(() => zeroRoot.Replace(new FormatPiece(f2, 0), 1));
        Assert.Null(zeroRoot.Pop(0));

        // Left subtree of length 3 + zero-length right root: removing from the left subtree
        // must NOT trigger 0 == 0 in RemoveAndBalance and pop the zero-length root.
        var leftChild = new TestNode(new FormatPiece(f1, 3));
        var zeroRootWithLeft = new TestNode(new FormatPiece(f2, 0), leftChild, null);
        var afterLeftDelete = zeroRootWithLeft.Remove(1, 2);
        Assert.NotNull(afterLeftDelete);
        Assert.Equal(1, afterLeftDelete!.TotalLength);
        Assert.Equal(0, afterLeftDelete.CurrentValue.Length);
        Assert.Equal(1, afterLeftDelete.Locate(0).Value.Length);
        Assert.Equal(0, afterLeftDelete.Locate(1).Value.Length);

        var nonZero = new TestNode(new FormatPiece(f1, 4));
        Assert.Throws<ArgumentException>(() => nonZero.Change(new FormatPiece(f2, 2), 0, 3));
        Assert.Throws<ArgumentOutOfRangeException>(() => nonZero.Change(new FormatPiece(f2, 2), 1, int.MaxValue));

        Assert.Throws<ArgumentNullException>(() =>
        {
            using var _ = new Node<FormatPiece>.NodeEnumerator(null!);
        });
        Assert.Throws<ArgumentOutOfRangeException>(() =>
        {
            using var _ = nonZero.SliceEnumerate(0, -2);
        });
        Assert.Throws<ArgumentOutOfRangeException>(() =>
        {
            using var _ = nonZero.SliceEnumerate(1, int.MaxValue);
        });
        Assert.Throws<InvalidOperationException>(() =>
        {
            using var e = nonZero.SliceEnumerate(0, 2);
            _ = e.Current;
        });
        Assert.Throws<InvalidOperationException>(() =>
        {
            using var e = nonZero.SliceEnumerate(0, 2);
            Assert.True(e.MoveNext());
            Assert.False(e.MoveNext());
            _ = e.Current;
        });
        Assert.Throws<InvalidOperationException>(() =>
        {
            var e = nonZero.SliceEnumerate(0, 2);
            Assert.True(e.MoveNext());
            e.Dispose();
            e.Dispose();
            _ = e.Current;
        });

        Node<FormatPiece>.NodeEnumerator defaultEnum = default;
        Assert.False(defaultEnum.MoveNext());
        defaultEnum.Dispose();
    }

    [Fact]
    public void SourceBuffer_SlicedEnumerate_ValidatesBoundsAndOverflow()
    {
        var f1 = new TestMeasurableFormat(10f);
        var buffer = new SourceBuffer("Hello", new FormatTree(new FormatPiece(f1, 5)));

        using (var emptyAtEnd = buffer.SlicedEnumerate(buffer.Length, 0))
            Assert.False(emptyAtEnd.MoveNext());

        using (var toEnd = buffer.SlicedEnumerate(buffer.Length, -1))
            Assert.False(toEnd.MoveNext());

        Assert.Throws<ArgumentOutOfRangeException>(() =>
        {
            using var _ = buffer.SlicedEnumerate(0, -2);
        });
        Assert.Throws<ArgumentOutOfRangeException>(() =>
        {
            using var _ = buffer.SlicedEnumerate(-1, 0);
        });
        Assert.Throws<ArgumentOutOfRangeException>(() =>
        {
            using var _ = buffer.SlicedEnumerate(1, int.MaxValue);
        });
    }

    private sealed class TestNode : Node<FormatPiece>
    {
        public int TotalLength => SubTreeLength;
        public FormatPiece CurrentValue => Value;

        public TestNode(FormatPiece value, TestNode? left = null, TestNode? right = null)
            : base(value, left, right)
        { }

        public (FormatPiece Value, int RelativeIndex) Locate(int index) => Find(index);
        public TestNode Replace(FormatPiece value, int index) => (TestNode)ReplaceAndBalance(value, index);
        public TestNode? Pop(int index) => (TestNode?)PopAndBalance(index);
        public TestNode? Remove(int start, int length) => (TestNode?)RemoveAndBalance(start, length);
        public TestNode Change(FormatPiece value, int start, int length) => (TestNode)ChangeAndBalance(value, start, length);
        public NodeEnumerator SliceEnumerate(int start, int length) => GetEnumerator(start, length);

        public void AssertAvlBalanced()
        {
            var left = (TestNode?)LeftSubNode;
            var right = (TestNode?)RightSubNode;
            var leftH = left?.SubTreeHeight ?? 0;
            var rightH = right?.SubTreeHeight ?? 0;
            Assert.InRange(leftH - rightH, -1, 1);
            Assert.Equal(Math.Max(leftH, rightH) + 1, SubTreeHeight);
            Assert.Equal(Value.Length + (left?.SubTreeLength ?? 0) + (right?.SubTreeLength ?? 0), SubTreeLength);
            left?.AssertAvlBalanced();
            right?.AssertAvlBalanced();
        }

        protected override Node<FormatPiece> BuildChildNode(
            FormatPiece value,
            Node<FormatPiece>? leftSubNode = null,
            Node<FormatPiece>? rightSubNode = null)
            => new TestNode(value, (TestNode?)leftSubNode, (TestNode?)rightSubNode);
    }

    [Fact]
    public void Node_RemoveAndChange_InPlaceTrimAndInteriorSplit_PreserveBalanceAndCoalescing()
    {
        var f1 = new TestMeasurableFormat(10f);
        var f2 = new TestMeasurableFormat(20f);
        var f3 = new TestMeasurableFormat(30f);

        // 1. Single-node TextTree prefix trim, suffix trim, and interior split.
        var prefixText = new TextTree(new TextPiece(0, 10, TextPiece.SourceType.Original));
        Assert.Equal(new[] { new TextPiece(3, 7, TextPiece.SourceType.Original) }, CollectPieces(prefixText.Remove(0, 3)));
        var suffixText = new TextTree(new TextPiece(0, 10, TextPiece.SourceType.Original));
        Assert.Equal(new[] { new TextPiece(0, 7, TextPiece.SourceType.Original) }, CollectPieces(suffixText.Remove(7, 3)));
        var interiorText = new TextTree(new TextPiece(0, 10, TextPiece.SourceType.Original));
        Assert.Equal(
            new[]
            {
                new TextPiece(0, 3, TextPiece.SourceType.Original),
                new TextPiece(6, 4, TextPiece.SourceType.Original)
            },
            CollectPieces(interiorText.Remove(3, 3)));

        // 2. Single-node FormatTree prefix/suffix/interior Change + coalescing, and interior Remove coalescing.
        Assert.Equal(
            new[] { new FormatPiece(f2, 3), new FormatPiece(f1, 7) },
            CollectPieces(new FormatTree(new FormatPiece(f1, 10)).Change(0, 3, f2)));
        Assert.Equal(
            new[] { new FormatPiece(f1, 7), new FormatPiece(f2, 3) },
            CollectPieces(new FormatTree(new FormatPiece(f1, 10)).Change(7, 3, f2)));
        Assert.Equal(
            new[] { new FormatPiece(f1, 3), new FormatPiece(f2, 4), new FormatPiece(f1, 3) },
            CollectPieces(new FormatTree(new FormatPiece(f1, 10)).Change(3, 4, f2)));
        Assert.Equal(
            new[] { new FormatPiece(f1, 10) },
            CollectPieces(new FormatTree(new FormatPiece(f1, 10)).Change(3, 4, f1)));
        Assert.Equal(
            new[] { new FormatPiece(f1, 6) },
            CollectPieces(new FormatTree(new FormatPiece(f1, 10)).Remove(3, 4)));

        // 3. Multi-node FormatTree with 24 alternating pieces: cross-node Change & Remove preserve exact per-char formats.
        FormatTree BuildMultiFmt()
        {
            var fmt = FormatTree.Empty;
            for (var i = 0; i < 24; i++)
                fmt = fmt.Append(new FormatPiece(i % 2 == 0 ? f1 : f2, 4)); // total 96
            return fmt;
        }

        static List<IFormat> ExpandPerCharFormats(FormatTree tree)
        {
            var result = new List<IFormat>(tree.Length);
            foreach (var piece in CollectPieces(tree))
            {
                for (var i = 0; i < piece.Length; i++)
                    result.Add(piece.Format);
            }
            return result;
        }

        var crossChanged = BuildMultiFmt().Change(10, 20, f3); // partial piece[2] + pieces 3..6 + partial piece[7]
        Assert.Equal(96, crossChanged.Length);
        var actualCross = ExpandPerCharFormats(crossChanged);
        Assert.Equal(96, actualCross.Count);
        for (var i = 0; i < 96; i++)
        {
            var expected = i is >= 10 and < 30 ? f3 : ((i / 4) % 2 == 0 ? f1 : f2);
            Assert.Same(expected, actualCross[i]);
        }

        var prefixChanged = BuildMultiFmt().Change(0, 12, f1);
        Assert.Equal(96, prefixChanged.Length);
        var actualPrefix = ExpandPerCharFormats(prefixChanged);
        for (var i = 0; i < 96; i++)
        {
            var expected = i < 12 ? f1 : ((i / 4) % 2 == 0 ? f1 : f2);
            Assert.Same(expected, actualPrefix[i]);
        }

        // Removing an interior slice from a multi-node TextTree preserves exact piece offsets.
        var multiText = TextTree.Empty;
        for (var i = 0; i < 20; i++)
            multiText = multiText.Insert(i * 5, new TextPiece(i * 5, 5, i % 2 == 0 ? TextPiece.SourceType.Original : TextPiece.SourceType.Add));
        var removedMultiText = multiText.Remove(12, 16); // trims node at [10,15), pops [15,20) & [20,25), trims [25,30)
        Assert.Equal(84, removedMultiText.Length);
        var collectedMultiText = CollectPieces(removedMultiText);
        Assert.Equal(84, collectedMultiText.Sum(p => p.Length));
        Assert.Equal(new TextPiece(10, 2, TextPiece.SourceType.Original), collectedMultiText[2]);
        Assert.Equal(new TextPiece(28, 2, TextPiece.SourceType.Add), collectedMultiText[3]);

        // 4. Direct Node<T> (TestNode) AVL balance check under prefix, suffix, interior, and cross-node Remove/Change.
        TestNode BuildBalancedTestNode(int count)
        {
            TestNode BuildRange(int lo, int hi)
            {
                var mid = lo + (hi - lo) / 2;
                var left = lo < mid ? BuildRange(lo, mid) : null;
                var right = mid + 1 < hi ? BuildRange(mid + 1, hi) : null;
                return new TestNode(new FormatPiece(mid % 2 == 0 ? f1 : f2, 6), left, right);
            }
            return BuildRange(0, count);
        }

        var testRoot = BuildBalancedTestNode(15); // 15 nodes * 6 = 90
        testRoot.AssertAvlBalanced();

        var afterPrefix = testRoot.Remove(42, 2); // start == 0 in root/mid node
        afterPrefix!.AssertAvlBalanced();
        Assert.Equal(88, afterPrefix.TotalLength);

        var afterSuffix = BuildBalancedTestNode(15).Remove(46, 2); // end == Length in node
        afterSuffix!.AssertAvlBalanced();
        Assert.Equal(88, afterSuffix.TotalLength);

        var afterInterior = BuildBalancedTestNode(15).Remove(44, 2); // interior split in root node
        afterInterior!.AssertAvlBalanced();
        Assert.Equal(88, afterInterior.TotalLength);

        var afterCrossChange = BuildBalancedTestNode(15).Change(new FormatPiece(f3, 24), 20, 24);
        afterCrossChange.AssertAvlBalanced();
        Assert.Equal(90, afterCrossChange.TotalLength);
    }
}

[Collection("ICU Collection")]
public class DocumentBoundsRegressionTests
{
    private static readonly TestMeasurableFormat DefaultFormat = new(charWidth: 10f);

    [Fact]
    public void Document_EmptyAndTrailingNewlineEdits_SucceedWithStrictNodeGuards()
    {
        var emptyManager = new TextManager(width: 200f);
        emptyManager.Insert("\n".AsSpan(), DefaultFormat);
        Assert.Equal("\n", TextSerializer.Serialize(emptyManager));
        Assert.Equal(40f, emptyManager.Height);

        var trailingManager = new TextManager("a\n", new FormatTree(new FormatPiece(DefaultFormat, 2)), width: 200f);
        trailingManager.UpdateCaret(2, 0, toLeft: false);
        trailingManager.Insert("\n".AsSpan(), DefaultFormat);
        Assert.Equal("a\n\n", TextSerializer.Serialize(trailingManager));
        Assert.Equal(60f, trailingManager.Height);

        trailingManager.UpdateCaret(1, 2, toLeft: false); // "\n\n"
        trailingManager.Delete();
        Assert.Equal("a", TextSerializer.Serialize(trailingManager));
        Assert.Equal(20f, trailingManager.Height);

        var singleTrailing = new TextManager("a\n", new FormatTree(new FormatPiece(DefaultFormat, 2)), width: 200f);
        singleTrailing.UpdateCaret(1, 0, toLeft: false);
        singleTrailing.Delete();
        Assert.Equal("a", TextSerializer.Serialize(singleTrailing));
        Assert.Equal(20f, singleTrailing.Height);
    }
}
