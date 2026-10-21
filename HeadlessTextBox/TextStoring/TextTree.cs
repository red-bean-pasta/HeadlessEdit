using HeadlessTextBox.Storage.WeightedTree;
using JetBrains.Annotations;

namespace HeadlessTextBox.TextStoring;

public class TextTree
{
    private Node<TextPiece>? _root;

    public int Length => _root?.SubTreeLength ?? 0;

    public TextTree(Node<TextPiece>? root = null)
    {
        _root = root;
    }

    public TextTree(
        TextPiece value, 
        Node<TextPiece>? leftSubNode = null, 
        Node<TextPiece>? rightSubNode = null)
    {
        _root = new Node<TextPiece>(value, leftSubNode, rightSubNode);
    }
    
    public static TextTree Empty => new(new TextPiece(0, 0, TextPiece.SourceType.Original), null, null);
    
    [MustDisposeResource]
    public NodeEnumerator GetEnumerator() => new(_root is null ? default : _root.GetEnumerator());

    [MustDisposeResource]
    public NodeEnumerator SlicedEnumerate(int start, int length) => new(_root is null ? default : _root.GetEnumerator(start, length));

    public (TextPiece Value, int RelativeIndex) Locate(Index position) => _root!.Find(position);

    public TextTree Insert(int position, TextPiece value)
    {
        _root = _root is null 
            ? new Node<TextPiece>(value, null, null) 
            : _root.InsertAndBalance(position, value);
        return this;
    }

    public TextTree Remove(int start, int length)
    {
        _root = _root?.RemoveAndBalance(start, length);
        if (_root is null)
            _root = new Node<TextPiece>(new TextPiece(0, 0, TextPiece.SourceType.Original), null, null);
        return this;
    }

    [MustDisposeResource]
    public ref struct NodeEnumerator
    {
        private Node<TextPiece>.NodeEnumerator _inner;

        public TextPiece Current => _inner.Current;

        public NodeEnumerator(Node<TextPiece>.NodeEnumerator inner)
        {
            _inner = inner;
        }

        public bool MoveNext() => _inner.MoveNext();

        public NodeEnumerator GetEnumerator() => this;

        public void Dispose() => _inner.Dispose();
    }
}