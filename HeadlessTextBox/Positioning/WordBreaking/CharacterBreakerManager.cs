using Icu;

namespace HeadlessTextBox.Positioning.WordBreaking;

/// <summary>
/// Provides physical-thread-local ICU UAX #29 extended grapheme cluster boundary queries.
/// </summary>
internal static unsafe class CharacterBreakerManager
{
    internal static BreakEnumerator Enumerate(Locale? locale, char* pinnedText, int textLength)
    {
        IcuBreakIterator.ValidateTextInput(pinnedText, textLength);
        return GetOrCreateForCurrentThread(locale).Enumerate(pinnedText, textLength);
    }

    internal static IcuBreakIterator GetOrCreateForCurrentThread(Locale? locale)
        => IcuThreadCache.GetOrCreateCharacterBreaker(locale);
}
