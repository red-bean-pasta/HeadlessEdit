using Icu;

namespace HeadlessTextBox.Positioning.WordBreaking;

/// <summary>
/// Provides physical-thread-local ICU UAX #29 extended grapheme cluster boundary queries.
/// </summary>
internal static unsafe class CharacterBreakerManager
{
    public static BreakEnumerator Enumerate(Locale? locale, char* pinnedText, int textLength)
    {
        IcuBreakIterator.ValidateTextInput(pinnedText, textLength);
        return GetOrCreateForCurrentThread(locale).Enumerate(pinnedText, textLength);
    }

    public static IcuBreakIterator GetOrCreateForCurrentThread(Locale? locale)
        => IcuThreadCache.GetOrCreateCharacterBreaker(locale);
}
