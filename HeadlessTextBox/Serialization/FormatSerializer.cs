using System.Text.Json;
using HeadlessTextBox.Compositing.Contracts;
using HeadlessTextBox.Compositing.Storage;
using HeadlessTextBox.Formatting;
using HeadlessTextBox.Serialization.FormatModels;

namespace HeadlessTextBox.Serialization;

/// <summary>
/// Serializes document formatting spans into the canonical V1 JSON envelope using explicit format type identifiers.
/// </summary>
public static class FormatSerializer
{
    // Isolate envelope serialization from caller JsonSerializerOptions (e.g., naming policy,
    // IgnoreReadOnlyProperties, DefaultIgnoreCondition, ReferenceHandler) so envelope fields remain canonical.
    private static readonly JsonSerializerOptions CompactEnvelopeOptions = new();
    private static readonly JsonSerializerOptions IndentedEnvelopeOptions = new() { WriteIndented = true };

    public static string SerializeV1(
        FormatTree tree,
        FormatRegistry registry,
        JsonSerializerOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(tree);
        ArgumentNullException.ThrowIfNull(registry);
        if (tree.Length < 0)
            throw new InvalidOperationException("FormatTree length cannot be negative.");

        return SerializeV1(tree.GetEnumerator(), registry, options);
    }

    public static string SerializeV1(
        FormatStorage storage,
        FormatRegistry registry,
        JsonSerializerOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(storage);
        ArgumentNullException.ThrowIfNull(registry);
        if (storage.Length < 0)
            throw new InvalidOperationException("FormatStorage length cannot be negative.");

        return SerializeV1(storage.SliceEnumeratePieces(0, storage.Length), registry, options);
    }

    public static string SerializeV1(
        SourceBuffer buffer,
        FormatRegistry registry,
        JsonSerializerOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(buffer);
        ArgumentNullException.ThrowIfNull(registry);
        if (buffer.Length < 0)
            throw new InvalidOperationException("SourceBuffer length cannot be negative.");

        return SerializeV1(buffer.SliceEnumerateFormatPieces(0, buffer.Length), registry, options);
    }

    public static string SerializeV1(
        TextManager manager,
        FormatRegistry registry,
        JsonSerializerOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(manager);
        ArgumentNullException.ThrowIfNull(registry);

        return SerializeV1(manager.Storage, registry, options);
    }

    private static string SerializeV1(
        FormatTree.NodeEnumerator enumerator,
        FormatRegistry registry,
        JsonSerializerOptions? options)
    {
        var styleIndices = new Dictionary<IFormat, int>();
        var styles = new List<StyleEntry>();
        var spans = new List<SpanSpec>();

        // Use explicit try/finally rather than `using (enumerator)` so the value-type ref struct is not copied before disposal.
        try
        {
            while (enumerator.MoveNext())
            {
                var branch = enumerator.Current;
                if (branch.Format is null)
                    throw new InvalidOperationException("FormatTree contains a piece with a null format.");
                if (branch.Length <= 0)
                    throw new InvalidOperationException(
                        $"FormatTree contains a piece with non-positive length ({branch.Length}).");

                if (!styleIndices.TryGetValue(branch.Format, out var styleIndex))
                {
                    var runtimeType = branch.Format.GetType();
                    if (!registry.TryGetId(runtimeType, out var typeId))
                        throw new InvalidOperationException(
                            $"Format type '{runtimeType.FullName ?? runtimeType.Name}' is not registered in {nameof(FormatRegistry)}.");

                    var data = JsonSerializer.SerializeToElement(branch.Format, runtimeType, options);
                    if (data.ValueKind == JsonValueKind.Null)
                        throw new JsonException(
                            $"Format type '{runtimeType.FullName ?? runtimeType.Name}' serialized to JSON null.");

                    styleIndex = styles.Count;
                    styleIndices.Add(branch.Format, styleIndex);
                    styles.Add(new StyleEntry(typeId, data));
                }

                spans.Add(new SpanSpec(branch.Length, styleIndex));
            }
        }
        finally
        {
            enumerator.Dispose();
        }

        var envelope = new V1(styles, spans);
        var envelopeOptions = options?.WriteIndented == true
            ? IndentedEnvelopeOptions
            : CompactEnvelopeOptions;

        return JsonSerializer.Serialize(envelope, envelopeOptions);
    }
}
