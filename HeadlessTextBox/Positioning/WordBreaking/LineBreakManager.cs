using HeadlessTextBox.TextSegmentation;
using HeadlessTextBox.Utils;
using Icu;

namespace HeadlessTextBox.Positioning.WordBreaking;

/// <summary>
/// Provides physical-thread-local ICU line-break enumeration without exposing shared mutable
/// <see cref="LineBreaker"/> instances to callers.
/// </summary>
public static unsafe class LineBreakerManager
{
    /// <summary>
    /// Enumerates ICU line break slices for <paramref name="pinnedText"/> on the current OS thread.
    /// Callers must keep <paramref name="pinnedText"/> pinned throughout iteration and must not
    /// interleave another enumeration for the same locale on the same thread.
    /// </summary>
    public static BreakEnumerator Enumerate(Locale? locale, char* pinnedText, int textLength)
    {
        IcuBreakIterator.ValidateTextInput(pinnedText, textLength);
        return GetOrCreateForCurrentThread(locale).Enumerate(pinnedText, textLength);
    }

    // White-box test seam exposing the thread-local mutable LineBreaker instance.
    internal static LineBreaker GetOrCreateForCurrentThread(Locale? locale)
        => IcuThreadCache<LineBreaker, LineBreaker>.GetOrCreate(locale, static loc => new LineBreaker(loc));
}
