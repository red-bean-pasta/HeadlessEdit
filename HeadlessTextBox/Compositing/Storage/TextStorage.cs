using HeadlessTextBox.Storage;
using HeadlessTextBox.TextStoring;
using HeadlessTextBox.Utils;

namespace HeadlessTextBox.Compositing.Storage;

public class TextStorage
{
    private readonly string _original;
    private readonly TextAddBuffer _added;
    private TextTree _textTree;
    
    
    public int Length => _textTree.Length;


    public TextStorage(string original)
    {
        ArgumentNullException.ThrowIfNull(original);
        _original = original;
        _added = new TextAddBuffer();

        _textTree = _original.Length == 0
            ? TextTree.Empty
            : new TextTree(new TextPiece(0, _original.Length, TextPiece.SourceType.Original));
    }
    
    
    public TextPieceEnumerator GetEnumerator() => new(this);

    public TextPieceEnumerator SlicedEnumerate(int start, int length) => new(this, start, length);

    public void CopyTo(int start, int length, Span<char> destination)
    {
        if (start < 0 || length < 0 || start + length > Length)
            throw new ArgumentOutOfRangeException(nameof(start));
        if (destination.Length < length)
            throw new ArgumentException("Destination span is shorter than requested slice length.", nameof(destination));

        if (length == 0)
            return;

        var written = 0;
        // Iterate via using + MoveNext() rather than foreach, which copies the value-type
        // enumerator and risks double-returning the underlying pooled NodeEnumerator buffer.
        using var enumerator = SlicedEnumerate(start, length);
        while (enumerator.MoveNext())
        {
            var pieceSpan = enumerator.Current;
            pieceSpan.CopyTo(destination.Slice(written));
            written += pieceSpan.Length;
        }

        AssertException.ThrowIf(written != length);
    }
    
    
    public void Remove(int position, int length)
    {
        _textTree = _textTree.Remove(position, length);
    }
    
    public void Insert(int position, ReadOnlySpan<char> text)
    {
        var (start, length) = _added.Append(text);
        var piece = new TextPiece(start, length, TextPiece.SourceType.Add);
        _textTree = _textTree.Insert(position, piece);
    }
    

    public ReadOnlySpan<char> GetPieceSpan(TextPiece piece) => GetContinuousSpan(piece.Start, piece.Length, piece.Source);

    private ReadOnlySpan<char> GetContinuousSpan(
        int start, 
        int length, 
        TextPiece.SourceType type)
    {
        return type == TextPiece.SourceType.Original
            ? _original.AsSpan(start, length)
            : _added.GetSpan(start, length);
    }
    
    
    public ref struct TextPieceEnumerator
    {
        private readonly TextStorage _storage;
        private TextTree.NodeEnumerator _pieceEnumerator;
    
    
        public ReadOnlySpan<char> Current => _storage.GetPieceSpan(_pieceEnumerator.Current);
    
    
        public TextPieceEnumerator(
            TextStorage storage,
            int start = 0, 
            int length = -1)
        {
            _storage = storage;
            _pieceEnumerator = storage._textTree.SlicedEnumerate(start, length);
        }
    
    
        // Intentionally omit GetEnumerator() => this: foreach copies value-type enumerators
        // and disposes the copy, risking double-return of the underlying pooled NodeEnumerator buffer.
        public bool MoveNext() => _pieceEnumerator.MoveNext();
    
    
        public void Dispose() => _pieceEnumerator.Dispose();
    }
}