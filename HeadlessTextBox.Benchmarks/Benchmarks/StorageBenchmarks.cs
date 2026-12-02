using System.Text;
using AvaloniaEdit.Document;
using BenchmarkDotNet.Attributes;
using HeadlessTextBox.Benchmarks.Infrastructure;
using HeadlessTextBox.Compositing.Storage;

namespace HeadlessTextBox.Benchmarks.Benchmarks;

[MemoryDiagnoser]
public class StorageBenchmarks
{
    private const string InsertSample = "hello world ";
    private const int RandomOpCount = 200;
    private const int MiddleTypingCount = 200;
    private const int SliceCopyCount = 500;
    private const int SliceLength = 256;

    [Params(10_000, 100_000, 1_000_000)]
    public int DocumentChars { get; set; }

    private TextStorage _textStorage = null!;
    private TextDocument _avaloniaDocument = null!;
    private StringBuilder _stringBuilder = null!;
    private int[] _randomEditOffsets = null!;
    private int[] _sliceReadOffsets = null!;
    private char[] _readBuffer = null!;

    [GlobalSetup]
    public void Setup()
    {
        var initialText = CorpusGenerator.GenerateTextOfLength(DocumentChars);
        _textStorage = new TextStorage(initialText);
        _avaloniaDocument = new TextDocument(initialText)
        {
            UndoStack = { SizeLimit = 0 }
        };
        _stringBuilder = new StringBuilder(initialText);

        _randomEditOffsets = CorpusGenerator.GenerateOffsets(
            RandomOpCount,
            Math.Max(1, DocumentChars - InsertSample.Length - 1),
            seed: 101);
        _sliceReadOffsets = CorpusGenerator.GenerateOffsets(
            SliceCopyCount,
            Math.Max(1, DocumentChars - SliceLength - 1),
            seed: 202);
        _readBuffer = new char[SliceLength];
    }

    [Benchmark(Baseline = true)]
    public int HeadlessTextBox_RandomInsertRemove_200()
    {
        for (var i = 0; i < _randomEditOffsets.Length; i++)
        {
            var offset = _randomEditOffsets[i];
            _textStorage.Insert(offset, InsertSample);
            _textStorage.Remove(offset, InsertSample.Length);
        }

        return _textStorage.Length;
    }

    [Benchmark]
    public int AvaloniaEdit_RandomInsertRemove_200()
    {
        for (var i = 0; i < _randomEditOffsets.Length; i++)
        {
            var offset = _randomEditOffsets[i];
            _avaloniaDocument.Insert(offset, InsertSample);
            _avaloniaDocument.Remove(offset, InsertSample.Length);
        }

        return _avaloniaDocument.TextLength;
    }

    [Benchmark]
    public int StringBuilder_RandomInsertRemove_200()
    {
        for (var i = 0; i < _randomEditOffsets.Length; i++)
        {
            var offset = _randomEditOffsets[i];
            _stringBuilder.Insert(offset, InsertSample);
            _stringBuilder.Remove(offset, InsertSample.Length);
        }

        return _stringBuilder.Length;
    }

    [Benchmark]
    public int HeadlessTextBox_MiddleTyping_200()
    {
        var mid = _textStorage.Length / 2;
        for (var i = 0; i < MiddleTypingCount; i++)
            _textStorage.Insert(mid + i, "a");
        for (var i = 0; i < MiddleTypingCount; i++)
            _textStorage.Remove(mid, 1);

        return _textStorage.Length;
    }

    [Benchmark]
    public int AvaloniaEdit_MiddleTyping_200()
    {
        var mid = _avaloniaDocument.TextLength / 2;
        for (var i = 0; i < MiddleTypingCount; i++)
            _avaloniaDocument.Insert(mid + i, "a");
        for (var i = 0; i < MiddleTypingCount; i++)
            _avaloniaDocument.Remove(mid, 1);

        return _avaloniaDocument.TextLength;
    }

    [Benchmark]
    public int StringBuilder_MiddleTyping_200()
    {
        var mid = _stringBuilder.Length / 2;
        for (var i = 0; i < MiddleTypingCount; i++)
            _stringBuilder.Insert(mid + i, 'a');
        for (var i = 0; i < MiddleTypingCount; i++)
            _stringBuilder.Remove(mid, 1);

        return _stringBuilder.Length;
    }

    [Benchmark]
    public int HeadlessTextBox_SliceCopy_500()
    {
        var checksum = 0;
        var span = _readBuffer.AsSpan();
        for (var i = 0; i < _sliceReadOffsets.Length; i++)
        {
            _textStorage.CopyTo(_sliceReadOffsets[i], SliceLength, span);
            checksum += _readBuffer[0] + _readBuffer[SliceLength - 1];
        }

        return checksum;
    }

    [Benchmark]
    public int AvaloniaEdit_SliceCopy_500()
    {
        var checksum = 0;
        for (var i = 0; i < _sliceReadOffsets.Length; i++)
        {
            var slice = _avaloniaDocument.GetText(_sliceReadOffsets[i], SliceLength);
            checksum += slice[0] + slice[SliceLength - 1];
        }

        return checksum;
    }

    [Benchmark]
    public int StringBuilder_SliceCopy_500()
    {
        var checksum = 0;
        for (var i = 0; i < _sliceReadOffsets.Length; i++)
        {
            _stringBuilder.CopyTo(_sliceReadOffsets[i], _readBuffer, 0, SliceLength);
            checksum += _readBuffer[0] + _readBuffer[SliceLength - 1];
        }

        return checksum;
    }
}
