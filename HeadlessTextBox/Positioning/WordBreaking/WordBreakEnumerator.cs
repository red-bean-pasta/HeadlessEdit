using HeadlessTextBox.Utils;

namespace HeadlessTextBox.Positioning.WordBreaking;

internal readonly record struct WordBreakSegment(Slice Slice, int RuleStatus)
{
    // ICU ubrk.h: UBRK_WORD_NONE = 0 .. UBRK_WORD_NONE_LIMIT = 100 (whitespace, punctuation, symbols).
    // Statuses >= 100 represent numeric (>=100), letter (>=200), kana (>=300), and ideographic (>=400) words.
    public const int WordNoneLimit = 100;

    public bool IsWord => RuleStatus >= WordNoneLimit;
}

internal ref struct WordBreakEnumerator
{
    private BreakEnumerator _slices;
    private readonly IcuBreakBindings.UbrkGetRuleStatusDelegate _getRuleStatus;
    private int _currentRuleStatus;

    public WordBreakSegment Current => new(_slices.Current, _currentRuleStatus);

    internal WordBreakEnumerator(
        IcuBreakIteratorHandle handle,
        IcuBreakBindings.UbrkFirstDelegate first,
        IcuBreakBindings.UbrkNextDelegate next,
        IcuBreakBindings.UbrkGetRuleStatusDelegate getRuleStatus)
    {
        _slices = new BreakEnumerator(handle, first, next);
        _getRuleStatus = getRuleStatus;
        _currentRuleStatus = 0;
    }

    public WordBreakEnumerator GetEnumerator() => this;

    public bool MoveNext()
    {
        if (_getRuleStatus is null)
            throw new InvalidOperationException("Cannot iterate an uninitialized WordBreakEnumerator.");

        if (!_slices.MoveNext())
            return false;

        _currentRuleStatus = _getRuleStatus(_slices.Handle);
        return true;
    }
}
