using System.Diagnostics;
using HarfBuzzSharp;
using HeadlessTextBox.Formatting;

namespace HeadlessTextBox.Positioning.PositionCalculating;

public static class MeasurableFormatHelper
{
    public static FormatPieceExtent Calculate(
        ReadOnlySpan<char> text, 
        IMeasurableFormat format,
        int scale)
    {
        var infos = new GlyphInfo[text.Length];
        var positions = new GlyphPosition[text.Length];

        var cluster = (uint)0;
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            
            var id = format.GetGlyphId(c);
            var info = new GlyphInfo(){ Cluster = cluster, Codepoint = id };

            var position = CalculateGlyphPosition(c, format, scale);
                
            infos[i] = info;
            positions[i] = position;

            cluster++;
        }
        
        var fontExtents = CalculateFontExtents(format, scale);
        
        return FormatPieceExtent.Build(fontExtents, infos, positions, format, scale, text);
    }

    private static GlyphPosition CalculateGlyphPosition(
        char character, 
        IMeasurableFormat format,
        int scale = 1)
    {
        // Upstream paragraph splitting and LinePositionHelper strip '\r'/'\n' before measuring;
        // other control characters (e.g. '\t') are measured directly via IMeasurableFormat for lossless parity with FontFormatHelper.
        Debug.Assert(character is not ('\r' or '\n'));
        var (leftBearing, width, rightBearing) = format.GetGlyphMetrics(character);
        var position = new GlyphPosition()
        {
            XAdvance = (int)((leftBearing + width + rightBearing) * scale),
            YAdvance = 0,
            XOffset = 0,
            YOffset = 0
        };
        return position;
    }

    public static FontExtents CalculateFontExtents(
        IMeasurableFormat format,
        int scale = 1)
    {
        var (ascender, descender, lineGap) = format.GetFontExtents();
        var extent = new FontExtents()
        {
            Ascender = (int)(ascender * scale),
            Descender = (int)(descender * scale),
            LineGap = (int)(lineGap * scale)
        };
        return extent;
    }
}