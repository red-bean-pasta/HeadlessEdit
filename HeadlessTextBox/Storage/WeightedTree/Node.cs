using System.Buffers;
using System.Diagnostics;
using HeadlessTextBox.Utils;
using JetBrains.Annotations;

namespace HeadlessTextBox.Storage.WeightedTree;

public class Node<T> where T : IBranch<T>
{
    public T Value;

    public Node<T>? LeftSubNode;
    public Node<T>? RightSubNode;

    public int SubTreeLength;
    public int SubTreeHeight;

    
    public int LeftLength => LeftSubNode?.SubTreeLength ?? 0;
    public int BeforeRightLength => LeftLength + Value.Length;
    public int LeftHeight => LeftSubNode?.SubTreeHeight ?? 0;
    public int RightHeight => RightSubNode?.SubTreeHeight ?? 0;
    
    
    public Node(
        T value, 
        Node<T>? leftSubNode = null, 
        Node<T>? rightSubNode = null)
    {
        Value = value;
        LeftSubNode = leftSubNode;
        RightSubNode = rightSubNode;

        InitCalculate();
    }
    
    [MustDisposeResource]
    public NodeEnumerator GetEnumerator(int start = 0, int length = -1) => new(this, start, length);
    
    
    public (T Value, int RelativeIndex) Find(Index absoluteIndex)
    {
        var normalized = absoluteIndex.GetOffset(SubTreeLength);
        return Find(normalized);
    }
    
    public (T Value, int RelativeIndex) Find(int absoluteIndex)
    {
        switch (CheckLeftRight(absoluteIndex))
        {
            case < 0:
                Debug.Assert(LeftSubNode is not null);
                return LeftSubNode.Find(absoluteIndex);
            case 0:
                return (Value, absoluteIndex - LeftLength);
            case > 0:
                if (RightSubNode is null && absoluteIndex == BeforeRightLength)
                    return (Value, Value.Length);
                Debug.Assert(RightSubNode is not null);
                return RightSubNode.Find(absoluteIndex - BeforeRightLength);
        }
    }

    
    public virtual Node<T> AppendAndBalance(T value)
    {
        var index = BeforeRightLength + (RightSubNode?.SubTreeLength ?? 0);
        return InsertAndBalance(index, value);
    }
    
    /// <returns>If depth added</returns>
    public virtual Node<T> InsertAndBalance(int index, T value)
    {
        Insert(value, index);
        return Balance();
    }
    
    public void Insert(T value, int insertIndex)
    {
        if (value.Length <= 0)
        {
            Debug.Assert(LeftSubNode is null && RightSubNode is null);
            Value = value;
        }
        else if (insertIndex <= LeftLength)
        {
            LeftSubNode = InsertToSubNode(LeftSubNode, value, insertIndex);
        }
        else if (insertIndex >= BeforeRightLength)
        {
            var rightIndex = insertIndex - BeforeRightLength;
            RightSubNode = InsertToSubNode(RightSubNode, value, rightIndex);
        }
        else
        {
            InsertToCurrentT(value, insertIndex - LeftLength);
        }
        
        Recalculate();
    }

    public void InsertToCurrentT(T value, int splitIndex)
    {
        var (leftSplit, rightSplit) = SplitT(Value, splitIndex);
        LeftSubNode = InsertToSubNode(LeftSubNode, leftSplit, LeftLength);
        RightSubNode = InsertToSubNode(RightSubNode, rightSplit, 0);
        Value = value;
    }

