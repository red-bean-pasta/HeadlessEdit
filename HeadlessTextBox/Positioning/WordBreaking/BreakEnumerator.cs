using HeadlessTextBox.Utils;

namespace HeadlessTextBox.Positioning.WordBreaking;

public ref struct BreakEnumerator
{
    private readonly IcuBreakIteratorHandle _handle;
    private readonly IcuBreakBindings.UbrkNextDelegate _next;

    private int _currentStart;
    private int _currentEnd;

    private bool _isFinished;

    internal IcuBreakIteratorHandle Handle => _handle;
    public Slice Current => new(_currentStart, _currentEnd - _currentStart);

    internal BreakEnumerator(
        IcuBreakIteratorHandle handle,
        IcuBreakBindings.UbrkFirstDelegate first,
        IcuBreakBindings.UbrkNextDelegate next)
    {
        _isFinished = false;

        _handle = handle;
        _next = next;

        _currentStart = first(handle);
        _currentEnd = _currentStart;
    }

    public BreakEnumerator GetEnumerator() => this;

    public bool MoveNext()
    {
        if (_handle is null || _next is null)
            throw new InvalidOperationException("Cannot iterate an uninitialized BreakEnumerator.");

        if (_isFinished)
            return false;

        var nextEnd = _next(_handle);
        if (nextEnd == -1)
        {
            _isFinished = true;
            return false;
        }

        _currentStart = _currentEnd;
        _currentEnd = nextEnd;
        return true;
    }
}
