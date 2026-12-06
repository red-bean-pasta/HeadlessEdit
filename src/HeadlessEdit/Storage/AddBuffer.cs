using System.Runtime.CompilerServices;
using HeadlessEdit.Utils;
using HeadlessEdit.Utils.Extensions;

namespace HeadlessEdit.Storage;

public class AddBuffer<T>
{
    protected readonly int ChunkSize;
    
    protected readonly List<T[]> Chunks = new();
    protected readonly List<int> ChunkSums = new();
    
    protected int InChunkNextPosition = 0;
    private int _baseOffset = 0;


    protected T[] LastChunk => Chunks[^1];
    protected int LastChunkSum
    {
        get => ChunkSums[^1];
        set => ChunkSums[^1] = value;
    }
    protected T LastItem
    {
        get => Chunks[^1][InChunkNextPosition - 1];
        set => Chunks[^1][InChunkNextPosition - 1] = value;
    }
    
    
    public int BaseOffset => _baseOffset;
    public int Length => ChunkSums.Count == 0 ? _baseOffset : LastChunkSum;


    public AddBuffer(int chunkSize) 
    {
        if (chunkSize <= 0)
            throw new ArgumentOutOfRangeException(nameof(chunkSize), "Chunk size must be positive.");

        ChunkSize = chunkSize;
    }


    public ReadOnlySpan<T> GetSpan(int start, int length) => GetMemory(start, length).Span;

    public ReadOnlyMemory<T> GetMemory(int start, int length)
    {
        ValidateRange(start, length);
        if (length == 0)
            return ReadOnlyMemory<T>.Empty;

        var chunkIndex = FindChunk(start);
        AssertException.ThrowIf(chunkIndex < 0, "AddBuffer failed to locate chunk for valid offset.");

        var chunkEnd = ChunkSums[chunkIndex];
        if (length > chunkEnd - start)
            throw new ArgumentOutOfRangeException(nameof(length), "Requested range crosses an AddBuffer chunk boundary.");

        var relativeStart = start - GetChunkStart(chunkIndex);
        return Chunks[chunkIndex].AsMemory(relativeStart, length);
    }

    /// <summary>
    /// Attempts to obtain a zero-copy span covering [<paramref name="start"/>, <paramref name="start"/> + <paramref name="length"/>)
    /// when the range resides within a single backing chunk.
    /// </summary>
    public bool TryGetSpan(int start, int length, out ReadOnlySpan<T> span)
    {
        ValidateRange(start, length);
        if (length == 0)
        {
            span = ReadOnlySpan<T>.Empty;
            return true;
        }

        var chunkIndex = FindChunk(start);
        AssertException.ThrowIf(chunkIndex < 0, "AddBuffer failed to locate chunk for valid offset.");

        if (length > ChunkSums[chunkIndex] - start)
        {
            span = default;
            return false;
        }

        var relativeStart = start - GetChunkStart(chunkIndex);
        span = Chunks[chunkIndex].AsSpan(relativeStart, length);
        return true;
    }

    /// <summary>
    /// Enumerates contiguous backing chunk spans covering [<paramref name="start"/>, <paramref name="start"/> + <paramref name="length"/>)
    /// without heap allocations (in ascending chunk order when <paramref name="reverse"/> is <see langword="false"/>,
    /// or from last chunk to first when <see langword="true"/>; elements within each yielded span remain in ascending order).
    /// </summary>
    public ChunkEnumerator EnumerateChunks(int start, int length, bool reverse = false)
        => new(this, start, length, reverse);
    
    
    public (int Start, int Count) Append(T value) 
    {
        var start = Length;
        const int length = 1;
        ValidateAppendLength(start, length);
        EnsureCapacity(length);

        LastChunk[InChunkNextPosition] = value;
        InChunkNextPosition += length;
        LastChunkSum = start + length;
        return (start, length);
    }
    
    public (int Start, int Length) Append(ReadOnlySpan<T> values)
    {
        var start = Length;
        var length = values.Length;
        if (length == 0)
            return (start, 0);

        ValidateAppendLength(start, length);
        EnsureCapacity(length);

        values.CopyTo(LastChunk.AsSpan(InChunkNextPosition));
        InChunkNextPosition += length;
        LastChunkSum = start + length;
        return (start, length);
    }

    private static void ValidateAppendLength(int start, int count)
    {
        if (count > int.MaxValue - start)
            throw new OverflowException("Appending would exceed the maximum AddBuffer offset.");
    }

    private void EnsureCapacity(int count)
    {
        if (Chunks.Count == 0)
        {
            AddNewChunk(count);
            return;
        }

        if (count <= LastChunk.Length - InChunkNextPosition)
            return;

        // Replace an unused tail chunk in-place instead of stranding a zero-length chunk before an oversized allocation.
        if (InChunkNextPosition == 0)
        {
            Chunks[^1] = new T[Math.Max(ChunkSize, count)];
            return;
        }

        AddNewChunk(count);
    }
    
