using HarfBuzzSharp;
using HeadlessTextBox.Formatting;
using HeadlessTextBox.Formatting.Measuring;

namespace HeadlessTextBox.Benchmarks.Infrastructure;

public sealed class BenchmarkFontFormat : IFontFormat, IDisposable
{
    private readonly string _fontPath;

    public Face Face { get; }
    public int FontSize { get; }

    public BenchmarkFontFormat(int fontSize = 16, string? fontPath = null)
    {
        if (fontSize <= 0)
            throw new ArgumentOutOfRangeException(nameof(fontSize), fontSize, "Font size must be greater than zero.");

        _fontPath = fontPath ?? GetDefaultFontPath();
        if (!File.Exists(_fontPath))
            throw new FileNotFoundException($"Font file not found at '{_fontPath}'.", _fontPath);

        FontSize = fontSize;
        using var blob = Blob.FromFile(_fontPath);
        Face = new Face(blob, 0);
    }

    public static string GetDefaultFontPath()
        => Path.Combine(AppContext.BaseDirectory, "Assets", "LiberationSans-Regular.ttf");

    public bool Equals(IFontFormat? other)
        => other is BenchmarkFontFormat f && FontSize == f.FontSize && _fontPath == f._fontPath;

    public bool Equals(IFormat? other) => Equals(other as IFontFormat);

    public override bool Equals(object? obj) => Equals(obj as IFontFormat);

    public override int GetHashCode() => HashCode.Combine(_fontPath, FontSize);

    public void Dispose() => Face.Dispose();
}

public sealed class BenchmarkMeasurableFormat : IMeasurableFormat
{
    public float CharWidth { get; }
    public float Ascender { get; }
    public float Descender { get; }
    public float LineGap { get; }
    public float LeftBearing { get; }

    public BenchmarkMeasurableFormat(
        float charWidth = 8f,
        float ascender = 14f,
        float descender = -4f,
        float lineGap = 2f,
        float leftBearing = 0f)
    {
        CharWidth = charWidth;
        Ascender = ascender;
        Descender = descender;
        LineGap = lineGap;
        LeftBearing = leftBearing;
    }

    public uint GetGlyphId(char character) => character;

    public GlyphMetrics GetGlyphMetrics(char character) => new(LeftBearing, CharWidth - LeftBearing, 0f);

    public FormatExtents GetFontExtents() => new(Ascender, Descender, LineGap);

    public bool Equals(IMeasurableFormat? other)
        => other is BenchmarkMeasurableFormat f
           && CharWidth.Equals(f.CharWidth)
           && Ascender.Equals(f.Ascender)
           && Descender.Equals(f.Descender)
           && LineGap.Equals(f.LineGap)
           && LeftBearing.Equals(f.LeftBearing);

    public bool Equals(IFormat? other) => Equals(other as IMeasurableFormat);

    public override bool Equals(object? obj) => Equals(obj as IMeasurableFormat);

    public override int GetHashCode() => HashCode.Combine(CharWidth, Ascender, Descender, LineGap, LeftBearing);
}