    public static Node<T> InsertToSubNode(Node<T>? subNode, T value, int insertIndex)
    {
        return subNode is null 
            ? new Node<T>(value, null, null) 
            : subNode.InsertAndBalance(insertIndex, value);
    }

    
    public virtual Node<T> ChangeAndBalance(T value, int start, int length)
    {
        var result = this;
        var remainValue = value;
        
        var (leftSlice, middleSlice, rightSlice) = DivideRange(start, length);
        
        if (leftSlice.Length > 0)
        {
            Debug.Assert(result.LeftSubNode is not null);
            (var leftValue, remainValue) = remainValue.Split(leftSlice.End);
            result.LeftSubNode = result.LeftSubNode.ChangeAndBalance(leftValue, leftSlice.Start, leftSlice.Length);
        }

        if (middleSlice.Length > 0)
        {
            (var middleValue, remainValue) = remainValue.Split(middleSlice.End);
            if (middleSlice.Length == Value.Length)
            {
                result = result.ReplaceAndBalance(middleValue, middleSlice.Start);
            }
            else 
            {
                var currentValue = result.Value;
                var middleLeft = middleValue;
                var middleRight = currentValue.Split(middleSlice.End).Item2;
                result = result.PopAndBalance(middleSlice.Start);
                result = result?.InsertAndBalance(middleSlice.Start, middleRight) ?? BuildChildNode(middleRight);
                result = result.InsertAndBalance(middleSlice.Start, middleLeft);
            }
        }

        if (rightSlice.Length > 0)
        {
            (var rightValue, remainValue) = remainValue.Split(middleSlice.End);
            Debug.Assert(remainValue.Length == 0);
            Debug.Assert(result.RightSubNode is not null);
            result.RightSubNode = result.RightSubNode.ChangeAndBalance(rightValue, rightSlice.Start - BeforeRightLength, rightSlice.Length);
        }
        
        Recalculate();
        return result.Balance();
    }
    
    
    public virtual Node<T> ReplaceAndBalance(T value, int index)
    {
        if (index < LeftLength)
        {
            Debug.Assert(LeftSubNode is not null);
            LeftSubNode = LeftSubNode.ReplaceAndBalance(value, index);
        }
        else if (index >= BeforeRightLength)
        {
            Debug.Assert(RightSubNode is not null);
            RightSubNode = RightSubNode.ReplaceAndBalance(value, index - BeforeRightLength);
        }
        else
        {
            Value = value;
        }
        
        Recalculate();
        return Balance();
    }
    
    
    public virtual Node<T>? RemoveAndBalance(int start, int length)
    {
        if (length <= 0)
            return this;

        // 1. Portion in left subtree
        if (start < LeftLength)
        {
            var leftRemove = Math.Min(length, LeftLength - start);
            Debug.Assert(LeftSubNode is not null);
            LeftSubNode = LeftSubNode.RemoveAndBalance(start, leftRemove);
            length -= leftRemove;
            if (length == 0)
            {
                Recalculate();
                return Balance();
            }
            // If length remains, start has now advanced to the beginning of this node's Value
            start = LeftLength;
        }

        // 2. If start is beyond this node's Value, it is entirely in right subtree
        if (start >= BeforeRightLength)
        {
            Debug.Assert(RightSubNode is not null);
            RightSubNode = RightSubNode.RemoveAndBalance(start - BeforeRightLength, length);
            Recalculate();
            return Balance();
        }

        // 3. Portion intersects this node's Value
        var startInValue = start - LeftLength;
        var middleRemove = Math.Min(length, Value.Length - startInValue);

        if (middleRemove == Value.Length)
        {
            // The entire Value is removed. Pop this node from the tree.
            var remainingLength = length - middleRemove;
            var newRoot = PopAndBalance(LeftLength);
            if (remainingLength > 0 && newRoot is not null)
            {
                newRoot = newRoot.RemoveAndBalance(LeftLength, remainingLength);
            }
            return newRoot;
        }

        // Partial removal of Value
        if (startInValue == 0)
        {
            var (_, rightPart) = Value.Split(middleRemove);
            Value = rightPart;
        }
        else if (startInValue + middleRemove == Value.Length)
        {
            var (leftPart, _) = Value.Split(startInValue);
            Value = leftPart;
        }
        else
        {
            var (leftPart, rest) = Value.Split(startInValue);
            var (_, rightPart) = rest.Split(middleRemove);
            Value = leftPart;
            RightSubNode = InsertToSubNode(RightSubNode, rightPart, 0);
        }

        var rightRemaining = length - middleRemove;
        if (rightRemaining > 0)
        {
            Debug.Assert(RightSubNode is not null);
            RightSubNode = RightSubNode.RemoveAndBalance(0, rightRemaining);
        }

        Recalculate();
        return Balance();
    }


