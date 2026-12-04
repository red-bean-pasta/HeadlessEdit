using HeadlessTextBox.Compositing.Contracts;
using HeadlessTextBox.Compositing.Storage;
using HeadlessTextBox.Formatting;
using HeadlessTextBox.Positioning;
using HeadlessTextBox.Serialization;
using HeadlessTextBox.Storage.Avl;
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
        var bridge = new FormatTree(new FormatPiece(f1, 10)).Change(2, 4, f2);
        var removedBridge = bridge.Remove(2, 4);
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
    public void TextPiece_TryMergeAndTextTreeRemove_CoalesceStrictlyInDocumentOrder()
    {
        var origLeft = new TextPiece(0, 3, TextPiece.SourceType.Original);
        var origRight = new TextPiece(3, 4, TextPiece.SourceType.Original);
        var addPiece = new TextPiece(0, 2, TextPiece.SourceType.Add);
        var nonContiguous = new TextPiece(4, 2, TextPiece.SourceType.Original);

        Assert.True(origLeft.TryMerge(origRight, out var merged));
        Assert.Equal(new TextPiece(0, 7, TextPiece.SourceType.Original), merged);

        Assert.False(origRight.TryMerge(origLeft, out _));
        Assert.False(origLeft.TryMerge(nonContiguous, out _));
        Assert.False(origLeft.TryMerge(addPiece, out _));

        // Splitting an Original piece with an Add insertion and then removing the Add insertion
        // restores and coalesces the contiguous Original piece.
        var splitAndRestored = new TextTree(new TextPiece(0, 7, TextPiece.SourceType.Original))
            .Insert(3, addPiece)
            .Remove(3, 2);
        Assert.Equal(new[] { new TextPiece(0, 7, TextPiece.SourceType.Original) }, CollectPieces(splitAndRestored));
    }

    private static readonly SummarizeNode<FormatPiece, LengthSummary> SummarizeFormat =
        static (piece, left, right) => new LengthSummary(piece.Length + left.Length + right.Length);

    private static readonly WeightedNodeUpdater<FormatPiece, int, IFormat> ExtendFormatDelegate =
        static (existing, _, delta) => (existing with { Length = existing.Length + delta }, existing.Format);

    private static readonly WeightedNodeUpdater<FormatPiece, FormatPiece, int> ReplaceFormatDelegate =
        static (_, _, replacement) => (replacement, 0);

    private static void AssertAvlBalanced<T, TSummary>(
        AvlNode<T, TSummary>? node,
        Func<T, TSummary, TSummary, TSummary> expectedSummary)
    {
        if (node is null)
            return;

        var leftDepth = node.Left?.Depth ?? 0;
        var rightDepth = node.Right?.Depth ?? 0;
        Assert.InRange(leftDepth - rightDepth, -1, 1);
        Assert.Equal(Math.Max(leftDepth, rightDepth) + 1, node.Depth);

        var leftSummary = node.Left is not null ? node.Left.Summary : default!;
        var rightSummary = node.Right is not null ? node.Right.Summary : default!;
        Assert.Equal(expectedSummary(node.Value, leftSummary, rightSummary), node.Summary);

        AssertAvlBalanced(node.Left, expectedSummary);
        AssertAvlBalanced(node.Right, expectedSummary);
    }

    private static List<T> CollectAvlValues<T, TSummary>(AvlNode<T, TSummary>? root)
    {
        var values = new List<T>();
        using var cursor = AvlCursor<T, TSummary>.FromStart(root);
        while (cursor.MoveNext())
            values.Add(cursor.Current);
        return values;
    }

    [Fact]
    public void AvlNodeAndCursor_JoinPopAndTraversal_MaintainBalanceAndContracts()
    {
        var f1 = new TestMeasurableFormat(10f);
        var f2 = new TestMeasurableFormat(20f);

        Assert.Null(AvlNode<FormatPiece, LengthSummary>.BuildBalanced(ReadOnlySpan<FormatPiece>.Empty, SummarizeFormat));

        var leftItems = Enumerable.Range(0, 31)
            .Select(i => new FormatPiece(i % 2 == 0 ? f1 : f2, 2))
            .ToArray();
        var rightItems = Enumerable.Range(0, 2)
            .Select(i => new FormatPiece(i % 2 == 0 ? f2 : f1, 3))
            .ToArray();

        var tallLeft = AvlNode<FormatPiece, LengthSummary>.BuildBalanced(leftItems, SummarizeFormat)!;
        var shortRight = AvlNode<FormatPiece, LengthSummary>.BuildBalanced(rightItems, SummarizeFormat)!;
        var mid = new AvlNode<FormatPiece, LengthSummary>(new FormatPiece(f1, 5), SummarizeFormat);

        Assert.True(tallLeft.Depth - shortRight.Depth > 2);
        var joinedLeftHeavy = AvlNode<FormatPiece, LengthSummary>.Join(tallLeft, mid, shortRight, SummarizeFormat);
        AssertAvlBalanced(joinedLeftHeavy, (v, l, r) => new LengthSummary(v.Length + l.Length + r.Length));
        Assert.Equal(
            leftItems.Append(new FormatPiece(f1, 5)).Concat(rightItems).ToArray(),
            CollectAvlValues(joinedLeftHeavy));

        // Symmetric right-heavy join with 2-arg Join.
        var tinyLeft = new AvlNode<FormatPiece, LengthSummary>(new FormatPiece(f2, 4), SummarizeFormat);
        var tallRight = AvlNode<FormatPiece, LengthSummary>.BuildBalanced(leftItems, SummarizeFormat)!;
        var joinedRightHeavy = AvlNode<FormatPiece, LengthSummary>.Join(tinyLeft, tallRight, SummarizeFormat)!;
        AssertAvlBalanced(joinedRightHeavy, (v, l, r) => new LengthSummary(v.Length + l.Length + r.Length));
        Assert.Equal(
            new[] { new FormatPiece(f2, 4) }.Concat(leftItems).ToArray(),
            CollectAvlValues(joinedRightHeavy));

        // PopSelf on single node returns null; on multi-node tree preserves balance.
        Assert.Null(new AvlNode<FormatPiece, LengthSummary>(new FormatPiece(f1, 1), SummarizeFormat).PopSelf(SummarizeFormat));
        var afterRootPop = joinedRightHeavy.PopSelf(SummarizeFormat)!;
        AssertAvlBalanced(afterRootPop, (v, l, r) => new LengthSummary(v.Length + l.Length + r.Length));
        Assert.Equal(joinedRightHeavy.Summary.Length - joinedRightHeavy.Value.Length, afterRootPop.Summary.Length);

        // AvlCursor contracts: default, before MoveNext, after exhaustion, double Dispose.
        AvlCursor<FormatPiece, LengthSummary> defaultCursor = default;
        Assert.False(defaultCursor.MoveNext());
        Assert.Throws<InvalidOperationException>(() =>
        {
            AvlCursor<FormatPiece, LengthSummary> c = default;
            _ = c.Current;
        });
        defaultCursor.Dispose();

        Assert.Throws<InvalidOperationException>(() =>
        {
            using var c = AvlCursor<FormatPiece, LengthSummary>.FromStart(afterRootPop);
            _ = c.CurrentNode;
        });

        Assert.Throws<InvalidOperationException>(() =>
        {
            var c = AvlCursor<FormatPiece, LengthSummary>.FromStart(tinyLeft);
            Assert.True(c.MoveNext());
            Assert.False(c.MoveNext());
            c.Dispose();
            c.Dispose();
            _ = c.Current;
        });
    }

    [Fact]
    public void WeightedAvl_BoundaryInsertUpdateAndZeroLengthNodeRemoval_BehaveCorrectly()
    {
        var f1 = new TestMeasurableFormat(10f);
        var f2 = new TestMeasurableFormat(20f);
        var f3 = new TestMeasurableFormat(30f);

        Assert.Throws<ArgumentOutOfRangeException>(() => new SequenceTree<FormatPiece>(new FormatPiece(f1, -1)));

        var zeroRoot = new AvlNode<FormatPiece, LengthSummary>(new FormatPiece(f1, 0), SummarizeFormat);
        var (zeroVal, zeroRel) = WeightedAvl.Find(zeroRoot, 0);
        Assert.Equal(0, zeroVal.Length);
        Assert.Equal(0, zeroRel);
        Assert.Throws<ArgumentOutOfRangeException>(() => WeightedAvl.Find(zeroRoot, -1));
        Assert.Throws<ArgumentOutOfRangeException>(() => WeightedAvl.Find(zeroRoot, 1));

        WeightedAvl.UpdateAt(zeroRoot, 0, new FormatPiece(f2, 0), ReplaceFormatDelegate, SummarizeFormat);
        Assert.Same(f2, WeightedAvl.Find(zeroRoot, 0).Value.Format);
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            WeightedAvl.UpdateAt(zeroRoot, 1, new FormatPiece(f2, 0), ReplaceFormatDelegate, SummarizeFormat));
        Assert.Null(WeightedAvl.Pop(zeroRoot, 0, SummarizeFormat));

        // Left subtree of length 3 + zero-length right root: removing from the left subtree
        // must NOT pop the zero-length root.
        var leftChild = new AvlNode<FormatPiece, LengthSummary>(new FormatPiece(f1, 3), SummarizeFormat);
        var zeroRootWithLeft = new AvlNode<FormatPiece, LengthSummary>(
            new FormatPiece(f2, 0),
            SummarizeFormat,
            left: leftChild);
        var afterLeftDelete = new SequenceTree<FormatPiece>(zeroRootWithLeft).Remove(1, 2);
        Assert.NotNull(afterLeftDelete.Root);
        Assert.Equal(1, afterLeftDelete.Length);
        Assert.Equal(0, afterLeftDelete.Root!.Value.Length);
        Assert.Equal(1, afterLeftDelete.Locate(0).Value.Length);
        Assert.Equal(0, afterLeftDelete.Locate(1).Value.Length);

        // InsertAtBoundary succeeds at item boundaries and fails loudly on mid-item offsets.
        var twoNodeRoot = new AvlNode<FormatPiece, LengthSummary>(
            new FormatPiece(f2, 4),
            SummarizeFormat,
            left: new AvlNode<FormatPiece, LengthSummary>(new FormatPiece(f1, 4), SummarizeFormat));
        Assert.Throws<ArgumentException>(() =>
            WeightedAvl.InsertAtBoundary(twoNodeRoot, 2, new FormatPiece(f3, 2), SummarizeFormat));
        Assert.Throws<ArgumentException>(() =>
            WeightedAvl.InsertAtBoundary(twoNodeRoot, 6, new FormatPiece(f3, 2), SummarizeFormat));

        var insertedAtBoundary = WeightedAvl.InsertAtBoundary(twoNodeRoot, 4, new FormatPiece(f3, 2), SummarizeFormat);
        AssertAvlBalanced(insertedAtBoundary, (v, l, r) => new LengthSummary(v.Length + l.Length + r.Length));
        Assert.Equal(
            new[] { new FormatPiece(f1, 4), new FormatPiece(f3, 2), new FormatPiece(f2, 4) },
            CollectAvlValues(insertedAtBoundary));

        // UpdateAt respects preferLeftAtBoundary at shared boundaries.
        WeightedAvl.UpdateAt(
            insertedAtBoundary,
            4,
            1,
            ExtendFormatDelegate,
            SummarizeFormat,
            preferLeftAtBoundary: true);
        Assert.Equal(
            new[] { new FormatPiece(f1, 5), new FormatPiece(f3, 2), new FormatPiece(f2, 4) },
            CollectAvlValues(insertedAtBoundary));

        // SeekCursor contracts.
        Assert.Throws<ArgumentOutOfRangeException>(() =>
        {
            using var cursor = WeightedAvl.SeekCursor(insertedAtBoundary, -1, out _);
        });
        Assert.Throws<ArgumentOutOfRangeException>(() =>
        {
            using var cursor = WeightedAvl.SeekCursor(insertedAtBoundary, insertedAtBoundary.Summary.Length, out _);
        });

        using (var seeked = WeightedAvl.SeekCursor(insertedAtBoundary, 6, out var startOffset))
        {
            Assert.Equal(1, startOffset);
            Assert.True(seeked.MoveNext());
            Assert.Equal(new FormatPiece(f3, 2), seeked.Current);
            Assert.True(seeked.MoveNext());
            Assert.Equal(new FormatPiece(f2, 4), seeked.Current);
            Assert.False(seeked.MoveNext());
        }

        // SequenceTree contracts & enumerator lifecycle.
        var nonZero = new SequenceTree<FormatPiece>(new FormatPiece(f1, 4));
        Assert.Throws<ArgumentException>(() => nonZero.Change(0, 3, new FormatPiece(f2, 2)));
        Assert.Throws<ArgumentOutOfRangeException>(() => nonZero.Change(1, int.MaxValue, new FormatPiece(f2, 2)));
        Assert.Throws<ArgumentOutOfRangeException>(() => SequenceTree<FormatPiece>.Empty.Pop(0));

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

        SequenceTree<FormatPiece>.Enumerator defaultEnum = default;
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

        // 4. Direct SequenceTree<FormatPiece> AVL balance check under prefix, suffix, interior, lopsided multi-node Remove, and Change.
        static SequenceTree<FormatPiece> BuildBalancedSequenceTree(int count, TestMeasurableFormat even, TestMeasurableFormat odd)
        {
            var items = Enumerable.Range(0, count)
                .Select(i => new FormatPiece(i % 2 == 0 ? even : odd, 6))
                .ToArray();
            var root = AvlNode<FormatPiece, LengthSummary>.BuildBalanced(items, SummarizeFormat);
            return new SequenceTree<FormatPiece>(root);
        }

        var seqTree = BuildBalancedSequenceTree(15, f1, f2); // 15 nodes * 6 = 90
        AssertAvlBalanced(seqTree.Root, (v, l, r) => new LengthSummary(v.Length + l.Length + r.Length));

        var afterPrefix = seqTree.Remove(42, 2); // start == 0 in root/mid node
        AssertAvlBalanced(afterPrefix.Root, (v, l, r) => new LengthSummary(v.Length + l.Length + r.Length));
        Assert.Equal(88, afterPrefix.Length);

        var afterSuffix = BuildBalancedSequenceTree(15, f1, f2).Remove(46, 2); // end == Length in node
        AssertAvlBalanced(afterSuffix.Root, (v, l, r) => new LengthSummary(v.Length + l.Length + r.Length));
        Assert.Equal(88, afterSuffix.Length);

        var afterInterior = BuildBalancedSequenceTree(15, f1, f2).Remove(44, 2); // interior split in root node
        AssertAvlBalanced(afterInterior.Root, (v, l, r) => new LengthSummary(v.Length + l.Length + r.Length));
        Assert.Equal(88, afterInterior.Length);

        var afterCrossChange = BuildBalancedSequenceTree(15, f1, f2).Change(20, 24, new FormatPiece(f3, 24));
        AssertAvlBalanced(afterCrossChange.Root, (v, l, r) => new LengthSummary(v.Length + l.Length + r.Length));
        Assert.Equal(90, afterCrossChange.Length);

        // Removing an entire deep right subtree (nodes 16..30 of a 31-node tree) drops right depth to 0;
        // Join must rebalance the remaining depth-5 left subtree without leaving balance factor > 1.
        var deepTree = BuildBalancedSequenceTree(31, f1, f2); // 31 * 6 = 186
        var lopsidedRemoved = deepTree.Remove(96, 90);
        AssertAvlBalanced(lopsidedRemoved.Root, (v, l, r) => new LengthSummary(v.Length + l.Length + r.Length));
        Assert.Equal(96, lopsidedRemoved.Length);
    }
}

