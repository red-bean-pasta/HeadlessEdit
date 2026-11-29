using HeadlessTextBox.Utils;
using Icu;

namespace HeadlessTextBox.Positioning.WordBreaking;

/// <summary>
/// Caches per-locale ICU objects in physical-thread TLS, resetting entries automatically if ICU is reinitialized.
/// </summary>
internal static class IcuThreadCache<T>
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
        public Dictionary<string, T> Items { get; } = new(StringComparer.Ordinal);
    }

    // Physical-thread TLS isolates mutable ICU iterators per OS thread without locking
    // or AsyncLocal context-flow races, and lets exited threads' caches become eligible for GC.
    [ThreadStatic]
    private static ThreadState? _threadState;

    public static T GetOrCreate(Locale? locale, Func<Locale, T> factory)
    {
        ArgumentNullException.ThrowIfNull(factory);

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

        if (state.Items.TryGetValue(resolvedLocale.Id, out var existing))
            return existing;

        var created = factory(resolvedLocale);
        state.Items.Add(resolvedLocale.Id, created);
        return created;
    }
}