    public virtual Node<T>? PopAndBalance(int index)
    {
        if (index < LeftLength)
        {
            Debug.Assert(LeftSubNode is not null);
            LeftSubNode = LeftSubNode.PopAndBalance(index);
        }
        else if (index >= BeforeRightLength)
        {
            RightSubNode = RightSubNode?.PopAndBalance(index - BeforeRightLength);
        }
        else if (LeftSubNode is not null)
        {
            var (value, left) = LeftSubNode.PopRightLeaf();
            LeftSubNode = left;
            Value = value;
        }
        else if (RightSubNode is not null)
        {
            var (value, right) = RightSubNode.PopLeftLeaf();
            RightSubNode = right;
            Value = value;
        }
        else
        {
            return null;
        }
        
        Recalculate();
        return Balance();
    }

    public (T Value, Node<T>? Node) PopRightLeaf()
    {
        if (RightSubNode is null)
            return (Value, LeftSubNode);
        
        var (leaf, right) = RightSubNode.PopRightLeaf();
        RightSubNode = right;
        Recalculate();
        return (leaf, Balance());
    }
    
    public (T Value, Node<T>? Node) PopLeftLeaf()
    {
        if (LeftSubNode is null)
            return (Value, RightSubNode);
        
        var (leaf, left) = LeftSubNode.PopLeftLeaf();
        LeftSubNode = left;
        Recalculate();
        return (leaf, Balance());
    }
    

