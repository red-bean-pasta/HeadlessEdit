using HeadlessTextBox.Storage.WeightedTree;

namespace HeadlessTextBox.TextStoring;

public readonly struct TextPiece : IMergeable<TextPiece>
{
    public enum SourceType
    {
        Original,
        Add
    }
    
    
    public SourceType Source { get; }
    
    public int Start { get; }
    
    public int Length { get; }


    public TextPiece(
        int start, 
        int length, 
        SourceType source)
    {
        Start = start;
        Source = source;
        Length = length;
    }
    
    
    public (TextPiece, TextPiece) Split(int index)
    {
        var left = new TextPiece(Start, index, Source);
        var right = new TextPiece(Start + index, Length - index, Source);
        return (left, right);
    }

    public bool TryMerge(TextPiece right, out TextPiece merged)
    {
        // Only coalesce strictly in document order (this followed by right); reordering by buffer
        // Start corrupts reverse-order insertions (e.g., undoing merged deletes or prepending).
        if (Source != right.Source || Start + Length != right.Start)
        {
            merged = default;
            return false;
        }

        merged = new TextPiece(Start, Length + right.Length, Source);
        return true;
    }
}