[Collection("ICU Collection")]
public class DocumentBoundsRegressionTests
{
    private static readonly TestMeasurableFormat DefaultFormat = new(charWidth: 10f);

    [Fact]
    public void Document_EmptyAndTrailingNewlineEdits_SucceedWithStrictNodeGuards()
    {
        var emptyBox = new TextBox(0f, 0f, 200f, 200f);
        emptyBox.Buffer.Insert("\n".AsSpan(), DefaultFormat);
        Assert.Equal("\n", TextSerializer.Serialize(emptyBox.Content));
        Assert.Equal(40f, emptyBox.MeasureContentHeight());

        var trailingBox = new TextBox(0f, 0f, 200f, 200f, "a\n", new FormatTree(new FormatPiece(DefaultFormat, 2)));
        trailingBox.Buffer.UpdateCaret(2, 0, toLeft: false);
        trailingBox.Buffer.Insert("\n".AsSpan(), DefaultFormat);
        Assert.Equal("a\n\n", TextSerializer.Serialize(trailingBox.Content));
        Assert.Equal(60f, trailingBox.MeasureContentHeight());

        trailingBox.Buffer.UpdateCaret(1, 2, toLeft: false); // "\n\n"
        trailingBox.Buffer.Delete();
        Assert.Equal("a", TextSerializer.Serialize(trailingBox.Content));
        Assert.Equal(20f, trailingBox.MeasureContentHeight());

        var singleTrailing = new TextBox(0f, 0f, 200f, 200f, "a\n", new FormatTree(new FormatPiece(DefaultFormat, 2)));
        singleTrailing.Buffer.UpdateCaret(1, 0, toLeft: false);
        singleTrailing.Buffer.Delete();
        Assert.Equal("a", TextSerializer.Serialize(singleTrailing.Content));
        Assert.Equal(20f, singleTrailing.MeasureContentHeight());
    }

