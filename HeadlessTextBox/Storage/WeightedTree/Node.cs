using System.Buffers;
using System.Diagnostics;
using HeadlessTextBox.Utils;
using JetBrains.Annotations;

namespace HeadlessTextBox.Storage.WeightedTree;

public delegate bool TryMergeValue<TValue>(
    TValue existing,
    TValue incoming,
    int relativeIndex,
    out TValue merged);

public class Node<T> where T : IBranch<T>
{
    protected T Value;

    protected Node<T>? LeftSubNode;
    protected Node<T>? RightSubNode;

    protected int SubTreeLength;
    protected int SubTreeHeight;

    public int TotalLength => SubTreeLength;
    
    protected int LeftLength => LeftSubNode?.SubTreeLength ?? 0;
    protected int BeforeRightLength => LeftLength + Value.Length;
    protected int LeftHeight => LeftSubNode?.SubTreeHeight ?? 0;
    protected int RightHeight => RightSubNode?.SubTreeHeight ?? 0;
    
    
    public Node(
        T value, 
        Node<T>? leftSubNode = null, 
        Node<T>? rightSubNode = null)
    {
        if (value is null)
            throw new ArgumentNullException(nameof(value));
        if (value.Length < 0)
            throw new ArgumentOutOfRangeException(nameof(value), "Node value length cannot be negative.");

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
        WeightedTreeBounds.ValidateIndex(absoluteIndex, SubTreeLength, nameof(absoluteIndex));

        switch (CheckLeftRight(absoluteIndex))
        {
            case < 0:
                Debug.Assert(LeftSubNode is not null);
                return LeftSubNode.Find(absoluteIndex);
            case 0:
                return (Value, absoluteIndex - LeftLength);
            case > 0:
                Debug.Assert(RightSubNode is not null);
                return RightSubNode.Find(absoluteIndex - BeforeRightLength);
        }
    }

    
    protected virtual Node<T> AppendAndBalance(T value)
    {
        var index = BeforeRightLength + (RightSubNode?.SubTreeLength ?? 0);
        return InsertAndBalance(index, value);
    }
    
    /// <returns>If depth added</returns>
    protected virtual Node<T> InsertAndBalance(int index, T value)
    {
        ValidateInsertArguments(index, value);
        Insert(value, index);
        return Balance();
    }

    public Node<T> InsertAndBalance(int index, T value, TryMergeValue<T> tryMerge)
    {
        ArgumentNullException.ThrowIfNull(tryMerge);
        ValidateInsertArguments(index, value);
        InsertWithMerge(value, index, tryMerge);
        return Balance();
    }

    public Node<T>? Remove(int start, int length) => RemoveAndBalance(start, length);

    public Node<T>? Pop(int index) => PopAndBalance(index);

    public TResult UpdateValueAt<TState, TResult>(
        int index,
        TState state,
        Func<T, TState, (T Updated, TResult Result)> updater,
        bool preferLeftAtBoundary = false)
    {
        WeightedTreeBounds.ValidateIndex(index, SubTreeLength, nameof(index));
        ArgumentNullException.ThrowIfNull(updater);
        return UpdateValueAtCore(index, state, updater, preferLeftAtBoundary);
    }

    private TResult UpdateValueAtCore<TState, TResult>(
        int index,
        TState state,
        Func<T, TState, (T Updated, TResult Result)> updater,
        bool preferLeftAtBoundary)
    {
        TResult result;

        if (index < LeftLength || (preferLeftAtBoundary && index == LeftLength && LeftSubNode is not null))
        {
            Debug.Assert(LeftSubNode is not null);
            result = LeftSubNode.UpdateValueAtCore(index, state, updater, preferLeftAtBoundary);
        }
        else if (index > BeforeRightLength || (!preferLeftAtBoundary && index == BeforeRightLength && RightSubNode is not null))
        {
            Debug.Assert(RightSubNode is not null);
            result = RightSubNode.UpdateValueAtCore(index - BeforeRightLength, state, updater, preferLeftAtBoundary);
        }
        else
        {
            (Value, result) = updater(Value, state);
        }

        Recalculate();
        return result;
    }

    protected void ValidateInsertArguments(int index, T value)
    {
        WeightedTreeBounds.ValidateIndex(index, SubTreeLength, nameof(index));
        if (value is null)
            throw new ArgumentNullException(nameof(value));
        if (value.Length < 0)
            throw new ArgumentOutOfRangeException(nameof(value), "Node value length cannot be negative.");
    }
    
    protected void Insert(T value, int insertIndex) => InsertCore(value, insertIndex, tryMerge: null);

    private void InsertWithMerge(T value, int insertIndex, TryMergeValue<T> tryMerge)
        => InsertCore(value, insertIndex, tryMerge);

