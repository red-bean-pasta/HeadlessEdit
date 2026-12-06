using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using HeadlessEdit.Compositing.Storage;
using HeadlessEdit.Formatting;
using HeadlessEdit.Storage.WeightedTree;
using HeadlessEdit.Utils;
using JetBrains.Annotations;

namespace HeadlessEdit.Compositing.Contracts;

public class SourceBuffer
{
    private readonly TextStorage _text;
    private readonly FormatStorage _format;

    
    public int Length => _text.Length;

    /// <summary>
    /// Raised immediately after text and format pieces are inserted at <c>(start, length)</c>
    /// when <c>length &gt; 0</c>.
    /// </summary>
    public event Action<int, int>? TextInserted;

    /// <summary>
    /// Raised immediately after text and format pieces are removed from <c>(start, length)</c>
    /// when <c>length &gt; 0</c>; subscribers observe the post-remove buffer state.
    /// </summary>
    public event Action<int, int>? TextRemoved;

    /// <summary>
    /// Raised immediately after formatting changes across <c>(start, length)</c>
    /// when <c>length &gt; 0</c>.
    /// </summary>
    public event Action<int, int>? FormatChanged;
    
    
    public SourceBuffer()
    : this(string.Empty, new FormatTree())
    { }
    
    public SourceBuffer(
        string text, 
        FormatTree format)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(format);
        if (text.Length != format.Length)
            throw new ArgumentException(
                $"Text length ({text.Length}) must match format tree length ({format.Length}).",
                nameof(format));

        _text = new TextStorage(text);
        _format = new FormatStorage(format);
    }
    
    
    // Enumerated lazy query
    public TextBufferEnumerator SlicedEnumerate(int start, int length) 
        => new(_text, _format, start, length);


    // Buffer manipulation
    /// <summary>
    /// Compacts the backing text storage while preserving text and formatting. Raises no change events.
    /// </summary>
    public void Compact() => _text.Compact();

    public IFormat Insert(
        int index, 
        ReadOnlySpan<char> text)
    {
        if (index < 0 || index > Length)
            throw new ArgumentOutOfRangeException(nameof(index));

        // Extend format first so an empty FormatTree fails before mutating _text.
        var format = _format.Extend(index, text.Length);
        _text.Insert(index, text);
        if (!text.IsEmpty)
            TextInserted?.Invoke(index, text.Length);
        return format;
    }
    
    public void Insert(
        int index, 
        ReadOnlySpan<char> text,
        IFormat format)
    {
        if (index < 0 || index > Length)
            throw new ArgumentOutOfRangeException(nameof(index));
        ArgumentNullException.ThrowIfNull(format);

        if (text.IsEmpty)
            return;

        _text.Insert(index, text);
        _format.Insert(index, text.Length, format);
        TextInserted?.Invoke(index, text.Length);
    }
    
    public void Insert(
        int index,
        ReadOnlySpan<char> text,
        ReadOnlySpan<FormatPiece> format)
    {
        if (index < 0 || index > Length)
            throw new ArgumentOutOfRangeException(nameof(index));

        FormatPiece.ValidateSpan(format, text.Length, nameof(format));
        InsertValidated(index, text, format);
    }

    /// <summary>
    /// Atomically validates <paramref name="format"/> and replaces the range
    /// [<paramref name="index"/>, <paramref name="index"/> + <paramref name="removeLength"/>)
    /// with <paramref name="text"/>, preventing partial mutation on invalid input.
    /// Emits <see cref="TextRemoved"/> (if <paramref name="removeLength"/> &gt; 0) in the
    /// exact post-remove, pre-insert state, followed by <see cref="TextInserted"/> (if <paramref name="text"/> is non-empty).
    /// </summary>
    public void Replace(
        int index,
        int removeLength,
        ReadOnlySpan<char> text,
        ReadOnlySpan<FormatPiece> format)
    {
        if (index < 0 || removeLength < 0 || index + removeLength > Length)
            throw new ArgumentOutOfRangeException(nameof(index));

        FormatPiece.ValidateSpan(format, text.Length, nameof(format));

        if (removeLength > 0)
            Remove(index, removeLength);

        InsertValidated(index, text, format);
    }

    private void InsertValidated(
        int index,
        ReadOnlySpan<char> text,
        ReadOnlySpan<FormatPiece> format)
    {
        if (text.IsEmpty)
            return;

        _text.Insert(index, text);

        var pos = index;
        foreach (var piece in format)
        {
            if (piece.Length == 0)
                continue;

            _format.Insert(pos, piece.Length, piece.Format);
            pos += piece.Length;
        }

        TextInserted?.Invoke(index, text.Length);
    }

    public void Insert(
        int index, 
        ReadOnlySpan<char> text,
        IEnumerable<FormatPiece> format)
    {
        if (index < 0 || index > Length)
            throw new ArgumentOutOfRangeException(nameof(index));

        using var rented = new RentedList<FormatPiece>(8);
        foreach (var piece in format)
            rented.Add(piece);

        Insert(index, text, rented.AsSpan());
    }

    public void CopyTextTo(int start, int length, Span<char> destination)
        => _text.CopyTo(start, length, destination);

    public bool TryGetContiguousText(int start, int length, out ReadOnlySpan<char> span)
        => _text.TryGetContiguousSpan(start, length, out span);

    [MustDisposeResource]
    public TextStorage.TextPieceEnumerator SliceEnumerateText(int start, int length)
        => _text.SlicedEnumerate(start, length);

    [MustDisposeResource]
    public FormatTree.NodeEnumerator SliceEnumerateFormatPieces(int start, int length)
        => _format.SliceEnumeratePieces(start, length);

    public bool TryGetFormatAt(int index, [NotNullWhen(true)] out IFormat? format)
        => _format.TryGetFormatAt(index, out format);

    public void Remove(int index, int length)
    {
        WeightedTreeBounds.ValidateRange(index, length, Length, nameof(index), nameof(length));
        if (length == 0)
            return;

        _text.Remove(index, length);
        _format.Remove(index, length);
        TextRemoved?.Invoke(index, length);
    }

    public void ChangeFormat(int index, int length, IFormat format)
    {
        ArgumentNullException.ThrowIfNull(format);
        WeightedTreeBounds.ValidateRange(index, length, Length, nameof(index), nameof(length));
        _format.Change(index, length, format);
        if (length > 0)
            FormatChanged?.Invoke(index, length);
    }
    

    // Flattened query
    public SourceRef this[Range range] => Slice(range);

    private SourceRef Slice(Range range)
    {
        var (start, end) = range.GetOffsetAndLength(Length);
        return Slice(start, end);
    }
    
    public SourceRef Slice(Slice slice) => Slice(slice.Start, slice.Length);

    public SourceRef Slice(int start, int length)
    {
        return new SourceRef(start, length, _text, _format);
    }
}


