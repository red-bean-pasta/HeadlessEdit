using System.Text.Json;
using System.Text.Json.Serialization;
using HeadlessTextBox.Compositing.Contracts;
using HeadlessTextBox.Compositing.Storage;
using HeadlessTextBox.Formatting;
using HeadlessTextBox.Formatting.Measuring;
using HeadlessTextBox.Serialization;
using HeadlessTextBox.Tests.Fixtures;
using Xunit;

namespace HeadlessTextBox.Tests;

[Collection("ICU Collection")]
public class FormatSerializationTests
{
    private sealed class MutableTestFormat : IMeasurableFormat
    {
        public float CharWidth { get; set; }
        public float Ascender { get; set; } = 14f;
        public float Descender { get; set; } = -4f;
        public float LineGap { get; set; } = 2f;
        public bool Bold { get; set; }
        public int Variant { get; set; }

        public uint GetGlyphId(char character) => character;
        public GlyphMetrics GetGlyphMetrics(char character) => new(0f, CharWidth, 0f);
        public FormatExtents GetFontExtents() => new(Ascender, Descender, LineGap);

        public bool Equals(IMeasurableFormat? other) =>
            other is MutableTestFormat f &&
            CharWidth.Equals(f.CharWidth) &&
            Ascender.Equals(f.Ascender) &&
            Descender.Equals(f.Descender) &&
            LineGap.Equals(f.LineGap) &&
            Bold == f.Bold &&
            Variant == f.Variant;

        public bool Equals(IFormat? other) => Equals(other as IMeasurableFormat);
        public override bool Equals(object? obj) => Equals(obj as IMeasurableFormat);
        public override int GetHashCode() => HashCode.Combine(CharWidth, Ascender, Descender, LineGap, Bold, Variant);
    }

    private class BaseFormat : IMeasurableFormat
    {
        public float Width { get; init; } = 8f;
        public virtual uint GetGlyphId(char character) => character;
        public virtual GlyphMetrics GetGlyphMetrics(char character) => new(0f, Width, 0f);
        public virtual FormatExtents GetFontExtents() => new(12f, -3f, 1f);
        public bool Equals(IMeasurableFormat? other) => other is BaseFormat f && Width.Equals(f.Width);
        public bool Equals(IFormat? other) => Equals(other as IMeasurableFormat);
        public override bool Equals(object? obj) => Equals(obj as IMeasurableFormat);
        public override int GetHashCode() => Width.GetHashCode();
    }

    private sealed class DerivedFormat : BaseFormat
    {
    }

    private abstract class AbstractFormat : IFormat
    {
        public bool Equals(IFormat? other) => ReferenceEquals(this, other);
    }

    private sealed class LegacyBodyFormat : IMeasurableFormat
    {
        public float CharWidth { get; init; } = 10f;
        public string Family { get; init; } = "Mono";

        public uint GetGlyphId(char character) => character;
        public GlyphMetrics GetGlyphMetrics(char character) => new(0f, CharWidth, 0f);
        public FormatExtents GetFontExtents() => new(14f, -4f, 2f);
        public bool Equals(IMeasurableFormat? other) => other is LegacyBodyFormat f && CharWidth.Equals(f.CharWidth) && Family == f.Family;
        public bool Equals(IFormat? other) => Equals(other as IMeasurableFormat);
        public override bool Equals(object? obj) => Equals(obj as IMeasurableFormat);
        public override int GetHashCode() => HashCode.Combine(CharWidth, Family);
    }

    private sealed class RenamedBodyFormat : IMeasurableFormat
    {
        public float CharWidth { get; init; } = 10f;
        public string Family { get; init; } = "Mono";

        public uint GetGlyphId(char character) => character;
        public GlyphMetrics GetGlyphMetrics(char character) => new(0f, CharWidth, 0f);
        public FormatExtents GetFontExtents() => new(14f, -4f, 2f);
        public bool Equals(IMeasurableFormat? other) => other is RenamedBodyFormat f && CharWidth.Equals(f.CharWidth) && Family == f.Family;
        public bool Equals(IFormat? other) => Equals(other as IMeasurableFormat);
        public override bool Equals(object? obj) => Equals(obj as IMeasurableFormat);
        public override int GetHashCode() => HashCode.Combine(CharWidth, Family);
    }

