using System.Diagnostics;
using HeadlessTextBox.Storage.WeightedTree;
using JetBrains.Annotations;

namespace HeadlessTextBox.Formatting;

public class FormatTree: Node<FormatPiece>
{
    public int Length => SubTreeLength;
    
    
    public FormatTree(): this(default, null, null)
    { }
    
    public FormatTree(
        FormatPiece value, 
        FormatTree? leftSubNode, 
        FormatTree? rightSubNode) 
        : base(value, leftSubNode, rightSubNode)
    { }
    
    public static FormatTree Empty => new(default, null, null);

    
    [MustDisposeResource]
    public NodeEnumerator GetEnumerator() => base.GetEnumerator();
    
    [MustDisposeResource]
    public NodeEnumerator SliceEnumerate(int start, int length) => base.GetEnumerator(start, length);
    

    
    public (FormatPiece Value, int RelativeIndex) Locate(Index position) => base.Find(position);
    

    public FormatTree Append(FormatPiece value)
    {
        return InsertAndBalance(Length, value);
    }


    public (FormatTree Tree, IFormat Format) Extend(int index, int length)
    {
        if (index < 0 || index > Length)
            throw new ArgumentOutOfRangeException(nameof(index));
        if (length < 0)
            throw new ArgumentOutOfRangeException(nameof(length));
        if (Length == 0)
            throw new InvalidOperationException("Cannot extend an empty FormatTree.");

        IFormat format;

        // Prefer extending the preceding piece at a boundary (index == LeftLength) when a left subtree exists.
        if (index < LeftLength || (index == LeftLength && LeftSubNode is not null))
        {
            Debug.Assert(LeftSubNode is not null);
            (LeftSubNode, format) = ((FormatTree)LeftSubNode).Extend(index, length);
        }
        else if (index > BeforeRightLength)
        {
            Debug.Assert(RightSubNode is not null);
            (RightSubNode, format) = ((FormatTree)RightSubNode).Extend(index - BeforeRightLength, length);
        }
        else
        {
            format = Value.Format;
            Value = Value with { Length = Value.Length + length };
        }
        
        Recalculate();
        return (this, format);
    }


    public FormatTree Insert(int index, FormatPiece value)
    {
        return InsertAndBalance(index, value);
    }

    protected override Node<FormatPiece> BuildChildNode(
        FormatPiece value, 
        Node<FormatPiece>? leftSubNode = null, 
        Node<FormatPiece>? rightSubNode = null)
    {
        return new FormatTree(value, (FormatTree?)leftSubNode, (FormatTree?)rightSubNode);
    }

    protected override FormatTree InsertAndBalance(
        int index, 
        FormatPiece value)
    {
        OptimizedInsert(index, value);
        return (FormatTree)Balance();
    }

    private void OptimizedInsert(int index, FormatPiece value)
    {
        if (Value.Length <= 0)
        {
            Debug.Assert(LeftSubNode is null && RightSubNode is null);
            Value = value;
            Recalculate();
            return;
        }

        if (value.Length <= 0)
            return;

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
    
    
    public FormatTree Remove(int start, int length)
    {
        return (FormatTree?)base.RemoveAndBalance(start, length) ?? Empty;
    }


    public FormatTree Change(int start, int length, IFormat format)
    {
        var piece = new FormatPiece(format, length);
        return (FormatTree)ChangeAndBalance(piece, start, length);
    }
}