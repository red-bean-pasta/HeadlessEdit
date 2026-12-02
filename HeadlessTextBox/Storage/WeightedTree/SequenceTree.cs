using HeadlessTextBox.Storage.Avl;
using HeadlessTextBox.Utils;
using JetBrains.Annotations;

namespace HeadlessTextBox.Storage.WeightedTree;

/// <summary>
/// Splittable and coalesceable length-weighted sequence tree composing <see cref="AvlNode{T, TSummary}"/>
/// and <see cref="WeightedAvl"/>.
/// </summary>
public readonly struct SequenceTree<T> where T : IMergeable<T>
{
    private static readonly SummarizeNode<T, LengthSummary> Summarize =
        static (value, left, right) => new LengthSummary(value.Length + left.Length + right.Length);

    private static readonly WeightedNodeUpdater<T, T, int> ReplaceValueDelegate =
        static (_, _, replacement) => (replacement, 0);

    private readonly AvlNode<T, LengthSummary>? _root;

    // White-box test seam exposing the internal AVL root node.
    internal AvlNode<T, LengthSummary>? Root => _root;

    public static SequenceTree<T> Empty => default;

    public int Length => _root?.Summary.Length ?? 0;

    public bool IsEmpty => _root is null;

    public SequenceTree(T value)
    {
        WeightedAvl.ValidateItem(value, nameof(value));
        _root = value.Length > 0 ? new AvlNode<T, LengthSummary>(value, Summarize) : null;
    }

    // Internal raw-node constructor for tree operations and white-box tests that construct or inspect balanced subtrees directly.
    internal SequenceTree(AvlNode<T, LengthSummary>? root)
    {
        _root = root;
    }

    public bool HasSameRoot(SequenceTree<T> other) => ReferenceEquals(_root, other._root);

    [MustDisposeResource]
    public Enumerator GetEnumerator() => SliceEnumerate(0, Length);

    [MustDisposeResource]
    public Enumerator SliceEnumerate(int start, int length) => new(_root, start, length);

    public (T Value, int RelativeIndex) Locate(Index position)
    {
        if (_root is null)
            throw new ArgumentOutOfRangeException(nameof(position), "Cannot locate an index in an empty SequenceTree.");

        return WeightedAvl.Find(_root, position);
    }

    public (T Value, int RelativeIndex) Locate(int index)
    {
        if (_root is null)
            throw new ArgumentOutOfRangeException(nameof(index), "Cannot locate an index in an empty SequenceTree.");

        return WeightedAvl.Find(_root, index);
    }

    public SequenceTree<T> Insert(int index, T value)
    {
        WeightedTreeBounds.ValidateIndex(index, Length, nameof(index));
        WeightedAvl.ValidateItem(value, nameof(value));

        if (value.Length == 0)
            return this;

        if (_root is null)
            return new SequenceTree<T>(new AvlNode<T, LengthSummary>(value, Summarize));

        return new SequenceTree<T>(InsertNode(_root, index, value));
    }

    public SequenceTree<T> Append(T value)
        => Insert(Length, value);

    public SequenceTree<T> Remove(int start, int length)
    {
        WeightedTreeBounds.ValidateRange(start, length, Length, nameof(start), nameof(length));
        if (length == 0)
            return this;

        var newRoot = RemoveNode(_root!, start, length);
        if (newRoot is null)
            return Empty;

        if (start > 0 && start < newRoot.Summary.Length)
            newRoot = CoalesceAtBoundary(newRoot, start);

        return new SequenceTree<T>(newRoot);
    }

    public SequenceTree<T> Change(int start, int length, T value)
    {
        WeightedTreeBounds.ValidateRange(start, length, Length, nameof(start), nameof(length));
        WeightedAvl.ValidateItem(value, nameof(value));
        if (value.Length != length)
        {
            throw new ArgumentException(
                $"Replacement value length ({value.Length}) must match range length ({length}).",
                nameof(value));
        }

        if (length == 0)
            return this;

        if (start == 0 && length == Length)
            return new SequenceTree<T>(value);

        return Remove(start, length).Insert(start, value);
    }

    public SequenceTree<T> Pop(int index)
    {
        if (_root is null)
            throw new ArgumentOutOfRangeException(nameof(index), "Cannot pop an element from an empty SequenceTree.");

        var newRoot = WeightedAvl.Pop(_root, index, Summarize);
        return new SequenceTree<T>(newRoot);
    }

    public TResult UpdateValueAt<TState, TResult>(
        int index,
        TState state,
        WeightedNodeUpdater<T, TState, TResult> updater,
        bool preferLeftAtBoundary = false)
    {
        WeightedTreeBounds.ValidateIndex(index, Length, nameof(index));
        ArgumentNullException.ThrowIfNull(updater);
        if (_root is null)
            throw new InvalidOperationException("Cannot update a value in an empty SequenceTree.");

        return WeightedAvl.UpdateAt(_root, index, state, updater, Summarize, preferLeftAtBoundary);
    }

    private static AvlNode<T, LengthSummary> InsertNode(
        AvlNode<T, LengthSummary> node,
        int index,
        T value)
    {
        var leftLength = WeightedAvl.LeftLength(node);
        var beforeRight = leftLength + node.Value.Length;

        if (index == leftLength && value.TryMerge(node.Value, out var mergedBefore))
        {
            WeightedAvl.ValidateItem(mergedBefore, nameof(IMergeable<T>.TryMerge));
            node.Value = mergedBefore;
            node.Recalculate(Summarize);
            return node;
        }

        if (index == beforeRight && node.Value.TryMerge(value, out var mergedAfter))
        {
            WeightedAvl.ValidateItem(mergedAfter, nameof(IMergeable<T>.TryMerge));
            node.Value = mergedAfter;
            node.Recalculate(Summarize);
            return node;
        }

        if (index <= leftLength)
        {
            node.Left = node.Left is null
                ? new AvlNode<T, LengthSummary>(value, Summarize)
                : InsertNode(node.Left, index, value);
            node.Recalculate(Summarize);
            return node.Balance(Summarize);
        }

        if (index >= beforeRight)
        {
            node.Right = node.Right is null
                ? new AvlNode<T, LengthSummary>(value, Summarize)
                : InsertNode(node.Right, index - beforeRight, value);
            node.Recalculate(Summarize);
            return node.Balance(Summarize);
        }

        var (leftSplit, rightSplit) = node.Value.Split(index - leftLength);
        if (leftSplit.TryMerge(value, out var mergedLeft) && mergedLeft.TryMerge(rightSplit, out var mergedAll))
        {
            WeightedAvl.ValidateItem(mergedAll, nameof(IMergeable<T>.TryMerge));
            node.Value = mergedAll;
            node.Recalculate(Summarize);
            return node;
        }

        var newLeft = node.Left is null
            ? new AvlNode<T, LengthSummary>(leftSplit, Summarize)
            : WeightedAvl.InsertAtBoundary(node.Left, leftLength, leftSplit, Summarize);
        var newRight = node.Right is null
            ? new AvlNode<T, LengthSummary>(rightSplit, Summarize)
            : WeightedAvl.InsertAtBoundary(node.Right, 0, rightSplit, Summarize);

        node.Value = value;
        return AvlNode<T, LengthSummary>.Join(newLeft, node, newRight, Summarize);
    }

    private static AvlNode<T, LengthSummary>? RemoveNode(
        AvlNode<T, LengthSummary> node,
        int start,
        int length)
    {
        var (leftSlice, middleSlice, rightSlice) = WeightedAvl.DivideRange(node, start, length);
        var leftLength = WeightedAvl.LeftLength(node);
        var beforeRight = leftLength + node.Value.Length;
        var inValueSlice = middleSlice.Offset(-leftLength);
        var inRightSlice = rightSlice.Offset(-beforeRight);

        var newLeft = node.Left;
        if (leftSlice.Length > 0)
        {
            AssertException.ThrowIf(newLeft is null, "SequenceTree.Remove expected non-null left child.");
            newLeft = RemoveNode(newLeft!, leftSlice.Start, leftSlice.Length);
        }

        var newRight = node.Right;
        if (inRightSlice.Length > 0)
        {
            AssertException.ThrowIf(newRight is null, "SequenceTree.Remove expected non-null right child.");
            newRight = RemoveNode(newRight!, inRightSlice.Start, inRightSlice.Length);
        }

        if (inValueSlice.Length == 0)
            return AvlNode<T, LengthSummary>.Join(newLeft, node, newRight, Summarize);

        if (inValueSlice.Length == node.Value.Length)
        {
            node.ClearLinks();
            return AvlNode<T, LengthSummary>.Join(newLeft, newRight, Summarize);
        }

        if (inValueSlice.Start == 0)
        {
            (_, node.Value) = node.Value.Split(inValueSlice.End);
            return AvlNode<T, LengthSummary>.Join(newLeft, node, newRight, Summarize);
        }

        if (inValueSlice.End == node.Value.Length)
        {
            (node.Value, _) = node.Value.Split(inValueSlice.Start);
            return AvlNode<T, LengthSummary>.Join(newLeft, node, newRight, Summarize);
        }

        var (leftPart, remainder) = node.Value.Split(inValueSlice.Start);
        var (_, rightPart) = remainder.Split(inValueSlice.Length);
        node.Value = leftPart;
        newRight = newRight is null
            ? new AvlNode<T, LengthSummary>(rightPart, Summarize)
            : WeightedAvl.InsertAtBoundary(newRight, 0, rightPart, Summarize);

        return AvlNode<T, LengthSummary>.Join(newLeft, node, newRight, Summarize);
    }

    private static AvlNode<T, LengthSummary> CoalesceAtBoundary(
        AvlNode<T, LengthSummary> root,
        int boundaryIndex)
    {
        var (leftPiece, _) = WeightedAvl.Find(root, boundaryIndex - 1);
        var (rightPiece, rightRel) = WeightedAvl.Find(root, boundaryIndex);
        if (rightRel != 0 || !leftPiece.TryMerge(rightPiece, out var merged))
            return root;

        WeightedAvl.ValidateItem(merged, nameof(IMergeable<T>.TryMerge));
        var afterPop = WeightedAvl.Pop(root, boundaryIndex, Summarize);
        AssertException.ThrowIf(afterPop is null, "Coalescing boundary expected a preceding SequenceTree node.");
        WeightedAvl.UpdateAt(afterPop!, boundaryIndex, merged, ReplaceValueDelegate, Summarize, preferLeftAtBoundary: true);
        return afterPop!;
    }

    [MustDisposeResource]
    public ref struct Enumerator
    {
        private AvlCursor<T, LengthSummary> _cursor;
        private int _remainingLength;
        private int _startOffset;
        private bool _started;

        // Intentionally omit GetEnumerator() => this: foreach copies value-type enumerators
        // by value and disposes the copy, double-returning the underlying pooled cursor buffer.

        public T Current
        {
            get
            {
                var value = _cursor.Current;
                if (_startOffset > 0)
                    (_, value) = value.Split(_startOffset);

                if (_remainingLength >= value.Length)
                    return value;

                var (left, _) = value.Split(_remainingLength);
                return left;
            }
        }

        // Minimal visibility callable by enclosing SequenceTree<T>; external callers use SliceEnumerate/GetEnumerator.
        internal Enumerator(AvlNode<T, LengthSummary>? root, int start = 0, int length = -1)
        {
            var totalLength = root?.Summary.Length ?? 0;
            _remainingLength = WeightedTreeBounds.NormalizeSliceLength(
                start,
                length,
                totalLength,
                nameof(start),
                nameof(length));
            _startOffset = 0;
            _started = false;
            _cursor = _remainingLength > 0 && root is not null
                ? WeightedAvl.SeekCursor(root, start, out _startOffset)
                : default;
        }

        public bool MoveNext()
        {
            if (!_started)
            {
                _started = true;
                return _remainingLength > 0 && _cursor.MoveNext();
            }

            if (_remainingLength <= 0)
                return false;

            _remainingLength -= _cursor.Current.Length - _startOffset;
            _startOffset = 0;
            if (_remainingLength <= 0)
            {
                _cursor.Reset();
                return false;
            }

            if (!_cursor.MoveNext())
            {
                _cursor.Reset();
                return false;
            }

            return true;
        }

        public void Dispose()
        {
            _remainingLength = 0;
            _startOffset = 0;
            _started = false;
            _cursor.Dispose();
        }
    }
}
