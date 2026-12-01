using System.Diagnostics;
using HarfBuzzSharp;
using HeadlessTextBox.Formatting;
using Buffer = HarfBuzzSharp.Buffer;

namespace HeadlessTextBox.Positioning.PositionCalculating;

internal static class FontFormatHelper
{
    private static readonly ThreadLocal<Buffer> BufferPool = new(
        () => new Buffer(),
        trackAllValues: true
    );

    public static int CalculateScaledFontSize(IFontFormat format, int scale)
    {
        ArgumentNullException.ThrowIfNull(format);
        if (format.FontSize <= 0)
            throw new ArgumentOutOfRangeException(nameof(format), format.FontSize, "Font size must be positive.");
        if (scale <= 0)
            throw new ArgumentOutOfRangeException(nameof(scale), scale, "Scale must be positive.");

        return checked(format.FontSize * scale);
    }

    public static Font CreateScaledFont(IFontFormat format, int scale)
    {
        var scaledSize = CalculateScaledFontSize(format, scale);
        var face = format.Face ?? throw new InvalidOperationException("IFontFormat.Face must not be null.");

        var workingFont = new Font(face);
        workingFont.SetScale(scaledSize, scaledSize);
        return workingFont;
    }

    public static FontExtents CalculateFontExtents(FontedFormat format, int scale)
    {
        ArgumentNullException.ThrowIfNull(format.Font);
        var scaledSize = CalculateScaledFontSize(format.Source, scale);

        format.Font.SetScale(scaledSize, scaledSize);
        return format.Font.GetFontExtentsForDirection(Direction.LeftToRight);
    }

    /// <param name="characters"></param>
    /// <param name="format"></param>
    /// <param name="scale"></param>
    /// <param name="reset">Useful when changing to a completely different language or script</param>
    /// <returns></returns>
    public static FormatPieceExtent Calculate(
        ReadOnlySpan<char> characters,
        FontedFormat format,
        int scale,
        bool reset = false)
    {
        var extents = CalculateFontExtents(format, scale);

        var buffer = BufferPool.Value;
        Debug.Assert(buffer is not null);
        buffer.ClearContents();
        if (reset) buffer.Reset();

        buffer.AddUtf16(characters);
        buffer.GuessSegmentProperties();
        format.Font.Shape(buffer);
        var infos = buffer.GlyphInfos;
        var positions = buffer.GlyphPositions;

        return FormatPieceExtent.Build(extents, infos, positions, format.Source, scale, characters);
    }
}