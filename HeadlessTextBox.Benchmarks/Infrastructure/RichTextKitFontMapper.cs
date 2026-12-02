using SkiaSharp;
using Topten.RichTextKit;

namespace HeadlessTextBox.Benchmarks.Infrastructure;

public sealed class RichTextKitFontMapper : FontMapper, IDisposable
{
    private readonly SKTypeface _typeface;

    public RichTextKitFontMapper(string? fontPath = null)
    {
        var path = fontPath ?? BenchmarkFontFormat.GetDefaultFontPath();
        if (!File.Exists(path))
            throw new FileNotFoundException($"Font file not found at '{path}'.", path);

        _typeface = SKTypeface.FromFile(path)
            ?? throw new InvalidOperationException($"SkiaSharp failed to load typeface from '{path}'.");
    }

    public override SKTypeface TypefaceFromStyle(IStyle style, bool ignoreFontVariants)
        => _typeface;

    public void Dispose() => _typeface.Dispose();
}