    protected void AddNewChunk(int minCapacity = 0)
    {
        var capacity = Math.Max(ChunkSize, minCapacity);
        Chunks.Add(new T[capacity]);
        ChunkSums.Add(ChunkSums.Count == 0 ? _baseOffset : LastChunkSum);
        InChunkNextPosition = 0;
    }
    
    
    /// <summary>
    /// Drops backing chunks strictly before global offset <paramref name="minValidOffset"/> while
    /// keeping all remaining chunk coordinates in monotonic global offset space.
    /// </summary>
    public void Prune(int minValidOffset)
    {
        var length = Length;
        if (minValidOffset < _baseOffset || minValidOffset > length)
            throw new ArgumentOutOfRangeException(nameof(minValidOffset));

        if (Chunks.Count == 0)
            return;

        if (minValidOffset == length)
        {
            // Reuse a regular tail chunk and defer allocation when the oversized tail is dropped.
            var keepTail = LastChunk.Length <= ChunkSize;
            var dropCount = Chunks.Count - (keepTail ? 1 : 0);
            if (dropCount > 0)
            {
                Chunks.RemoveRange(0, dropCount);
                ChunkSums.RemoveRange(0, dropCount);
            }

            if (keepTail && InChunkNextPosition > 0 && RuntimeHelpers.IsReferenceOrContainsReferences<T>())
            {
                Array.Clear(LastChunk, 0, InChunkNextPosition);
            }

            InChunkNextPosition = 0;
            _baseOffset = length;
            return;
        }

        var chunkIndex = FindChunk(minValidOffset);
        AssertException.ThrowIf(chunkIndex < 0, "AddBuffer failed to locate chunk during prune.");
        if (chunkIndex == 0)
            return;

        _baseOffset = ChunkSums[chunkIndex - 1];
        Chunks.RemoveRange(0, chunkIndex);
        ChunkSums.RemoveRange(0, chunkIndex);
    }


    /// <summary>
    /// Returns whether the range [<paramref name="start"/>, <paramref name="start"/> + <paramref name="length"/>)
    /// resides within a single contiguous backing chunk.
    /// </summary>
    public bool IsContiguous(int start, int length)
    {
        AssertException.ThrowIf(start < _baseOffset || start > Length || length < 0 || length > Length - start);
        if (length <= 1)
            return true;

        var chunkIndex = FindChunk(start);
        AssertException.ThrowIf(chunkIndex < 0, "AddBuffer failed to locate chunk for valid offset.");
        return length <= ChunkSums[chunkIndex] - start;
    }


    private void ValidateRange(int start, int length)
    {
        if (start < _baseOffset || start > Length)
            throw new ArgumentOutOfRangeException(nameof(start));
        if (length < 0 || length > Length - start)
            throw new ArgumentOutOfRangeException(nameof(length));
    }

    private int GetChunkStart(int chunkIndex) => chunkIndex == 0 ? _baseOffset : ChunkSums[chunkIndex - 1];

    protected int FindChunk(int start)
    {
        if (Chunks.Count == 0 || start < _baseOffset)
            return -1;
        if (Chunks.Count == 1)
            return start < ChunkSums[0] ? 0 : -1;

        return ChunkSums.FindFirstGreater(start);
    }

    public ref struct ChunkEnumerator
    {
        private readonly AddBuffer<T> _buffer;
        private readonly bool _reverse;
        private int _chunkIndex;
        private int _cursor; // next global start when !_reverse; exclusive global end when _reverse
        private int _remaining;
        private ReadOnlySpan<T> _current;

        public ReadOnlySpan<T> Current => _current.IsEmpty
            ? throw new InvalidOperationException("Enumerator is not positioned on a valid element.")
            : _current;

        public ChunkEnumerator(AddBuffer<T> buffer, int start, int length, bool reverse = false)
        {
            ArgumentNullException.ThrowIfNull(buffer);
            buffer.ValidateRange(start, length);
            _buffer = buffer;
            _reverse = reverse;
            _remaining = length;
            _current = default;

            if (length == 0)
            {
                _chunkIndex = -1;
                _cursor = start;
                return;
            }

            if (reverse)
            {
                _cursor = start + length;
                _chunkIndex = buffer.FindChunk(_cursor - 1);
            }
            else
            {
                _cursor = start;
                _chunkIndex = buffer.FindChunk(start);
            }

            AssertException.ThrowIf(_chunkIndex < 0, "AddBuffer failed to locate chunk for valid offset.");
        }

        public ChunkEnumerator GetEnumerator() => this;

        public bool MoveNext()
        {
            if (_remaining <= 0)
            {
                _current = default;
                return false;
            }

            AssertException.ThrowIf(
                (uint)_chunkIndex >= (uint)_buffer.Chunks.Count,
                "AddBuffer chunk index out of bounds during enumeration.");

            var chunkStart = _buffer.GetChunkStart(_chunkIndex);
            if (_reverse)
            {
                var sliceStart = Math.Max(chunkStart, _cursor - _remaining);
                var take = _cursor - sliceStart;
                AssertException.ThrowIf(take <= 0, "AddBuffer chunk enumeration failed to advance.");

                _current = _buffer.Chunks[_chunkIndex].AsSpan(sliceStart - chunkStart, take);
                _cursor = sliceStart;
                _chunkIndex--;
                _remaining -= take;
                return true;
            }
            else
            {
                var chunkEnd = _buffer.ChunkSums[_chunkIndex];
                var take = Math.Min(_remaining, chunkEnd - _cursor);
                AssertException.ThrowIf(take <= 0, "AddBuffer chunk enumeration failed to advance.");

                _current = _buffer.Chunks[_chunkIndex].AsSpan(_cursor - chunkStart, take);
                _cursor += take;
                _chunkIndex++;
                _remaining -= take;
                return true;
            }
        }
    }
}