    [Fact]
    public void Document_CompositionContractsAndMultiParagraphEdits_PreserveAvlAndHeightInvariants()
    {
        Assert.Equal(typeof(object), typeof(Document).BaseType);
        Assert.DoesNotContain(
            typeof(Paragraph).GetInterfaces(),
            i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IBranch<>));
        Assert.True(typeof(IWeighted).IsAssignableFrom(typeof(Paragraph)));
        Assert.Null(typeof(Paragraph).GetMethod(nameof(IBranch<TextPiece>.Split)));
        Assert.Null(typeof(Document).GetMethod("InsertAndBalance"));
        Assert.Null(typeof(Document).GetMethod("ReplaceAndBalance"));
        Assert.Null(typeof(Document).GetMethod("UpdateValueAt"));
        Assert.Null(typeof(Document).GetMethod("Pop"));
        Assert.Null(typeof(Document).GetProperty("TotalLength"));

        var initialText = string.Join('\n', Enumerable.Range(0, 12).Select(i => $"P{i:D2}"));
        var buffer = new SourceBuffer(initialText, new FormatTree(new FormatPiece(DefaultFormat, initialText.Length)));
        var doc = Document.Build(200f, buffer);

        static void AssertDocumentBalanced(AvlNode<Paragraph, ParagraphSummary>? node)
        {
            if (node is null)
                return;

            var leftDepth = node.Left?.Depth ?? 0;
            var rightDepth = node.Right?.Depth ?? 0;
            Assert.InRange(leftDepth - rightDepth, -1, 1);
            Assert.Equal(Math.Max(leftDepth, rightDepth) + 1, node.Depth);

            var leftLen = node.Left?.Summary.Length ?? 0;
            var rightLen = node.Right?.Summary.Length ?? 0;
            var leftH = node.Left?.Summary.ScaledHeight ?? 0;
            var rightH = node.Right?.Summary.ScaledHeight ?? 0;
            Assert.Equal(new ParagraphSummary(node.Value.Length + leftLen + rightLen, node.Value.ScaledHeight + leftH + rightH), node.Summary);

            AssertDocumentBalanced(node.Left);
            AssertDocumentBalanced(node.Right);
        }

        AssertDocumentBalanced(doc.Root);
        Assert.Equal(initialText.Length, doc.Length);
        Assert.Equal(240f, doc.SubTreeHeightY);

        // Inline insert inside paragraph 5 updates summary in place without breaking balance.
        buffer.Insert(21, "XYZ".AsSpan(), DefaultFormat);
        doc = doc.Insert(21, 3, buffer, 200f, null);
        AssertDocumentBalanced(doc.Root);
        Assert.Equal(buffer.Length, doc.Length);
        Assert.Equal(240f, doc.SubTreeHeightY);

        // Multi-paragraph removal collapsing paragraphs 2..9 exercises Pop + Join rebalancing.
        var removedSpan = "2\nP03\nP04\nP05XYZ\nP06\nP07\nP08\nP09\nP1".AsSpan();
        buffer.Remove(9, removedSpan.Length);
        doc = doc.Remove(9, removedSpan.Length, buffer, 200f, null);
        AssertDocumentBalanced(doc.Root);
        Assert.Equal(buffer.Length, doc.Length);
        Assert.Equal(80f, doc.SubTreeHeightY);
    }
}
