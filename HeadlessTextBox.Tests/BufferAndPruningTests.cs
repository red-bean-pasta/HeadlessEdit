using HeadlessTextBox.Compositing.Contracts;
using HeadlessTextBox.Editing;
using HeadlessTextBox.Formatting;
using HeadlessTextBox.Positioning;
using HeadlessTextBox.Serialization;
using HeadlessTextBox.Storage;
using HeadlessTextBox.Tests.Fixtures;
using Xunit;

namespace HeadlessTextBox.Tests;

[Collection("ICU Collection")]
public class BufferAndPruningTests
{
    [Fact]
    public void AddBuffer_InvalidChunkSize_Throws()
    {
        Assert.Throws<ArgumentOutOfRangeException>("chunkSize", () => new AddBuffer<char>(0));
        Assert.Throws<ArgumentOutOfRangeException>("chunkSize", () => new AddBuffer<char>(-4));
    }

    [Fact]
    public void AddBuffer_AppendLargeSpans_AllocatesSufficientChunkWithoutGhostChunks()
    {
        var buffer = new AddBuffer<char>(4);

        var (emptyStart, emptyLength) = buffer.Append(ReadOnlySpan<char>.Empty);
        Assert.Equal(0, emptyStart);
        Assert.Equal(0, emptyLength);
        Assert.Equal(0, buffer.Length);

        var (s1, l1) = buffer.Append("ABCDEFGH".AsSpan());
        Assert.Equal(0, s1);
        Assert.Equal(8, l1);
        Assert.Equal(8, buffer.Length);
        Assert.Equal("ABCDEFGH", buffer.GetSpan(0, 8).ToString());
        Assert.True(buffer.IsContiguous(0, 8));

        // Partial fill in a new chunk followed by another oversized append across chunk boundaries.
        var (s2, l2) = buffer.Append('I');
        Assert.Equal(8, s2);
        Assert.Equal(1, l2);

        var (s3, l3) = buffer.Append("JKLMNOP".AsSpan());
        Assert.Equal(9, s3);
        Assert.Equal(7, l3);
        Assert.Equal("I", buffer.GetSpan(8, 1).ToString());
        Assert.Equal("JKLMNOP", buffer.GetSpan(9, 7).ToString());
        Assert.False(buffer.IsContiguous(8, 2));
        Assert.True(buffer.IsContiguous(9, 7));
    }

    [Fact]
    public void AddBuffer_PruneAndBoundsValidation_PreserveGlobalOffsetsAndFailLoudly()
    {
        var buffer = new AddBuffer<string>(3);
        buffer.Append(new[] { "a", "b", "c" }.AsSpan()); // chunk 0: [0, 3)
        buffer.Append(new[] { "d", "e" }.AsSpan());      // chunk 1: [3, 5), 1 uninitialized tail slot
        buffer.Append(new[] { "f", "g", "h", "i" }.AsSpan()); // oversized chunk 2: [5, 9)

        Assert.Throws<ArgumentOutOfRangeException>("start", () => buffer.GetMemory(-1, 1));
        Assert.Throws<ArgumentOutOfRangeException>("start", () => buffer.GetMemory(10, 0));
        Assert.Throws<ArgumentOutOfRangeException>("length", () => buffer.GetMemory(0, -1));
        Assert.Throws<ArgumentOutOfRangeException>("length", () => buffer.GetMemory(8, 2));
        Assert.Throws<ArgumentOutOfRangeException>("length", () => buffer.GetMemory(2, 2)); // crosses chunk 0 -> 1
        Assert.Throws<ArgumentOutOfRangeException>("length", () => buffer.GetMemory(3, 3)); // crosses chunk 1 -> 2 (uninitialized tail)

        Assert.Throws<ArgumentOutOfRangeException>("minValidOffset", () => buffer.Prune(-1));
        Assert.Throws<ArgumentOutOfRangeException>("minValidOffset", () => buffer.Prune(10));

        // Prune before end of chunk 0: no chunk dropped.
        buffer.Prune(2);
        Assert.Equal(0, buffer.BaseOffset);
        Assert.Equal("a", buffer.GetSpan(0, 1)[0]);

        // Prune at offset 4 inside chunk 1: drops chunk 0, keeps global offsets [3, 9).
        buffer.Prune(4);
        Assert.Equal(3, buffer.BaseOffset);
        Assert.Equal(9, buffer.Length);
        Assert.Throws<ArgumentOutOfRangeException>("start", () => buffer.GetMemory(2, 1));
        Assert.Throws<ArgumentOutOfRangeException>("start", () => buffer.GetMemory(2, 0));
        Assert.Throws<ArgumentOutOfRangeException>("minValidOffset", () => buffer.Prune(2));
        Assert.Equal("d", buffer.GetSpan(3, 1)[0]);
        Assert.Equal(new[] { "d", "e" }, buffer.GetSpan(3, 2).ToArray());
        Assert.Equal(new[] { "f", "g", "h", "i" }, buffer.GetSpan(5, 4).ToArray());

        // Idempotent at chunk boundary.
        buffer.Prune(4);
        Assert.Equal(3, buffer.BaseOffset);

        // Full prune at Length drops all dead chunks, resets oversized tail chunk, and stays monotonic.
        buffer.Prune(buffer.Length);
        Assert.Equal(9, buffer.BaseOffset);
        Assert.Equal(9, buffer.Length);
        Assert.Empty(buffer.GetSpan(9, 0).ToArray());
        Assert.Throws<ArgumentOutOfRangeException>("start", () => buffer.GetMemory(8, 1));

        var (nextStart, nextLength) = buffer.Append("j");
        Assert.Equal(9, nextStart);
        Assert.Equal(1, nextLength);
        Assert.Equal("j", buffer.GetSpan(9, 1)[0]);
    }

