using HarfBuzzSharp;
using HeadlessTextBox.Formatting.Measuring;

namespace HeadlessTextBox.Formatting;

public interface IFormat : IEquatable<IFormat>
{ }


public interface IMeasurableFormat : IFormat, IEquatable<IMeasurableFormat>
{
    uint GetGlyphId(char character);
    
    GlyphMetrics GetGlyphMetrics(char character);
    
    FormatExtents GetFontExtents();
}


public interface IFontFormat : IFormat, IEquatable<IFontFormat>
{
    Face Face { get; }
    
    int FontSize { get; }
}