    private void InsertCore(T value, int insertIndex, TryMergeValue<T>? tryMerge)
    {
        if (tryMerge is not null
            && insertIndex >= LeftLength
            && insertIndex <= BeforeRightLength
            && tryMerge(Value, value, insertIndex - LeftLength, out var merged))
        {
            Value = merged;
            Recalculate();
            return;
        }

        if (insertIndex <= LeftLength)
        {
            LeftSubNode = InsertToSubNode(LeftSubNode, value, insertIndex, tryMerge);
        }
        else if (insertIndex >= BeforeRightLength)
        {
            var rightIndex = insertIndex - BeforeRightLength;
            RightSubNode = InsertToSubNode(RightSubNode, value, rightIndex, tryMerge);
        }
        else
        {
            InsertToCurrentT(value, insertIndex - LeftLength);
        }
        
        Recalculate();
    }

    protected virtual void InsertToCurrentT(T value, int splitIndex)
    {
        var (leftSplit, rightSplit) = SplitT(Value, splitIndex);
        LeftSubNode = InsertToSubNode(LeftSubNode, leftSplit, LeftLength);
        RightSubNode = InsertToSubNode(RightSubNode, rightSplit, 0);
        Value = value;
    }

    protected Node<T> InsertToSubNode(Node<T>? subNode, T value, int insertIndex)
        => InsertToSubNode(subNode, value, insertIndex, tryMerge: null);

    private Node<T> InsertToSubNode(
        Node<T>? subNode,
        T value,
        int insertIndex,
        TryMergeValue<T>? tryMerge)
    {
        if (subNode is null)
            return BuildChildNode(value, null, null);

        return tryMerge is null
            ? subNode.InsertAndBalance(insertIndex, value)
            : subNode.InsertAndBalance(insertIndex, value, tryMerge);
    }

    
    protected virtual Node<T> ChangeAndBalance(T value, int start, int length)
    {
        WeightedTreeBounds.ValidateRange(start, length, SubTreeLength, nameof(start), nameof(length));
        if (value is null)
            throw new ArgumentNullException(nameof(value));
        if (value.Length != length)
            throw new ArgumentException(
                $"Replacement value length ({value.Length}) must match range length ({length}).",
                nameof(value));

        if (length == 0)
            return this;

        var result = this;
        var remainValue = value;
        
        var (leftSlice, middleSlice, rightSlice) = DivideRange(start, length);
        var inValueSlice = middleSlice.Offset(-LeftLength);
        var inRightSlice = rightSlice.Offset(-BeforeRightLength);

        var leftValue = default(T)!;
        var middleValue = default(T)!;
        if (leftSlice.Length > 0)
            (leftValue, remainValue) = remainValue.Split(leftSlice.Length);
        if (inValueSlice.Length > 0)
            (middleValue, remainValue) = remainValue.Split(inValueSlice.Length);
        var rightValue = remainValue;

        if (leftSlice.Length > 0)
        {
            Debug.Assert(result.LeftSubNode is not null);
            result.LeftSubNode = result.LeftSubNode.ChangeAndBalance(leftValue, leftSlice.Start, leftSlice.Length);
        }

        if (inRightSlice.Length > 0)
        {
            Debug.Assert(result.RightSubNode is not null);
            result.RightSubNode = result.RightSubNode.ChangeAndBalance(rightValue, inRightSlice.Start, inRightSlice.Length);
        }

        result.Recalculate();

        if (inValueSlice.Length > 0)
        {
            if (inValueSlice.Length == result.Value.Length)
            {
                result.Value = middleValue;
                result.Recalculate();
                return result.Balance();
            }

            if (inValueSlice.Start == 0)
            {
                var insertIndex = result.LeftLength;
                (_, result.Value) = result.Value.Split(inValueSlice.End);
                result.Recalculate();
                result = result.Balance();
                return result.InsertAndBalance(insertIndex, middleValue);
            }

            if (inValueSlice.End == result.Value.Length)
            {
                (result.Value, _) = result.Value.Split(inValueSlice.Start);
                result.Recalculate();
                var insertIndex = result.BeforeRightLength;
                result = result.Balance();
                return result.InsertAndBalance(insertIndex, middleValue);
            }

            var leftStart = result.LeftLength;
            var (l, _, r) = TrisectT(result.Value, inValueSlice.Start, inValueSlice.End);
            result.Value = l;
            result.Recalculate();
            result = result.Balance();
            result = result.InsertAndBalance(leftStart + l.Length, middleValue);
            return result.InsertAndBalance(leftStart + l.Length + middleValue.Length, r);
        }

        return result.Balance();
    }
    
    
    protected virtual Node<T> ReplaceAndBalance(T value, int index)
    {
        WeightedTreeBounds.ValidateIndex(index, SubTreeLength, nameof(index));
        if (value is null)
            throw new ArgumentNullException(nameof(value));
        if (value.Length < 0)
            throw new ArgumentOutOfRangeException(nameof(value), "Replacement value length cannot be negative.");

        switch (CheckLeftRight(index))
        {
            case < 0:
                Debug.Assert(LeftSubNode is not null);
                LeftSubNode = LeftSubNode.ReplaceAndBalance(value, index);
                break;
            case 0:
                Value = value;
                break;
            case > 0:
                Debug.Assert(RightSubNode is not null);
                RightSubNode = RightSubNode.ReplaceAndBalance(value, index - BeforeRightLength);
                break;
        }
        
        Recalculate();
        return Balance();
    }
    
    
    protected virtual Node<T>? RemoveAndBalance(int start, int length)
    {
        WeightedTreeBounds.ValidateRange(start, length, SubTreeLength, nameof(start), nameof(length));
        if (length == 0)
            return this;

        var result = this;
        
        var (leftSlice, middleSlice, rightSlice) = DivideRange(start, length);
        var inValueSlice = middleSlice.Offset(-LeftLength);
        var inRightSlice = rightSlice.Offset(-BeforeRightLength);
        
        if (leftSlice.Length > 0)
        {
            Debug.Assert(result.LeftSubNode is not null);
            result.LeftSubNode = result.LeftSubNode.RemoveAndBalance(leftSlice.Start, leftSlice.Length);
        }

        if (inRightSlice.Length > 0)
        {
            Debug.Assert(result.RightSubNode is not null);
            result.RightSubNode = result.RightSubNode.RemoveAndBalance(inRightSlice.Start, inRightSlice.Length);
        }

        result.Recalculate();

        if (inValueSlice.Length > 0)
        {
            if (inValueSlice.Length == result.Value.Length)
                return result.PopAndBalance(result.LeftLength);

            if (inValueSlice.Start == 0)
            {
                (_, result.Value) = result.Value.Split(inValueSlice.End);
                result.Recalculate();
                return result.Balance();
            }

            if (inValueSlice.End == result.Value.Length)
            {
                (result.Value, _) = result.Value.Split(inValueSlice.Start);
                result.Recalculate();
                return result.Balance();
            }

            var (l, _, r) = TrisectT(result.Value, inValueSlice.Start, inValueSlice.End);
            result.Value = l;
            result.Recalculate();
            var insertIndex = result.BeforeRightLength;
            result = result.Balance();
            return result.InsertAndBalance(insertIndex, r);
        }

        return result.Balance();
    }


