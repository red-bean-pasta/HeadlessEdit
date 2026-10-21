using System.Buffers;
using System.Diagnostics;
using JetBrains.Annotations;

namespace HeadlessTextBox.Positioning;

public class DocumentNode
{
    public Paragraph Value { get; set; }

    public DocumentNode? Left { get; set; }
    public DocumentNode? Right { get; set; }

    public int SubTreeLength { get; private set; }
    public int Depth { get; private set; }
    public float SubTreeHeightY { get; private set; }

    public int LeftLength => Left?.SubTreeLength ?? 0;
    public int BeforeRightLength => LeftLength + Value.Length;
    public int LeftDepth => Left?.Depth ?? 0;
    public int RightDepth => Right?.Depth ?? 0;
    public float LeftHeight => Left?.SubTreeHeightY ?? 0f;
    public float BeforeRightHeight => LeftHeight + Value.Height;

    public DocumentNode(Paragraph value, DocumentNode? left = null, DocumentNode? right = null)
    {
        Value = value;
        Left = left;
        Right = right;
        Recalculate();
    }

    public void Recalculate()
    {
        Depth = Math.Max(LeftDepth, RightDepth) + 1;
        SubTreeLength = Value.Length + LeftLength + (Right?.SubTreeLength ?? 0);
        SubTreeHeightY = Value.Height + LeftHeight + (Right?.SubTreeHeightY ?? 0f);
    }

    public DocumentNode AppendAndBalance(Paragraph paragraph)
    {
        var index = SubTreeLength;
        return InsertAndBalance(index, paragraph);
    }

    public DocumentNode InsertAndBalance(int index, Paragraph paragraph)
    {
        Insert(paragraph, index);
        return Balance();
    }

    private void Insert(Paragraph paragraph, int insertIndex)
    {
        if (insertIndex <= LeftLength)
        {
            Left = Left is null ? new DocumentNode(paragraph) : Left.InsertAndBalance(insertIndex, paragraph);
        }
        else if (insertIndex >= BeforeRightLength)
        {
            var rightIndex = insertIndex - BeforeRightLength;
            Right = Right is null ? new DocumentNode(paragraph) : Right.InsertAndBalance(rightIndex, paragraph);
        }
        else
        {
            // Insert between paragraphs (at boundary)
            Right = Right is null 
                ? new DocumentNode(paragraph) 
                : Right.InsertAndBalance(0, paragraph);
        }

        Recalculate();
    }

    public DocumentNode? PopAndBalance(int index)
    {
        if (index < LeftLength)
        {
            Debug.Assert(Left is not null);
            Left = Left.PopAndBalance(index);
        }
        else if (index >= BeforeRightLength)
        {
            Right = Right?.PopAndBalance(index - BeforeRightLength);
        }
        else if (Left is not null)
        {
            var (value, left) = Left.PopRightLeaf();
            Left = left;
            Value = value;
        }
        else if (Right is not null)
        {
            var (value, right) = Right.PopLeftLeaf();
            Right = right;
            Value = value;
        }
        else
        {
            return null;
        }

        Recalculate();
        return Balance();
    }

    private (Paragraph Value, DocumentNode? Node) PopRightLeaf()
    {
        if (Right is null)
            return (Value, Left);

        var (leaf, right) = Right.PopRightLeaf();
        Right = right;
        Recalculate();
        return (leaf, Balance());
    }

    private (Paragraph Value, DocumentNode? Node) PopLeftLeaf()
    {
        if (Left is null)
            return (Value, Right);

        var (leaf, left) = Left.PopLeftLeaf();
        Left = left;
        Recalculate();
        return (leaf, Balance());
    }

    public DocumentNode Balance()
    {
        var difference = LeftDepth - RightDepth;
        switch (difference)
        {
            case > 1:
                StraightenLeft();
                return RotateRight(this);
            case < -1:
                StraightenRight();
                return RotateLeft(this);
            default:
                return this;
        }
    }

    private static DocumentNode RotateRight(DocumentNode node)
    {
        Debug.Assert(node.Left is not null);

        var newRoot = node.Left;
        var newLeft = newRoot.Left;
        var newRight = node;

        newRight.Left = newRoot.Right;
        newRight.Recalculate();

        newRoot.Left = newLeft;
        newRoot.Right = newRight;
        newRoot.Recalculate();

        return newRoot;
    }

