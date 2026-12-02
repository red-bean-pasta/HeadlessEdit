using System.Text.Json;
using System.Text.Json.Serialization;

namespace HeadlessTextBox.Serialization.FormatModels;

public readonly record struct V1(
    [property: JsonPropertyOrder(1)] List<StyleEntry> Styles,
    [property: JsonPropertyOrder(2)] List<SpanSpec> Spans)
{
    [JsonPropertyOrder(0)]
    public int Version { get; } = 1;
}

public readonly record struct StyleEntry(
    [property: JsonPropertyOrder(0)] string Type,
    [property: JsonPropertyOrder(1)] JsonElement Data);

public readonly record struct SpanSpec(
    [property: JsonPropertyOrder(0)] int Length,
    [property: JsonPropertyOrder(1)] int StyleIndex);
