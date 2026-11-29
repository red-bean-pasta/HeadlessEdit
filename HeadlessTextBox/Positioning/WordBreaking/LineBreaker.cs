using HeadlessTextBox.Utils;
using Icu;

namespace HeadlessTextBox.Positioning.WordBreaking;

/// <summary>
/// Wraps a native ICU line break iterator with GC-managed handle reclamation.
/// Direct instances are not thread-safe, must not be used concurrently or with nested enumerations,
/// and require callers to keep the text buffer pinned for the full lifetime of the returned <see cref="BreakEnumerator"/>.
/// </summary>
public sealed unsafe class LineBreaker
{
    private enum UBreakIteratorType
    {
        Character = 0,
        Word = 1,
        Line = 2,
        Sentence = 3,
        Title = 4
    }

    private readonly IcuBreakBindings _bindings;
    private readonly IcuBreakIteratorHandle _handle;

    public LineBreaker(Locale locale)
    {
        ArgumentNullException.ThrowIfNull(locale);
        if (locale.Id is null)
            throw new ArgumentException("Locale Id cannot be null.", nameof(locale));

        var bindings = IcuBreakBindings.GetCurrent();
        var rawHandle = bindings.Open((int)UBreakIteratorType.Line, locale.Id, null, 0, out var status);
        if (rawHandle == IntPtr.Zero)
        {
            var detail = IsFailure(status)
                ? $"status {status}"
                : "ICU returned a null break iterator handle";
            throw new InvalidOperationException(
                $"ICU line breaker initialization failed for locale '{locale.Id}': {detail}.");
        }

        var safeHandle = new IcuBreakIteratorHandle(
            rawHandle,
            bindings.ClosePtr,
            bindings.LibraryHandle,
            bindings.SessionToken);

        if (IsFailure(status))
        {
            safeHandle.Dispose();
            throw new InvalidOperationException(
                $"ICU line breaker initialization failed for locale '{locale.Id}': {status}.");
        }

        _bindings = bindings;
        _handle = safeHandle;
    }

    internal IcuBreakIteratorHandle HandleForTesting => _handle;

    /// <summary>
    /// Resets the iterator to <paramref name="pinnedText"/> and returns a single-pass break enumerator.
    /// The caller must keep <paramref name="pinnedText"/> pinned until enumeration completes and must not
    /// interleave another enumeration on this <see cref="LineBreaker"/> instance.
    /// </summary>
    public BreakEnumerator Enumerate(
        char* pinnedText,
        int textLength)
    {
        ValidateTextInput(pinnedText, textLength);

        if (!IcuHooks.IsSessionActive(_bindings.LibraryHandle, _bindings.SessionToken))
            throw new InvalidOperationException(
                "ICU native library has been cleaned up or reinitialized since this LineBreaker was created.");

        _bindings.SetText(_handle, pinnedText, textLength, out var status);
        if (IsFailure(status))
            throw new InvalidOperationException($"ICU failed to set text: {status}.");

        return new BreakEnumerator(_handle, _bindings.First, _bindings.Next);
    }

    internal static void ValidateTextInput(char* pinnedText, int textLength)
    {
        if (textLength < 0)
            throw new ArgumentOutOfRangeException(nameof(textLength), textLength, "Text length cannot be negative.");

        if (pinnedText == null && textLength > 0)
            throw new ArgumentNullException(nameof(pinnedText), "Pinned text pointer cannot be null when text length is positive.");
    }

    private static bool IsFailure(ErrorCode code) => (int)code > 0;
}
