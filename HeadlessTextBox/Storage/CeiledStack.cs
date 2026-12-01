namespace HeadlessTextBox.Storage;

public class CeiledStack<T>
{
    private int _count;
    private int _next;
    
    private readonly T[] _items;
    
    
    public int Capacity => _items.Length;
    private int CurrentIndex => Wrap(_next - 1, Capacity);
    
    
    public CeiledStack(int size)
    {
        if (size <= 0)
            throw new ArgumentOutOfRangeException(nameof(size), "Stack capacity must be positive.");

        _items = new T[size];
        _count = 0;
        _next = 0;
    }


    public void Add(in T item)
    {
        _items[_next] = item;
        MoveToNextSlot();
    }

    public bool Pop(out T value)
    {
        if (!GetCurrentValue(out value))
            return false;
        
        MoveToPreviousSlot();
        return true;
    }


    public bool GetCurrentValue(out T value)
    {
        if (_count <= 0)
        {
            value = default!;
            return false;
        }

        value = _items[CurrentIndex];
        return true;
    }

    public void ReplaceCurrentValue(in T item)
    {
        if (_count <= 0)
            throw new InvalidOperationException("Cannot replace the current value of an empty stack.");

        _items[CurrentIndex] = item;
    }

    public bool GetFirstValue(out T value)
    {
        if (_count <= 0)
        {
            value = default!;
            return false;
        }

        value = _items[Wrap(_next - _count, Capacity)];
        return true;
    }
    
    
    public void Clear()
    {
        _count = 0;
        _next = 0;
    }
    
    
    private void MoveToPreviousSlot()
    {
        if (_count <= 0) return;
        
        _count--;
        _next--;
        _next = Wrap(_next, Capacity);
    }
    
    private void MoveToNextSlot()
    {
        if (_count < Capacity)
            _count++;
        
        _next++;
        _next %= Capacity;
    }
    
    private static int Wrap(int i, int n)
    {
        return (i % n + n) % n;
    }
}