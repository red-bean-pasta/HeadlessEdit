using System.Diagnostics;
using HeadlessTextBox.Storage.WeightedTree;
using HeadlessTextBox.Utils;
using JetBrains.Annotations;

namespace HeadlessTextBox.Formatting;

public class FormatTree
{
    private readonly FormatNode? _root;

    public int Length => _root?.TotalLength ?? 0;

    public static FormatTree Empty { get; } = new();

    public FormatTree()
    {
        _root = null;
    }

    public FormatTree(FormatPiece piece)
    {
        ValidatePiece(piece, nameof(piece));
        _root = piece.Length > 0 ? new FormatNode(piece) : null;
    }

    private FormatTree(FormatNode? root)
    {
        _root = root;
    }

    [MustDisposeResource]
    public NodeEnumerator GetEnumerator()
        => _root is null ? default : new NodeEnumerator(_root.GetNodeEnumerator());

    [MustDisposeResource]
    public NodeEnumerator SliceEnumerate(int start, int length)
    {
        var effectiveLength = WeightedTreeBounds.NormalizeSliceLength(
            start,
            length,
            Length,
            nameof(start),
            nameof(length));

        return _root is null || effectiveLength == 0
            ? default
            : new NodeEnumerator(_root.GetNodeEnumerator(start, effectiveLength));
    }

    public (FormatPiece Value, int RelativeIndex) Locate(Index position)
    {
        if (_root is null)
            throw new ArgumentOutOfRangeException(nameof(position), "Cannot locate an index in an empty FormatTree.");

        return _root.Locate(position);
    }

    public FormatTree Append(FormatPiece value) => Insert(Length, value);

    public (FormatTree Tree, IFormat Format) Extend(int index, int length)
    {
        WeightedTreeBounds.ValidateIndex(index, Length, nameof(index));
        if (length < 0)
            throw new ArgumentOutOfRangeException(nameof(length));
        if (_root is null)
            throw new InvalidOperationException("Cannot extend an empty FormatTree.");

        var (newRoot, format) = _root.Extend(index, length);
        return (WrapRoot(newRoot), format);
    }

    public FormatTree Insert(int index, FormatPiece value)
    {
        WeightedTreeBounds.ValidateIndex(index, Length, nameof(index));
        ValidatePiece(value, nameof(value));

        if (value.Length == 0)
            return this;

        if (_root is null)
            return new FormatTree(new FormatNode(value));

        return WrapRoot(_root.Insert(index, value));
    }

    public FormatTree Remove(int start, int length)
    {
        WeightedTreeBounds.ValidateRange(start, length, Length, nameof(start), nameof(length));
        if (length == 0)
            return this;

        var newRoot = _root!.Remove(start, length);
        return newRoot is null ? Empty : WrapRoot(newRoot);
    }

    public FormatTree Change(int start, int length, IFormat format)
    {
        ArgumentNullException.ThrowIfNull(format);
        WeightedTreeBounds.ValidateRange(start, length, Length, nameof(start), nameof(length));
        if (length == 0)
            return this;

        var newRoot = _root!.Change(new FormatPiece(format, length), start, length);
        return WrapRoot(newRoot);
    }

    private FormatTree WrapRoot(FormatNode newRoot)
        => ReferenceEquals(newRoot, _root) ? this : new FormatTree(newRoot);

    private static void ValidatePiece(FormatPiece piece, string paramName)
    {
        if (piece.Length < 0)
            throw new ArgumentOutOfRangeException(paramName, "FormatPiece length cannot be negative.");
        if (piece.Length > 0 && piece.Format is null)
            throw new ArgumentNullException(paramName, "FormatPiece format cannot be null when length is positive.");
    }

    [MustDisposeResource]
    public ref struct NodeEnumerator
    {
        private Node<FormatPiece>.NodeEnumerator _inner;

        public FormatPiece Current => _inner.Current;

        internal NodeEnumerator(Node<FormatPiece>.NodeEnumerator inner)
        {
            _inner = inner;
        }

        // Intentionally omit GetEnumerator() => this: foreach copies value-type enumerators
        // by value and disposes the copy, double-returning the pooled _paths buffer when
        // combined with using. Callers must iterate with `using` + `while (MoveNext())`.

        public bool MoveNext() => _inner.MoveNext();

        public void Dispose() => _inner.Dispose();
    }

