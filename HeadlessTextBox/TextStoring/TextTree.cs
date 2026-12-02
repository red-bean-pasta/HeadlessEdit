using HeadlessTextBox.Storage.WeightedTree;
using JetBrains.Annotations;

namespace HeadlessTextBox.TextStoring;

public class TextTree
{
    private readonly SequenceTree<TextPiece> _tree;

    public int Length => _tree.Length;

    public static TextTree Empty { get; } = new();

    public TextTree()
    {
        _tree = SequenceTree<TextPiece>.Empty;
    }

    public TextTree(TextPiece piece)
    {
        ValidatePiece(piece, nameof(piece));
        _tree = new SequenceTree<TextPiece>(piece);
    }

    private TextTree(SequenceTree<TextPiece> tree)
    {
        _tree = tree;
    }

    [MustDisposeResource]
    public NodeEnumerator GetEnumerator() => new(_tree.GetEnumerator());

    [MustDisposeResource]
    public NodeEnumerator SlicedEnumerate(int start, int length)
        => new(_tree.SliceEnumerate(start, length));

    public (TextPiece Value, int RelativeIndex) Locate(Index position) => _tree.Locate(position);

    public TextTree Insert(int position, TextPiece value)
    {
        WeightedTreeBounds.ValidateIndex(position, Length, nameof(position));
        ValidatePiece(value, nameof(value));

        if (value.Length == 0)
            return this;

        return WrapTree(_tree.Insert(position, value));
    }

    public TextTree Remove(int start, int length)
    {
        WeightedTreeBounds.ValidateRange(start, length, Length, nameof(start), nameof(length));
        if (length == 0)
            return this;

        var updated = _tree.Remove(start, length);
        return updated.IsEmpty ? Empty : WrapTree(updated);
    }

    private TextTree WrapTree(SequenceTree<TextPiece> updated)
        => _tree.HasSameRoot(updated) ? this : new TextTree(updated);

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
        private SequenceTree<TextPiece>.Enumerator _inner;

        public TextPiece Current => _inner.Current;

        // Minimal visibility callable by enclosing TextTree; transfers ownership of a pooled SequenceTree<TextPiece>.Enumerator.
        internal NodeEnumerator(SequenceTree<TextPiece>.Enumerator inner)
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
