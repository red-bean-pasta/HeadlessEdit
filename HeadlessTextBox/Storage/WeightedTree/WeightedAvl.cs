using HeadlessTextBox.Storage.Avl;
using HeadlessTextBox.Utils;

namespace HeadlessTextBox.Storage.WeightedTree;

public delegate (T Updated, TResult Result) WeightedNodeUpdater<T, in TState, TResult>(
    T value,
    int relativeIndex,
    TState state);

/// <summary>
/// Shared length-weighted indexing and mutation operations over <see cref="AvlNode{T, TSummary}"/>.
/// Knows <see cref="IWeighted.Length"/>, never splitting.
/// </summary>
public static class WeightedAvl
{
    public static int LeftLength<T, TSummary>(AvlNode<T, TSummary> node)
        where T : IWeighted
        where TSummary : IWeighted
    {
        ArgumentNullException.ThrowIfNull(node);
        return node.Left is not null ? node.Left.Summary.Length : 0;
    }

    public static int BeforeRightLength<T, TSummary>(AvlNode<T, TSummary> node)
        where T : IWeighted
        where TSummary : IWeighted
    {
        ArgumentNullException.ThrowIfNull(node);
        return LeftLength(node) + node.Value.Length;
    }

    public static int CheckLeftRight<T, TSummary>(AvlNode<T, TSummary> node, int index)
        where T : IWeighted
        where TSummary : IWeighted
    {
        var leftLength = LeftLength(node);
        if (index < leftLength)
            return -1;

        var beforeRight = leftLength + node.Value.Length;
        if (index < beforeRight || (index == beforeRight && node.Right is null))
            return 0;

        return 1;
    }

    public static (Slice Left, Slice Middle, Slice Right) DivideRange<T, TSummary>(
        AvlNode<T, TSummary> node,
        int start,
        int length)
        where T : IWeighted
        where TSummary : IWeighted
    {
        var leftLength = LeftLength(node);
        var beforeRight = leftLength + node.Value.Length;
        var end = start + length;

        var leftSplitPoint = Math.Clamp(leftLength, start, end);
        var rightSplitPoint = Math.Clamp(beforeRight, start, end);

        var left = new Slice(start, leftSplitPoint - start);
        var middle = new Slice(leftSplitPoint, rightSplitPoint - leftSplitPoint);
        var right = new Slice(rightSplitPoint, end - rightSplitPoint);
        return (left, middle, right);
    }

    public static (T Value, int RelativeIndex) Find<T, TSummary>(
        AvlNode<T, TSummary> root,
        Index absoluteIndex)
        where T : IWeighted
        where TSummary : IWeighted
    {
        ArgumentNullException.ThrowIfNull(root);
        var normalized = absoluteIndex.GetOffset(root.Summary.Length);
        return Find(root, normalized);
    }

    public static (T Value, int RelativeIndex) Find<T, TSummary>(
        AvlNode<T, TSummary> root,
        int absoluteIndex)
        where T : IWeighted
        where TSummary : IWeighted
    {
        ArgumentNullException.ThrowIfNull(root);
        WeightedTreeBounds.ValidateIndex(absoluteIndex, root.Summary.Length, nameof(absoluteIndex));

        var current = root;
        var remaining = absoluteIndex;
        while (true)
        {
            switch (CheckLeftRight(current, remaining))
            {
                case < 0:
                    AssertException.ThrowIf(current.Left is null, "WeightedAvl.Find expected non-null left child.");
                    current = current.Left!;
                    break;
                case 0:
                    return (current.Value, remaining - LeftLength(current));
                case > 0:
                    AssertException.ThrowIf(current.Right is null, "WeightedAvl.Find expected non-null right child.");
                    remaining -= BeforeRightLength(current);
                    current = current.Right!;
                    break;
            }
        }
    }

    public static AvlNode<T, TSummary>? Pop<T, TSummary>(
        AvlNode<T, TSummary> root,
        int index,
        SummarizeNode<T, TSummary> summarize)
        where T : IWeighted
        where TSummary : IWeighted
    {
        ArgumentNullException.ThrowIfNull(root);
        ArgumentNullException.ThrowIfNull(summarize);
        WeightedTreeBounds.ValidateIndex(index, root.Summary.Length, nameof(index));
        return PopCore(root, index, summarize);
    }

    private static AvlNode<T, TSummary>? PopCore<T, TSummary>(
        AvlNode<T, TSummary> node,
        int index,
        SummarizeNode<T, TSummary> summarize)
        where T : IWeighted
        where TSummary : IWeighted
    {
        switch (CheckLeftRight(node, index))
        {
            case < 0:
                AssertException.ThrowIf(node.Left is null, "WeightedAvl.Pop expected non-null left child.");
                node.Left = PopCore(node.Left!, index, summarize);
                break;
            case > 0:
                AssertException.ThrowIf(node.Right is null, "WeightedAvl.Pop expected non-null right child.");
                node.Right = PopCore(node.Right!, index - BeforeRightLength(node), summarize);
                break;
            case 0:
                return node.PopSelf(summarize);
        }

        node.Recalculate(summarize);
        return node.Balance(summarize);
    }