public ref struct TextBufferEnumerator
{
    private int _remainInTextSpan;
    private TextStorage.TextPieceEnumerator _textEnumerator;
    private FormatStorage.FormatEnumerator _formatEnumerator;
    
    
    public TextElement Current => GetCurrent();
    
    
    public TextBufferEnumerator(
        TextStorage text,
        FormatStorage format,
        int start = 0, 
        int length = -1)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(format);
        Debug.Assert(text.Length == format.Length);

        var normalizedLength = WeightedTreeBounds.NormalizeSliceLength(
            start,
            length,
            text.Length,
            nameof(start),
            nameof(length));
        _textEnumerator = text.SlicedEnumerate(start, normalizedLength);
        _formatEnumerator = format.SliceEnumerate(start, normalizedLength);

        _remainInTextSpan = 0;
    }


    public bool MoveNext()
    {
        // Decrement before checking so _remainInTextSpan equals Current.Length on the first char of a span.
        if (--_remainInTextSpan <= 0)
        {
            if (!_textEnumerator.MoveNext())
            {
                Debug.Assert(!_formatEnumerator.MoveNext());
                return false;
            }
            
            _remainInTextSpan = _textEnumerator.Current.Length;
        }

        _formatEnumerator.MoveNext();
        
        Debug.Assert(_remainInTextSpan > 0);
        return true;
    }


    private TextElement GetCurrent()
    {
        var textIndex = _textEnumerator.Current.Length - _remainInTextSpan;
        var c = _textEnumerator.Current[textIndex];
        
        var f = _formatEnumerator.Current;
        
        return new TextElement(c, f);
    }
    

    public void Dispose()
    {
        _textEnumerator.Dispose();
        _formatEnumerator.Dispose();
    }
}
