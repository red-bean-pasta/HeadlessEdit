using HeadlessEdit.Storage;
using HeadlessEdit.TextStoring;
using HeadlessEdit.Utils;
using JetBrains.Annotations;

namespace HeadlessEdit.Compositing.Storage;

public class TextStorage
{
    private string _original;
    private TextAddBuffer _added;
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

    /// <summary>
    /// Rebuilds the backing storage as a contiguous copy of the current text and releases unused storage.
    /// </summary>
    public void Compact()
    {
        var length = Length;
        if (_added.Length == 0 && length == _original.Length &&
            TryGetContiguousSpan(0, length, out _))
            return;

        var compacted = length == 0
            ? string.Empty
            : string.Create(length, this, static (span, storage) => storage.CopyTo(0, span.Length, span));
        var tree = length == 0
            ? TextTree.Empty
            : new TextTree(new TextPiece(0, length, TextPiece.SourceType.Original));
        var added = new TextAddBuffer();

        _original = compacted;
        _added = added;
        _textTree = tree;
    }
    
    
    [MustDisposeResource]
    public TextPieceEnumerator GetEnumerator() => new(this);

    [MustDisposeResource]
    public TextPieceEnumerator SlicedEnumerate(int start, int length) => new(this, start, length);

    public void CopyTo(int start, int length, Span<char> destination)
    {
        ValidateSliceBounds(start, length);
        if (destination.Length < length)
            throw new ArgumentException("Destination span is shorter than requested slice length.", nameof(destination));

        if (length == 0)
            return;

        if (TryGetContiguousSpan(start, length, out var contiguous))
        {
            contiguous.CopyTo(destination);
            return;
        }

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

    /// <summary>
    /// Attempts to return a zero-copy span covering [<paramref name="start"/>, <paramref name="start"/> + <paramref name="length"/>)
    /// when the range lies inside a single piece and, for added text, a single <see cref="TextAddBuffer"/> chunk.
    /// </summary>
    public bool TryGetContiguousSpan(int start, int length, out ReadOnlySpan<char> span)
    {
        ValidateSliceBounds(start, length);
        if (length == 0)
        {
            span = ReadOnlySpan<char>.Empty;
            return true;
        }

        var (piece, relativeIndex) = _textTree.Locate(start);
        AssertException.ThrowIf(
            relativeIndex < 0 || relativeIndex >= piece.Length,
            "TextTree.Locate returned out-of-bounds relative index.");

        if (length > piece.Length - relativeIndex)
        {
            span = default;
            return false;
        }

        switch (piece.Source)
        {
            case TextPiece.SourceType.Original:
                span = _original.AsSpan(piece.Start + relativeIndex, length);
                return true;
            case TextPiece.SourceType.Add:
                return _added.TryGetSpan(piece.Start + relativeIndex, length, out span);
            default:
                throw new InvalidOperationException($"Unsupported TextPiece source type '{piece.Source}'.");
        }
    }

    private void ValidateSliceBounds(int start, int length)
    {
        if (start < 0 || start > Length)
            throw new ArgumentOutOfRangeException(nameof(start));
        if (length < 0 || length > Length - start)
            throw new ArgumentOutOfRangeException(nameof(length));
    }
    
    
    public void Remove(int position, int length)
    {
        _textTree = _textTree.Remove(position, length);
    }
    
    public void Insert(int position, ReadOnlySpan<char> text)
    {
        if (position < 0 || position > Length)
            throw new ArgumentOutOfRangeException(nameof(position));
        if (text.IsEmpty)
            return;

        var (start, length) = _added.Append(text);
        var piece = new TextPiece(start, length, TextPiece.SourceType.Add);
        _textTree = _textTree.Insert(position, piece);
    }
    
    
    [MustDisposeResource]
    public ref struct TextPieceEnumerator
    {
        // Keep the backing buffers that belong to the enumerated tree across compaction.
        private readonly string _original;
        private readonly TextAddBuffer _added;
        private TextTree.NodeEnumerator _pieceEnumerator;
        // Stepping chunks at read time keeps TextTree decoupled from TextAddBuffer chunk boundaries
        // so adjacent logical Add offsets can coalesce freely without heap allocations.
        private AddBuffer<char>.ChunkEnumerator _chunkEnumerator;
        private ReadOnlySpan<char> _current;
    
    
        public ReadOnlySpan<char> Current => _current.IsEmpty
            ? throw new InvalidOperationException("Enumerator is not positioned on a valid element.")
            : _current;
    
    
        public TextPieceEnumerator(
            TextStorage storage,
            int start = 0, 
            int length = -1)
        {
            ArgumentNullException.ThrowIfNull(storage);
            _original = storage._original;
            _added = storage._added;
            _pieceEnumerator = storage._textTree.SlicedEnumerate(start, length);
            _chunkEnumerator = default;
            _current = default;
        }
    
    
        // Intentionally omit GetEnumerator() => this: foreach copies value-type enumerators
        // and disposes the copy, risking double-return of the underlying pooled NodeEnumerator buffer.
        public bool MoveNext()
        {
            if (_chunkEnumerator.MoveNext())
            {
                _current = _chunkEnumerator.Current;
                return true;
            }

            if (!_pieceEnumerator.MoveNext())
            {
                _current = default;
                return false;
            }

            var piece = _pieceEnumerator.Current;
            switch (piece.Source)
            {
                case TextPiece.SourceType.Original:
                    _current = _original.AsSpan(piece.Start, piece.Length);
                    AssertException.ThrowIf(_current.IsEmpty, "TextTree yielded an empty Original piece.");
                    return true;
                case TextPiece.SourceType.Add:
                    _chunkEnumerator = _added.EnumerateChunks(piece.Start, piece.Length);
                    var moved = _chunkEnumerator.MoveNext();
                    AssertException.ThrowIf(!moved, "TextTree yielded an Add piece that produced no AddBuffer chunks.");
                    _current = _chunkEnumerator.Current;
                    return true;
                default:
                    throw new InvalidOperationException($"Unsupported TextPiece source type '{piece.Source}'.");
            }
        }
    
    
        public void Dispose()
        {
            _pieceEnumerator.Dispose();
            _chunkEnumerator = default;
            _current = default;
        }
    }
}