    private static DocumentNode RotateLeft(DocumentNode node)
    {
        Debug.Assert(node.Right is not null);

        var newRoot = node.Right;
        var newLeft = node;

        newLeft.Right = newRoot.Left;
        newLeft.Recalculate();

        var newRight = newRoot.Right;

        newRoot.Left = newLeft;
        newRoot.Right = newRight;
        newRoot.Recalculate();

        return newRoot;
    }

    private void StraightenLeft()
    {
        var left = Left;
        Debug.Assert(left is not null);

        Left = left.LeftDepth < left.RightDepth
            ? RotateLeft(left)
            : left;
    }

    private void StraightenRight()
    {
        var right = Right;
        Debug.Assert(right is not null);

        Right = right.RightDepth < right.LeftDepth
            ? RotateRight(right)
            : right;
    }

    public (int Start, float InParagraphHeight, Paragraph Paragraph) FindParagraphWithHeight(float startY)
    {
        Debug.Assert(startY >= 0);

        var leftHeight = LeftHeight;
        if (startY < leftHeight)
        {
            Debug.Assert(Left is not null);
            return Left.FindParagraphWithHeight(startY);
        }

        var beforeRightHeight = BeforeRightHeight;
        if (Right is not null && startY >= beforeRightHeight)
        {
            var (rightStart, inParaHeight, para) = Right.FindParagraphWithHeight(startY - beforeRightHeight);
            return (BeforeRightLength + rightStart, inParaHeight, para);
        }

        return (LeftLength, startY - leftHeight, Value);
    }

    public (Paragraph Paragraph, int RelativeIndex, float TopY) FindParagraphWithIndex(int absoluteIndex)
    {
        var leftHeight = LeftHeight;
        if (absoluteIndex < LeftLength)
        {
            Debug.Assert(Left is not null);
            return Left.FindParagraphWithIndex(absoluteIndex);
        }

        if (absoluteIndex < BeforeRightLength)
        {
            return (Value, absoluteIndex - LeftLength, leftHeight);
        }

        if (Right is null && absoluteIndex == BeforeRightLength)
        {
            return (Value, Value.Length, leftHeight);
        }

        Debug.Assert(Right is not null);
        var (para, relIndex, rightTopY) = Right.FindParagraphWithIndex(absoluteIndex - BeforeRightLength);
        return (para, relIndex, leftHeight + Value.Height + rightTopY);
    }

    public (Paragraph Paragraph, int RelativeIndex) Find(int absoluteIndex)
    {
        if (absoluteIndex < LeftLength)
        {
            Debug.Assert(Left is not null);
            return Left.Find(absoluteIndex);
        }

        if (absoluteIndex < BeforeRightLength)
        {
            return (Value, absoluteIndex - LeftLength);
        }

        if (Right is null && absoluteIndex == BeforeRightLength)
        {
            return (Value, Value.Length);
        }

        Debug.Assert(Right is not null);
        return Right.Find(absoluteIndex - BeforeRightLength);
    }

    [MustDisposeResource]
    public DocumentNodeEnumerator GetEnumerator() => new(this);

    [MustDisposeResource]
    public ref struct DocumentNodeEnumerator
    {
        private readonly DocumentNode[]? _paths;
        private int _depth;
        private DocumentNode? _current;

        public Paragraph Current => _current!.Value;

        public DocumentNodeEnumerator GetEnumerator() => this;

        public DocumentNodeEnumerator(DocumentNode? root)
        {
            if (root is null)
            {
                _paths = null;
                _depth = 0;
                _current = null;
                return;
            }

            _paths = ArrayPool<DocumentNode>.Shared.Rent(root.Depth + 2);
            _depth = 0;
            _current = null;
            PushLeft(root);
        }

        private void PushLeft(DocumentNode? node)
        {
            if (_paths is null) return;
            while (node is not null)
            {
                _paths[_depth++] = node;
                node = node.Left;
            }
        }

        public bool MoveNext()
        {
            if (_depth == 0 || _paths is null)
            {
                _current = null;
                return false;
            }

            var node = _paths[--_depth];
            _current = node;
            PushLeft(node.Right);
            return true;
        }

        public void Dispose()
        {
            if (_paths != null)
                ArrayPool<DocumentNode>.Shared.Return(_paths, clearArray: true);
        }
    }
}
