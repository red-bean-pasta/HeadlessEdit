using HarfBuzzSharp;
using HeadlessTextBox.Formatting;
using HeadlessTextBox.Formatting.Measuring;

namespace HeadlessTextBox.Tests.Fixtures;

public sealed class TestMeasurableFormat : IMeasurableFormat
{
    public float CharWidth { get; }
    public float Ascender { get; }
    public float Descender { get; }
    public float LineGap { get; }
    public float LeftBearing { get; }

    public TestMeasurableFormat(
        float charWidth = 10f,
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
    {
        if (other is not TestMeasurableFormat f)
            return false;

        return CharWidth.Equals(f.CharWidth) &&
               Ascender.Equals(f.Ascender) &&
               Descender.Equals(f.Descender) &&
               LineGap.Equals(f.LineGap) &&
               LeftBearing.Equals(f.LeftBearing);
    }

    public bool Equals(IFormat? other) => Equals(other as IMeasurableFormat);

    public override bool Equals(object? obj) => Equals(obj as IMeasurableFormat);

    public override int GetHashCode() => HashCode.Combine(CharWidth, Ascender, Descender, LineGap, LeftBearing);
}