    protected virtual Node<T>? PopAndBalance(int index)
    {
        WeightedTreeBounds.ValidateIndex(index, SubTreeLength, nameof(index));

        switch (CheckLeftRight(index))
        {
            case < 0:
                Debug.Assert(LeftSubNode is not null);
                LeftSubNode = LeftSubNode.PopAndBalance(index);
                break;
            case > 0:
                Debug.Assert(RightSubNode is not null);
                RightSubNode = RightSubNode.PopAndBalance(index - BeforeRightLength);
                break;
            case 0:
                if (LeftSubNode is not null)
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
                break;
        }
        
        Recalculate();
        return Balance();
    }

    protected (T Value, Node<T>? Node) PopRightLeaf()
    {
        if (RightSubNode is null)
            return (Value, LeftSubNode);
        
        var (leaf, right) = RightSubNode.PopRightLeaf();
        RightSubNode = right;
        Recalculate();
        return (leaf, Balance());
    }
    
    protected (T Value, Node<T>? Node) PopLeftLeaf()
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
    protected virtual Node<T> Balance()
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

    protected static Node<T> RotateRight(Node<T> node)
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

    protected static Node<T> RotateLeft(Node<T> node)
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

    protected void StraightenLeft()
    {
        var left = LeftSubNode;
        Debug.Assert(left is not null);
        
        LeftSubNode = left.LeftHeight < left.RightHeight
            ? RotateLeft(left)
            : left;
    }
    
    protected void StraightenRight()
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
    
    protected virtual void Recalculate() => InitCalculate();


    // left subtree: [0, leftLength)
    // current value: [leftLength, leftLength + T.Length)
    // right subtree: [starts at leftLength + T.Length, ...)
    protected int CheckLeftRight(int index)
    {
        if (index < LeftLength)
            return -1;
        
        if (index < BeforeRightLength || (index == BeforeRightLength && RightSubNode is null)) 
            return 0;
        
        return 1;
    }

