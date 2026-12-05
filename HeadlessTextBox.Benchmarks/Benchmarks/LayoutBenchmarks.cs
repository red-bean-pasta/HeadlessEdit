using System.Numerics;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;
using BenchmarkDotNet.Attributes;
using HeadlessTextBox.Benchmarks.Infrastructure;
using HeadlessTextBox.Compositing.Contracts;
using HeadlessTextBox.Positioning;
using Icu;
using Topten.RichTextKit;

namespace HeadlessTextBox.Benchmarks.Benchmarks;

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

        var headlessHeight = MeasureLayoutHeight(new Document(LayoutWidth, _fontSourceBuffer, _locale));
        if (headlessHeight <= 0f)
            throw new InvalidOperationException("HeadlessTextBox produced non-positive layout height.");
        if (_rtkTextBlock.MeasuredHeight <= 0f)
            throw new InvalidOperationException("RichTextKit produced non-positive layout height.");
        if (_avaloniaTextLayout.Height <= 0.0)
            throw new InvalidOperationException("Avalonia TextLayout produced non-positive layout height.");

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
    public float HeadlessTextBox_HarfBuzz_ColdLayout()
    {
        var doc = new Document(LayoutWidth, _fontSourceBuffer, _locale);
        return MeasureLayoutHeight(doc);
    }

    [Benchmark]
    public float HeadlessTextBox_Measurable_ColdLayout()
    {
        var doc = new Document(LayoutWidth, _measurableSourceBuffer, _locale);
        return MeasureLayoutHeight(doc);
    }

    private static float MeasureLayoutHeight(Document document)
    {
        // Building the paragraph tree is lazy, so a cold layout must visit every line.
        using var lines = document.EnumerateLines(0, double.MaxValue);
        var bottom = 0f;
        while (lines.MoveNext())
            bottom = lines.Current.BottomY;
        return bottom;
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
    public int HeadlessTextBox_HitTest_100()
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
