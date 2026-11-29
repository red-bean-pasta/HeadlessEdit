using HeadlessTextBox.Utils;
using Icu;

namespace HeadlessTextBox.Positioning.WordBreaking;

/// <summary>
/// Provides physical-thread-local ICU line-break enumeration without exposing shared mutable
/// <see cref="LineBreaker"/> instances to callers.
/// </summary>
public static unsafe class LineBreakerManager
{
    private sealed class ThreadCache
    {
        public ThreadCache(IntPtr libraryHandle, object sessionToken)
        {
            LibraryHandle = libraryHandle;
            SessionToken = sessionToken;
        }

        public IntPtr LibraryHandle { get; }
        public object SessionToken { get; }
        public Dictionary<string, LineBreaker> Breakers { get; } = new(StringComparer.Ordinal);
    }

    // Physical-thread TLS isolates synchronous layout iterations per OS thread without locking
    // or AsyncLocal context-flow races, and lets exited threads' caches become eligible for GC.
    [ThreadStatic]
    private static ThreadCache? _threadCache;

    /// <summary>
    /// Enumerates ICU line break slices for <paramref name="pinnedText"/> on the current OS thread.
    /// Callers must keep <paramref name="pinnedText"/> pinned throughout iteration and must not
    /// interleave another enumeration for the same locale on the same thread.
    /// </summary>
    public static BreakEnumerator Enumerate(Locale? locale, char* pinnedText, int textLength)
    {
        LineBreaker.ValidateTextInput(pinnedText, textLength);
        return GetOrCreateForCurrentThread(locale).Enumerate(pinnedText, textLength);
    }

    internal static LineBreaker GetOrCreateForCurrentThread(Locale? locale)
    {
        var (libraryHandle, sessionToken) = IcuHooks.GetActiveSession();

        var cache = _threadCache;
        if (cache is null
            || cache.LibraryHandle != libraryHandle
            || !ReferenceEquals(cache.SessionToken, sessionToken))
        {
            cache = new ThreadCache(libraryHandle, sessionToken);
            _threadCache = cache;
        }

        var resolvedLocale = locale ?? new Locale();
        if (resolvedLocale.Id is null)
            throw new ArgumentException("Locale Id cannot be null.", nameof(locale));

        if (cache.Breakers.TryGetValue(resolvedLocale.Id, out var breaker))
            return breaker;

        breaker = new LineBreaker(resolvedLocale);
        cache.Breakers.Add(resolvedLocale.Id, breaker);
        return breaker;
    }
}
