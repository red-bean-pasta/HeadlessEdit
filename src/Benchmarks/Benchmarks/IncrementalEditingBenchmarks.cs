using Avalonia.Media;
using AvaloniaEdit.Document;
using BenchmarkDotNet.Attributes;
using HeadlessEdit.Benchmarks.Infrastructure;
using Icu;

namespace HeadlessEdit.Benchmarks.Benchmarks;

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
    private Typeface _avaloniaTypeface;

    private TextBox _textBox = null!;
    private AvaloniaParagraphCache _avaloniaCache = null!;
    private TextDocument _avaloniaEditDoc = null!;
    private int _midCaretPos;
    private int _midParagraphIndex;
    private int _midParagraphOffset;
    private int _formatSpanLength;

    [GlobalSetup]
    public void Setup()
    {
        IcuBootstrap.EnsureInitialized();
        AvaloniaHeadlessBootstrap.EnsureInitialized();

        _locale = new Locale("en-US");
        _font16 = new BenchmarkFontFormat(16);
        _font20 = new BenchmarkFontFormat(20);
        _avaloniaTypeface = new Typeface(AvaloniaHeadlessBootstrap.BenchmarkFontFamily);

        var initialText = CorpusGenerator.GenerateParagraphs(ParagraphCount, targetCharsPerParagraph: 400);
        var formats = CorpusGenerator.BuildUniformFormatTree(initialText.Length, _font16);

        _textBox = new TextBox(0f, 0f, BoxWidth, BoxHeight, initialText, formats, undoStackSize: 256, _locale);
        _avaloniaCache = new AvaloniaParagraphCache(initialText, _avaloniaTypeface, 16.0, BoxWidth, BoxHeight);
        _avaloniaEditDoc = new TextDocument(initialText);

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

        (_midParagraphIndex, _midParagraphOffset) = _avaloniaCache.LocateCharacter(_midCaretPos);
        _avaloniaCache.CenterViewportOnParagraph(_midParagraphIndex);
        if (_avaloniaCache.EnumerateViewportGlyphs() <= 0f)
            throw new InvalidOperationException("AvaloniaParagraphCache produced no visible viewport glyphs.");
    }

    [GlobalCleanup]
    public void Cleanup()
    {
        _avaloniaCache.Dispose();
        _font16.Dispose();
        _font20.Dispose();
    }

    [Benchmark(Baseline = true)]
    public float HeadlessEdit_IncrementalTypeAndBackspace()
    {
        _textBox.Buffer.UpdateCaret(_midCaretPos, 0, toLeft: false, snapToGrapheme: false);
        _textBox.Buffer.InsertInherit('a', _font16);
        var checksum = HeadlessEdit_ViewportEnumerateGlyphs();
        _textBox.Buffer.Backspace();
        return checksum + HeadlessEdit_ViewportEnumerateGlyphs();
    }

    [Benchmark]
    public float AvaloniaParagraphCache_IncrementalTypeAndBackspace()
    {
        _avaloniaCache.InsertChar(_midParagraphIndex, _midParagraphOffset, 'a');
        var checksum = _avaloniaCache.EnumerateViewportGlyphs();
        _avaloniaCache.RemoveChar(_midParagraphIndex, _midParagraphOffset);
        return checksum + _avaloniaCache.EnumerateViewportGlyphs();
    }

    [Benchmark]
    public float HeadlessEdit_SplitAndMergeParagraph()
    {
        _textBox.Buffer.UpdateCaret(_midCaretPos, 0, toLeft: false, snapToGrapheme: false);
        _textBox.Buffer.InsertInherit('\n', _font16);
        var checksum = HeadlessEdit_ViewportEnumerateGlyphs();
        _textBox.Buffer.Backspace();
        return checksum + HeadlessEdit_ViewportEnumerateGlyphs();
    }

    [Benchmark]
    public float HeadlessEdit_ToggleFormat_SingleParagraph()
    {
        _textBox.Buffer.Format(_midCaretPos, _formatSpanLength, _font20);
        var checksum = HeadlessEdit_ViewportEnumerateGlyphs();
        _textBox.Buffer.Format(_midCaretPos, _formatSpanLength, _font16);
        return checksum + HeadlessEdit_ViewportEnumerateGlyphs();
    }

    [Benchmark]
    public int HeadlessEdit_UndoRedo_10Edits()
    {
        UndoRedoBurst();
        return _textBox.Content.Length;
    }

    [Benchmark]
    public float HeadlessEdit_UndoRedo_10Edits_AndEnumerateViewport()
    {
        UndoRedoBurst();
        return HeadlessEdit_ViewportEnumerateGlyphs();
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
    public float HeadlessEdit_ViewportEnumerateGlyphs()
    {
        var sum = 0f;
        foreach (var glyph in _textBox.EnumerateInScope())
            sum += glyph.X + glyph.Y;
        return sum;
    }

    [Benchmark]
    public float AvaloniaParagraphCache_ViewportEnumerateGlyphs()
    {
        return _avaloniaCache.EnumerateViewportGlyphs();
    }

    [Benchmark]
    public float HeadlessEdit_ResizeWidth_AndEnumerateViewport()
    {
        _textBox.ChangeSize(ResizeWidth, BoxHeight);
        var checksum = HeadlessEdit_ViewportEnumerateGlyphs();
        _textBox.ChangeSize(BoxWidth, BoxHeight);
        return checksum + HeadlessEdit_ViewportEnumerateGlyphs();
    }

    [Benchmark]
    public float AvaloniaParagraphCache_ResizeWidth_AndEnumerateViewport()
    {
        _avaloniaCache.ChangeWidth(ResizeWidth);
        var checksum = _avaloniaCache.EnumerateViewportGlyphs();
        _avaloniaCache.ChangeWidth(BoxWidth);
        return checksum + _avaloniaCache.EnumerateViewportGlyphs();
    }
}
