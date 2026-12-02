using HeadlessTextBox.Utils;

namespace HeadlessTextBox.Storage.Avl;

/// <summary>
/// Computes a node's cached subtree summary from its item and optional child summaries.
/// Passes <see langword="default"/> for missing children so value-type summaries avoid <see cref="Nullable{T}"/> overhead.
/// </summary>
public delegate TSummary SummarizeNode<in T, TSummary>(T value, TSummary? left, TSummary? right);

/// <summary>
/// Pure augmented AVL tree node storing an item, a cached subtree summary, child links, and tree depth.
/// Knows nothing about lengths, coordinates, or splitting.
/// </summary>
public sealed class AvlNode<T, TSummary>
{
    public T Value { get; set; }
    public TSummary Summary { get; private set; } = default!;
    public AvlNode<T, TSummary>? Left { get; set; }
    public AvlNode<T, TSummary>? Right { get; set; }
    public int Depth { get; private set; }

    private int LeftDepth => Left?.Depth ?? 0;
    private int RightDepth => Right?.Depth ?? 0;

    public AvlNode(
        T value,
        SummarizeNode<T, TSummary> summarize,
        AvlNode<T, TSummary>? left = null,
        AvlNode<T, TSummary>? right = null)
    {
        if (value is null)
            throw new ArgumentNullException(nameof(value));
        ArgumentNullException.ThrowIfNull(summarize);

        Value = value;
        Left = left;
        Right = right;
        Recalculate(summarize);
    }

    public void Recalculate(SummarizeNode<T, TSummary> summarize)
    {
        ArgumentNullException.ThrowIfNull(summarize);

        Depth = Math.Max(LeftDepth, RightDepth) + 1;
        Summary = summarize(
            Value,
            Left is not null ? Left.Summary : default,
            Right is not null ? Right.Summary : default);
    }

    public AvlNode<T, TSummary> Balance(SummarizeNode<T, TSummary> summarize)
    {
        ArgumentNullException.ThrowIfNull(summarize);

        var balanceFactor = LeftDepth - RightDepth;
        switch (balanceFactor)
        {
            case > 1:
                StraightenLeft(summarize);
                return RotateRight(this, summarize);
            case < -1:
                StraightenRight(summarize);
                return RotateLeft(this, summarize);
            default:
                return this;
        }
    }

    public (AvlNode<T, TSummary> Leaf, AvlNode<T, TSummary>? Remaining) PopRightLeaf(
        SummarizeNode<T, TSummary> summarize)
    {
        ArgumentNullException.ThrowIfNull(summarize);

        if (Right is null)
        {
            var remaining = Left;
            Left = null;
            return (this, remaining);
        }

        var (leaf, right) = Right.PopRightLeaf(summarize);
        Right = right;
        Recalculate(summarize);
        return (leaf, Balance(summarize));
    }

    public (AvlNode<T, TSummary> Leaf, AvlNode<T, TSummary>? Remaining) PopLeftLeaf(
        SummarizeNode<T, TSummary> summarize)
    {
        ArgumentNullException.ThrowIfNull(summarize);

        if (Left is null)
        {
            var remaining = Right;
            Right = null;
            return (this, remaining);
        }

        var (leaf, left) = Left.PopLeftLeaf(summarize);
        Left = left;
        Recalculate(summarize);
        return (leaf, Balance(summarize));
    }

    public AvlNode<T, TSummary>? PopSelf(SummarizeNode<T, TSummary> summarize)
    {
        ArgumentNullException.ThrowIfNull(summarize);

        var left = Left;
        var right = Right;
        ClearLinks();
        return Join(left, right, summarize);
    }

    /// <summary>
    /// Joins two AVL trees around <paramref name="mid"/> even when subtree depths differ by more than 1
    /// (for example after multi-node range removal).
    /// </summary>
    public static AvlNode<T, TSummary> Join(
        AvlNode<T, TSummary>? left,
        AvlNode<T, TSummary> mid,
        AvlNode<T, TSummary>? right,
        SummarizeNode<T, TSummary> summarize)
    {
        ArgumentNullException.ThrowIfNull(mid);
        ArgumentNullException.ThrowIfNull(summarize);

        mid.ClearLinks();

        var leftDepth = left?.Depth ?? 0;
        var rightDepth = right?.Depth ?? 0;

        if (leftDepth > rightDepth + 1)
            return JoinWithTallerLeft(left!, mid, right, rightDepth, summarize);

        if (rightDepth > leftDepth + 1)
            return JoinWithTallerRight(left, leftDepth, mid, right!, summarize);

        mid.Left = left;
        mid.Right = right;
        mid.Recalculate(summarize);
        return mid;
    }

