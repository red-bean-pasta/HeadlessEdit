using Icu;

namespace HeadlessTextBox.Positioning.WordBreaking;

/// <summary>
/// Provides physical-thread-local ICU word-break enumeration for word and clause range resolution.
/// </summary>
internal static unsafe class WordBreakerManager
{
    internal static WordBreakEnumerator Enumerate(Locale? locale, char* pinnedText, int textLength)
    {
        IcuBreakIterator.ValidateTextInput(pinnedText, textLength);
        return GetOrCreateForCurrentThread(locale).EnumerateWords(pinnedText, textLength);
    }

    internal static IcuBreakIterator GetOrCreateForCurrentThread(Locale? locale)
        => IcuThreadCache<IcuBreakIterator>.GetOrCreate(
            locale,
            static loc => new IcuBreakIterator(IcuBreakIteratorType.Word, loc));
}