    [JsonConverter(typeof(StringPayloadFormatConverter))]
    private sealed class StringPayloadFormat : IMeasurableFormat
    {
        public string Tag { get; }
        public float CharWidth { get; }

        public StringPayloadFormat(string tag, float charWidth)
        {
            Tag = tag;
            CharWidth = charWidth;
        }

        public uint GetGlyphId(char character) => character;
        public GlyphMetrics GetGlyphMetrics(char character) => new(0f, CharWidth, 0f);
        public FormatExtents GetFontExtents() => new(14f, -4f, 2f);
        public bool Equals(IMeasurableFormat? other) => other is StringPayloadFormat f && Tag == f.Tag && CharWidth.Equals(f.CharWidth);
        public bool Equals(IFormat? other) => Equals(other as IMeasurableFormat);
        public override bool Equals(object? obj) => Equals(obj as IMeasurableFormat);
        public override int GetHashCode() => HashCode.Combine(Tag, CharWidth);
    }

    private sealed class StringPayloadFormatConverter : JsonConverter<StringPayloadFormat>
    {
        public override StringPayloadFormat? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            if (reader.TokenType != JsonTokenType.String)
                throw new JsonException("Expected string token.");

            var raw = reader.GetString()!;
            var parts = raw.Split('|');
            return new StringPayloadFormat(parts[0], float.Parse(parts[1], System.Globalization.CultureInfo.InvariantCulture));
        }

        public override void Write(Utf8JsonWriter writer, StringPayloadFormat value, JsonSerializerOptions options)
        {
            writer.WriteStringValue(string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{value.Tag}|{value.CharWidth}"));
        }
    }

    private readonly record struct StructFormat(float CharWidth) : IMeasurableFormat
    {
        public uint GetGlyphId(char character) => character;
        public GlyphMetrics GetGlyphMetrics(char character) => new(0f, CharWidth, 0f);
        public FormatExtents GetFontExtents() => new(14f, -4f, 2f);
        public bool Equals(IMeasurableFormat? other) => other is StructFormat f && CharWidth.Equals(f.CharWidth);
        public bool Equals(IFormat? other) => Equals(other as IMeasurableFormat);
    }

    private sealed class GenericFormat<TWeight> : IMeasurableFormat where TWeight : notnull
    {
        public float CharWidth { get; init; } = 9f;
        public TWeight Weight { get; init; } = default!;

        public uint GetGlyphId(char character) => character;
        public GlyphMetrics GetGlyphMetrics(char character) => new(0f, CharWidth, 0f);
        public FormatExtents GetFontExtents() => new(14f, -4f, 2f);
        public bool Equals(IMeasurableFormat? other) =>
            other is GenericFormat<TWeight> f &&
            CharWidth.Equals(f.CharWidth) &&
            EqualityComparer<TWeight>.Default.Equals(Weight, f.Weight);
        public bool Equals(IFormat? other) => Equals(other as IMeasurableFormat);
        public override bool Equals(object? obj) => Equals(obj as IMeasurableFormat);
        public override int GetHashCode() => HashCode.Combine(CharWidth, Weight);
    }

    private sealed class TestFontFormatJsonConverter : JsonConverter<TestFontFormat>
    {
        public override TestFontFormat Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            using var doc = JsonDocument.ParseValue(ref reader);
            var size = doc.RootElement.GetProperty("FontSize").GetInt32();
            return new TestFontFormat(fontSize: size);
        }