    [Fact]
    public void CeiledStack_AndTextManager_NonPositiveUndoCapacity_Throws()
    {
        Assert.Throws<ArgumentOutOfRangeException>("size", () => new CeiledStack<int>(0));
        Assert.Throws<ArgumentOutOfRangeException>("size", () => new CeiledStack<int>(-1));
        Assert.Throws<ArgumentOutOfRangeException>("size", () => new TextManager(200f, undoStackSize: 0));
        Assert.Throws<ArgumentOutOfRangeException>("size", () => new TextManager(200f, undoStackSize: -3));
    }

    [Fact]
    public void TextManager_PruningAcrossChunkBoundariesAndSmallCapacities_PreservesUndoRedo()
    {
        var f1 = new TestMeasurableFormat(10f);
        var f2 = new TestMeasurableFormat(16f);

        // Capacity == 1 must prune old chunks rather than skipping due to modulo bug.
        // Insert subsequent payloads at index 0 so TextTree does not coalesce across chunks (Item #4 is deferred).
        var capOne = new TextManager(400f, undoStackSize: 1);
        var chunkPayload = new string('a', 70_000);
        capOne.Paste(chunkPayload.AsSpan(), f1);
        capOne.UpdateCaret(0, 0, toLeft: false);
        capOne.Paste("second".AsSpan(), f2);
        capOne.Format(0, 3, f1);

        capOne.Undo(); // undoes Format on "sec"
        Assert.Equal(16f, capOne.GetCharRect(0).Width);
        capOne.Undo(); // stack capacity 1: nothing further to undo
        Assert.Equal("second" + chunkPayload, TextSerializer.Serialize(capOne));

        capOne.Redo();
        Assert.Equal(10f, capOne.GetCharRect(0).Width);

        // Small capacity (3) crossing multiple 65,536-char chunks in TextBuffer.
        var capThree = new TextManager(400f, undoStackSize: 3);
        var bigA = new string('A', 40_000);
        var bigB = new string('B', 40_000);
        var bigC = new string('C', 40_000);
        var tail = "TAIL";

        capThree.Paste(bigA.AsSpan(), f1);
        capThree.UpdateCaret(0, 0, toLeft: false);
        capThree.Paste(bigB.AsSpan(), f2);
        capThree.UpdateCaret(0, 0, toLeft: false);
        capThree.Paste(bigC.AsSpan(), f1);
        capThree.UpdateCaret(0, 0, toLeft: false);
        capThree.Paste(tail.AsSpan(), f2); // triggers prune past first 40k chunk

        Assert.Equal(tail + bigC + bigB + bigA, TextSerializer.Serialize(capThree));

        capThree.Undo();
        Assert.Equal(bigC + bigB + bigA, TextSerializer.Serialize(capThree));
        capThree.Undo();
        Assert.Equal(bigB + bigA, TextSerializer.Serialize(capThree));
        capThree.Undo();
        Assert.Equal(bigA, TextSerializer.Serialize(capThree));
        capThree.Undo(); // already at pruned boundary
        Assert.Equal(bigA, TextSerializer.Serialize(capThree));

        capThree.Redo();
        capThree.Redo();
        capThree.Redo();
        Assert.Equal(tail + bigC + bigB + bigA, TextSerializer.Serialize(capThree));
    }

    [Fact]
    public void RecordManager_PruningPastRefAndFormatChunkBoundaries_PreservesSurvivingUndoRedo()
    {
        var f1 = new TestMeasurableFormat(10f);
        var f2 = new TestMeasurableFormat(14f);
        var storage = new SourceBuffer();
        var document = Document.Build(400f, storage);
        var manager = new RecordManager(3);

        // Exceed 8,192 TextRefBuffer & FormatBuffer entries to force multi-chunk pruning.
        const int totalEdits = 8_250;
        for (var i = 0; i < totalEdits; i++)
        {
            var pos = storage.Length;
            var ch = (char)('a' + (i % 26));
            var fmt = (i % 2 == 0) ? f1 : f2;
            var span = new[] { ch }.AsSpan();
            storage.Insert(pos, span, fmt);
            document = document.Insert(pos, 1, storage);
            manager.Insert(new Caret(pos, 0), span, fmt, forceNewRecord: true);
        }

        Assert.Equal(totalEdits, storage.Length);
        Assert.Equal(totalEdits, document.Length);

        for (var u = 0; u < 3; u++)
        {
            Assert.True(manager.TryUndo(storage, document, out document, out _));
        }

        Assert.Equal(totalEdits - 3, storage.Length);
        Assert.False(manager.TryUndo(storage, document, out _, out _));

        for (var r = 0; r < 3; r++)
        {
            Assert.True(manager.TryRedo(storage, document, out document, out _));
        }

        Assert.Equal(totalEdits, storage.Length);
        Assert.Equal(totalEdits, document.Length);
    }
}
