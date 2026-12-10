namespace HeadlessEdit.TextSegmentation;

/// <summary>
/// Caches per-locale ICU character and word breakers on each physical thread.
/// </summary>
internal static class IcuThreadCache
{
    private readonly struct WordBreakerTag { }
    private readonly struct CharacterBreakerTag { }

    public static IcuBreakIterator GetOrCreateWordBreaker(string? locale)
        => IcuThreadCache<WordBreakerTag, IcuBreakIterator>.GetOrCreate(
            locale,
            static loc => new IcuBreakIterator(IcuBreakIteratorType.Word, loc));

    public static IcuBreakIterator GetOrCreateCharacterBreaker(string? locale)
        => IcuThreadCache<CharacterBreakerTag, IcuBreakIterator>.GetOrCreate(
            locale,
            static loc => new IcuBreakIterator(IcuBreakIteratorType.Character, loc));
}

/// <summary>
/// Provides a physical-thread-local per-locale cache with separate entries for each <typeparamref name="TTag"/>.
/// </summary>
internal static class IcuThreadCache<TTag, TValue>
{
    // Physical-thread TLS isolates mutable ICU iterators per OS thread without locking
    // or AsyncLocal context-flow races, and lets exited threads' caches become eligible for GC.
    [ThreadStatic]
    private static Dictionary<string, TValue>? _entries;

    public static TValue GetOrCreate(string? locale, Func<string, TValue> factory)
    {
        var entries = _entries ??= new Dictionary<string, TValue>(StringComparer.Ordinal);
        var resolvedLocale = IcuBreakIterator.ResolveLocale(locale);

        if (entries.TryGetValue(resolvedLocale, out var existing))
            return existing;

        var created = factory(resolvedLocale);
        entries.Add(resolvedLocale, created);
        return created;
    }
}
