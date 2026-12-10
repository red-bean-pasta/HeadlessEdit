namespace HeadlessEdit.TextSegmentation;

/// <summary>
/// Provides physical-thread-local ICU word-break enumeration for word and clause range resolution.
/// </summary>
public static unsafe class WordBreakerManager
{
    public static WordBreakEnumerator Enumerate(string? locale, char* pinnedText, int textLength)
    {
        IcuBreakIterator.ValidateTextInput(pinnedText, textLength);
        return GetOrCreateForCurrentThread(locale).EnumerateWords(pinnedText, textLength);
    }

    private static IcuBreakIterator GetOrCreateForCurrentThread(string? locale)
        => IcuThreadCache.GetOrCreateWordBreaker(locale);
}
