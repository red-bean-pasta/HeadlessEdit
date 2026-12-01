using System.Diagnostics;
using HeadlessTextBox.Storage.WeightedTree;
using HeadlessTextBox.Utils;
using JetBrains.Annotations;

namespace HeadlessTextBox.Formatting;

public class FormatTree
{
    private static readonly TryMergeValue<FormatPiece> TryMergePieceDelegate = TryMergePiece;
    private static readonly Func<FormatPiece, int, (FormatPiece Updated, IFormat Result)> ExtendPieceDelegate =
        static (existing, delta) => (existing with { Length = existing.Length + delta }, existing.Format);

    private readonly Node<FormatPiece>? _root;

    public int Length => _root?.TotalLength ?? 0;

    public static FormatTree Empty { get; } = new();

    public FormatTree()
    {
        _root = null;
    }

    public FormatTree(FormatPiece piece)
    {
        ValidatePiece(piece, nameof(piece));
        _root = piece.Length > 0 ? new Node<FormatPiece>(piece) : null;
    }

    private FormatTree(Node<FormatPiece>? root)
    {
        _root = root;
    }

    [MustDisposeResource]
    public NodeEnumerator GetEnumerator()
        => _root is null ? default : new NodeEnumerator(_root.GetEnumerator());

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
            : new NodeEnumerator(_root.GetEnumerator(start, effectiveLength));
    }

    public (FormatPiece Value, int RelativeIndex) Locate(Index position)
    {
        if (_root is null)
            throw new ArgumentOutOfRangeException(nameof(position), "Cannot locate an index in an empty FormatTree.");

        return _root.Find(position);
    }

    public FormatTree Append(FormatPiece value) => Insert(Length, value);

    public (FormatTree Tree, IFormat Format) Extend(int index, int length)
    {
        WeightedTreeBounds.ValidateIndex(index, Length, nameof(index));
        if (length < 0)
            throw new ArgumentOutOfRangeException(nameof(length));
        if (_root is null)
            throw new InvalidOperationException("Cannot extend an empty FormatTree.");

        // Prefer extending the preceding piece at a boundary so adjacent runs stay coalesced.
        var format = _root.UpdateValueAt(
            index,
            length,
            ExtendPieceDelegate,
            preferLeftAtBoundary: true);
        return (this, format);
    }

    public FormatTree Insert(int index, FormatPiece value)
    {
        WeightedTreeBounds.ValidateIndex(index, Length, nameof(index));
        ValidatePiece(value, nameof(value));

        if (value.Length == 0)
            return this;

        if (_root is null)
            return new FormatTree(new Node<FormatPiece>(value));

        return WrapRoot(_root.InsertAndBalance(index, value, TryMergePieceDelegate));
    }

    public FormatTree Remove(int start, int length)
    {
        WeightedTreeBounds.ValidateRange(start, length, Length, nameof(start), nameof(length));
        if (length == 0)
            return this;

        var newRoot = _root!.Remove(start, length);
        if (newRoot is null)
            return Empty;

        if (start > 0 && start < newRoot.TotalLength)
            newRoot = CoalesceAtBoundary(newRoot, start);

        return WrapRoot(newRoot);
    }

    public FormatTree Change(int start, int length, IFormat format)
    {
        ArgumentNullException.ThrowIfNull(format);
        WeightedTreeBounds.ValidateRange(start, length, Length, nameof(start), nameof(length));
        if (length == 0)
            return this;

        var piece = new FormatPiece(format, length);
        var (existing, relIndex) = _root!.Find(start);
        if (relIndex + length <= existing.Length && existing.Format.Equals(piece.Format))
            return this;

        if (start == 0 && length == Length)
            return new FormatTree(piece);

        // Remove deletes the replaced range and coalesces any newly-adjacent neighbors at start;
        // Insert then merges piece with matching left/right neighbors via TryMergePiece.
        return Remove(start, length).Insert(start, piece);
    }

    private FormatTree WrapRoot(Node<FormatPiece> newRoot)
        => ReferenceEquals(newRoot, _root) ? this : new FormatTree(newRoot);

    private static Node<FormatPiece> CoalesceAtBoundary(Node<FormatPiece> root, int boundaryIndex)
    {
        Debug.Assert(boundaryIndex > 0 && boundaryIndex < root.TotalLength);

        var (leftPiece, _) = root.Find(boundaryIndex - 1);
        var (rightPiece, rightRel) = root.Find(boundaryIndex);
        if (rightRel != 0 || !leftPiece.Format.Equals(rightPiece.Format))
            return root;

        var afterPop = root.Pop(boundaryIndex);
        AssertException.ThrowIf(afterPop is null, "Coalescing boundary expected a preceding FormatPiece node.");
        afterPop!.UpdateValueAt(
            boundaryIndex,
            rightPiece.Length,
            ExtendPieceDelegate,
            preferLeftAtBoundary: true);
        return afterPop;
    }

    private static bool TryMergePiece(
        FormatPiece existing,
        FormatPiece incoming,
        int relativeIndex,
        out FormatPiece merged)
    {
        if (!existing.Format.Equals(incoming.Format))
        {
            merged = default;
            return false;
        }

        merged = existing with { Length = existing.Length + incoming.Length };
        return true;
    }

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
}
