using System.Diagnostics;
using HarfBuzzSharp;
using HeadlessTextBox.Formatting;
using HeadlessTextBox.Positioning.PositionCalculating;

namespace HeadlessTextBox.Positioning.LineManaging;

/// <summary>
/// Computes horizontal line placement adjustments such as leading negative left-bearing compensation.
/// </summary>
public static class LinePlacementHelper
{
    /// <summary>
    /// Returns the horizontal start offset needed to keep a leading glyph with a negative left side
    /// bearing inside the line bounds when appending to an empty line.
    /// </summary>
    public static int GetStartOffset(FormatPieceExtent extent, int lineGlyphCount)
    {
        if (lineGlyphCount != 0 || extent.GlyphLength == 0)
            return 0;

        var metadata = extent.Metadata;
        if (metadata.Format is IMeasurableFormat measurableFormat)
            return ToStartOffset(GetMeasurableLeftBearing(measurableFormat, metadata));

        if (metadata.Format is IFontFormat fontFormat)
        {
            using var workingFont = FontFormatHelper.CreateScaledFont(fontFormat, metadata.Scale);
            return ToStartOffset(GetHarfBuzzLeftBearing(workingFont, extent.GlyphInfos[0].Codepoint));
        }

        throw new ArgumentException($"Unknown format type: {metadata.Format.GetType().Name}");
    }

    /// <summary>
    /// Returns the horizontal start offset for an <see cref="IFontFormat"/> extent using a pass-owned
    /// <see cref="FontedFormat"/>. <see cref="FontedFormat.Font"/> must already be scaled to
    /// <see cref="FontFormatHelper.CalculateScaledFontSize"/> for <c>(IFontFormat)extent.Metadata.Format</c>
    /// and <c>extent.Metadata.Scale</c>.
    /// </summary>
    public static int GetStartOffset(FormatPieceExtent extent, int lineGlyphCount, FontedFormat format)
    {
        var metadata = extent.Metadata;
        if (metadata.Format is not IFontFormat fontFormat)
            throw new ArgumentException(
                $"Expected IFontFormat extent, got {metadata.Format.GetType().Name}.",
                nameof(extent));

        if (format.Font is null)
            throw new ArgumentNullException(nameof(format), "FontedFormat.Font must not be null.");

        if (lineGlyphCount != 0 || extent.GlyphLength == 0)
            return 0;

#if DEBUG
        var expectedScale = FontFormatHelper.CalculateScaledFontSize(fontFormat, metadata.Scale);
        format.Font.GetScale(out var scaleX, out var scaleY);
        Debug.Assert(scaleX == expectedScale && scaleY == expectedScale);
#endif

        return ToStartOffset(GetHarfBuzzLeftBearing(format.Font, extent.GlyphInfos[0].Codepoint));
    }

    private static int GetMeasurableLeftBearing(
        IMeasurableFormat measurableFormat,
        FormatPieceExtent.Headings metadata)
    {
        var metrics = measurableFormat.GetGlyphMetrics(metadata.SourceChars[0]);
        return (int)(metrics.LeftBearing * metadata.Scale);
    }

    // Shaping set the font scale, so HarfBuzz extents already use the same units as advances.
    private static int GetHarfBuzzLeftBearing(Font workingFont, uint glyphId)
        => workingFont.TryGetGlyphExtents(glyphId, out var extents) ? extents.XBearing : 0;

    private static int ToStartOffset(int leftBearing)
        => leftBearing < 0 ? checked(-leftBearing) : 0;
}
