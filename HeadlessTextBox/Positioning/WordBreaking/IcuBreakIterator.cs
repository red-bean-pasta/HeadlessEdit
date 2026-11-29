using HeadlessTextBox.Utils;
using Icu;

namespace HeadlessTextBox.Positioning.WordBreaking;

internal enum IcuBreakIteratorType
{
    Character = 0,
    Word = 1,
    Line = 2,
    Sentence = 3,
    Title = 4
}

/// <summary>
/// Wraps a native ICU break iterator with GC-managed <see cref="IcuBreakIteratorHandle"/> ownership.
/// </summary>
internal sealed unsafe class IcuBreakIterator
{
    private readonly IcuBreakIteratorType _type;
    private readonly IcuBreakBindings _bindings;
    private readonly IcuBreakIteratorHandle _handle;

    public IcuBreakIterator(IcuBreakIteratorType type, Locale locale)
    {
        ArgumentNullException.ThrowIfNull(locale);
        if (locale.Id is null)
            throw new ArgumentException("Locale Id cannot be null.", nameof(locale));

        var bindings = IcuBreakBindings.GetCurrent();
        var rawHandle = bindings.Open((int)type, locale.Id, null, 0, out var status);
        if (rawHandle == IntPtr.Zero)
        {
            var detail = IsFailure(status)
                ? $"status {status}"
                : "ICU returned a null break iterator handle";
            throw new InvalidOperationException(
                $"ICU {GetTypeName(type)} breaker initialization failed for locale '{locale.Id}': {detail}.");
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
                $"ICU {GetTypeName(type)} breaker initialization failed for locale '{locale.Id}': {status}.");
        }

        _type = type;
        _bindings = bindings;
        _handle = safeHandle;
    }

    internal IcuBreakIteratorHandle Handle => _handle;

    public BreakEnumerator Enumerate(char* pinnedText, int textLength)
    {
        SetText(pinnedText, textLength);
        return new BreakEnumerator(_handle, _bindings.First, _bindings.Next);
    }

    public WordBreakEnumerator EnumerateWords(char* pinnedText, int textLength)
    {
        AssertException.ThrowIf(
            _type != IcuBreakIteratorType.Word,
            "Word break enumeration requires a Word break iterator.");
        SetText(pinnedText, textLength);
        return new WordBreakEnumerator(_handle, _bindings.First, _bindings.Next, _bindings.GetRuleStatus);
    }

    internal static void ValidateTextInput(char* pinnedText, int textLength)
    {
        if (textLength < 0)
            throw new ArgumentOutOfRangeException(nameof(textLength), textLength, "Text length cannot be negative.");

        if (pinnedText == null && textLength > 0)
            throw new ArgumentNullException(
                nameof(pinnedText),
                "Pinned text pointer cannot be null when text length is positive.");
    }

    private void SetText(char* pinnedText, int textLength)
    {
        ValidateTextInput(pinnedText, textLength);

        if (!IcuHooks.IsSessionActive(_bindings.LibraryHandle, _bindings.SessionToken))
            throw new InvalidOperationException(
                "ICU native library has been cleaned up or reinitialized since this break iterator was created.");

        _bindings.SetText(_handle, pinnedText, textLength, out var status);
        if (IsFailure(status))
            throw new InvalidOperationException($"ICU failed to set text: {status}.");
    }

    private static string GetTypeName(IcuBreakIteratorType type) => type switch
    {
        IcuBreakIteratorType.Character => "character",
        IcuBreakIteratorType.Word => "word",
        IcuBreakIteratorType.Line => "line",
        IcuBreakIteratorType.Sentence => "sentence",
        IcuBreakIteratorType.Title => "title",
        _ => type.ToString()
    };

    private static bool IsFailure(ErrorCode code) => (int)code > 0;
}
