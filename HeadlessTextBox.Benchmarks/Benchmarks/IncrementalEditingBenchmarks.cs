using System.Text;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;
using AvaloniaEdit.Document;
using BenchmarkDotNet.Attributes;
using HeadlessTextBox.Benchmarks.Infrastructure;
using Icu;
using Topten.RichTextKit;

namespace HeadlessTextBox.Benchmarks.Benchmarks;

[MemoryDiagnoser]
public class IncrementalEditingBenchmarks
{
    private const float BoxWidth = 600f;
    private const float BoxHeight = 400f;
    private const float ResizeWidth = 450f;
    private const int UndoBurstCount = 10;

    [Params(20, 200, 1_000)]
    public int ParagraphCount { get; set; }

    private Locale _locale = null!;
    private BenchmarkFontFormat _font16 = null!;
    private BenchmarkFontFormat _font20 = null!;
    private RichTextKitFontMapper _rtkFontMapper = null!;
    private Style _rtkStyle = null!;
    private Typeface _avaloniaTypeface;

    private TextBox _textBox = null!;
    private TextDocument _avaloniaEditDoc = null!;
    private StringBuilder _mutableText = null!;
    private int _midCaretPos;
    private int _formatSpanLength;

    [GlobalSetup]
    public void Setup()
    {
        IcuBootstrap.EnsureInitialized();
        AvaloniaHeadlessBootstrap.EnsureInitialized();

        _locale = new Locale("en-US");
        _font16 = new BenchmarkFontFormat(16);
        _font20 = new BenchmarkFontFormat(20);
        _rtkFontMapper = new RichTextKitFontMapper();
        _rtkStyle = new Style { FontFamily = "Liberation Sans", FontSize = 16f };
        _avaloniaTypeface = new Typeface(AvaloniaHeadlessBootstrap.BenchmarkFontFamily);

        var initialText = CorpusGenerator.GenerateParagraphs(ParagraphCount, targetCharsPerParagraph: 400);
        var formats = CorpusGenerator.BuildUniformFormatTree(initialText.Length, _font16);

        _textBox = new TextBox(0f, 0f, BoxWidth, BoxHeight, initialText, formats, undoStackSize: 256, _locale);

        _avaloniaEditDoc = new TextDocument(initialText);
        _mutableText = new StringBuilder(initialText);

        var midRaw = initialText.Length / 2;
        var nextNewline = initialText.IndexOf('\n', midRaw);
        _midCaretPos = nextNewline >= 0 && nextNewline + 25 < initialText.Length
            ? nextNewline + 25
            : Math.Max(1, midRaw);
        _formatSpanLength = Math.Min(40, Math.Max(1, initialText.Length - _midCaretPos - 1));

        _textBox.ScrollToCharacter(_midCaretPos);
        _textBox.Scroll(-BoxHeight * 0.5f);
        if (!_textBox.TryGetCharRect(_midCaretPos, out var editLine) ||
            editLine.Y < 0f || editLine.Y + editLine.Height > BoxHeight)
            throw new InvalidOperationException("The benchmark edit position is outside the viewport.");
    }

    [GlobalCleanup]
    public void Cleanup()
    {
        _font16.Dispose();
        _font20.Dispose();
        _rtkFontMapper.Dispose();
    }

    [Benchmark(Baseline = true)]
    public float HeadlessTextBox_IncrementalTypeAndBackspace()
    {
        _textBox.Buffer.UpdateCaret(_midCaretPos, 0, toLeft: false, snapToGrapheme: false);
        _textBox.Buffer.InsertInherit('a', _font16);
        var checksum = HeadlessTextBox_ViewportEnumerateGlyphs();
        _textBox.Buffer.Backspace();
        return checksum + HeadlessTextBox_ViewportEnumerateGlyphs();
    }

    [Benchmark]
    public float RichTextKit_EditAndFullRelayout()
    {
        _mutableText[_midCaretPos] = _mutableText[_midCaretPos] == 'a' ? 'b' : 'a';
        var tb = new TextBlock
        {
            MaxWidth = BoxWidth,
            FontMapper = _rtkFontMapper
        };
        tb.AddText(_mutableText.ToString(), _rtkStyle);
        tb.Layout();
        return tb.MeasuredHeight;
    }