    protected static (T Left, T Right) SplitT(T value, int index)
    {
        Debug.Assert(0 < index && index < value.Length);
        return value.Split(index);
    }
    
    protected (T Left, T Middle, T Right) TrisectT(T value, int start, int end)
    {
        var (l, r) = value.Split(start);
        var (middle, right) = r.Split(end - start);
        return (l, middle, right);
    }

    protected (Slice Left, Slice Middle, Slice Right) DivideRange(int start, int length)
    {
        var leftSplitPoint = Math.Clamp(LeftLength, start, start + length);
        var rightSplitPoint = Math.Clamp(BeforeRightLength, start, start + length);
        
        var left = new Slice(start, leftSplitPoint - start);
        var middle = new Slice(leftSplitPoint, rightSplitPoint - leftSplitPoint);
        var right = new Slice(rightSplitPoint, start + length - rightSplitPoint);
        
        return (left, middle, right);
    }

    protected virtual Node<T> BuildChildNode(T value, Node<T>? leftSubNode = null, Node<T>? rightSubNode = null)
    {
        return new Node<T>(value, leftSubNode, rightSubNode);
    }
    
    
    [MustDisposeResource]
    public ref struct NodeEnumerator
    {
        private int _remainingLength;
        private int _startOffset;
        
        private Node<T>[] _paths;
        private int _depth;

        private bool _enumerateStarted = false;

            
        private Node<T> CurrentNode => _paths[_depth - 1];
        public T Current => GetCurrentValue();
    
    
        public NodeEnumerator(Node<T> root, int start = 0, int length = -1)
        {
            ArgumentNullException.ThrowIfNull(root);
            _remainingLength = WeightedTreeBounds.NormalizeSliceLength(
                start,
                length,
                root.SubTreeLength,
                nameof(start),
                nameof(length));
            _startOffset = 0;
            _depth = 0;
            _enumerateStarted = false;

            if (_remainingLength > 0)
            {
                var maxDepth = root.SubTreeHeight;
                _paths = ArrayPool<Node<T>>.Shared.Rent(maxDepth);
                MoveTo(root, start);
            }
            else
            {
                _paths = null!;
            }
        }
        
        
        // Intentionally omit GetEnumerator() => this: foreach copies value-type enumerators
        // by value and disposes the copy, double-returning the pooled _paths buffer when
        // combined with using. Callers must iterate with `using` + `while (MoveNext())`.
    

        public bool MoveNext()
        {
            if (!_enumerateStarted)
            {
                _enumerateStarted = true;
                return _remainingLength > 0 && _depth > 0;
            }
            
            if (_depth == 0) 
                return false;

            _remainingLength -= CurrentNode.Value.Length - _startOffset;
            _startOffset = 0;
            if (_remainingLength <= 0)
            {
                _depth = 0;
                return false;
            }

            var right = CurrentNode.RightSubNode;
            PopPath();
            if (right is not null) 
                MoveToLeftest(right);
            return _depth > 0;
        }


        private void MoveTo(Node<T> root, int start)
        {
            while (true)
            {
                if (start < root.LeftLength)
                {
                    AddPath(root);
                    
                    var leftNode = root.LeftSubNode;
                    var leftStart = start;
                    Debug.Assert(leftNode is not null && leftNode.SubTreeLength > 0);
                    root = leftNode;
                    start = leftStart;
                    
                    continue;
                }

                if (start < root.BeforeRightLength)
                {
                    _startOffset = start - root.LeftLength;
                    AddPath(root);
                    return;
                }
                
                var rightNode = root.RightSubNode;
                var rightStart = start - root.BeforeRightLength;
                Debug.Assert(rightNode is not null && rightNode.SubTreeLength > 0);
                root = rightNode;
                start = rightStart;
            }
        }

        private void MoveToLeftest(Node<T> root) => MoveTo(root, 0);

        private void AddPath(Node<T> node)
        {
            _depth++;
            _paths[_depth - 1] = node;
        }

        private void PopPath()
        {
            _depth--;
        }


        private T GetCurrentValue()
        {
            if (!_enumerateStarted || _depth <= 0)
                throw new InvalidOperationException("Enumerator is not positioned on a valid element.");

            var value = CurrentNode.Value;
            if (_startOffset > 0)
                (_, value) = value.Split(_startOffset);

            if (_remainingLength >= value.Length)
                return value;
            
            var (left, _) = value.Split(_remainingLength);
            return left;
        }
    
    
        public void Dispose()
        {
            _depth = 0;
            var paths = _paths;
            if (paths is not null)
            {
                _paths = null!;
                ArrayPool<Node<T>>.Shared.Return(paths, clearArray: true);
            }
        }
    }
}
