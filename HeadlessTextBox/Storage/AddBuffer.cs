using System.Runtime.CompilerServices;
using HeadlessTextBox.Utils;
using HeadlessTextBox.Utils.Extensions;

namespace HeadlessTextBox.Storage;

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
    public int Length => LastChunkSum;


    public AddBuffer(int chunkSize) 
    {
        if (chunkSize <= 0)
            throw new ArgumentOutOfRangeException(nameof(chunkSize), "Chunk size must be positive.");

        ChunkSize = chunkSize;
        AddNewChunk();
    }


    public ReadOnlySpan<T> GetSpan(int start, int length) => GetMemory(start, length).Span;

    public ReadOnlyMemory<T> GetMemory(int start, int length)
    {
        if (start < _baseOffset || start > Length)
            throw new ArgumentOutOfRangeException(nameof(start));
        if (length < 0 || length > Length - start)
            throw new ArgumentOutOfRangeException(nameof(length));
        if (length == 0)
            return ReadOnlyMemory<T>.Empty;

        var chunkIndex = FindChunk(start);
        AssertException.ThrowIf(chunkIndex < 0, "AddBuffer failed to locate chunk for valid offset.");

        var chunkEnd = ChunkSums[chunkIndex];
        if (length > chunkEnd - start)
            throw new ArgumentOutOfRangeException(nameof(length), "Requested range crosses an AddBuffer chunk boundary.");

        var previousSum = chunkIndex == 0 ? _baseOffset : ChunkSums[chunkIndex - 1];
        var relativeStart = start - previousSum;
        return Chunks[chunkIndex].AsMemory(relativeStart, length);
    }
    
    
    public (int Start, int Count) Append(T value) 
    {
        EnsureCapacity(1);

        var start = LastChunkSum;
        var length = 1;
        LastChunk[InChunkNextPosition] = value;
        InChunkNextPosition += length;
        LastChunkSum += length;
        return (start, length);
    }
    
    public (int Start, int Length) Append(ReadOnlySpan<T> values)
    {
        if (values.IsEmpty)
            return (LastChunkSum, 0);

        EnsureCapacity(values.Length);

        var start = LastChunkSum;
        var length = values.Length;
        
        values.CopyTo(LastChunk.AsSpan(InChunkNextPosition));
        InChunkNextPosition += values.Length;
        LastChunkSum += values.Length;
        return (start, length);
    }

    private void EnsureCapacity(int count)
    {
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
        if (minValidOffset < _baseOffset || minValidOffset > Length)
            throw new ArgumentOutOfRangeException(nameof(minValidOffset));

        if (minValidOffset == Length)
        {
            if (Chunks.Count > 1)
            {
                var dropCount = Chunks.Count - 1;
                Chunks.RemoveRange(0, dropCount);
                ChunkSums.RemoveRange(0, dropCount);
            }

            if (LastChunk.Length > ChunkSize)
            {
                Chunks[0] = new T[ChunkSize];
            }
            else if (InChunkNextPosition > 0 && RuntimeHelpers.IsReferenceOrContainsReferences<T>())
            {
                Array.Clear(LastChunk, 0, InChunkNextPosition);
            }

            InChunkNextPosition = 0;
            _baseOffset = Length;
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

        return FindChunk(start) == FindChunk(start + length - 1);
    }


    protected int FindChunk(int start) => ChunkSums.FindFirstGreater(start);
}