    [Benchmark]
    public double Avalonia_EditAndFullRelayout()
    {
        _mutableText[_midCaretPos] = _mutableText[_midCaretPos] == 'a' ? 'b' : 'a';
        using var layout = new TextLayout(
            _mutableText.ToString(),
            _avaloniaTypeface,
            16.0,
            foreground: null,
            Avalonia.Media.TextAlignment.Left,
            TextWrapping.Wrap,
            maxWidth: BoxWidth);
        return layout.Height;
    }

    [Benchmark]
    public float HeadlessTextBox_SplitAndMergeParagraph()
    {
        _textBox.Buffer.UpdateCaret(_midCaretPos, 0, toLeft: false, snapToGrapheme: false);
        _textBox.Buffer.InsertInherit('\n', _font16);
        var checksum = HeadlessTextBox_ViewportEnumerateGlyphs();
        _textBox.Buffer.Backspace();
        return checksum + HeadlessTextBox_ViewportEnumerateGlyphs();
    }

    [Benchmark]
    public float HeadlessTextBox_ToggleFormat_SingleParagraph()
    {
        _textBox.Buffer.Format(_midCaretPos, _formatSpanLength, _font20);
        var checksum = HeadlessTextBox_ViewportEnumerateGlyphs();
        _textBox.Buffer.Format(_midCaretPos, _formatSpanLength, _font16);
        return checksum + HeadlessTextBox_ViewportEnumerateGlyphs();
    }

    [Benchmark]
    public int HeadlessTextBox_UndoRedo_10Edits()
    {
        UndoRedoBurst();
        return _textBox.Content.Length;
    }

    [Benchmark]
    public float HeadlessTextBox_UndoRedo_10Edits_AndEnumerateViewport()
    {
        UndoRedoBurst();
        return HeadlessTextBox_ViewportEnumerateGlyphs();
    }

    private void UndoRedoBurst()
    {
        _textBox.Buffer.UpdateCaret(_midCaretPos, 0, toLeft: false, snapToGrapheme: false);
        for (var i = 0; i < UndoBurstCount; i++)
            _textBox.Buffer.Paste("a", _font16);
        for (var i = 0; i < UndoBurstCount; i++)
            _textBox.Buffer.Undo();
        for (var i = 0; i < UndoBurstCount; i++)
            _textBox.Buffer.Redo();
        for (var i = 0; i < UndoBurstCount; i++)
            _textBox.Buffer.Undo();
    }

    [Benchmark]
    public int AvaloniaEdit_UndoRedo_10Edits()
    {
        for (var i = 0; i < UndoBurstCount; i++)
            _avaloniaEditDoc.Insert(_midCaretPos + i, "a");
        for (var i = 0; i < UndoBurstCount; i++)
            _avaloniaEditDoc.UndoStack.Undo();
        for (var i = 0; i < UndoBurstCount; i++)
            _avaloniaEditDoc.UndoStack.Redo();
        for (var i = 0; i < UndoBurstCount; i++)
            _avaloniaEditDoc.UndoStack.Undo();
        return _avaloniaEditDoc.TextLength;
    }

    [Benchmark]
    public float HeadlessTextBox_ViewportEnumerateGlyphs()
    {
        var sum = 0f;
        foreach (var glyph in _textBox.EnumerateInScope())
            sum += glyph.X + glyph.Y;
        return sum;
    }

    [Benchmark]
    public float HeadlessTextBox_ResizeWidth_AndEnumerateViewport()
    {
        _textBox.ChangeSize(ResizeWidth, BoxHeight);
        var checksum = HeadlessTextBox_ViewportEnumerateGlyphs();
        _textBox.ChangeSize(BoxWidth, BoxHeight);
        return checksum + HeadlessTextBox_ViewportEnumerateGlyphs();
    }
}
