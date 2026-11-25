using HeadlessTextBox.Utils;
using HeadlessTextBox.Utils.Extensions;

namespace HeadlessTextBox.Storage;

public class AddBuffer<T>
{
    protected readonly int ChunkSize;
    
    protected readonly List<T[]> Chunks = new();
    protected readonly List<int> ChunkSums = new();
    
    protected int InChunkNextPosition = 0;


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
    
    
    public int Length => LastChunkSum;


    public AddBuffer(int chunkSize) 
    {
        ChunkSize = chunkSize;
        AddNewChunk();
    }


    public ReadOnlySpan<T> GetSpan(int start, int length) => GetMemory(start, length).Span;

    public ReadOnlyMemory<T> GetMemory(int start, int length)
    {
        if (length == 0)
            return ReadOnlyMemory<T>.Empty;

        var chunkIndex = FindChunk(start);
        var previousSum = chunkIndex == 0 ? 0 : ChunkSums[chunkIndex - 1];
        var relativeStart = start - previousSum;
        var memory = Chunks[chunkIndex].AsMemory(relativeStart, length);
        return memory;
    }
    
    
    public (int Start, int Count) Append(T value) 
    {
        if (InChunkNextPosition + 1 > ChunkSize) 
            AddNewChunk();

        var start = LastChunkSum;
        var length = 1;
        LastChunk[InChunkNextPosition] = value;
        InChunkNextPosition += length;
        LastChunkSum += length;
        return (start, length);
    }
    
    public (int Start, int Length) Append(ReadOnlySpan<T> values) {
        if (InChunkNextPosition + values.Length > ChunkSize) 
            AddNewChunk();

        var start = LastChunkSum;
        var length = values.Length;
        
        values.CopyTo(LastChunk.AsSpan(InChunkNextPosition));
        InChunkNextPosition += values.Length;
        LastChunkSum += values.Length;
        return (start, length);
    }
    
    protected void AddNewChunk() {
        Chunks.Add(new T[ChunkSize]);
        ChunkSums.Add(ChunkSums.Count == 0 ? 0 : LastChunkSum);
        InChunkNextPosition = 0;
    }
    
    
    public void Prune(int length)
    {
        var start = 0 + length;
        var chunkIndex = FindChunk(start);
        var chunkSum = chunkIndex == 0 ? 0 : ChunkSums[chunkIndex - 1];
        
        Chunks.RemoveRange(0, chunkIndex);
        ChunkSums.RemoveRange(0, chunkIndex);
        for (var i = 0; i < ChunkSums.Count; i++) 
            ChunkSums[i] -= chunkSum;
    }


    /// <summary>
    /// Returns whether the range [<paramref name="start"/>, <paramref name="start"/> + <paramref name="length"/>)
    /// resides within a single contiguous backing chunk.
    /// </summary>
    public bool IsContiguous(int start, int length)
    {
        AssertException.ThrowIf(start < 0 || length < 0 || start + length > Length);
        if (length <= 1)
            return true;

        return FindChunk(start) == FindChunk(start + length - 1);
    }


    protected int FindChunk(int start) => ChunkSums.FindFirstGreater(start);
}