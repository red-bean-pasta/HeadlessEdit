using System.Diagnostics;
using HarfBuzzSharp;
using HeadlessTextBox.Formatting;
using Buffer = HarfBuzzSharp.Buffer;

namespace HeadlessTextBox.Positioning.PositionCalculating;

/// <summary>
/// Shapes text runs and computes vertical font extents via HarfBuzzSharp.
/// </summary>
public static class FontFormatHelper
{
    private static readonly ThreadLocal<Buffer> BufferPool = new(
        () => new Buffer(),
        trackAllValues: false
    );

    /// <summary>
    /// Computes the integer HarfBuzz font scale (<c>format.FontSize * scale</c>) and validates positive bounds.
    /// </summary>
    public static int CalculateScaledFontSize(IFontFormat format, int scale)
    {
        ArgumentNullException.ThrowIfNull(format);
        if (format.FontSize <= 0)
            throw new ArgumentOutOfRangeException(nameof(format), format.FontSize, "Font size must be positive.");
        if (scale <= 0)
            throw new ArgumentOutOfRangeException(nameof(scale), scale, "Scale must be positive.");

        return checked(format.FontSize * scale);
    }

    /// <summary>
    /// Creates a new working <see cref="Font"/> from <paramref name="format"/>'s <see cref="IFontFormat.Face"/>
    /// scaled to <paramref name="scale"/>. The caller owns and must dispose the returned <see cref="Font"/>.
    /// </summary>
    public static Font CreateScaledFont(IFontFormat format, int scale)
    {
        var scaledSize = CalculateScaledFontSize(format, scale);
        var face = format.Face ?? throw new InvalidOperationException("IFontFormat.Face must not be null.");

        var workingFont = new Font(face);
        workingFont.SetScale(scaledSize, scaledSize);
        return workingFont;
    }

    /// <summary>
    /// Applies the scaled font size for <paramref name="format"/> to <see cref="FontedFormat.Font"/>
    /// via <see cref="Font.SetScale"/> and returns its horizontal-direction <see cref="FontExtents"/>.
    /// </summary>
    public static FontExtents CalculateFontExtents(FontedFormat format, int scale)
    {
        ArgumentNullException.ThrowIfNull(format.Font);
        var scaledSize = CalculateScaledFontSize(format.Source, scale);

        format.Font.SetScale(scaledSize, scaledSize);
        return format.Font.GetFontExtentsForDirection(Direction.LeftToRight);
    }

    /// <summary>
    /// Shapes <paramref name="characters"/> using <paramref name="format"/> scaled by <paramref name="scale"/>.
    /// Calls <see cref="Font.SetScale"/> on <see cref="FontedFormat.Font"/> and uses a thread-local shaping
    /// buffer; the returned <see cref="FormatPieceExtent"/> owns independent managed glyph arrays.
    /// </summary>
    /// <param name="characters">The character slice to shape.</param>
    /// <param name="format">The format and working HarfBuzz font pair.</param>
    /// <param name="scale">Positive fixed-point scale factor.</param>
    /// <param name="reset">Useful when changing to a completely different language or script.</param>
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