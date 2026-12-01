using HeadlessTextBox.Formatting;
using HeadlessTextBox.Positioning.PositionCalculating;

namespace HeadlessTextBox.Positioning.LineManaging;

internal static class LinePlacementHelper
{
    public static int GetStartOffset(FormatPieceExtent extent, int lineGlyphCount)
    {
        if (lineGlyphCount != 0 || extent.GlyphLength == 0)
            return 0;

        var leftBearing = GetFirstGlyphLeftBearing(extent);
        return leftBearing < 0 ? checked(-leftBearing) : 0;
    }

    private static int GetFirstGlyphLeftBearing(FormatPieceExtent extent)
    {
        var metadata = extent.Metadata;

        if (metadata.Format is IMeasurableFormat measurableFormat)
        {
            var metrics = measurableFormat.GetGlyphMetrics(metadata.SourceChars[0]);
            return (int)(metrics.LeftBearing * metadata.Scale);
        }

        if (metadata.Format is IFontFormat fontFormat)
        {
            // Shaping set the font scale, so HarfBuzz extents already use the same units as advances.
            var id = extent.GlyphInfos[0].Codepoint;
            return fontFormat.Font.TryGetGlyphExtents(id, out var extents) ? extents.XBearing : 0;
        }

        throw new ArgumentException($"Unknown format type: {metadata.Format.GetType().Name}");
    }
}
