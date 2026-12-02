using HeadlessTextBox.Storage.WeightedTree;
using JetBrains.Annotations;

namespace HeadlessTextBox.Formatting;

public class FormatTree
{
    private static readonly WeightedNodeUpdater<FormatPiece, int, IFormat> ExtendPieceDelegate =
        static (existing, _, delta) => (existing with { Length = existing.Length + delta }, existing.Format);

    private readonly SequenceTree<FormatPiece> _tree;

    public int Length => _tree.Length;

    public static FormatTree Empty { get; } = new();

    public FormatTree()
    {
        _tree = SequenceTree<FormatPiece>.Empty;
    }

    public FormatTree(FormatPiece piece)
    {
        ValidatePiece(piece, nameof(piece));
        _tree = new SequenceTree<FormatPiece>(piece);
    }

    private FormatTree(SequenceTree<FormatPiece> tree)
    {
        _tree = tree;
    }

    [MustDisposeResource]
    public NodeEnumerator GetEnumerator() => new(_tree.GetEnumerator());

    [MustDisposeResource]
    public NodeEnumerator SliceEnumerate(int start, int length)
        => new(_tree.SliceEnumerate(start, length));

    public (FormatPiece Value, int RelativeIndex) Locate(Index position) => _tree.Locate(position);

    public FormatTree Append(FormatPiece value) => Insert(Length, value);

    public (FormatTree Tree, IFormat Format) Extend(int index, int length)
    {
        WeightedTreeBounds.ValidateIndex(index, Length, nameof(index));
        if (length < 0)
            throw new ArgumentOutOfRangeException(nameof(length));
        if (_tree.IsEmpty)
            throw new InvalidOperationException("Cannot extend an empty FormatTree.");

        // Prefer extending the preceding piece at a boundary so adjacent runs stay coalesced.
        var format = _tree.UpdateValueAt(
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

        return WrapTree(_tree.Insert(index, value));
    }

    public FormatTree Remove(int start, int length)
    {
        WeightedTreeBounds.ValidateRange(start, length, Length, nameof(start), nameof(length));
        if (length == 0)
            return this;

        var updated = _tree.Remove(start, length);
        return updated.IsEmpty ? Empty : WrapTree(updated);
    }

    public FormatTree Change(int start, int length, IFormat format)
    {
        ArgumentNullException.ThrowIfNull(format);
        WeightedTreeBounds.ValidateRange(start, length, Length, nameof(start), nameof(length));
        if (length == 0)
            return this;

        var piece = new FormatPiece(format, length);
        var (existing, relIndex) = _tree.Locate(start);
        if (relIndex + length <= existing.Length && existing.Format.Equals(piece.Format))
            return this;

        return WrapTree(_tree.Change(start, length, piece));
    }

    private FormatTree WrapTree(SequenceTree<FormatPiece> updated)
        => _tree.HasSameRoot(updated) ? this : new FormatTree(updated);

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
        private SequenceTree<FormatPiece>.Enumerator _inner;

        public FormatPiece Current => _inner.Current;

        // Minimal visibility callable by enclosing FormatTree; transfers ownership of a pooled SequenceTree<FormatPiece>.Enumerator.
        internal NodeEnumerator(SequenceTree<FormatPiece>.Enumerator inner)
        {
            _inner = inner;
        }

        // Intentionally omit GetEnumerator() => this: foreach copies value-type enumerators
        // by value and disposes the copy, double-returning the pooled cursor buffer when
        // combined with using. Callers must iterate with `using` + `while (MoveNext())`.

        public bool MoveNext() => _inner.MoveNext();

        public void Dispose() => _inner.Dispose();
    }
}