    public static TResult UpdateAt<T, TSummary, TState, TResult>(
        AvlNode<T, TSummary> root,
        int index,
        TState state,
        WeightedNodeUpdater<T, TState, TResult> updater,
        SummarizeNode<T, TSummary> summarize,
        bool preferLeftAtBoundary = false)
        where T : IWeighted
        where TSummary : IWeighted
    {
        ArgumentNullException.ThrowIfNull(root);
        ArgumentNullException.ThrowIfNull(updater);
        ArgumentNullException.ThrowIfNull(summarize);
        WeightedTreeBounds.ValidateIndex(index, root.Summary.Length, nameof(index));

        return UpdateAtCore(root, index, state, updater, summarize, preferLeftAtBoundary);
    }

    private static TResult UpdateAtCore<T, TSummary, TState, TResult>(
        AvlNode<T, TSummary> node,
        int index,
        TState state,
        WeightedNodeUpdater<T, TState, TResult> updater,
        SummarizeNode<T, TSummary> summarize,
        bool preferLeftAtBoundary)
        where T : IWeighted
        where TSummary : IWeighted
    {
        var leftLength = LeftLength(node);
        var beforeRight = leftLength + node.Value.Length;
        TResult result;

        if (index < leftLength || (preferLeftAtBoundary && index == leftLength && node.Left is not null))
        {
            AssertException.ThrowIf(node.Left is null, "WeightedAvl.UpdateAt expected non-null left child.");
            result = UpdateAtCore(node.Left!, index, state, updater, summarize, preferLeftAtBoundary);
        }
        else if (index > beforeRight || (!preferLeftAtBoundary && index == beforeRight && node.Right is not null))
        {
            AssertException.ThrowIf(node.Right is null, "WeightedAvl.UpdateAt expected non-null right child.");
            result = UpdateAtCore(node.Right!, index - beforeRight, state, updater, summarize, preferLeftAtBoundary);
        }
        else
        {
            var (updated, itemResult) = updater(node.Value, index - leftLength, state);
            if (updated is null)
                throw new InvalidOperationException("Updated node value cannot be null.");
            if (updated.Length < 0)
                throw new ArgumentOutOfRangeException(nameof(updater), "Updated node value length cannot be negative.");

            node.Value = updated;
            result = itemResult;
        }

        node.Recalculate(summarize);
        return result;
    }

    public static AvlNode<T, TSummary> InsertAtBoundary<T, TSummary>(
        AvlNode<T, TSummary> root,
        int index,
        T value,
        SummarizeNode<T, TSummary> summarize)
        where T : IWeighted
        where TSummary : IWeighted
    {
        ArgumentNullException.ThrowIfNull(root);
        ArgumentNullException.ThrowIfNull(summarize);
        WeightedTreeBounds.ValidateIndex(index, root.Summary.Length, nameof(index));
        ValidateItem(value, nameof(value));

        return InsertAtBoundaryCore(root, index, value, summarize);
    }

    private static AvlNode<T, TSummary> InsertAtBoundaryCore<T, TSummary>(
        AvlNode<T, TSummary> node,
        int index,
        T value,
        SummarizeNode<T, TSummary> summarize)
        where T : IWeighted
        where TSummary : IWeighted
    {
        var leftLength = LeftLength(node);
        var beforeRight = leftLength + node.Value.Length;

        if (index <= leftLength)
        {
            node.Left = node.Left is null
                ? new AvlNode<T, TSummary>(value, summarize)
                : InsertAtBoundaryCore(node.Left, index, value, summarize);
        }
        else if (index >= beforeRight)
        {
            node.Right = node.Right is null
                ? new AvlNode<T, TSummary>(value, summarize)
                : InsertAtBoundaryCore(node.Right, index - beforeRight, value, summarize);
        }
        else
        {
            throw new ArgumentException($"Index {index} is not on an item boundary.", nameof(index));
        }

        node.Recalculate(summarize);
        return node.Balance(summarize);
    }

    public static AvlCursor<T, TSummary> SeekCursor<T, TSummary>(
        AvlNode<T, TSummary> root,
        int start,
        out int startOffset)
        where T : IWeighted
        where TSummary : IWeighted
    {
        ArgumentNullException.ThrowIfNull(root);
        if (start < 0 || start >= root.Summary.Length)
            throw new ArgumentOutOfRangeException(nameof(start));

        var cursor = AvlCursor<T, TSummary>.CreateForSeek(root.Depth);
        try
        {
            var current = root;
            var remaining = start;

            while (true)
            {
                var leftLength = LeftLength(current);
                if (remaining < leftLength)
                {
                    AssertException.ThrowIf(
                        current.Left is null || current.Left.Summary.Length <= 0,
                        "WeightedAvl.SeekCursor expected non-empty left subtree.");
                    cursor.DescendLeft(current);
                    current = current.Left!;
                    continue;
                }

                var beforeRight = leftLength + current.Value.Length;
                if (remaining < beforeRight)
                {
                    startOffset = remaining - leftLength;
                    cursor.StopHere(current);
                    return cursor;
                }

                AssertException.ThrowIf(
                    current.Right is null || current.Right.Summary.Length <= 0,
                    "WeightedAvl.SeekCursor expected non-empty right subtree.");
                cursor.DescendRight();
                remaining -= beforeRight;
                current = current.Right!;
            }
        }
        catch
        {
            cursor.Dispose();
            throw;
        }
    }

    internal static void ValidateItem<T>(T value, string paramName) where T : IWeighted
    {
        if (value is null)
            throw new ArgumentNullException(paramName);
        if (value.Length < 0)
            throw new ArgumentOutOfRangeException(paramName, "Node value length cannot be negative.");
    }
}
