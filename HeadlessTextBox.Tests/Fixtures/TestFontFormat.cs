using HarfBuzzSharp;
using HeadlessTextBox.Formatting;

namespace HeadlessTextBox.Tests.Fixtures;

public sealed class TestFontFormat : IFontFormat, IDisposable
{
    private readonly string _fontPath;

    public Face Face { get; }
    public int FontSize { get; }

    public TestFontFormat(string? fontPath = null, int fontSize = 16)
    {
        if (fontSize <= 0)
            throw new ArgumentOutOfRangeException(nameof(fontSize), fontSize, "Font size must be greater than zero.");

        _fontPath = fontPath ?? Path.Combine(AppContext.BaseDirectory, "Assets", "LiberationSans-Regular.ttf");
        if (!File.Exists(_fontPath))
            throw new FileNotFoundException($"Font file not found at '{_fontPath}'.", _fontPath);

        FontSize = fontSize;

        using var blob = Blob.FromFile(_fontPath);
        Face = new Face(blob, 0);
    }

    public bool Equals(IFontFormat? other)
        => other is TestFontFormat f && FontSize == f.FontSize && _fontPath == f._fontPath;

    public bool Equals(IFormat? other) => Equals(other as IFontFormat);

    public override bool Equals(object? obj) => Equals(obj as IFontFormat);

    public override int GetHashCode() => HashCode.Combine(_fontPath, FontSize);

    public void Dispose()
    {
        Face.Dispose();
    }
}