    public static AvlNode<T, TSummary>? Join(
        AvlNode<T, TSummary>? left,
        AvlNode<T, TSummary>? right,
        SummarizeNode<T, TSummary> summarize)
    {
        ArgumentNullException.ThrowIfNull(summarize);

        if (left is null)
            return right;
        if (right is null)
            return left;

        if (left.Depth >= right.Depth)
        {
            var (mid, trimmedLeft) = left.PopRightLeaf(summarize);
            return Join(trimmedLeft, mid, right, summarize);
        }

        var (rightMid, trimmedRight) = right.PopLeftLeaf(summarize);
        return Join(left, rightMid, trimmedRight, summarize);
    }

    public static AvlNode<T, TSummary>? BuildBalanced(
        ReadOnlySpan<T> values,
        SummarizeNode<T, TSummary> summarize)
    {
        ArgumentNullException.ThrowIfNull(summarize);

        if (values.IsEmpty)
            return null;

        var mid = values.Length / 2;
        var left = mid > 0 ? BuildBalanced(values[..mid], summarize) : null;
        var right = mid + 1 < values.Length ? BuildBalanced(values[(mid + 1)..], summarize) : null;
        return new AvlNode<T, TSummary>(values[mid], summarize, left, right);
    }

    internal void ClearLinks()
    {
        Left = null;
        Right = null;
    }

    private static AvlNode<T, TSummary> JoinWithTallerLeft(
        AvlNode<T, TSummary> left,
        AvlNode<T, TSummary> mid,
        AvlNode<T, TSummary>? right,
        int rightDepth,
        SummarizeNode<T, TSummary> summarize)
    {
        if (left.RightDepth <= rightDepth + 1)
        {
            mid.Left = left.Right;
            mid.Right = right;
            mid.Recalculate(summarize);

            left.Right = mid;
            left.Recalculate(summarize);
            return left.Balance(summarize);
        }

        AssertException.ThrowIf(left.Right is null, "JoinWithTallerLeft expected non-null right child.");
        left.Right = JoinWithTallerLeft(left.Right!, mid, right, rightDepth, summarize);
        left.Recalculate(summarize);
        return left.Balance(summarize);
    }

    private static AvlNode<T, TSummary> JoinWithTallerRight(
        AvlNode<T, TSummary>? left,
        int leftDepth,
        AvlNode<T, TSummary> mid,
        AvlNode<T, TSummary> right,
        SummarizeNode<T, TSummary> summarize)
    {
        if (right.LeftDepth <= leftDepth + 1)
        {
            mid.Left = left;
            mid.Right = right.Left;
            mid.Recalculate(summarize);

            right.Left = mid;
            right.Recalculate(summarize);
            return right.Balance(summarize);
        }

        AssertException.ThrowIf(right.Left is null, "JoinWithTallerRight expected non-null left child.");
        right.Left = JoinWithTallerRight(left, leftDepth, mid, right.Left!, summarize);
        right.Recalculate(summarize);
        return right.Balance(summarize);
    }

    private void StraightenLeft(SummarizeNode<T, TSummary> summarize)
    {
        var left = Left;
        AssertException.ThrowIf(left is null, "StraightenLeft expected non-null left child.");

        Left = left!.LeftDepth < left.RightDepth
            ? RotateLeft(left, summarize)
            : left;
    }

    private void StraightenRight(SummarizeNode<T, TSummary> summarize)
    {
        var right = Right;
        AssertException.ThrowIf(right is null, "StraightenRight expected non-null right child.");

        Right = right!.RightDepth < right.LeftDepth
            ? RotateRight(right, summarize)
            : right;
    }

    private static AvlNode<T, TSummary> RotateRight(
        AvlNode<T, TSummary> node,
        SummarizeNode<T, TSummary> summarize)
    {
        var newRoot = node.Left;
        AssertException.ThrowIf(newRoot is null, "RotateRight expected non-null left child.");

        node.Left = newRoot!.Right;
        node.Recalculate(summarize);

        newRoot.Right = node;
        newRoot.Recalculate(summarize);
        return newRoot;
    }

    private static AvlNode<T, TSummary> RotateLeft(
        AvlNode<T, TSummary> node,
        SummarizeNode<T, TSummary> summarize)
    {
        var newRoot = node.Right;
        AssertException.ThrowIf(newRoot is null, "RotateLeft expected non-null right child.");

        node.Right = newRoot!.Left;
        node.Recalculate(summarize);

        newRoot.Left = node;
        newRoot.Recalculate(summarize);
        return newRoot;
    }
}
