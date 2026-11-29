using HeadlessTextBox.Storage.WeightedTree;
using JetBrains.Annotations;

namespace HeadlessTextBox.TextStoring;

public class TextTree
{
    private readonly TextNode? _root;

    public int Length => _root?.TotalLength ?? 0;

    public static TextTree Empty { get; } = new();

    public TextTree()
    {
        _root = null;
    }

    public TextTree(TextPiece piece)
    {
        ValidatePiece(piece, nameof(piece));
        _root = piece.Length > 0 ? new TextNode(piece) : null;
    }

    private TextTree(TextNode? root)
    {
        _root = root;
    }

    [MustDisposeResource]
    public NodeEnumerator GetEnumerator()
        => _root is null ? default : new NodeEnumerator(_root.GetNodeEnumerator());

    [MustDisposeResource]
    public NodeEnumerator SlicedEnumerate(int start, int length)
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

    public (TextPiece Value, int RelativeIndex) Locate(Index position)
    {
        if (_root is null)
            throw new ArgumentOutOfRangeException(nameof(position), "Cannot locate an index in an empty TextTree.");

        return _root.Locate(position);
    }

    public TextTree Insert(int position, TextPiece value)
    {
        WeightedTreeBounds.ValidateIndex(position, Length, nameof(position));
        ValidatePiece(value, nameof(value));

        if (value.Length == 0)
            return this;

        if (_root is null)
            return new TextTree(new TextNode(value));

        return WrapRoot(_root.Insert(position, value));
    }

    public TextTree Remove(int start, int length)
    {
        WeightedTreeBounds.ValidateRange(start, length, Length, nameof(start), nameof(length));
        if (length == 0)
            return this;

        var newRoot = _root!.Remove(start, length);
        return newRoot is null ? Empty : WrapRoot(newRoot);
    }

    private TextTree WrapRoot(TextNode newRoot)
        => ReferenceEquals(newRoot, _root) ? this : new TextTree(newRoot);

    private static void ValidatePiece(TextPiece piece, string paramName)
    {
        if (piece.Start < 0)
            throw new ArgumentOutOfRangeException(paramName, "TextPiece start cannot be negative.");
        if (piece.Length < 0)
            throw new ArgumentOutOfRangeException(paramName, "TextPiece length cannot be negative.");
    }

    [MustDisposeResource]
    public ref struct NodeEnumerator
    {
        private Node<TextPiece>.NodeEnumerator _inner;

        public TextPiece Current => _inner.Current;

        internal NodeEnumerator(Node<TextPiece>.NodeEnumerator inner)
        {
            _inner = inner;
        }

        // Intentionally omit GetEnumerator() => this: foreach copies value-type enumerators
        // by value and disposes the copy, double-returning the pooled _paths buffer when
        // combined with using. Callers must iterate with `using` + `while (MoveNext())`.

        public bool MoveNext() => _inner.MoveNext();

        public void Dispose() => _inner.Dispose();
    }

    private sealed class TextNode : Node<TextPiece>
    {
        public int TotalLength => SubTreeLength;

        public TextNode(
            TextPiece value,
            TextNode? leftSubNode = null,
            TextNode? rightSubNode = null)
            : base(value, leftSubNode, rightSubNode)
        {
            if (value.Start < 0)
                throw new ArgumentOutOfRangeException(nameof(value), "TextNode start cannot be negative.");
            if (value.Length <= 0)
                throw new ArgumentOutOfRangeException(nameof(value), "TextNode value length must be positive.");
        }

        [MustDisposeResource]
        public Node<TextPiece>.NodeEnumerator GetNodeEnumerator(int start = 0, int length = -1)
            => base.GetEnumerator(start, length);

        public (TextPiece Value, int RelativeIndex) Locate(Index position) => Find(position);

        public TextNode Insert(int index, TextPiece value) => InsertAndBalance(index, value);

        public TextNode? Remove(int start, int length) => (TextNode?)RemoveAndBalance(start, length);

        protected override Node<TextPiece> BuildChildNode(
            TextPiece value,
            Node<TextPiece>? leftSubNode = null,
            Node<TextPiece>? rightSubNode = null)
        {
            return new TextNode(value, (TextNode?)leftSubNode, (TextNode?)rightSubNode);
        }

        protected override TextNode InsertAndBalance(int index, TextPiece value)
        {
            ValidateInsertArguments(index, value);
            if (value.Start < 0)
                throw new ArgumentOutOfRangeException(nameof(value), "TextPiece start cannot be negative.");
            if (value.Length == 0)
                return this;

            OptimizedInsert(value, index);
            return (TextNode)Balance();
        }

        private void OptimizedInsert(TextPiece value, int insertIndex)
        {
            // Only coalesce at Value's exact boundaries in document order; reordering by buffer
            // Start corrupts reverse-order insertions (e.g., undoing merged deletes or prepending).
            if (insertIndex == LeftLength && TryMergePieces(value, Value, out var prepended))
            {
                Value = prepended;
                Recalculate();
                return;
            }

            if (insertIndex == BeforeRightLength && TryMergePieces(Value, value, out var appended))
            {
                Value = appended;
                Recalculate();
                return;
            }

            base.Insert(value, insertIndex);
        }

        private static bool TryMergePieces(TextPiece left, TextPiece right, out TextPiece merged)
        {
            if (left.Source != right.Source || left.Start + left.Length != right.Start)
            {
                merged = default;
                return false;
            }

            merged = new TextPiece(left.Start, left.Length + right.Length, left.Source);
            return true;
        }
    }
}
