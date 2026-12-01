using HarfBuzzSharp;
using HeadlessTextBox.Formatting;
using Microsoft.Extensions.ObjectPool;

namespace HeadlessTextBox.Positioning.PositionCalculating;

/// <summary>
/// Stack-local cache of working HarfBuzz <see cref="Font"/> instances created from shared
/// <see cref="Face"/> objects for a single layout scope.
/// </summary>
internal ref struct ScopedFontCache
{
    private static readonly ObjectPool<Dictionary<Face, Font>> Pool =
        new DefaultObjectPoolProvider().Create(new FontDictionaryPolicy());

    private Dictionary<Face, Font>? _fonts;

    /// <summary>
    /// Resolves <paramref name="format"/> to a scope-owned <see cref="FontedFormat"/>.
    /// </summary>
    public FontedFormat Resolve(IFontFormat format)
    {
        ArgumentNullException.ThrowIfNull(format);
        var face = format.Face ?? throw new InvalidOperationException("IFontFormat.Face must not be null.");
        return new FontedFormat(format, GetOrCreate(face));
    }

    /// <summary>
    /// Returns the scope-owned working <see cref="Font"/> for <paramref name="face"/>,
    /// keyed by reference identity.
    /// </summary>
    public Font GetOrCreate(Face face)
    {
        ArgumentNullException.ThrowIfNull(face);

        _fonts ??= Pool.Get();
        if (_fonts.TryGetValue(face, out var cached))
            return cached;

        var created = new Font(face);
        _fonts.Add(face, created);
        return created;
    }

    public void Dispose()
    {
        var fonts = _fonts;
        if (fonts is null)
            return;

        _fonts = null;
        try
        {
            foreach (var font in fonts.Values)
                font.Dispose();
        }
        finally
        {
            Pool.Return(fonts);
        }
    }

    private sealed class FontDictionaryPolicy : PooledObjectPolicy<Dictionary<Face, Font>>
    {
        // Key by reference identity so callers sharing one Face across sizes reuse a single working Font.
        public override Dictionary<Face, Font> Create()
            => new(ReferenceEqualityComparer.Instance);

        public override bool Return(Dictionary<Face, Font> obj)
        {
            obj.Clear();
            return true;
        }
    }
}
