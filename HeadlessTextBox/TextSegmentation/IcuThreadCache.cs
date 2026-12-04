using HeadlessTextBox.Utils;
using Icu;

namespace HeadlessTextBox.TextSegmentation;

/// <summary>
/// Caches per-locale ICU character and word breakers in physical-thread TLS, resetting entries automatically if ICU is reinitialized.
/// </summary>
internal static class IcuThreadCache
{
    private readonly struct WordBreakerTag { }
    private readonly struct CharacterBreakerTag { }

    public static IcuBreakIterator GetOrCreateWordBreaker(Locale? locale)
        => IcuThreadCache<WordBreakerTag, IcuBreakIterator>.GetOrCreate(
            locale,
            static loc => new IcuBreakIterator(IcuBreakIteratorType.Word, loc));

    public static IcuBreakIterator GetOrCreateCharacterBreaker(Locale? locale)
        => IcuThreadCache<CharacterBreakerTag, IcuBreakIterator>.GetOrCreate(
            locale,
            static loc => new IcuBreakIterator(IcuBreakIteratorType.Character, loc));
}

/// <summary>
/// Provides a reusable physical-thread-local per-locale cache keyed by <typeparamref name="TTag"/>
/// that resets automatically when the active native ICU session changes.
/// </summary>
internal static class IcuThreadCache<TTag, TValue>
{
    private sealed class ThreadState
    {
        public ThreadState(IntPtr libraryHandle, object sessionToken)
        {
            LibraryHandle = libraryHandle;
            SessionToken = sessionToken;
        }

        public IntPtr LibraryHandle { get; }
        public object SessionToken { get; }
        public Dictionary<string, TValue> Entries { get; } = new(StringComparer.Ordinal);
    }

    // Physical-thread TLS isolates mutable ICU iterators per OS thread without locking
    // or AsyncLocal context-flow races, and lets exited threads' caches become eligible for GC.
    [ThreadStatic]
    private static ThreadState? _threadState;

    public static TValue GetOrCreate(Locale? locale, Func<Locale, TValue> factory)
    {
        var (libraryHandle, sessionToken) = IcuHooks.GetActiveSession();

        var state = _threadState;
        if (state is null
            || state.LibraryHandle != libraryHandle
            || !ReferenceEquals(state.SessionToken, sessionToken))
        {
            state = new ThreadState(libraryHandle, sessionToken);
            _threadState = state;
        }

        var resolvedLocale = locale ?? new Locale();
        if (resolvedLocale.Id is null)
            throw new ArgumentException("Locale Id cannot be null.", nameof(locale));

        if (state.Entries.TryGetValue(resolvedLocale.Id, out var existing))
            return existing;

        var created = factory(resolvedLocale);
        state.Entries.Add(resolvedLocale.Id, created);
        return created;
    }
}
