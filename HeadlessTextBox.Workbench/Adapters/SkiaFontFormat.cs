using HarfBuzzSharp;
using HeadlessTextBox.Formatting;
using SkiaSharp;

namespace HeadlessTextBox.Workbench.Adapters;

public sealed class SkiaFontFormat : IFontFormat, IDisposable
{
    public Font Font { get; }
    public int FontSize { get; }
    public SKTypeface Typeface { get; }
    public SKFont SkFont { get; }

    public SkiaFontFormat(string fontPath, int fontSize)
    {
        if (string.IsNullOrWhiteSpace(fontPath))
            throw new ArgumentException("Font path must not be null or empty.", nameof(fontPath));

        if (!File.Exists(fontPath))
            throw new FileNotFoundException($"Font file not found at: {fontPath}", fontPath);

        if (fontSize <= 0)
            throw new ArgumentOutOfRangeException(nameof(fontSize), fontSize, "Font size must be greater than zero.");

        FontSize = fontSize;
        Typeface = SKTypeface.FromFile(fontPath)
            ?? throw new InvalidOperationException($"SkiaSharp failed to load typeface from '{fontPath}'.");

        SkFont = new SKFont(Typeface, fontSize);

        using var blob = Blob.FromFile(fontPath);
        using var face = new Face(blob, 0);
        Font = new Font(face);
    }

    public SkiaFontFormat(Stream fontStream, int fontSize)
    {
        if (fontStream is null)
            throw new ArgumentNullException(nameof(fontStream));

        if (fontSize <= 0)
            throw new ArgumentOutOfRangeException(nameof(fontSize), fontSize, "Font size must be greater than zero.");

        FontSize = fontSize;
        var memoryStream = new MemoryStream();
        fontStream.CopyTo(memoryStream);
        memoryStream.Position = 0;
        var bytes = memoryStream.ToArray();

        Typeface = SKTypeface.FromData(SKData.CreateCopy(bytes))
            ?? throw new InvalidOperationException("SkiaSharp failed to load typeface from stream.");

        SkFont = new SKFont(Typeface, fontSize);

        memoryStream.Position = 0;
        using var blob = Blob.FromStream(memoryStream);
        using var face = new Face(blob, 0);
        Font = new Font(face);
    }

    public bool Equals(IFontFormat? other)
    {
        if (other is not SkiaFontFormat skiaFormat)
            return false;

        return FontSize == skiaFormat.FontSize &&
               Typeface.FamilyName == skiaFormat.Typeface.FamilyName;
    }

    public bool Equals(IFormat? other) => Equals(other as IFontFormat);

    public override bool Equals(object? obj) => Equals(obj as IFontFormat);

    public override int GetHashCode() => HashCode.Combine(FontSize, Typeface.FamilyName);

    public void Dispose()
    {
        SkFont.Dispose();
        Typeface.Dispose();
        Font.Dispose();
    }
}
