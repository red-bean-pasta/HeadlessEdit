using System.Diagnostics.CodeAnalysis;
using HeadlessTextBox.Formatting;

namespace HeadlessTextBox.Serialization;

/// <summary>
/// Bidirectional mapping between stable string format identifiers and concrete <see cref="IFormat"/> CLR types.
/// </summary>
public sealed class FormatRegistry
{
    private readonly Dictionary<string, Type> _idToType = new(StringComparer.Ordinal);
    private readonly Dictionary<Type, string> _typeToId = new();

    /// <summary>
    /// Registers a concrete <see cref="IFormat"/> type under a stable string identifier.
    /// </summary>
    public FormatRegistry Register<T>(string typeId) where T : IFormat
    {
        ArgumentNullException.ThrowIfNull(typeId);
        if (string.IsNullOrWhiteSpace(typeId))
            throw new ArgumentException("Format type identifier must not be empty or whitespace.", nameof(typeId));

        var type = typeof(T);
        if (type.IsInterface || type.IsAbstract || type.ContainsGenericParameters)
            throw new ArgumentException(
                $"Format type '{type.FullName ?? type.Name}' must be a concrete type implementing {nameof(IFormat)}.");

        if (_idToType.TryGetValue(typeId, out var existingType))
            throw new ArgumentException(
                $"Format type identifier '{typeId}' is already registered for '{existingType.FullName ?? existingType.Name}'.",
                nameof(typeId));

        if (_typeToId.TryGetValue(type, out var existingId))
            throw new ArgumentException(
                $"Format type '{type.FullName ?? type.Name}' is already registered under identifier '{existingId}'.");

        _idToType.Add(typeId, type);
        _typeToId.Add(type, typeId);
        return this;
    }

    /// <summary>
    /// Resolves a registered <see cref="IFormat"/> CLR type from its serialized identifier.
    /// </summary>
    public bool TryGetType(string typeId, [NotNullWhen(true)] out Type? formatType)
    {
        ArgumentNullException.ThrowIfNull(typeId);
        return _idToType.TryGetValue(typeId, out formatType);
    }

    /// <summary>
    /// Resolves the serialized identifier for an exact runtime <see cref="IFormat"/> CLR type.
    /// </summary>
    public bool TryGetId(Type formatType, [NotNullWhen(true)] out string? typeId)
    {
        ArgumentNullException.ThrowIfNull(formatType);
        return _typeToId.TryGetValue(formatType, out typeId);
    }
}
