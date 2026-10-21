using System.Diagnostics;
using HeadlessTextBox.Storage.WeightedTree;
using JetBrains.Annotations;

namespace HeadlessTextBox.Formatting;

public class FormatTree
{
    private Node<FormatPiece>? _root;

    public int Length => _root?.SubTreeLength ?? 0;

    public FormatTree() : this(null) { }

    public FormatTree(Node<FormatPiece>? root)
    {
        _root = root;
    }

    public FormatTree(
        FormatPiece value, 
        Node<FormatPiece>? leftSubNode = null, 
        Node<FormatPiece>? rightSubNode = null)
    {
        _root = new Node<FormatPiece>(value, leftSubNode, rightSubNode);
    }
    
    public static FormatTree Empty => new(default, null, null);

    [MustDisposeResource]
    public NodeEnumerator GetEnumerator() => new(_root is null ? default : _root.GetEnumerator());
    
    [MustDisposeResource]
    public NodeEnumerator SliceEnumerate(int start, int length) => new(_root is null ? default : _root.GetEnumerator(start, length));

    public (FormatPiece Value, int RelativeIndex) Locate(Index position) => _root!.Find(position);

    public FormatTree Append(FormatPiece value)
    {
        _root = _root is null ? new Node<FormatPiece>(value, null, null) : _root.AppendAndBalance(value);
        return this;
    }

    public FormatTree Insert(int index, FormatPiece value)
    {
        _root = _root is null ? new Node<FormatPiece>(value, null, null) : OptimizedInsertAndBalance(_root, index, value);
        return this;
    }

    private static Node<FormatPiece> OptimizedInsertAndBalance(Node<FormatPiece> node, int index, FormatPiece value)
    {
        if (value.Length <= 0)
        {
            node.Insert(value, index);
            return node.Balance();
        }

        if (index <= node.LeftLength)
        {
            node.LeftSubNode = node.LeftSubNode is null
                ? new Node<FormatPiece>(value, null, null)
                : OptimizedInsertAndBalance(node.LeftSubNode, index, value);
            node.Recalculate();
            return node.Balance();
        }

        if (index >= node.BeforeRightLength)
        {
            node.RightSubNode = node.RightSubNode is null
                ? new Node<FormatPiece>(value, null, null)
                : OptimizedInsertAndBalance(node.RightSubNode, index - node.BeforeRightLength, value);
            node.Recalculate();
            return node.Balance();
        }

        if (!node.Value.Format.Equals(value.Format))
        {
            node.InsertToCurrentT(value, index - node.LeftLength);
            node.Recalculate();
            return node.Balance();
        }

        node.Value = node.Value with { Length = node.Value.Length + value.Length };
        node.Recalculate();
        return node.Balance();
    }

    public FormatTree Remove(int start, int length)
    {
        _root = _root?.RemoveAndBalance(start, length);
        if (_root is null)
            _root = new Node<FormatPiece>(default, null, null);
        return this;
    }

    public FormatTree Change(int start, int length, IFormat format)
    {
        var piece = new FormatPiece(format, length);
        _root = _root?.ChangeAndBalance(piece, start, length);
        return this;
    }

    public (FormatTree Tree, IFormat Format) Extend(int index, int length)
    {
        if (_root is null)
            throw new InvalidOperationException("Cannot extend empty FormatTree");

        var (newRoot, format) = ExtendNode(_root, index, length);
        _root = newRoot;
        return (this, format);
    }

    private static (Node<FormatPiece> Node, IFormat Format) ExtendNode(Node<FormatPiece> node, int index, int length)
    {
        IFormat format;
        if (index <= node.LeftLength)
        {
            Debug.Assert(node.LeftSubNode is not null);
            var (newLeft, f) = ExtendNode(node.LeftSubNode, index, length);
            node.LeftSubNode = newLeft;
            format = f;
        }
        else if (index > node.BeforeRightLength)
        {
            Debug.Assert(node.RightSubNode is not null);
            var (newRight, f) = ExtendNode(node.RightSubNode, index - node.BeforeRightLength, length);
            node.RightSubNode = newRight;
            format = f;
        }
        else
        {
            format = node.Value.Format;
            node.Value = node.Value with { Length = node.Value.Length + length };
        }

        node.Recalculate();
        return (node, format);
    }

    [MustDisposeResource]
    public ref struct NodeEnumerator
    {
        private Node<FormatPiece>.NodeEnumerator _inner;

        public FormatPiece Current => _inner.Current;

        public NodeEnumerator(Node<FormatPiece>.NodeEnumerator inner)
        {
            _inner = inner;
        }

        public bool MoveNext() => _inner.MoveNext();

        public NodeEnumerator GetEnumerator() => this;

        public void Dispose() => _inner.Dispose();
    }
}