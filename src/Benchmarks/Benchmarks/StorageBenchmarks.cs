using System.Text;
using AvaloniaEdit.Document;
using BenchmarkDotNet.Attributes;
using HeadlessEdit.Benchmarks.Infrastructure;
using HeadlessEdit.Compositing.Storage;

namespace HeadlessEdit.Benchmarks.Benchmarks;

[MemoryDiagnoser]
// Cap auto-iterations at 25 (still >= DefaultJob's 15-iteration minimum): RandomInsertRemove_200
// appends 2,400 chars/op to TextStorage's append-only add buffer, so 45+ iterations x 16,384 ops
// exceeds Int32.MaxValue total appended characters without compaction.
[MaxIterationCount(25)]
public class StorageBenchmarks
{
    private const string InsertSample = "hello world ";
    private const string FragmentReplaceSample = "<edited>";
    private const int RandomOpCount = 200;
    private const int MiddleTypingCount = 200;
    private const int SliceCopyCount = 500;
    private const int SliceLength = 256;

    [Params(10_000, 100_000, 1_000_000)]
    public int DocumentChars { get; set; }

    private TextStorage _textStorage = null!;
    private TextDocument _avaloniaDocument = null!;
    private StringBuilder _stringBuilder = null!;
    private TextStorage _fragmentedTextStorage = null!;
    private TextDocument _fragmentedAvaloniaDocument = null!;
    private StringBuilder _fragmentedStringBuilder = null!;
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

        BuildFragmentedBuffers(initialText);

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

    private void BuildFragmentedBuffers(string initialText)
    {
        _fragmentedTextStorage = new TextStorage(initialText);
        _fragmentedAvaloniaDocument = new TextDocument(initialText)
        {
            UndoStack = { SizeLimit = 0 }
        };
        _fragmentedStringBuilder = new StringBuilder(initialText);

        // Space edits roughly every 250 chars (clamped for GlobalSetup cost) so 256-char
        // slice reads cross piece boundaries instead of hitting the single-piece fast path.
        var editCount = Math.Clamp(DocumentChars / 250, 500, 4_000);
        var maxOffset = Math.Max(1, DocumentChars - FragmentReplaceSample.Length - 1);
        var editOffsets = CorpusGenerator.GenerateOffsets(editCount, maxOffset, seed: 303);

        for (var i = 0; i < editOffsets.Length; i++)
        {
            var offset = editOffsets[i];
            _fragmentedTextStorage.Remove(offset, FragmentReplaceSample.Length);
            _fragmentedTextStorage.Insert(offset, FragmentReplaceSample);

            _fragmentedAvaloniaDocument.Replace(offset, FragmentReplaceSample.Length, FragmentReplaceSample);

            _fragmentedStringBuilder.Remove(offset, FragmentReplaceSample.Length);
            _fragmentedStringBuilder.Insert(offset, FragmentReplaceSample);
        }

        if (_fragmentedTextStorage.Length != DocumentChars ||
            _fragmentedAvaloniaDocument.TextLength != DocumentChars ||
            _fragmentedStringBuilder.Length != DocumentChars)
        {
            throw new InvalidOperationException("Fragmented storage buffers diverged in length.");
        }

        var verifyLen = Math.Min(SliceLength, DocumentChars);
        var verifyOffset = Math.Max(0, (DocumentChars / 2) - (verifyLen / 2));
        var storageSlice = new char[verifyLen];
        var sbSlice = new char[verifyLen];
        _fragmentedTextStorage.CopyTo(verifyOffset, verifyLen, storageSlice);
        _fragmentedStringBuilder.CopyTo(verifyOffset, sbSlice, 0, verifyLen);
        var avaloniaSlice = _fragmentedAvaloniaDocument.GetText(verifyOffset, verifyLen);

        if (!storageSlice.AsSpan().SequenceEqual(avaloniaSlice.AsSpan()) ||
            !storageSlice.AsSpan().SequenceEqual(sbSlice.AsSpan()))
        {
            throw new InvalidOperationException("Fragmented storage buffers diverged in content.");
        }
    }

    [Benchmark(Baseline = true)]
    public int HeadlessEdit_RandomInsertRemove_200()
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
    public int HeadlessEdit_MiddleTyping_200()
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
    public int HeadlessEdit_SliceCopy_500()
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

    [Benchmark]
    public int HeadlessEdit_FragmentedSliceCopy_500()
    {
        var checksum = 0;
        var span = _readBuffer.AsSpan();
        for (var i = 0; i < _sliceReadOffsets.Length; i++)
        {
            _fragmentedTextStorage.CopyTo(_sliceReadOffsets[i], SliceLength, span);
            checksum += _readBuffer[0] + _readBuffer[SliceLength - 1];
        }

        return checksum;
    }

    [Benchmark]
    public int AvaloniaEdit_FragmentedSliceCopy_500()
    {
        var checksum = 0;
        for (var i = 0; i < _sliceReadOffsets.Length; i++)
        {
            var slice = _fragmentedAvaloniaDocument.GetText(_sliceReadOffsets[i], SliceLength);
            checksum += slice[0] + slice[SliceLength - 1];
        }

        return checksum;
    }

    [Benchmark]
    public int StringBuilder_FragmentedSliceCopy_500()
    {
        var checksum = 0;
        for (var i = 0; i < _sliceReadOffsets.Length; i++)
        {
            _fragmentedStringBuilder.CopyTo(_sliceReadOffsets[i], _readBuffer, 0, SliceLength);
            checksum += _readBuffer[0] + _readBuffer[SliceLength - 1];
        }

        return checksum;
    }
}
