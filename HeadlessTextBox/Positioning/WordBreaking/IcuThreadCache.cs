using HeadlessTextBox.Utils;
using Icu;

namespace HeadlessTextBox.Positioning.WordBreaking;

/// <summary>
/// Caches per-locale ICU breakers in physical-thread TLS, resetting entries automatically if ICU is reinitialized.
/// </summary>
internal static class IcuThreadCache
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
        public Dictionary<string, LineBreaker> LineBreakers { get; } = new(StringComparer.Ordinal);
        public Dictionary<string, IcuBreakIterator> WordBreakers { get; } = new(StringComparer.Ordinal);
        public Dictionary<string, IcuBreakIterator> CharacterBreakers { get; } = new(StringComparer.Ordinal);
    }

    // Physical-thread TLS isolates mutable ICU iterators per OS thread without locking
    // or AsyncLocal context-flow races, and lets exited threads' caches become eligible for GC.
    [ThreadStatic]
    private static ThreadState? _threadState;

    public static LineBreaker GetOrCreateLineBreaker(Locale? locale)
        => GetOrCreate(GetThreadState().LineBreakers, locale, static loc => new LineBreaker(loc));

    public static IcuBreakIterator GetOrCreateWordBreaker(Locale? locale)
        => GetOrCreate(GetThreadState().WordBreakers, locale, static loc => new IcuBreakIterator(IcuBreakIteratorType.Word, loc));

    public static IcuBreakIterator GetOrCreateCharacterBreaker(Locale? locale)
        => GetOrCreate(GetThreadState().CharacterBreakers, locale, static loc => new IcuBreakIterator(IcuBreakIteratorType.Character, loc));

    private static ThreadState GetThreadState()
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

        return state;
    }

    private static T GetOrCreate<T>(Dictionary<string, T> map, Locale? locale, Func<Locale, T> factory)
    {
        var resolvedLocale = locale ?? new Locale();
        if (resolvedLocale.Id is null)
            throw new ArgumentException("Locale Id cannot be null.", nameof(locale));

        if (map.TryGetValue(resolvedLocale.Id, out var existing))
            return existing;

        var created = factory(resolvedLocale);
        map.Add(resolvedLocale.Id, created);
        return created;
    }
}
