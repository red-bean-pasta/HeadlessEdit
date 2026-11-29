using System.Buffers;
using JetBrains.Annotations;

namespace HeadlessTextBox.Utils;

[MustDisposeResource]
public struct RentedArray<T> : IDisposable
{
    public int Count { get; private set; }
    private T[] _buffer;
    
    
    public T LastItem => _buffer[Count - 1];
    public bool IsFull => Count >= _buffer.Length;
    
    
    public RentedArray(int length)
    {
        _buffer = ArrayPool<T>.Shared.Rent(length);
        Count = 0;
    }
    
    
    public ReadOnlySpan<T> AsSpan() => _buffer.AsSpan(0, Count);

    
    public void Add(T value)
    {
        _buffer[Count] = value;
        Count++;
    }


    public T this[Index index]
    {
        get => _buffer[index];
        set => _buffer[index] = value;
    }
    
    public ReadOnlySpan<T> this[Range range] => AsSpan()[range];
    
    
    public void Dispose()
    {
        var buffer = _buffer;
        if (buffer is not null)
        {
            _buffer = null!;
            ArrayPool<T>.Shared.Return(buffer, clearArray: true);
        }
    }
}