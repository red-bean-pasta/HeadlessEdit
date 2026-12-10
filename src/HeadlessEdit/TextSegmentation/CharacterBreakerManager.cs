namespace HeadlessEdit.TextSegmentation;

/// <summary>
/// Provides physical-thread-local ICU UAX #29 extended grapheme cluster boundary queries.
/// </summary>
public static unsafe class CharacterBreakerManager
{
    public static BreakEnumerator Enumerate(string? locale, char* pinnedText, int textLength)
    {
        IcuBreakIterator.ValidateTextInput(pinnedText, textLength);
        return GetOrCreateForCurrentThread(locale).Enumerate(pinnedText, textLength);
    }

    // Internal access to the thread-local mutable IcuBreakIterator for direct boundary queries in TextManager.
    internal static IcuBreakIterator GetOrCreateForCurrentThread(string? locale)
        => IcuThreadCache.GetOrCreateCharacterBreaker(locale);
}
