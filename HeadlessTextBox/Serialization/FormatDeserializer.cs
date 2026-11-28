using System.Text.Json;
using HeadlessTextBox.Formatting;
using HeadlessTextBox.Serialization.FormatModels;

namespace HeadlessTextBox.Serialization;

/// <summary>
/// Deserializes format specifications into a <see cref="FormatTree"/> using an explicit <see cref="FormatRegistry"/>.
/// </summary>
public static class FormatDeserializer
{
    public static FormatTree Deserialize(
        string spec,
        FormatRegistry registry,
        JsonSerializerOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(spec);
        ArgumentNullException.ThrowIfNull(registry);

        var docOptions = options is null
            ? default
            : new JsonDocumentOptions
            {
                AllowTrailingCommas = options.AllowTrailingCommas,
                CommentHandling = options.ReadCommentHandling,
                MaxDepth = options.MaxDepth
            };

        using var doc = JsonDocument.Parse(spec, docOptions);
        var root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Object)
            throw new JsonException("Format specification root must be a JSON object.");

        if (!root.TryGetProperty("Version", out var versionElement) ||
            versionElement.ValueKind != JsonValueKind.Number ||
            !versionElement.TryGetInt32(out var version))
        {
            throw new JsonException("Format specification must contain an integer 'Version' property.");
        }

        return version switch
        {
            1 => DeserializeV1(root, registry, options),
            _ => throw new NotSupportedException($"Unsupported format specification version '{version}'.")
        };
    }

    private static FormatTree DeserializeV1(
        JsonElement root,
        FormatRegistry registry,
        JsonSerializerOptions? options)
    {
        // Validate the entire envelope (styles metadata + span indices/lengths) before instantiating
        // any style objects so malformed inputs cannot construct and leak native-handle IFormat types.
        var styleSpecs = ParseStyleSpecs(root, registry);
        var spans = ParseSpans(root, styleSpecs.Count);
        var styles = DeserializeStyles(styleSpecs, options);
        return BuildFormatTree(styles, spans);
    }

    private static List<(Type FormatType, JsonElement Data)> ParseStyleSpecs(
        JsonElement root,
        FormatRegistry registry)
    {
        if (!root.TryGetProperty("Styles", out var stylesElement) ||
            stylesElement.ValueKind != JsonValueKind.Array)
        {
            throw new JsonException("Format specification must contain an array 'Styles' property.");
        }

        var styleSpecs = new List<(Type FormatType, JsonElement Data)>(stylesElement.GetArrayLength());
        var index = 0;
        foreach (var entry in stylesElement.EnumerateArray())
        {
            if (entry.ValueKind != JsonValueKind.Object)
                throw new JsonException($"Style entry at Styles[{index}] must be a JSON object.");

            if (!entry.TryGetProperty("Type", out var typeElement) ||
                typeElement.ValueKind != JsonValueKind.String)
            {
                throw new JsonException($"Style entry at Styles[{index}] must contain a string 'Type' property.");
            }

            var typeId = typeElement.GetString();
            if (string.IsNullOrWhiteSpace(typeId))
                throw new JsonException($"Style entry at Styles[{index}] must contain a non-empty 'Type' identifier.");

            if (!registry.TryGetType(typeId, out var formatType))
                throw new JsonException($"Unknown format type identifier '{typeId}' at Styles[{index}].");

            if (!entry.TryGetProperty("Data", out var dataElement) ||
                dataElement.ValueKind == JsonValueKind.Null)
            {
                throw new JsonException($"Style entry at Styles[{index}] must contain a non-null 'Data' property.");
            }

            styleSpecs.Add((formatType, dataElement));
            index++;
        }

        return styleSpecs;
    }

    private static List<SpanSpec> ParseSpans(JsonElement root, int styleCount)
    {
        if (!root.TryGetProperty("Spans", out var spansElement) ||
            spansElement.ValueKind != JsonValueKind.Array)
        {
            throw new JsonException("Format specification must contain an array 'Spans' property.");
        }

        var spans = new List<SpanSpec>(spansElement.GetArrayLength());
        var totalLength = 0;
        var index = 0;
        foreach (var entry in spansElement.EnumerateArray())
        {
            if (entry.ValueKind != JsonValueKind.Object)
                throw new JsonException($"Span entry at Spans[{index}] must be a JSON object.");

            if (!entry.TryGetProperty("Length", out var lengthElement) ||
                lengthElement.ValueKind != JsonValueKind.Number ||
                !lengthElement.TryGetInt32(out var length) ||
                length <= 0)
            {
                throw new JsonException($"Span entry at Spans[{index}] must contain an integer 'Length' greater than 0.");
            }

            if (!entry.TryGetProperty("StyleIndex", out var styleIndexElement) ||
                styleIndexElement.ValueKind != JsonValueKind.Number ||
                !styleIndexElement.TryGetInt32(out var styleIndex) ||
                styleIndex < 0 ||
                styleIndex >= styleCount)
            {
                throw new JsonException(
                    $"Span entry at Spans[{index}] must contain an integer 'StyleIndex' within [0, {styleCount}).");
            }

            try
            {
                totalLength = checked(totalLength + length);
            }
            catch (OverflowException ex)
            {
                throw new JsonException($"Cumulative span length overflows Int32 at Spans[{index}].", ex);
            }

            spans.Add(new SpanSpec(length, styleIndex));
            index++;
        }

        return spans;
    }

    private static List<IFormat> DeserializeStyles(
        List<(Type FormatType, JsonElement Data)> styleSpecs,
        JsonSerializerOptions? options)
    {
        var styles = new List<IFormat>(styleSpecs.Count);
        for (var i = 0; i < styleSpecs.Count; i++)
        {
            var (formatType, data) = styleSpecs[i];
            var deserialized = data.Deserialize(formatType, options);
            if (deserialized is not IFormat format)
                throw new JsonException(
                    $"Format entry at Styles[{i}] deserialized to null for type '{formatType.FullName ?? formatType.Name}'.");

            styles.Add(format);
        }

        return styles;
    }

    private static FormatTree BuildFormatTree(List<IFormat> styles, List<SpanSpec> spans)
    {
        var tree = FormatTree.Empty;
        foreach (var span in spans)
            tree = tree.Append(new FormatPiece(styles[span.StyleIndex], span.Length));

        return tree;
    }
}
