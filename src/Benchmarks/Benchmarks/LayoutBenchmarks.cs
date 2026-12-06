using System.Numerics;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;
using BenchmarkDotNet.Attributes;
using HeadlessEdit.Benchmarks.Infrastructure;
using HeadlessEdit.Compositing.Contracts;
using HeadlessEdit.Positioning;
using Icu;
using Topten.RichTextKit;

namespace HeadlessEdit.Benchmarks.Benchmarks;

[MemoryDiagnoser]
public class LayoutBenchmarks
{
    private const float LayoutWidth = 600f;
    private const float ViewportHeight = 400f;
    private const int HitTestCount = 100;

    [Params(1_000, 10_000, 50_000)]
    public int DocumentChars { get; set; }

    private Locale _locale = null!;
    private BenchmarkFontFormat _fontFormat = null!;
    private BenchmarkMeasurableFormat _measurableFormat = null!;
    private RichTextKitFontMapper _rtkFontMapper = null!;
    private Style _rtkStyle = null!;
    private Typeface _avaloniaTypeface;

    private string _text = null!;
    private SourceBuffer _fontSourceBuffer = null!;
    private SourceBuffer _measurableSourceBuffer = null!;

    private TextBox _htbBox = null!;
    private TextBlock _rtkTextBlock = null!;
    private TextLayout _avaloniaTextLayout = null!;
    private Vector2[] _hitPoints = null!;

    [GlobalSetup]
    public void Setup()
    {
        IcuBootstrap.EnsureInitialized();
        AvaloniaHeadlessBootstrap.EnsureInitialized();

        _locale = new Locale("en-US");
        _fontFormat = new BenchmarkFontFormat(16);
        _measurableFormat = new BenchmarkMeasurableFormat();
        _rtkFontMapper = new RichTextKitFontMapper();
        _rtkStyle = new Style { FontFamily = "Liberation Sans", FontSize = 16f };
        _avaloniaTypeface = new Typeface(AvaloniaHeadlessBootstrap.BenchmarkFontFamily);

        _text = CorpusGenerator.GenerateTextOfLength(DocumentChars);
        _fontSourceBuffer = new SourceBuffer(
            _text,
            CorpusGenerator.BuildUniformFormatTree(_text.Length, _fontFormat));
        _measurableSourceBuffer = new SourceBuffer(
            _text,
            CorpusGenerator.BuildUniformFormatTree(_text.Length, _measurableFormat));

        _htbBox = new TextBox(
            0f,
            0f,
            LayoutWidth,
            ViewportHeight,
            _text,
            CorpusGenerator.BuildUniformFormatTree(_text.Length, _fontFormat),
            undoStackSize: 16,
            _locale);

        _rtkTextBlock = new TextBlock
        {
            MaxWidth = LayoutWidth,
            FontMapper = _rtkFontMapper
        };
        _rtkTextBlock.AddText(_text, _rtkStyle);
        _rtkTextBlock.Layout();

        _avaloniaTextLayout = new TextLayout(
            _text,
            _avaloniaTypeface,
            16.0,
            foreground: null,
            Avalonia.Media.TextAlignment.Left,
            TextWrapping.Wrap,
            maxWidth: LayoutWidth);

        var (headlessHeight, headlessLines) = MeasureLayout(new Document(LayoutWidth, _fontSourceBuffer, _locale));
        var rtkLines = _rtkTextBlock.LineCount;
        var avaloniaLines = _avaloniaTextLayout.TextLines.Count;

        if (headlessHeight <= 0f || headlessLines <= 0)
            throw new InvalidOperationException("HeadlessEdit produced invalid layout output.");
        if (_rtkTextBlock.MeasuredHeight <= 0f || rtkLines <= 0)
            throw new InvalidOperationException("RichTextKit produced invalid layout output.");
        if (_avaloniaTextLayout.Height <= 0.0 || avaloniaLines <= 0)
            throw new InvalidOperationException("Avalonia TextLayout produced invalid layout output.");

        VerifyLineCountParity(headlessLines, avaloniaLines, rtkLines);
        Console.WriteLine(
            $"[LayoutParity chars={DocumentChars}] " +
            $"HeadlessEdit={headlessLines} lines ({headlessHeight:F1}px), " +
            $"Avalonia={avaloniaLines} lines ({_avaloniaTextLayout.Height:F1}px), " +
            $"RichTextKit={rtkLines} lines ({_rtkTextBlock.MeasuredHeight:F1}px)");

        // Pointer hit-testing targets the visible viewport; clamp Y to ViewportHeight so we
        // measure in-view clicks rather than linear off-screen walks from the viewport anchor.
        var maxHitY = MathF.Min(
            ViewportHeight,
            MathF.Min(
                headlessHeight,
                MathF.Min(_rtkTextBlock.MeasuredHeight, (float)_avaloniaTextLayout.Height)));
        var rng = new Random(777);
        _hitPoints = new Vector2[HitTestCount];
        for (var i = 0; i < HitTestCount; i++)
        {
            var x = (float)(rng.NextDouble() * (LayoutWidth - 20f));
            var y = (float)(rng.NextDouble() * MathF.Max(1f, maxHitY - 1f));
            _hitPoints[i] = new Vector2(x, y);
        }
    }

