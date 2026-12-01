using HarfBuzzSharp;
using HeadlessTextBox.Formatting;

namespace HeadlessTextBox.Positioning.PositionCalculating;

/// <summary>
/// Pairs an <see cref="IFontFormat"/> with its pass-owned working HarfBuzz <see cref="HarfBuzzSharp.Font"/>.
/// </summary>
internal readonly struct FontedFormat
{
    public IFontFormat Source { get; }
    public Font Font { get; }
    public int FontSize => Source.FontSize;

    public FontedFormat(IFontFormat source, Font font)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(font);
        Source = source;
        Font = font;
    }
}
