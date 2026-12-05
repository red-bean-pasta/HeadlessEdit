using System.Diagnostics.CodeAnalysis;
using HeadlessTextBox.Compositing.Storage;
using HeadlessTextBox.Formatting;
using HeadlessTextBox.Utils;
using JetBrains.Annotations;

namespace HeadlessTextBox.Compositing.Contracts;

/// <summary>
/// A contiguous view of text with its associated formatting.
/// Useful for tasks that expect contiguous text, such as word wrapping and line breaking.
/// <br/>
/// This is a fat struct. Remember to pass with `in`.
/// </summary>
public readonly ref struct SourceRef
{
    private int Offset { get; }
    public int Length { get; }
    
    private readonly FormatStorage _formatStorage;

    private readonly ReadOnlySpan<char> _textCache;

    
    public SourceRef(
        int offset, 
        int length, 
        TextStorage text,
        FormatStorage format)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(format);
        if (offset < 0 || length < 0 || offset > text.Length || offset > format.Length ||
            length > text.Length - offset || length > format.Length - offset)
            throw new ArgumentOutOfRangeException(nameof(offset));

        Offset = offset;
        Length = length;
        _formatStorage = format;

        if (text.TryGetContiguousSpan(offset, length, out var contiguous))
        {
            _textCache = contiguous;
            return;
        }

        var cache = new char[length];
        text.CopyTo(offset, length, cache);
        _textCache = cache;
    }

    private SourceRef(
        int offset,
        ReadOnlySpan<char> textCache,
        FormatStorage formatStorage)
    {
        Offset = offset;
        Length = textCache.Length;
        _textCache = textCache;
        _formatStorage = formatStorage;
    }

    [MustDisposeResource]
    public SourceSliceEnumerator GetEnumerator()
    {
        ThrowIfUninitialized();
        return new(Offset, Length, _formatStorage, _textCache);
    }

    [MustDisposeResource]
    public FormatTree.NodeEnumerator EnumerateFormatPieces()
    {
        ThrowIfUninitialized();
        return _formatStorage.SliceEnumeratePieces(Offset, Length);
    }

    public bool TryGetFormat([NotNullWhen(true)] out IFormat? format)
    {
        ThrowIfUninitialized();
        return _formatStorage.TryGetFormatAt(Offset, out format);
    }

    private void ThrowIfUninitialized()
    {
        if (_formatStorage is null)
            throw new InvalidOperationException("SourceRef is uninitialized.");
    }
    
    
    public SourceRef this[Range range] => Slice(range);

    public SourceRef Slice(Slice slice) => Slice(slice.Start, slice.Length);

    public SourceRef Slice(Range range)
    {
        ThrowIfUninitialized();
        var (offset, length) = range.GetOffsetAndLength(Length);
        return Slice(offset, length);
    }

    public SourceRef Slice(int offset, int length)
    {
        ThrowIfUninitialized();
        var newOffset = Offset + offset;
        var newTextCache = _textCache.Slice(offset, length);
        return new SourceRef(newOffset, newTextCache, _formatStorage);
    }

    
    public ReadOnlySpan<char> GetTextSpan()
    {
        ThrowIfUninitialized();
        return _textCache;
    }
}


public ref struct SourceSliceEnumerator
{
    private int _index;
    
    private readonly ReadOnlySpan<char> _textCache;
    
    private FormatStorage.FormatEnumerator _formatEnumerator;
    
    
    public TextElement Current => GetCurrent();
    
    
    public SourceSliceEnumerator(
        int offset,
        int length,
        FormatStorage formatStorage, 
        ReadOnlyMemory<char> textCache
    ) : this(offset, length, formatStorage, textCache.Span)
    { }
    
    public SourceSliceEnumerator(
        int offset,
        int length,
        FormatStorage formatStorage, 
        ReadOnlySpan<char> textCache)
    {
        AssertException.ThrowIf(textCache.Length != length);
        
        _index = -1;
        _textCache = textCache;
        _formatEnumerator = formatStorage.SliceEnumerate(offset, length);
    }


    private TextElement GetCurrent()
    {
        var c = _textCache[_index];
        var f =  _formatEnumerator.Current;
        return new TextElement(c, f);
    }
    
    public bool MoveNext()
    {
        _index++;
        if (_index < _textCache.Length)
        {
            _formatEnumerator.MoveNext();
            return true;
        }
        return false;
    }


    public void Dispose()
    {
        _formatEnumerator.Dispose();
    }
}