    [GlobalCleanup]
    public void Cleanup()
    {
        _avaloniaTextLayout.Dispose();
        _fontFormat.Dispose();
        _rtkFontMapper.Dispose();
    }

    [Benchmark(Baseline = true)]
    public float HeadlessEdit_HarfBuzz_ColdLayout()
    {
        var doc = new Document(LayoutWidth, _fontSourceBuffer, _locale);
        return MeasureLayoutHeight(doc);
    }

    [Benchmark]
    public float HeadlessEdit_Measurable_ColdLayout()
    {
        var doc = new Document(LayoutWidth, _measurableSourceBuffer, _locale);
        return MeasureLayoutHeight(doc);
    }

    private static float MeasureLayoutHeight(Document document)
    {
        return MeasureLayout(document).Height;
    }

    private static (float Height, int LineCount) MeasureLayout(Document document)
    {
        // Building the paragraph tree is lazy, so a cold layout must visit every line.
        using var lines = document.EnumerateLines(0, double.MaxValue);
        var bottom = 0f;
        var count = 0;
        while (lines.MoveNext())
        {
            bottom = lines.Current.BottomY;
            count++;
        }

        return (bottom, count);
    }

    private static void VerifyLineCountParity(int headlessLines, int avaloniaLines, int rtkLines)
    {
        var minLines = Math.Min(headlessLines, Math.Min(avaloniaLines, rtkLines));
        var maxLines = Math.Max(headlessLines, Math.Max(avaloniaLines, rtkLines));
        var divergence = (maxLines - minLines) / (double)minLines;

        // Different engines use slightly different word-break/rounding rules, so exact equality
        // isn't expected, but >10% divergence indicates a mismatched font, width, or wrap mode.
        if (divergence > 0.10)
        {
            throw new InvalidOperationException(
                $"Layout line counts diverged by {divergence:P1}: " +
                $"HeadlessEdit={headlessLines}, Avalonia={avaloniaLines}, RichTextKit={rtkLines}.");
        }
    }

    [Benchmark]
    public float RichTextKit_ColdLayout()
    {
        var tb = new TextBlock
        {
            MaxWidth = LayoutWidth,
            FontMapper = _rtkFontMapper
        };
        tb.AddText(_text, _rtkStyle);
        tb.Layout();
        return tb.MeasuredHeight;
    }

    [Benchmark]
    public double Avalonia_ColdLayout()
    {
        using var layout = new TextLayout(
            _text,
            _avaloniaTypeface,
            16.0,
            foreground: null,
            Avalonia.Media.TextAlignment.Left,
            TextWrapping.Wrap,
            maxWidth: LayoutWidth);
        return layout.Height;
    }

    [Benchmark]
    public int HeadlessEdit_HitTest_100()
    {
        var sum = 0;
        for (var i = 0; i < _hitPoints.Length; i++)
            sum += _htbBox.GetIndexAt(_hitPoints[i]);

        return sum;
    }

    [Benchmark]
    public int RichTextKit_HitTest_100()
    {
        var sum = 0;
        for (var i = 0; i < _hitPoints.Length; i++)
            sum += _rtkTextBlock.HitTest(_hitPoints[i].X, _hitPoints[i].Y).ClosestCodePointIndex;

        return sum;
    }

    [Benchmark]
    public int Avalonia_HitTest_100()
    {
        var sum = 0;
        for (var i = 0; i < _hitPoints.Length; i++)
            sum += _avaloniaTextLayout.HitTestPoint(new Point(_hitPoints[i].X, _hitPoints[i].Y)).TextPosition;

        return sum;
    }
}
