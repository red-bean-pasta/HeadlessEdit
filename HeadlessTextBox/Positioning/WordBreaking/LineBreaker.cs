using Icu;

namespace HeadlessTextBox.Positioning.WordBreaking;

/// <summary>
/// Wraps a native ICU line break iterator with GC-managed handle reclamation.
/// Direct instances are not thread-safe, must not be used concurrently or with nested enumerations,
/// and require callers to keep the text buffer pinned for the full lifetime of the returned <see cref="BreakEnumerator"/>.
/// </summary>
public sealed unsafe class LineBreaker
{
    private readonly IcuBreakIterator _iterator;

    public LineBreaker(Locale locale)
    {
        _iterator = new IcuBreakIterator(IcuBreakIteratorType.Line, locale);
    }

    internal IcuBreakIteratorHandle HandleForTesting => _iterator.Handle;

    /// <summary>
    /// Resets the iterator to <paramref name="pinnedText"/> and returns a single-pass break enumerator.
    /// The caller must keep <paramref name="pinnedText"/> pinned until enumeration completes and must not
    /// interleave another enumeration on this <see cref="LineBreaker"/> instance.
    /// </summary>
    public BreakEnumerator Enumerate(
        char* pinnedText,
        int textLength)
        => _iterator.Enumerate(pinnedText, textLength);

    internal static void ValidateTextInput(char* pinnedText, int textLength)
        => IcuBreakIterator.ValidateTextInput(pinnedText, textLength);
}