    // Rotate the tree if skewed.
    // Example:
    // a -> b -> c
    // =>
    // a <- b -> c
    public virtual Node<T> Balance()
    {
        var difference = LeftHeight - RightHeight;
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

    public static Node<T> RotateRight(Node<T> node)
    {
        Debug.Assert(node.LeftSubNode is not null);
        
        var newRoot = node.LeftSubNode;
        
        var newLeft = newRoot.LeftSubNode;
        
        var newRight = node;
        newRight.LeftSubNode = newRoot.RightSubNode;
        newRight.Recalculate();
        
        newRoot.LeftSubNode = newLeft;
        newRoot.RightSubNode = newRight;
        newRoot.Recalculate();
        
        return newRoot;
    }

    public static Node<T> RotateLeft(Node<T> node)
    {
        Debug.Assert(node.RightSubNode is not null);

        var newRoot = node.RightSubNode;
        
        var newLeft = node;
        newLeft.RightSubNode = newRoot.LeftSubNode;
        newLeft.Recalculate();
        
        var newRight = newRoot.RightSubNode;
        
        newRoot.LeftSubNode = newLeft;
        newRoot.RightSubNode = newRight;
        newRoot.Recalculate();
        
        return newRoot;
    }

    public void StraightenLeft()
    {
        var left = LeftSubNode;
        Debug.Assert(left is not null);
        
        LeftSubNode = left.LeftHeight < left.RightHeight
            ? RotateLeft(left)
            : left;
    }
    
    public void StraightenRight()
    {
        var right = RightSubNode;
        Debug.Assert(right is not null);
        
        RightSubNode = right.RightHeight < right.LeftHeight
            ? RotateRight(right)
            : right;
    }

    
    private void InitCalculate()
    {
        SubTreeHeight = Math.Max(
            LeftSubNode?.SubTreeHeight ?? 0,
            RightSubNode?.SubTreeHeight ?? 0
        ) + 1;

        SubTreeLength = 
            Value.Length
            + (LeftSubNode?.SubTreeLength ?? 0)
            + (RightSubNode?.SubTreeLength ?? 0);
    }
    
    public virtual void Recalculate() => InitCalculate();


    // left subtree: [0, leftLength)
    // current value: [leftLength, leftLength + T.Length)
    // right subtree: [starts at leftLength + T.Length, ...)
    public int CheckLeftRight(int index)
    {
        if (index < LeftLength)
            return -1;
        
        if (index < BeforeRightLength) 
            return 0;
        
        return 1;
    }

    public static (T Left, T Right) SplitT(T value, int index)
    {
        Debug.Assert(0 < index && index < value.Length);
        return value.Split(index);
    }
    
    public (T Left, T Middle, T Right) TrisectT(T value, int start, int end)
    {
        var (l, r) = value.Split(start);
        var (middle, right) = r.Split(end - start);
        return (l, middle, right);
    }

    public (Slice Left, Slice Middle, Slice Right) DivideRange(int start, int length)
    {
        var end = start + length;

        var leftStart = Math.Max(start, 0);
        var leftEnd = Math.Min(end, LeftLength);
        var leftLen = Math.Max(0, leftEnd - leftStart);
        var left = new Slice(leftStart, leftLen);

        var midStart = Math.Max(start, LeftLength);
        var midEnd = Math.Min(end, BeforeRightLength);
        var midLen = Math.Max(0, midEnd - midStart);
        var middle = new Slice(midStart, midLen);

        var rightStart = Math.Max(start, BeforeRightLength);
        var rightEnd = Math.Min(end, SubTreeLength);
        var rightLen = Math.Max(0, rightEnd - rightStart);
        var right = new Slice(rightStart, rightLen);

        return (left, middle, right);
    }

    public static Node<T> BuildChildNode(T value, Node<T>? leftSubNode = null, Node<T>? rightSubNode = null)
    {
        return new Node<T>(value, leftSubNode, rightSubNode);
    }
    
    
    [MustDisposeResource]
    public ref struct NodeEnumerator
    {
        private int _remainingLength;
        private readonly Node<T>[] _paths;
        private int _depth;

        private Node<T>? _nextSubTree;
        private Node<T>? _currentNode;
        private int _initialStart;

        public T Current => GetCurrentValue();

        public NodeEnumerator(Node<T> root, int start = 0, int length = -1)
        {
            _remainingLength = length < 0 ? root.SubTreeLength - start : length;
            _paths = ArrayPool<Node<T>>.Shared.Rent(root.SubTreeHeight + 2);
            _depth = 0;
            _nextSubTree = root;
            _currentNode = null;
            _initialStart = start;
        }

        [MustDisposeResource]
        public NodeEnumerator GetEnumerator() => this;

        public bool MoveNext()
        {
            if (_remainingLength <= 0)
                return false;

            if (_currentNode is not null)
            {
                _remainingLength -= _currentNode.Value.Length;
                if (_remainingLength <= 0)
                    return false;
            }

            if (_nextSubTree is not null)
            {
                PushPathToStart(_nextSubTree, _initialStart);
                _nextSubTree = null;
                _initialStart = 0;
            }

            if (_depth == 0)
                return false;

            _currentNode = PopPath();
            _nextSubTree = _currentNode.RightSubNode;
            return true;
        }

        private void PushPathToStart(Node<T> root, int start)
        {
            var curr = root;
            while (curr is not null)
            {
                if (start < curr.LeftLength)
                {
                    PushPath(curr);
                    curr = curr.LeftSubNode;
                }
                else if (start < curr.BeforeRightLength)
                {
                    var offsetInNode = start - curr.LeftLength;
                    if (offsetInNode > 0)
                    {
                        var (_, right) = curr.Value.Split(offsetInNode);
                        PushPath(new Node<T>(right, null, curr.RightSubNode));
                    }
                    else
                    {
                        PushPath(curr);
                    }
                    break;
                }
                else
                {
                    start -= curr.BeforeRightLength;
                    curr = curr.RightSubNode;
                }
            }
        }

        private void PushPath(Node<T> node)
        {
            _paths[_depth++] = node;
        }

        private Node<T> PopPath()
        {
            return _paths[--_depth];
        }

        private T GetCurrentValue()
        {
            if (_currentNode is null)
                throw new InvalidOperationException("Enumeration has not started or has already finished.");

            var value = _currentNode.Value;
            if (_remainingLength >= value.Length)
                return value;

            var (left, _) = value.Split(_remainingLength);
            return left;
        }

        public void Dispose()
        {
            if (_paths != null)
                ArrayPool<Node<T>>.Shared.Return(_paths, clearArray: true);
        }
    }
}

