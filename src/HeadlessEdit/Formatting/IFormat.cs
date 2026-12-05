using HarfBuzzSharp;
using HeadlessEdit.Formatting.Measuring;

namespace HeadlessEdit.Formatting;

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