    private sealed class FormatNode : Node<FormatPiece>
    {
        public int TotalLength => SubTreeLength;

        public FormatNode(
            FormatPiece value,
            FormatNode? leftSubNode = null,
            FormatNode? rightSubNode = null)
            : base(value, leftSubNode, rightSubNode)
        {
            if (value.Length <= 0)
                throw new ArgumentOutOfRangeException(nameof(value), "FormatNode value length must be positive.");
            if (value.Format is null)
                throw new ArgumentNullException(nameof(value), "FormatNode format cannot be null.");
        }

        [MustDisposeResource]
        public Node<FormatPiece>.NodeEnumerator GetNodeEnumerator(int start = 0, int length = -1)
            => base.GetEnumerator(start, length);

        public (FormatPiece Value, int RelativeIndex) Locate(Index position) => Find(position);

        public FormatNode Insert(int index, FormatPiece value) => InsertAndBalance(index, value);

        public FormatNode? Remove(int start, int length)
        {
            var result = (FormatNode?)RemoveAndBalance(start, length);
            if (result is not null && start > 0 && start < result.TotalLength)
                result = result.CoalesceAtBoundary(start);
            return result;
        }

        public FormatNode Change(FormatPiece piece, int start, int length)
        {
            var (existing, relIndex) = Locate(start);
            if (relIndex + length <= existing.Length && existing.Format.Equals(piece.Format))
                return this;

            if (start == 0 && length == TotalLength)
                return new FormatNode(piece);

            // Remove deletes the replaced range and coalesces any newly-adjacent neighbors at start;
            // Insert then merges piece with matching left/right neighbors via OptimizedInsert.
            var remaining = Remove(start, length);
            return remaining is null ? new FormatNode(piece) : remaining.Insert(start, piece);
        }

        private FormatNode CoalesceAtBoundary(int boundaryIndex)
        {
            Debug.Assert(boundaryIndex > 0 && boundaryIndex < TotalLength);

            var (leftPiece, _) = Locate(boundaryIndex - 1);
            var (rightPiece, rightRel) = Locate(boundaryIndex);
            if (rightRel != 0 || !leftPiece.Format.Equals(rightPiece.Format))
                return this;

            var afterPop = (FormatNode?)PopAndBalance(boundaryIndex);
            AssertException.ThrowIf(afterPop is null, "Coalescing boundary expected a preceding FormatNode.");
            (afterPop, _) = afterPop!.Extend(boundaryIndex, rightPiece.Length);
            return afterPop;
        }

        public (FormatNode Tree, IFormat Format) Extend(int index, int length)
        {
            IFormat format;

            // Prefer extending the preceding piece at a boundary (index == LeftLength) when a left subtree exists.
            if (index < LeftLength || (index == LeftLength && LeftSubNode is not null))
            {
                Debug.Assert(LeftSubNode is not null);
                (LeftSubNode, format) = ((FormatNode)LeftSubNode).Extend(index, length);
            }
            else if (index > BeforeRightLength)
            {
                Debug.Assert(RightSubNode is not null);
                (RightSubNode, format) = ((FormatNode)RightSubNode).Extend(index - BeforeRightLength, length);
            }
            else
            {
                format = Value.Format;
                Value = Value with { Length = Value.Length + length };
            }

            Recalculate();
            return (this, format);
        }

        protected override Node<FormatPiece> BuildChildNode(
            FormatPiece value,
            Node<FormatPiece>? leftSubNode = null,
            Node<FormatPiece>? rightSubNode = null)
        {
            return new FormatNode(value, (FormatNode?)leftSubNode, (FormatNode?)rightSubNode);
        }

        protected override FormatNode InsertAndBalance(int index, FormatPiece value)
        {
            ValidateInsertArguments(index, value);
            if (value.Length == 0)
                return this;
            if (value.Format is null)
                throw new ArgumentNullException(nameof(value));

            OptimizedInsert(index, value);
            return (FormatNode)Balance();
        }

        private void OptimizedInsert(int index, FormatPiece value)
        {
            if (index < LeftLength || index > BeforeRightLength)
            {
                base.Insert(value, index);
                return;
            }

            if (!Value.Format.Equals(value.Format))
            {
                base.Insert(value, index);
                return;
            }

            Value = Value with { Length = Value.Length + value.Length };
            Recalculate();
        }
    }
}