        public override void Write(Utf8JsonWriter writer, TestFontFormat value, JsonSerializerOptions options)
        {
            writer.WriteStartObject();
            writer.WriteNumber("FontSize", value.FontSize);
            writer.WriteEndObject();
        }
    }

    private sealed class NullEmittingFormat : IFormat
    {
        public bool Equals(IFormat? other) => ReferenceEquals(this, other);
    }

    private sealed class NullEmittingConverter : JsonConverter<NullEmittingFormat>
    {
        public override NullEmittingFormat? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) => null;
        public override void Write(Utf8JsonWriter writer, NullEmittingFormat value, JsonSerializerOptions options) => writer.WriteNullValue();
    }

    private sealed class CountingFormat : IFormat
    {
        public int Value { get; init; }
        public bool Equals(IFormat? other) => other is CountingFormat f && Value == f.Value;
        public override bool Equals(object? obj) => Equals(obj as IFormat);
        public override int GetHashCode() => Value;
    }

    private sealed class CountingConverter : JsonConverter<CountingFormat>
    {
        public int ReadCount { get; private set; }

        public override CountingFormat Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            ReadCount++;
            using var doc = JsonDocument.ParseValue(ref reader);
            return new CountingFormat { Value = doc.RootElement.GetProperty("Value").GetInt32() };
        }

        public override void Write(Utf8JsonWriter writer, CountingFormat value, JsonSerializerOptions options)
        {
            writer.WriteStartObject();
            writer.WriteNumber("Value", value.Value);
            writer.WriteEndObject();
        }
    }

    private static List<FormatPiece> CollectPieces(FormatTree tree)
    {
        var pieces = new List<FormatPiece>();
        using var enumerator = tree.GetEnumerator();
        while (enumerator.MoveNext())
            pieces.Add(enumerator.Current);
        return pieces;
    }

    private static void DisposeFontFormats(FormatTree tree)
    {
        using var enumerator = tree.GetEnumerator();
        while (enumerator.MoveNext())
        {
            if (enumerator.Current.Format is IDisposable disposable)
                disposable.Dispose();
        }
    }

    [Fact]
    public void RoundTrip_SingleTypeAcrossAllSerializerOverloads_DeduplicatesStylesAndPreservesSpans()
    {
        var registry = new FormatRegistry()
            .Register<TestMeasurableFormat>("measurable");

        var f1 = new TestMeasurableFormat(charWidth: 10f, ascender: 15f, descender: -5f, lineGap: 3f);
        var f2 = new TestMeasurableFormat(charWidth: 22f, ascender: 18f, descender: -6f, lineGap: 4f);
        var f1Duplicate = new TestMeasurableFormat(charWidth: 10f, ascender: 15f, descender: -5f, lineGap: 3f);

        var tree = FormatTree.Empty
            .Append(new FormatPiece(f1, 2))
            .Append(new FormatPiece(f2, 3))
            .Append(new FormatPiece(f1Duplicate, 4));
        var storage = new FormatStorage(tree);
        var textStorage = new TextStorage("123456789");
        var buffer = new SourceBuffer("123456789", tree);
        var manager = new TextManager("123456789", tree, width: 300f);

        var jsonFromTree = FormatSerializer.SerializeV1(tree, registry);
        var jsonFromStorage = FormatSerializer.SerializeV1(storage, registry);
        var jsonFromBuffer = FormatSerializer.SerializeV1(buffer, registry);
        var jsonFromManager = FormatSerializer.SerializeV1(manager, registry);

        Assert.Equal(jsonFromTree, jsonFromStorage);
        Assert.Equal(jsonFromTree, jsonFromBuffer);
        Assert.Equal(jsonFromTree, jsonFromManager);
        Assert.StartsWith("{\"Version\":1,", jsonFromTree, StringComparison.Ordinal);

        Assert.Equal("123456789", TextSerializer.Serialize(textStorage));
        Assert.Equal("123456789", TextSerializer.Serialize(buffer));
        Assert.Equal("123456789", TextSerializer.Serialize(manager));

        using (var doc = JsonDocument.Parse(jsonFromTree))
        {
            var props = doc.RootElement.EnumerateObject().Select(p => p.Name).ToArray();
            Assert.Equal(new[] { "Version", "Styles", "Spans" }, props);
            var stylesArray = doc.RootElement.GetProperty("Styles");
            var spansArray = doc.RootElement.GetProperty("Spans");
            Assert.Equal(2, stylesArray.GetArrayLength());
            Assert.Equal(3, spansArray.GetArrayLength());
            Assert.Equal(new[] { "Type", "Data" }, stylesArray[0].EnumerateObject().Select(p => p.Name).ToArray());
            Assert.Equal(new[] { "Length", "StyleIndex" }, spansArray[0].EnumerateObject().Select(p => p.Name).ToArray());
        }

        var restoredTree = FormatDeserializer.Deserialize(jsonFromTree, registry);
        var restoredPieces = CollectPieces(restoredTree);
        Assert.Equal(3, restoredPieces.Count);
        Assert.Equal(new FormatPiece(f1, 2), restoredPieces[0]);
        Assert.Equal(new FormatPiece(f2, 3), restoredPieces[1]);
        Assert.Equal(new FormatPiece(f1, 4), restoredPieces[2]);
        Assert.Same(restoredPieces[0].Format, restoredPieces[2].Format);

        var restoredManager = new TextManager(TextSerializer.Serialize(manager), restoredTree, width: 300f);
        Assert.Equal("123456789", TextSerializer.Serialize(restoredManager));
        Assert.Equal(10f, restoredManager.GetCharRect(0).Width);
        Assert.Equal(22f, restoredManager.GetCharRect(2).Width);
        Assert.Equal(10f, restoredManager.GetCharRect(8).Width);
    }

    [Fact]
    public void RoundTrip_EmptyDocument_ProducesCanonicalEmptyEnvelopeAndEmptyManager()
    {
        var registry = new FormatRegistry();
        var manager = new TextManager(width: 200f);

        var json = FormatSerializer.SerializeV1(manager, registry);
        Assert.Equal("{\"Version\":1,\"Styles\":[],\"Spans\":[]}", json);
        Assert.Equal(string.Empty, TextSerializer.Serialize(manager));

        var restoredTree = FormatDeserializer.Deserialize(json, registry);
        Assert.Equal(0, restoredTree.Length);
        Assert.Empty(CollectPieces(restoredTree));

        var restoredManager = new TextManager(string.Empty, restoredTree, width: 200f);
        Assert.Equal(string.Empty, TextSerializer.Serialize(restoredManager));
    }

    [Fact]
    public void RoundTrip_MixedConcreteFormatTypes_PreservesLayoutAndGlyphMeasurement()
    {
        var registry = new FormatRegistry()
            .Register<TestFontFormat>("font")
            .Register<TestMeasurableFormat>("measurable");
        var options = new JsonSerializerOptions
        {
            Converters = { new TestFontFormatJsonConverter() }
        };

        using var fontFormat = new TestFontFormat(fontSize: 20);
        var measurableFormat = new TestMeasurableFormat(charWidth: 12f, ascender: 16f, descender: -4f, lineGap: 2f);
        const string text = "HiWorld!";
        var tree = FormatTree.Empty
            .Append(new FormatPiece(fontFormat, 2))
            .Append(new FormatPiece(measurableFormat, 5))
            .Append(new FormatPiece(fontFormat, 1));

        var manager = new TextManager(text, tree, width: 300f);
        var json = FormatSerializer.SerializeV1(manager, registry, options);
        var serializedText = TextSerializer.Serialize(manager);

        var restoredTree = FormatDeserializer.Deserialize(json, registry, options);
        try
        {
            var pieces = CollectPieces(restoredTree);
            Assert.Equal(3, pieces.Count);
            Assert.IsType<TestFontFormat>(pieces[0].Format);
            Assert.IsType<TestMeasurableFormat>(pieces[1].Format);
            Assert.IsType<TestFontFormat>(pieces[2].Format);
            Assert.Same(pieces[0].Format, pieces[2].Format);
            Assert.Equal(20, ((TestFontFormat)pieces[0].Format).FontSize);
            Assert.Equal(measurableFormat, pieces[1].Format);

            var restoredManager = new TextManager(serializedText, restoredTree, width: 300f);
            Assert.Equal(text, TextSerializer.Serialize(restoredManager));
            Assert.True(restoredManager.Height > 0f);
            Assert.Equal(12f, restoredManager.GetCharRect(2).Width);

            var glyphCount = 0;
            using var glyphs = restoredManager.EnumerateVisualGlyphs(0f, restoredManager.Height);
            while (glyphs.MoveNext())
                glyphCount++;
            Assert.Equal(text.Length, glyphCount);
        }
        finally
        {
            DisposeFontFormats(restoredTree);
        }
    }

    [Fact]
    public void DecoupledTypeIdentity_AcrossIndependentRegistries_SurvivesTypeRename()
    {
        var writerRegistry = new FormatRegistry()
            .Register<LegacyBodyFormat>("body");
        var readerRegistry = new FormatRegistry()
            .Register<RenamedBodyFormat>("body");

        var legacy = new LegacyBodyFormat { CharWidth = 14f, Family = "Sans" };
        var tree = FormatTree.Empty.Append(new FormatPiece(legacy, 5));

        var json = FormatSerializer.SerializeV1(tree, writerRegistry);

        Assert.Throws<JsonException>(() => FormatDeserializer.Deserialize(json, new FormatRegistry()));
        Assert.Throws<InvalidOperationException>(() =>
            FormatSerializer.SerializeV1(FormatTree.Empty.Append(new FormatPiece(new RenamedBodyFormat(), 5)), writerRegistry));

        var restored = FormatDeserializer.Deserialize(json, readerRegistry);
        var piece = Assert.Single(CollectPieces(restored));
        var renamed = Assert.IsType<RenamedBodyFormat>(piece.Format);
        Assert.Equal(14f, renamed.CharWidth);
        Assert.Equal("Sans", renamed.Family);
    }

    [Fact]
    public void RoundTrip_TypeLevelConverterNonObjectPayload_StructFormat_AndClosedGenericFormat()
    {
        var registry = new FormatRegistry()
            .Register<StringPayloadFormat>("tag-format")
            .Register<StructFormat>("struct-format")
            .Register<GenericFormat<int>>("generic-int");

        var strFormat = new StringPayloadFormat("highlight", 11.5f);
        var structFormat = new StructFormat(13f);
        var genericFormat = new GenericFormat<int> { CharWidth = 15f, Weight = 700 };

        var tree = FormatTree.Empty
            .Append(new FormatPiece(strFormat, 2))
            .Append(new FormatPiece(structFormat, 3))
            .Append(new FormatPiece(genericFormat, 4));

        var json = FormatSerializer.SerializeV1(tree, registry);
        using (var doc = JsonDocument.Parse(json))
        {
            var data0 = doc.RootElement.GetProperty("Styles")[0].GetProperty("Data");
            Assert.Equal(JsonValueKind.String, data0.ValueKind);
            Assert.Equal("highlight|11.5", data0.GetString());
        }

        var restored = FormatDeserializer.Deserialize(json, registry);
        var pieces = CollectPieces(restored);
        Assert.Equal(3, pieces.Count);
        Assert.Equal(strFormat, pieces[0].Format);
        Assert.Equal(structFormat, pieces[1].Format);
        Assert.Equal(genericFormat, pieces[2].Format);
    }

    [Fact]
    public void FormatRegistry_FailsLoudlyOnInvalidOrDuplicateRegistrations_AndEnforcesExactRuntimeType()
    {
        var registry = new FormatRegistry();

        Assert.Throws<ArgumentNullException>(() => registry.Register<TestMeasurableFormat>(null!));
        Assert.Throws<ArgumentException>(() => registry.Register<TestMeasurableFormat>(string.Empty));
        Assert.Throws<ArgumentException>(() => registry.Register<TestMeasurableFormat>("   "));
        Assert.Throws<ArgumentException>(() => registry.Register<IFormat>("iface"));
        Assert.Throws<ArgumentException>(() => registry.Register<IMeasurableFormat>("measurable-iface"));
        Assert.Throws<ArgumentException>(() => registry.Register<AbstractFormat>("abstract"));

        registry.Register<BaseFormat>("base");

        // Duplicate typeId must fail and leave existing registration intact without polluting _typeToId.
        Assert.Throws<ArgumentException>(() => registry.Register<TestMeasurableFormat>("base"));
        Assert.False(registry.TryGetId(typeof(TestMeasurableFormat), out _));

        // Duplicate CLR type must fail and leave new typeId unregistered.
        Assert.Throws<ArgumentException>(() => registry.Register<BaseFormat>("base-alias"));
        Assert.False(registry.TryGetType("base-alias", out _));
        Assert.True(registry.TryGetType("base", out var resolved));
        Assert.Equal(typeof(BaseFormat), resolved);

        Assert.Throws<ArgumentNullException>(() => registry.TryGetType(null!, out _));
        Assert.Throws<ArgumentNullException>(() => registry.TryGetId(null!, out _));

        // Exact runtime type match: DerivedFormat is not BaseFormat.
        var derivedTree = FormatTree.Empty.Append(new FormatPiece(new DerivedFormat(), 2));
        Assert.Throws<InvalidOperationException>(() => FormatSerializer.SerializeV1(derivedTree, registry));

        var unregisteredTree = FormatTree.Empty.Append(new FormatPiece(new TestMeasurableFormat(), 2));
        Assert.Throws<InvalidOperationException>(() => FormatSerializer.SerializeV1(unregisteredTree, registry));
    }

    [Fact]
    public void HostileCallerJsonSerializerOptions_LeavesEnvelopeCanonicalWhileApplyingToPayloads()
    {
        var registry = new FormatRegistry()
            .Register<MutableTestFormat>("mutable");

        var style = new MutableTestFormat
        {
            CharWidth = 18f,
            Ascender = 14f,
            Descender = -4f,
            LineGap = 2f,
            Bold = false,
            Variant = 0
        };
        var tree = FormatTree.Empty.Append(new FormatPiece(style, 4));

        var hostileOptions = new JsonSerializerOptions
        {
            IgnoreReadOnlyProperties = true,
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingDefault,
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            PropertyNameCaseInsensitive = true,
            WriteIndented = true
        };

        var json = FormatSerializer.SerializeV1(tree, registry, hostileOptions);
        Assert.Contains('\n', json);

        using (var doc = JsonDocument.Parse(json))
        {
            var root = doc.RootElement;
            Assert.Equal(1, root.GetProperty("Version").GetInt32());

            var styleEntry = root.GetProperty("Styles")[0];
            Assert.Equal("mutable", styleEntry.GetProperty("Type").GetString());
            var data = styleEntry.GetProperty("Data");
            Assert.Equal(18f, data.GetProperty("charWidth").GetSingle());
            Assert.False(data.TryGetProperty("bold", out _));
            Assert.False(data.TryGetProperty("variant", out _));

            var spanEntry = root.GetProperty("Spans")[0];
            Assert.Equal(4, spanEntry.GetProperty("Length").GetInt32());
            Assert.Equal(0, spanEntry.GetProperty("StyleIndex").GetInt32());
        }

        var restored = FormatDeserializer.Deserialize(json, registry, hostileOptions);
        var restoredPiece = Assert.Single(CollectPieces(restored));
        Assert.Equal(style, restoredPiece.Format);
    }

    [Fact]
    public void HostileCallerReferenceHandlerPreserve_DoesNotCorruptEnvelope()
    {
        var registry = new FormatRegistry()
            .Register<MutableTestFormat>("mutable");

        var style = new MutableTestFormat { CharWidth = 16f, Bold = true, Variant = 2 };
        var tree = FormatTree.Empty.Append(new FormatPiece(style, 3));
        var options = new JsonSerializerOptions
        {
            ReferenceHandler = ReferenceHandler.Preserve
        };

        var json = FormatSerializer.SerializeV1(tree, registry, options);
        using (var doc = JsonDocument.Parse(json))
        {
            var root = doc.RootElement;
            Assert.Equal(1, root.GetProperty("Version").GetInt32());
            Assert.False(root.TryGetProperty("$id", out _));
            Assert.True(root.GetProperty("Styles")[0].GetProperty("Data").TryGetProperty("$id", out _));
        }

        var restored = FormatDeserializer.Deserialize(json, registry, options);
        var restoredPiece = Assert.Single(CollectPieces(restored));
        Assert.Equal(style, restoredPiece.Format);
    }

    [Fact]
    public void FailLoudly_NullArguments_AndCorruptedTreeOrNullConverterOutput()
    {
        var registry = new FormatRegistry()
            .Register<NullEmittingFormat>("null-fmt");
        var emptyTree = FormatTree.Empty;

        Assert.Throws<ArgumentNullException>(() => FormatSerializer.SerializeV1((FormatTree)null!, registry));
        Assert.Throws<ArgumentNullException>(() => FormatSerializer.SerializeV1(emptyTree, null!));
        Assert.Throws<ArgumentNullException>(() => FormatSerializer.SerializeV1((FormatStorage)null!, registry));
        Assert.Throws<ArgumentNullException>(() => FormatSerializer.SerializeV1(new FormatStorage(), null!));
        Assert.Throws<ArgumentNullException>(() => FormatSerializer.SerializeV1((SourceBuffer)null!, registry));
        Assert.Throws<ArgumentNullException>(() => FormatSerializer.SerializeV1(new SourceBuffer(), null!));
        Assert.Throws<ArgumentNullException>(() => FormatSerializer.SerializeV1((TextManager)null!, registry));
        Assert.Throws<ArgumentNullException>(() => FormatSerializer.SerializeV1(new TextManager(100f), null!));

        Assert.Throws<ArgumentNullException>(() => FormatDeserializer.Deserialize(null!, registry));
        Assert.Throws<ArgumentNullException>(() => FormatDeserializer.Deserialize("{}", null!));

        Assert.Throws<ArgumentNullException>(() => TextSerializer.Serialize((TextStorage)null!));
        Assert.Throws<ArgumentNullException>(() => TextSerializer.Serialize((SourceBuffer)null!));
        Assert.Throws<ArgumentNullException>(() => TextSerializer.Serialize((TextManager)null!));

        Assert.Throws<ArgumentNullException>(() => new FormatStorage(null!));
        Assert.Throws<ArgumentNullException>(() => new SourceBuffer(null!, emptyTree));
        Assert.Throws<ArgumentNullException>(() => new SourceBuffer(string.Empty, null!));

        var nullFormatTree = new FormatTree(new FormatPiece(null!, 2), null, null);
        Assert.Throws<InvalidOperationException>(() => FormatSerializer.SerializeV1(nullFormatTree, registry));

        var negativeLengthTree = new FormatTree(new FormatPiece(new NullEmittingFormat(), -1), null, null);
        Assert.Throws<InvalidOperationException>(() => FormatSerializer.SerializeV1(negativeLengthTree, registry));

        var nullJsonTree = FormatTree.Empty.Append(new FormatPiece(new NullEmittingFormat(), 2));
        var options = new JsonSerializerOptions { Converters = { new NullEmittingConverter() } };
        Assert.Throws<JsonException>(() => FormatSerializer.SerializeV1(nullJsonTree, registry, options));
    }

    [Theory]
    [InlineData("{")]
    [InlineData("[]")]
    [InlineData("123")]
    [InlineData("null")]
    [InlineData("{}")]
    [InlineData("{\"Version\":\"1\",\"Styles\":[],\"Spans\":[]}")]
    [InlineData("{\"Version\":1.5,\"Styles\":[],\"Spans\":[]}")]
    [InlineData("{\"version\":1,\"Styles\":[],\"Spans\":[]}")]
    [InlineData("{\"Version\":1,\"styles\":[],\"Spans\":[]}")]
    [InlineData("{\"Version\":1,\"Styles\":[],\"spans\":[]}")]
    [InlineData("{\"Version\":1,\"Spans\":[]}")]
    [InlineData("{\"Version\":1,\"Styles\":{}}")]
    [InlineData("{\"Version\":1,\"Styles\":[],\"Spans\":{}}")]
    [InlineData("{\"Version\":1,\"Styles\":[123],\"Spans\":[]}")]
    [InlineData("{\"Version\":1,\"Styles\":[{\"Data\":{}}],\"Spans\":[]}")]
    [InlineData("{\"Version\":1,\"Styles\":[{\"Type\":123,\"Data\":{}}],\"Spans\":[]}")]
    [InlineData("{\"Version\":1,\"Styles\":[{\"Type\":\"\",\"Data\":{}}],\"Spans\":[]}")]
    [InlineData("{\"Version\":1,\"Styles\":[{\"Type\":\"   \",\"Data\":{}}],\"Spans\":[]}")]
    [InlineData("{\"Version\":1,\"Styles\":[{\"Type\":\"unknown\",\"Data\":{}}],\"Spans\":[]}")]
    [InlineData("{\"Version\":1,\"Styles\":[{\"Type\":\"measurable\"}],\"Spans\":[]}")]
    [InlineData("{\"Version\":1,\"Styles\":[{\"Type\":\"measurable\",\"Data\":null}],\"Spans\":[]}")]
    [InlineData("{\"Version\":1,\"Styles\":[{\"Type\":\"measurable\",\"Data\":{}}],\"Spans\":[123]}")]
    [InlineData("{\"Version\":1,\"Styles\":[{\"Type\":\"measurable\",\"Data\":{}}],\"Spans\":[{\"StyleIndex\":0}]}")]
    [InlineData("{\"Version\":1,\"Styles\":[{\"Type\":\"measurable\",\"Data\":{}}],\"Spans\":[{\"Length\":0,\"StyleIndex\":0}]}")]
    [InlineData("{\"Version\":1,\"Styles\":[{\"Type\":\"measurable\",\"Data\":{}}],\"Spans\":[{\"Length\":-3,\"StyleIndex\":0}]}")]
    [InlineData("{\"Version\":1,\"Styles\":[{\"Type\":\"measurable\",\"Data\":{}}],\"Spans\":[{\"Length\":1.5,\"StyleIndex\":0}]}")]
    [InlineData("{\"Version\":1,\"Styles\":[{\"Type\":\"measurable\",\"Data\":{}}],\"Spans\":[{\"Length\":2}]}")]
    [InlineData("{\"Version\":1,\"Styles\":[{\"Type\":\"measurable\",\"Data\":{}}],\"Spans\":[{\"Length\":2,\"StyleIndex\":-1}]}")]
    [InlineData("{\"Version\":1,\"Styles\":[{\"Type\":\"measurable\",\"Data\":{}}],\"Spans\":[{\"Length\":2,\"StyleIndex\":1}]}")]
    [InlineData("{\"Version\":1,\"Styles\":[{\"Type\":\"measurable\",\"Data\":{}}],\"Spans\":[{\"Length\":2147483647,\"StyleIndex\":0},{\"Length\":1,\"StyleIndex\":0}]}")]
    public void FailLoudly_MalformedEnvelope_ThrowsJsonException(string invalidSpec)
    {
        var registry = new FormatRegistry()
            .Register<TestMeasurableFormat>("measurable");

        Assert.ThrowsAny<JsonException>(() => FormatDeserializer.Deserialize(invalidSpec, registry));
    }

    [Theory]
    [InlineData("{\"Version\":0,\"Styles\":[],\"Spans\":[]}")]
    [InlineData("{\"Version\":2,\"Styles\":[],\"Spans\":[]}")]
    [InlineData("{\"Version\":-1,\"Styles\":[],\"Spans\":[]}")]
    public void FailLoudly_UnsupportedVersion_ThrowsNotSupportedException(string spec)
    {
        var registry = new FormatRegistry();
        Assert.Throws<NotSupportedException>(() => FormatDeserializer.Deserialize(spec, registry));
    }

    [Fact]
    public void FailLoudly_ConverterReturningNull_ThrowsJsonException()
    {
        var registry = new FormatRegistry()
            .Register<NullEmittingFormat>("null-fmt");
        var options = new JsonSerializerOptions { Converters = { new NullEmittingConverter() } };
        const string spec = "{\"Version\":1,\"Styles\":[{\"Type\":\"null-fmt\",\"Data\":{}}],\"Spans\":[{\"Length\":1,\"StyleIndex\":0}]}";

        Assert.Throws<JsonException>(() => FormatDeserializer.Deserialize(spec, registry, options));
    }

    [Theory]
    [InlineData("{\"Version\":1,\"Styles\":[{\"Type\":\"counting\",\"Data\":{\"Value\":1}}],\"Spans\":[{\"Length\":2,\"StyleIndex\":1}]}")]
    [InlineData("{\"Version\":1,\"Styles\":[{\"Type\":\"counting\",\"Data\":{\"Value\":1}}],\"Spans\":[{\"Length\":0,\"StyleIndex\":0}]}")]
    [InlineData("{\"Version\":1,\"Styles\":[{\"Type\":\"counting\",\"Data\":{\"Value\":1}},{\"Type\":\"unknown\",\"Data\":{}}],\"Spans\":[{\"Length\":2,\"StyleIndex\":0}]}")]
    public void Deserialize_ValidatesEntireEnvelopeBeforeConstructingStyles(string invalidEnvelope)
    {
        var converter = new CountingConverter();
        var registry = new FormatRegistry()
            .Register<CountingFormat>("counting");
        var options = new JsonSerializerOptions { Converters = { converter } };

        Assert.ThrowsAny<JsonException>(() => FormatDeserializer.Deserialize(invalidEnvelope, registry, options));
        Assert.Equal(0, converter.ReadCount);
    }

    [Fact]
    public void SourceBuffer_MismatchedTextAndFormatLength_ThrowsArgumentException()
    {
        var format = new TestMeasurableFormat();
        var lengthTwoTree = FormatTree.Empty.Append(new FormatPiece(format, 2));

        Assert.Throws<ArgumentException>(() => new SourceBuffer("abc", lengthTwoTree));
        Assert.Throws<ArgumentException>(() => new SourceBuffer("a", lengthTwoTree));
        Assert.Throws<ArgumentException>(() => new SourceBuffer("a", FormatTree.Empty));
        Assert.Throws<ArgumentException>(() => new TextManager("abc", lengthTwoTree, 100f));
    }
}
