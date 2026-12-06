using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using HeadlessEdit.Compositing.Contracts;
using HeadlessEdit.Compositing.Storage;
using HeadlessEdit.Editing;
using HeadlessEdit.Editing.Recording;
using HeadlessEdit.Formatting;
using HeadlessEdit.Positioning;
using HeadlessEdit.Serialization;
using HeadlessEdit.Storage;
using HeadlessEdit.Tests.Fixtures;
using HeadlessEdit.TextStoring;
using HeadlessEdit.Utils;
using Xunit;

namespace HeadlessEdit.Tests;

[Collection("ICU Collection")]
public class BufferAndPruningTests
{
    [Fact]
    public void TextStorage_Compact_HandlesEmptyDeletedAndAlreadyContiguousText()
    {
        var empty = new TextStorage(string.Empty);
        empty.Compact();
        Assert.Equal(0, empty.Length);

        var storage = new TextStorage("original");
        Assert.True(storage.TryGetContiguousSpan(0, storage.Length, out var before));
        storage.Compact();
        Assert.True(storage.TryGetContiguousSpan(0, storage.Length, out var after));
        Assert.True(before == after);

        storage.Insert(0, "added");
        storage.Remove(0, storage.Length);
        storage.Compact();
        Assert.Equal(0, storage.Length);
        Assert.True(storage.TryGetContiguousSpan(0, 0, out var cleared));
        Assert.True(cleared.IsEmpty);

        storage.Insert(0, "fresh");
        Span<char> copied = stackalloc char[5];
        storage.CopyTo(0, copied.Length, copied);
        Assert.Equal("fresh", copied.ToString());
    }

    [Fact]
    public void TextStorage_Compact_ConsolidatesFragmentedChunksAndPreservesOpenEnumeration()
    {
        var storage = new TextStorage("abcdef");
        var first = new string('x', TextAddBuffer.DefaultChunkSize);
        var second = new string('y', 512);
        storage.Insert(2, first);
        storage.Insert(2 + first.Length, second);
        storage.Insert(storage.Length - 1, "tail");
        storage.Remove(1, 2);
        var expected = "a" + first[1..] + second + "cdetailf";
        Assert.Equal(expected, TextSerializer.Serialize(storage));
        Assert.False(storage.TryGetContiguousSpan(0, storage.Length, out _));
        Assert.False(storage.TryGetContiguousSpan(first.Length - 1, 2, out _));

        using var before = storage.SlicedEnumerate(0, storage.Length);
        storage.Compact();
        Assert.True(storage.TryGetContiguousSpan(0, storage.Length, out var compacted));
        Assert.Equal(expected, compacted.ToString());

        var originalPieces = new List<string>();
        while (before.MoveNext())
            originalPieces.Add(before.Current.ToString());
        Assert.Equal(expected, string.Concat(originalPieces));

        storage.Insert(storage.Length - 5, "!");
        storage.Remove(storage.Length - 5, 4);
        Span<char> copied = stackalloc char[5];
        storage.CopyTo(storage.Length - copied.Length, copied.Length, copied);
        Assert.Equal("cde!f", copied.ToString());

        using var after = storage.SlicedEnumerate(storage.Length - 3, 3);
        Assert.True(after.MoveNext());
        Assert.Equal("e", after.Current.ToString());
        Assert.True(after.MoveNext());
        Assert.Equal("!", after.Current.ToString());
        Assert.True(after.MoveNext());
        Assert.Equal("f", after.Current.ToString());
        Assert.False(after.MoveNext());
    }

    [Fact]
    public void TextStorage_Compact_DefersAddChunkAllocationUntilNextInsert()
    {
        var storage = new TextStorage(string.Empty);
        var addedField = typeof(TextStorage).GetField("_added", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var chunksField = typeof(AddBuffer<char>).GetField("Chunks", BindingFlags.Instance | BindingFlags.NonPublic)!;

        List<char[]> GetAddedChunks() => (List<char[]>)chunksField.GetValue(addedField.GetValue(storage))!;

        storage.Compact();
        Assert.Empty(GetAddedChunks());

        storage.Insert(0, "first");
        Assert.Single(GetAddedChunks());

        storage.Compact();
        Assert.Empty(GetAddedChunks());
        Assert.Equal("first", TextSerializer.Serialize(storage));

        storage.Insert(5, " second");
        Assert.Single(GetAddedChunks());
        Assert.Equal("first second", TextSerializer.Serialize(storage));
    }

    [Fact]
    public void SourceBuffer_Compact_PreservesFormatPiecesWithoutRaisingEvents()
    {
        var regular = new TestMeasurableFormat(charWidth: 10f);
        var wide = new TestMeasurableFormat(charWidth: 20f);
        var buffer = new SourceBuffer();
        buffer.Insert(0, "ac", regular);
        buffer.Insert(1, "b", wide);
        var eventCount = 0;
        buffer.TextInserted += (_, _) => eventCount++;
        buffer.TextRemoved += (_, _) => eventCount++;
        buffer.FormatChanged += (_, _) => eventCount++;

        buffer.Compact();

        Assert.Equal(0, eventCount);
        Assert.True(buffer.TryGetContiguousText(0, buffer.Length, out var text));
        Assert.Equal("abc", text.ToString());
        using var formats = buffer.SliceEnumerateFormatPieces(0, buffer.Length);
        foreach (var format in new[] { regular, wide, regular })
        {
            Assert.True(formats.MoveNext());
            Assert.Equal(new FormatPiece(format, 1), formats.Current);
        }
        Assert.False(formats.MoveNext());
    }

    [Fact]
    public void AddBuffer_InvalidChunkSize_Throws()
    {
        Assert.Throws<ArgumentOutOfRangeException>("chunkSize", () => new AddBuffer<char>(0));
        Assert.Throws<ArgumentOutOfRangeException>("chunkSize", () => new AddBuffer<char>(-4));
    }

    [Fact]
    public void AddBuffer_EmptyOperations_KeepChunksUnallocatedUntilFirstAppend()
    {
        var buffer = new OffsetAddBuffer(chunkSize: 4);
        Assert.Equal(0, buffer.ChunkCount);
        Assert.Equal(0, buffer.Length);
        Assert.Equal(0, buffer.BaseOffset);

        Assert.Equal((0, 0), buffer.Append(ReadOnlySpan<char>.Empty));
        buffer.Prune(0);
        Assert.True(buffer.TryGetSpan(0, 0, out var span));
        Assert.True(span.IsEmpty);
        Assert.True(buffer.GetSpan(0, 0).IsEmpty);
        Assert.True(buffer.IsContiguous(0, 0));
        Assert.False(buffer.EnumerateChunks(0, 0).MoveNext());
        Assert.False(buffer.EnumerateChunks(0, 0, reverse: true).MoveNext());
        Assert.Equal(-1, buffer.LocateChunk(0));
        Assert.Throws<ArgumentOutOfRangeException>("length", () => buffer.GetMemory(0, 1));
        Assert.Equal(0, buffer.ChunkCount);

        Assert.Equal((0, 1), buffer.Append('a'));
        Assert.Equal(1, buffer.ChunkCount);
        Assert.Equal("a", buffer.GetSpan(0, 1).ToString());

        buffer.Prune(buffer.Length);
        Assert.Equal(1, buffer.ChunkCount);
        Assert.Equal((1, 0), buffer.Append(ReadOnlySpan<char>.Empty));
        Assert.Equal((1, 2), buffer.Append("bc".AsSpan()));
        Assert.Equal(1, buffer.ChunkCount);
        Assert.Equal("bc", buffer.GetSpan(1, 2).ToString());
    }

    [Fact]
    public void AddBuffer_DefaultChunks_StayBelowLargeObjectHeapThreshold()
    {
        AssertSmallChunk(new TextAddBuffer(), 'a');
        AssertSmallChunk(new TextBuffer(), 'a');
        AssertSmallChunk(new TextRefBuffer(), new TextBufferRef(0, 0, 1));
        AssertSmallChunk(new FormatBuffer(), new FormatBufferPiece(0, 1, new TestMeasurableFormat(10f)));

        static void AssertSmallChunk<T>(AddBuffer<T> buffer, T item)
        {
            buffer.Append(item);
            Assert.True(MemoryMarshal.TryGetArray(buffer.GetMemory(0, 1), out var segment));
            // Count the array header as well as the element storage.
            var chunkBytes = 3 * IntPtr.Size + segment.Array!.Length * Unsafe.SizeOf<T>();
            Assert.InRange(chunkBytes, 1, 84_999);
        }
    }

    [Fact]
    public void AddBuffer_AppendLargeSpans_AllocatesSufficientChunkWithoutGhostChunks()
    {
        var buffer = new OffsetAddBuffer(chunkSize: 4);

        var (s1, l1) = buffer.Append("ABCDEFGH".AsSpan());
        Assert.Equal(0, s1);
        Assert.Equal(8, l1);
        Assert.Equal(8, buffer.Length);
        Assert.Equal(1, buffer.ChunkCount);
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
    public void AddBuffer_PruneOversizedTail_DefersAllocatingItsReplacement()
    {
        var buffer = new OffsetAddBuffer(chunkSize: 4);
        buffer.Append("abcd".AsSpan());
        buffer.Append("efghi".AsSpan());
        var end = buffer.Length;

        buffer.Prune(end);
        Assert.Equal(0, buffer.ChunkCount);
        Assert.Equal(end, buffer.BaseOffset);
        Assert.Equal(end, buffer.Length);
        Assert.Equal((end, 0), buffer.Append(ReadOnlySpan<char>.Empty));
        buffer.Prune(end);
        Assert.Equal(0, buffer.ChunkCount);

        Assert.Equal((end, 1), buffer.Append('j'));
        Assert.Equal(1, buffer.ChunkCount);
        Assert.Equal("j", buffer.GetSpan(end, 1).ToString());
    }

    [Fact]
    public void AddBuffer_AppendOverflow_PreservesBufferState()
    {
        var buffer = new OffsetAddBuffer(chunkSize: 2, baseOffset: int.MaxValue - 2);

        Assert.Equal((int.MaxValue - 2, 1), buffer.Append('A'));
        Assert.Throws<OverflowException>(() => buffer.Append("XY".AsSpan()));
        Assert.Equal(int.MaxValue - 1, buffer.Length);

        Assert.Equal((int.MaxValue - 1, 1), buffer.Append('B'));
        Assert.Throws<OverflowException>(() => buffer.Append('C'));
        Assert.Equal(int.MaxValue, buffer.Length);
        Assert.Equal(int.MaxValue - 2, buffer.BaseOffset);
        Assert.Equal(1, buffer.ChunkCount);
        Assert.Equal((int.MaxValue, 0), buffer.Append(ReadOnlySpan<char>.Empty));
        Assert.Equal("AB", buffer.GetSpan(buffer.BaseOffset, 2).ToString());
    }

    [Fact]
    public void AddBuffer_FindChunk_RejectsOffsetsOutsideLiveRange()
    {
        var buffer = new OffsetAddBuffer(chunkSize: 2, baseOffset: 10);
        Assert.Equal(-1, buffer.LocateChunk(10));

        buffer.Append("ab".AsSpan());
        Assert.Equal(-1, buffer.LocateChunk(9));
        Assert.Equal(0, buffer.LocateChunk(10));
        Assert.Equal(-1, buffer.LocateChunk(12));

        buffer.Append('c');
        Assert.Equal(-1, buffer.LocateChunk(9));
        Assert.Equal(1, buffer.LocateChunk(12));
        Assert.Equal(-1, buffer.LocateChunk(13));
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

        // Full prune at Length drops all chunks when the tail is oversized and preserves the offset.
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
        Assert.Throws<ArgumentOutOfRangeException>("size", () => new TextManager(undoStackSize: 0));
        Assert.Throws<ArgumentOutOfRangeException>("size", () => new TextManager(undoStackSize: -3));
    }

    [Fact]
    public void TextManager_PruningAcrossChunkBoundariesAndSmallCapacities_PreservesUndoRedo()
    {
        var f1 = new TestMeasurableFormat(10f);
        var f2 = new TestMeasurableFormat(16f);

        // Capacity == 1 must prune old chunks rather than skipping due to modulo bug.
        // Insert subsequent payloads at index 0 to test prepending across chunks.
        var capOneBox = new TextBox(0f, 0f, 400f, 400f, undoStackSize: 1);
        var chunkPayload = new string('a', 70_000);
        capOneBox.Buffer.Paste(chunkPayload.AsSpan(), f1);
        capOneBox.Buffer.UpdateCaret(0, 0, toLeft: false);
        capOneBox.Buffer.Paste("second".AsSpan(), f2);
        capOneBox.Buffer.Format(0, 3, f1);

        capOneBox.Buffer.Undo(); // undoes Format on "sec"
        capOneBox.ScrollToCharacter(0);
        Assert.Equal(16f, capOneBox.GetVisibleCharRect(0).Width);
        capOneBox.Buffer.Undo(); // stack capacity 1: nothing further to undo
        Assert.Equal("second" + chunkPayload, TextSerializer.Serialize(capOneBox.Content));

        capOneBox.Buffer.Redo();
        Assert.Equal(10f, capOneBox.GetVisibleCharRect(0).Width);

        // Small capacity (3) crossing multiple oversized TextBuffer chunks.
        var capThreeBuf = new SourceBuffer();
        var capThree = new TextManager(capThreeBuf, undoStackSize: 3);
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

        Assert.Equal(tail + bigC + bigB + bigA, TextSerializer.Serialize(capThreeBuf));

        capThree.Undo();
        Assert.Equal(bigC + bigB + bigA, TextSerializer.Serialize(capThreeBuf));
        capThree.Undo();
        Assert.Equal(bigB + bigA, TextSerializer.Serialize(capThreeBuf));
        capThree.Undo();
        Assert.Equal(bigA, TextSerializer.Serialize(capThreeBuf));
        capThree.Undo(); // already at pruned boundary
        Assert.Equal(bigA, TextSerializer.Serialize(capThreeBuf));

        capThree.Redo();
        capThree.Redo();
        capThree.Redo();
        Assert.Equal(tail + bigC + bigB + bigA, TextSerializer.Serialize(capThreeBuf));
    }

    [Fact]
    public void RecordManager_PruningPastRefAndFormatChunkBoundaries_PreservesSurvivingUndoRedo()
    {
        var f1 = new TestMeasurableFormat(10f);
        var f2 = new TestMeasurableFormat(14f);
        var storage = new SourceBuffer();
        var document = new Document(400f, storage);
        storage.TextInserted += document.Insert;
        storage.TextRemoved += document.Remove;
        storage.FormatChanged += document.UpdateFormat;
        var manager = new RecordManager(3);

        // Append enough TextRefBuffer and FormatBuffer entries to force repeated chunk pruning.
        const int totalEdits = 8_250;
        for (var i = 0; i < totalEdits; i++)
        {
            var pos = storage.Length;
            var ch = (char)('a' + (i % 26));
            var fmt = (i % 2 == 0) ? f1 : f2;
            var span = new[] { ch }.AsSpan();
            storage.Insert(pos, span, fmt);
            manager.Insert(new Caret(pos, 0), new Caret(pos + 1, 0), span, fmt, forceNewRecord: true);
        }

        Assert.Equal(totalEdits, storage.Length);
        Assert.Equal(totalEdits, document.Length);

        for (var u = 0; u < 3; u++)
        {
            Assert.True(manager.TryUndo(storage, out _));
        }

        Assert.Equal(totalEdits - 3, storage.Length);
        Assert.False(manager.TryUndo(storage, out _));

        for (var r = 0; r < 3; r++)
        {
            Assert.True(manager.TryRedo(storage, out _));
        }

        Assert.Equal(totalEdits, storage.Length);
        Assert.Equal(totalEdits, document.Length);
    }

    [Fact]
    public void AddBuffer_ChunkEnumerator_StepsAcrossChunksAndRespectsPruneAndBounds()
    {
        var buffer = new AddBuffer<string>(3);
        buffer.Append(new[] { "a", "b", "c" }.AsSpan());      // chunk 0: [0, 3)
        buffer.Append(new[] { "d", "e" }.AsSpan());           // chunk 1: [3, 5), 1 unused tail slot
        buffer.Append(new[] { "f", "g", "h", "i" }.AsSpan()); // oversized chunk 2: [5, 9)

        // Cross-chunk range [1, 8): spans chunks 0, 1, and 2 in forward and reverse chunk order.
        Assert.Equal(
            new[] { new[] { "b", "c" }, new[] { "d", "e" }, new[] { "f", "g", "h" } },
            CollectChunks(buffer, 1, 7));
        Assert.Equal(
            new[] { new[] { "f", "g", "h" }, new[] { "d", "e" }, new[] { "b", "c" } },
            CollectChunksReverse(buffer, 1, 7));

        // Exact chunk boundaries, single-element, and zero-length slices.
        Assert.Equal(new[] { new[] { "a", "b", "c" } }, CollectChunks(buffer, 0, 3));
        Assert.Equal(new[] { new[] { "d", "e" } }, CollectChunks(buffer, 3, 2));
        Assert.Equal(new[] { new[] { "f", "g", "h", "i" } }, CollectChunks(buffer, 5, 4));
        Assert.Equal(new[] { new[] { "e" } }, CollectChunks(buffer, 4, 1));
        Assert.Equal(new[] { new[] { "e" } }, CollectChunksReverse(buffer, 4, 1));
        Assert.Empty(CollectChunks(buffer, 0, 0));
        Assert.Empty(CollectChunks(buffer, 4, 0));
        Assert.Empty(CollectChunks(buffer, 9, 0));
        Assert.Empty(CollectChunksReverse(buffer, 0, 0));
        Assert.Empty(CollectChunksReverse(buffer, 4, 0));
        Assert.Empty(CollectChunksReverse(buffer, 9, 0));

        // Invalid ranges fail loudly.
        AssertInvalidEnumerateRange(buffer, -1, 1, "start");
        AssertInvalidEnumerateRange(buffer, 10, 0, "start");
        AssertInvalidEnumerateRange(buffer, 3, -1, "length");
        AssertInvalidEnumerateRange(buffer, 6, 4, "length");
        AssertInvalidEnumerateRange(buffer, 3, int.MaxValue, "length");

        // Enumerator.Current throws before MoveNext(), after completion, and on default instances.
        Assert.Throws<InvalidOperationException>(() =>
        {
            var e = buffer.EnumerateChunks(0, 1);
            _ = e.Current;
        });
        Assert.Throws<InvalidOperationException>(() =>
        {
            var e = buffer.EnumerateChunks(0, 1);
            Assert.True(e.MoveNext());
            Assert.False(e.MoveNext());
            _ = e.Current;
        });
        Assert.Throws<InvalidOperationException>(() =>
        {
            AddBuffer<string>.ChunkEnumerator e = default;
            Assert.False(e.MoveNext());
            _ = e.Current;
        });
        Assert.Throws<InvalidOperationException>(() =>
        {
            var e = buffer.EnumerateChunks(0, 1, reverse: true);
            _ = e.Current;
        });
        Assert.Throws<InvalidOperationException>(() =>
        {
            var e = buffer.EnumerateChunks(0, 1, reverse: true);
            Assert.True(e.MoveNext());
            Assert.False(e.MoveNext());
            _ = e.Current;
        });

        // After pruning chunk 0, BaseOffset == 3; pruned ranges fail loudly and remaining chunks step cleanly.
        buffer.Prune(4);
        Assert.Equal(3, buffer.BaseOffset);
        AssertInvalidEnumerateRange(buffer, 2, 1, "start");
        AssertInvalidEnumerateRange(buffer, 2, 0, "start");
        Assert.Equal(new[] { new[] { "e" }, new[] { "f", "g", "h" } }, CollectChunks(buffer, 4, 4));
        Assert.Equal(new[] { new[] { "f", "g", "h" }, new[] { "e" } }, CollectChunksReverse(buffer, 4, 4));

        // Full prune leaves length-0 slice at Length valid and empty.
        buffer.Prune(buffer.Length);
        Assert.Empty(CollectChunks(buffer, buffer.Length, 0));
        Assert.Empty(CollectChunksReverse(buffer, buffer.Length, 0));

        static List<string[]> CollectChunks(AddBuffer<string> buf, int start, int length)
        {
            var result = new List<string[]>();
            foreach (var chunk in buf.EnumerateChunks(start, length))
                result.Add(chunk.ToArray());
            return result;
        }

        static List<string[]> CollectChunksReverse(AddBuffer<string> buf, int start, int length)
        {
            var result = new List<string[]>();
            foreach (var chunk in buf.EnumerateChunks(start, length, reverse: true))
                result.Add(chunk.ToArray());
            return result;
        }

        static void AssertInvalidEnumerateRange(AddBuffer<string> buf, int start, int length, string expectedParam)
        {
            var forwardEx = Assert.Throws<ArgumentOutOfRangeException>(() =>
            {
                _ = buf.EnumerateChunks(start, length);
            });
            Assert.Equal(expectedParam, forwardEx.ParamName);

            var reverseEx = Assert.Throws<ArgumentOutOfRangeException>(() =>
            {
                _ = buf.EnumerateChunks(start, length, reverse: true);
            });
            Assert.Equal(expectedParam, reverseEx.ParamName);
        }
    }

    [Fact]
    public void TextStorage_AndTextManager_CrossChunkCoalescedAddPieces_ReadSliceEditAndUndoRedoCleanly()
    {
        var prefix = "ORIG:";
        var storage = new TextStorage(prefix);

        // TextTree coalesces the inserts into one Add piece even across a full chunk boundary.
        const int boundary = TextAddBuffer.DefaultChunkSize;
        const string exactBoundaryB = "012345";
        const string exactBoundaryC = "6789";
        var exactBoundaryA = new string('x', boundary - exactBoundaryB.Length);
        storage.Insert(storage.Length, exactBoundaryA.AsSpan());
        storage.Insert(storage.Length, exactBoundaryB.AsSpan());
        storage.Insert(storage.Length, exactBoundaryC.AsSpan());

        var expectedSmallBoundary = prefix + exactBoundaryA + exactBoundaryB + exactBoundaryC;
        Assert.Equal(expectedSmallBoundary, TextSerializer.Serialize(storage));

        var smallSpanLengths = new List<int>();
        using (var enumerator = storage.GetEnumerator())
        {
            while (enumerator.MoveNext())
                smallSpanLengths.Add(enumerator.Current.Length);
        }
        Assert.Equal(new[] { prefix.Length, boundary, exactBoundaryC.Length }, smallSpanLengths);

        // Append additional multi-chunk payloads sequentially at the end, mixing Original + multiple Add chunks.
        var bigA = new string('A', 40_000);
        var bigB = new string('B', 40_000);
        var bigC = new string('C', 40_000);
        var tail = "TAIL";
        storage.Insert(storage.Length, bigA.AsSpan());
        storage.Insert(storage.Length, bigB.AsSpan());
        storage.Insert(storage.Length, bigC.AsSpan());
        storage.Insert(storage.Length, tail.AsSpan());

        var expectedFull = expectedSmallBoundary + bigA + bigB + bigC + tail;
        Assert.Equal(expectedFull, TextSerializer.Serialize(storage));

        // SlicedEnumerate and CopyTo across Original -> chunk 0 -> chunk 1 -> chunk 2 boundaries.
        var sliceStart = 2;
        var sliceLength = expectedFull.Length - sliceStart - 2;
        var slicedChunks = new List<string>();
        using (var sliced = storage.SlicedEnumerate(sliceStart, sliceLength))
        {
            while (sliced.MoveNext())
                slicedChunks.Add(sliced.Current.ToString());
        }
        Assert.True(slicedChunks.Count >= 3);
        Assert.Equal(expectedFull.Substring(sliceStart, sliceLength), string.Concat(slicedChunks));

        var copied = new char[sliceLength];
        storage.CopyTo(sliceStart, sliceLength, copied);
        Assert.Equal(expectedFull.Substring(sliceStart, sliceLength), new string(copied));

        // TextStorage argument guards & TextPieceEnumerator.Current contracts.
        Assert.Throws<ArgumentOutOfRangeException>("position", () => storage.Insert(-1, "z".AsSpan()));
        Assert.Throws<ArgumentOutOfRangeException>("position", () => storage.Insert(storage.Length + 1, "z".AsSpan()));
        storage.Insert(0, ReadOnlySpan<char>.Empty);
        Assert.Equal(expectedFull.Length, storage.Length);
        Assert.Throws<ArgumentOutOfRangeException>("length", () => storage.CopyTo(1, int.MaxValue, new char[4]));

        Assert.Throws<InvalidOperationException>(() =>
        {
            using var e = storage.SlicedEnumerate(0, 2);
            _ = e.Current;
        });
        Assert.Throws<InvalidOperationException>(() =>
        {
            using var e = storage.SlicedEnumerate(0, 2);
            Assert.True(e.MoveNext());
            Assert.False(e.MoveNext());
            _ = e.Current;
        });
        Assert.Throws<InvalidOperationException>(() =>
        {
            TextStorage.TextPieceEnumerator e = default;
            Assert.False(e.MoveNext());
            _ = e.Current;
        });

        // SourceBuffer.SlicedEnumerate across coalesced multi-chunk Add pieces.
        var f1 = new TestMeasurableFormat(10f);
        var f2 = new TestMeasurableFormat(16f);
        var sourceBuffer = new SourceBuffer("01", new FormatTree(new FormatPiece(f1, 2)));
        sourceBuffer.Insert(sourceBuffer.Length, new string('M', boundary - 6).AsSpan(), f1);
        sourceBuffer.Insert(sourceBuffer.Length, "abcdef".AsSpan(), f2);
        sourceBuffer.Insert(sourceBuffer.Length, "ghij".AsSpan(), f2);

        var sbTail = new List<(char Char, IFormat Format)>();
        using (var sbEnum = sourceBuffer.SlicedEnumerate(boundary - 6, 12))
        {
            while (sbEnum.MoveNext())
                sbTail.Add((sbEnum.Current.Char, sbEnum.Current.Format));
        }
        Assert.Equal(
            new (char, IFormat)[]
            {
                ('M', f1), ('M', f1),
                ('a', f2), ('b', f2), ('c', f2), ('d', f2), ('e', f2), ('f', f2),
                ('g', f2), ('h', f2), ('i', f2), ('j', f2)
            },
            sbTail);

        // TextManager sequential Paste (no UpdateCaret(0, 0) workaround) with undoStackSize 1 and 3.
        var capOneBox = new TextBox(0f, 0f, 400f, 400f, undoStackSize: 1);
        var capOnePrefix = new string('a', boundary - exactBoundaryB.Length);
        capOneBox.Buffer.Paste(capOnePrefix.AsSpan(), f1);
        capOneBox.Buffer.Paste(exactBoundaryB.AsSpan(), f2);
        capOneBox.Buffer.Paste(exactBoundaryC.AsSpan(), f2);
        capOneBox.Buffer.Format(boundary - 4, 6, f1);

        capOneBox.ScrollToCharacter(boundary);
        Assert.Equal(10f, capOneBox.GetVisibleCharRect(boundary).Width);
        capOneBox.Buffer.Undo(); // undoes Format across chunk boundary
        capOneBox.ScrollToCharacter(boundary);
        Assert.Equal(16f, capOneBox.GetVisibleCharRect(boundary).Width);
        capOneBox.Buffer.Undo(); // stack capacity 1: nothing further to undo
        Assert.Equal(capOnePrefix + exactBoundaryB + exactBoundaryC, TextSerializer.Serialize(capOneBox.Content));
        capOneBox.Buffer.Redo();
        capOneBox.ScrollToCharacter(boundary);
        Assert.Equal(10f, capOneBox.GetVisibleCharRect(boundary).Width);

        var capThreeBuf = new SourceBuffer();
        var capThree = new TextManager(capThreeBuf, undoStackSize: 3);
        capThree.Paste(bigA.AsSpan(), f1);
        capThree.Paste(bigB.AsSpan(), f2);
        capThree.Paste(bigC.AsSpan(), f1);
        capThree.Paste(tail.AsSpan(), f2);

        Assert.Equal(bigA + bigB + bigC + tail, TextSerializer.Serialize(capThreeBuf));
        capThree.Undo();
        Assert.Equal(bigA + bigB + bigC, TextSerializer.Serialize(capThreeBuf));
        capThree.Undo();
        Assert.Equal(bigA + bigB, TextSerializer.Serialize(capThreeBuf));
        capThree.Undo();
        Assert.Equal(bigA, TextSerializer.Serialize(capThreeBuf));
        capThree.Undo(); // pruned past capacity 3
        Assert.Equal(bigA, TextSerializer.Serialize(capThreeBuf));

        capThree.Redo();
        capThree.Redo();
        capThree.Redo();
        Assert.Equal(bigA + bigB + bigC + tail, TextSerializer.Serialize(capThreeBuf));
    }

    [Fact]
    public void RecordManager_MultiChunkTextUnitAndFormatUnit_UndoRedoAndCalculateLengthSucceed()
    {
        var f1 = new TestMeasurableFormat(10f);
        var f2 = new TestMeasurableFormat(14f);
        var f3 = new TestMeasurableFormat(18f);

        // 1. Cross-chunk TextUnit in TextRefBuffer (8,191 -> 8,192) via merged Backspace + Undo/Redo.
        var storage = new SourceBuffer();
        var manager = new RecordManager(capacity: 8);
        const int preBoundaryCount = 8_191;
        for (var i = 0; i < preBoundaryCount; i++)
        {
            var ch = (char)('a' + (i % 26));
            var span = new[] { ch }.AsSpan();
            storage.Insert(i, span, f1);
            manager.Insert(new Caret(i, 0), new Caret(i + 1, 0), span, f1, forceNewRecord: true);
        }

        var expectedBeforeBackspace = TextSerializer.Serialize(storage);
        var document = new Document(400f, storage);

        for (var b = 0; b < 3; b++)
        {
            var pos = storage.Length - 1;
            var removedChar = expectedBeforeBackspace[pos];
            var removedSpan = new[] { removedChar }.AsSpan();
            manager.Backspace(
                new Caret(pos + 1, 0),
                new Caret(pos, 0),
                removedSpan,
                new FormatPiece[] { new(f1, 1) },
                forceNewRecord: b == 0);
            storage.Remove(pos, 1);
            document.Remove(pos, 1);
        }

        var expectedAfterBackspace = expectedBeforeBackspace[..^3];
        Assert.Equal(expectedAfterBackspace, TextSerializer.Serialize(storage));

        Assert.True(manager.TryUndo(storage, out var undoCaret));
        Assert.Equal(new TextChange(null, new Slice(preBoundaryCount - 3, 3), null,
            new Caret(preBoundaryCount - 3, 0), new Caret(preBoundaryCount, 0)), undoCaret);
        Assert.Equal(expectedBeforeBackspace, TextSerializer.Serialize(storage));

        Assert.True(manager.TryRedo(storage, out var redoCaret));
        Assert.Equal(new TextChange(new Slice(preBoundaryCount - 3, 3), null, null,
            new Caret(preBoundaryCount, 0), new Caret(preBoundaryCount - 3, 0)), redoCaret);
        Assert.Equal(expectedAfterBackspace, TextSerializer.Serialize(storage));

        // 2. Cross-chunk FormatUnit in FormatBuffer (8,191 -> 8,192) on both RemovedFormat and AppliedFormat.
        var fmtStorage = new SourceBuffer(
            "ABCDEFGH",
            FormatTree.Empty
                .Append(new FormatPiece(f1, 2))
                .Append(new FormatPiece(f2, 2))
                .Append(new FormatPiece(f1, 2))
                .Append(new FormatPiece(f2, 2)));
        var fmtManager = new RecordManager(capacity: 8);
        var singleF1 = new FormatPiece[] { new(f1, 2) };
        for (var i = 0; i < 4_095; i++)
            fmtManager.ChangeFormat(null, null, 0, 2, singleF1, f2); // 4,095 * 2 = 8,190 FormatBuffer entries

        // Push one more entry to land FormatBuffer.Length at 8,191.
        fmtStorage.Insert(8, "!".AsSpan(), f1);
        fmtManager.Insert(new Caret(8, 0), new Caret(9, 0), "!".AsSpan(), f1, forceNewRecord: true);

        var overridden = new FormatPiece[]
        {
            new(f1, 2),
            new(f2, 2),
            new(f1, 2),
            new(f2, 2)
        };
        fmtManager.ChangeFormat(new Caret(0, 8), new Caret(0, 8), 0, 8, overridden, f3);
        fmtStorage.ChangeFormat(0, 8, f3);

        Assert.True(fmtManager.TryUndo(fmtStorage, out var fmtUndoCaret));
        Assert.Equal(new Caret(0, 8), fmtUndoCaret.CaretAfter);
        Assert.Equal(
            new IFormat[] { f1, f1, f2, f2, f1, f1, f2, f2, f1 },
            CollectFormats(fmtStorage));

        Assert.True(fmtManager.TryRedo(fmtStorage, out var fmtRedoCaret));
        Assert.Equal(new Caret(0, 8), fmtRedoCaret.CaretAfter);
        Assert.Equal(
            new IFormat[] { f3, f3, f3, f3, f3, f3, f3, f3, f1 },
            CollectFormats(fmtStorage));

        // Multi-piece AppliedFormat crossing 8,191 -> 8,192 inside an Insert record.
        var multiFmtSeed = new SourceBuffer("Z", new FormatTree(new FormatPiece(f1, 1)));
        var multiFmtManager = new RecordManager(capacity: 8);
        for (var i = 0; i < 4_095; i++)
            multiFmtManager.ChangeFormat(null, null, 0, 1, new FormatPiece[] { new(f1, 1) }, f2); // 8,190 entries
        multiFmtSeed.Insert(1, "!".AsSpan(), f1);
        multiFmtManager.Insert(new Caret(1, 0), new Caret(2, 0), "!".AsSpan(), f1, forceNewRecord: true); // 8,191 entries

        var appliedPieces = new FormatPiece[]
        {
            new(f1, 2),
            new(f2, 2),
            new(f3, 2),
            new(f1, 2)
        };
        multiFmtSeed.Insert(2, "12345678".AsSpan(), appliedPieces.AsSpan());
        multiFmtManager.Insert(new Caret(2, 0), new Caret(10, 0), "12345678".AsSpan(), appliedPieces.AsSpan(), forceNewRecord: true);

        Assert.True(multiFmtManager.TryUndo(multiFmtSeed, out _));
        Assert.Equal("Z!", TextSerializer.Serialize(multiFmtSeed));
        Assert.True(multiFmtManager.TryRedo(multiFmtSeed, out var multiRedoCaret));
        Assert.Equal(new Caret(10, 0), multiRedoCaret.CaretAfter);
        Assert.Equal("Z!12345678", TextSerializer.Serialize(multiFmtSeed));
        Assert.Equal(
            new IFormat[] { f1, f1, f1, f1, f2, f2, f3, f3, f1, f1 },
            CollectFormats(multiFmtSeed));

        // 3. A merged insert spans oversized TextBuffer chunks and crosses a TextRefBuffer boundary.
        var mergedStorage = new SourceBuffer();
        var mergedManager = new RecordManager(capacity: 8);
        for (var i = 0; i < 8_191; i++)
        {
            var span = "x".AsSpan();
            mergedStorage.Insert(i, span, f1);
            mergedManager.Insert(new Caret(i, 0), new Caret(i + 1, 0), span, f1, forceNewRecord: true);
        }

        var beforeHuge = TextSerializer.Serialize(mergedStorage);
        var chunkA = new string('X', 40_000);
        var chunkB = new string('Y', 40_000);

        mergedManager.Insert(new Caret(8_191, 0), new Caret(8_191 + 40_000, 0), chunkA.AsSpan(), f1, forceNewRecord: true);
        mergedStorage.Insert(8_191, chunkA.AsSpan(), f1);

        mergedManager.Insert(new Caret(8_191 + 40_000, 0), new Caret(8_191 + 80_000, 0), chunkB.AsSpan(), f2, forceNewRecord: false);
        mergedStorage.Insert(8_191 + 40_000, chunkB.AsSpan(), f2);

        Assert.Equal(beforeHuge + chunkA + chunkB, TextSerializer.Serialize(mergedStorage));

        Assert.True(mergedManager.TryUndo(mergedStorage, out var mergedUndoCaret));
        Assert.Equal(new Caret(8_191, 0), mergedUndoCaret.CaretAfter);
        Assert.Equal(beforeHuge, TextSerializer.Serialize(mergedStorage));

        Assert.True(mergedManager.TryRedo(mergedStorage, out var mergedRedoCaret));
        Assert.Equal(new Caret(8_191 + 80_000, 0), mergedRedoCaret.CaretAfter);
        Assert.Equal(beforeHuge + chunkA + chunkB, TextSerializer.Serialize(mergedStorage));
        Assert.Same(f1, CollectFormats(mergedStorage, 8_191, 1)[0]);
        Assert.Same(f2, CollectFormats(mergedStorage, 8_191 + 40_000, 1)[0]);

        static List<IFormat> CollectFormats(SourceBuffer buffer, int start = 0, int length = -1)
        {
            var formats = new List<IFormat>();
            var sliceLen = length < 0 ? buffer.Length - start : length;
            using var enumerator = buffer.SlicedEnumerate(start, sliceLen);
            while (enumerator.MoveNext())
                formats.Add(enumerator.Current.Format);
            return formats;
        }
    }

    [Fact]
    public void TextUnitLength_LargeConsecutiveInsertDeleteAndBackspace_UndoRedoRestoresExactState()
    {
        var f1 = new TestMeasurableFormat(10f);
        var f2 = new TestMeasurableFormat(15f);

        // 1. Consecutive coalesced inserts + 2,000 non-coalesced backspaces via TextBox/TextManager.
        var box = new TextBox(0f, 0f, 400f, 400f);
        const int totalCount = 2_000;
        var expectedChars = new char[totalCount];
        for (var i = 0; i < totalCount; i++)
        {
            var ch = (char)('a' + (i % 26));
            expectedChars[i] = ch;
            box.Buffer.Insert(new[] { ch }.AsSpan(), i % 2 == 0 ? f1 : f2);
        }

        var fullText = new string(expectedChars);
        Assert.Equal(fullText, TextSerializer.Serialize(box.Content));

        // 2,000 consecutive single-char backspaces create 2,000 separate TextBufferRefs in one TextUnit.
        for (var i = 0; i < totalCount; i++)
            box.Buffer.Backspace();

        Assert.Equal(string.Empty, TextSerializer.Serialize(box.Content));
        Assert.Equal(0f, box.GetVisibleCharRect(0).X);

        box.Buffer.Undo();
        Assert.Equal(fullText, TextSerializer.Serialize(box.Content));
        box.ScrollToCharacter(0);
        Assert.Equal(10f, box.GetVisibleCharRect(0).Width);
        Assert.Equal(15f, box.GetVisibleCharRect(1).Width);

        box.Buffer.Redo();
        Assert.Equal(string.Empty, TextSerializer.Serialize(box.Content));

        box.Buffer.Undo();
        Assert.Equal(fullText, TextSerializer.Serialize(box.Content));

        // 2. Consecutive deletes from middle.
        box.Buffer.UpdateCaret(500, 0, toLeft: false);
        const int deleteCount = 1_200;
        for (var i = 0; i < deleteCount; i++)
            box.Buffer.Delete();

        var afterDelete = fullText.Remove(500, deleteCount);
        Assert.Equal(afterDelete, TextSerializer.Serialize(box.Content));

        box.Buffer.Undo();
        Assert.Equal(fullText, TextSerializer.Serialize(box.Content));

        box.Buffer.Redo();
        Assert.Equal(afterDelete, TextSerializer.Serialize(box.Content));

        // 3. RecordManager cross-chunk Delete + merged ExtendUnit path.
        var rmStorage = new SourceBuffer();
        var recordManager = new RecordManager(capacity: 8);
        for (var i = 0; i < 8_191; i++)
        {
            var span = "a".AsSpan();
            rmStorage.Insert(i, span, f1);
            recordManager.Insert(new Caret(i, 0), new Caret(i + 1, 0), span, f1, forceNewRecord: true);
        }

        var beforeDelete = TextSerializer.Serialize(rmStorage);
        for (var d = 0; d < 4; d++)
        {
            var removed = beforeDelete.Substring(d, 1).AsSpan();
            recordManager.Delete(
                new Caret(0, 0),
                new Caret(0, 0),
                removed,
                new FormatPiece[] { new(f1, 1) },
                forceNewRecord: d == 0);
            rmStorage.Remove(0, 1);
        }

        Assert.Equal(beforeDelete[4..], TextSerializer.Serialize(rmStorage));
        Assert.True(recordManager.TryUndo(rmStorage, out var rmUndoCaret));
        Assert.Equal(new Caret(0, 0), rmUndoCaret.CaretAfter);
        Assert.Equal(beforeDelete, TextSerializer.Serialize(rmStorage));
        Assert.True(recordManager.TryRedo(rmStorage, out var rmRedoCaret));
        Assert.Equal(new Caret(0, 0), rmRedoCaret.CaretAfter);
        Assert.Equal(beforeDelete[4..], TextSerializer.Serialize(rmStorage));
    }

    [Fact]
    public void AddBuffer_IsContiguous_SingleLookupAndPostPruneBoundaries()
    {
        var buffer = new AddBuffer<char>(4);
        Assert.True(buffer.IsContiguous(0, 0));

        buffer.Append("ABCD".AsSpan()); // chunk 0: [0, 4)
        buffer.Append("EFGH".AsSpan()); // chunk 1: [4, 8)
        buffer.Append("IJ".AsSpan());   // chunk 2: [8, 10)

        Assert.True(buffer.IsContiguous(0, 0));
        Assert.True(buffer.IsContiguous(4, 0));
        Assert.True(buffer.IsContiguous(10, 0));
        Assert.True(buffer.IsContiguous(3, 1));
        Assert.True(buffer.IsContiguous(0, 4));
        Assert.True(buffer.IsContiguous(4, 4));
        Assert.True(buffer.IsContiguous(8, 2));
        Assert.False(buffer.IsContiguous(3, 2));
        Assert.False(buffer.IsContiguous(7, 2));
        Assert.False(buffer.IsContiguous(0, 10));

        buffer.Prune(4);
        Assert.Equal(4, buffer.BaseOffset);
        Assert.True(buffer.IsContiguous(4, 4));
        Assert.True(buffer.IsContiguous(8, 2));
        Assert.False(buffer.IsContiguous(7, 2));

        buffer.Prune(buffer.Length);
        Assert.Equal(10, buffer.BaseOffset);
        Assert.True(buffer.IsContiguous(10, 0));
    }

    [Fact]
    public void TextManager_DeleteAndBackspace_SingleAndMultiFormatSelections_AndAlternatingFormatUndoRedo()
    {
        var f1 = new TestMeasurableFormat(10f);
        var f2 = new TestMeasurableFormat(15f);
        var box = new TextBox(0f, 0f, 400f, 400f);

        // Alternating formats + trailing newline to exercise FormatUnit overlays and trailing empty paragraph height.
        box.Buffer.Insert("a".AsSpan(), f1);
        box.Buffer.Insert("b".AsSpan(), f2);
        box.Buffer.Insert("c".AsSpan(), f1);
        box.Buffer.Insert("d".AsSpan(), f2);
        box.Buffer.Insert("\n".AsSpan(), f1);
        Assert.Equal("abcd\n", TextSerializer.Serialize(box.Content));
        Assert.Equal(40f, box.MeasureVisibleContentHeight());

        // Single-char Delete at index 0 ('a', f1) and Backspace at index 3 ('d', f2).
        box.Buffer.UpdateCaret(0, 0, toLeft: false);
        box.Buffer.Delete();
        Assert.Equal("bcd\n", TextSerializer.Serialize(box.Content));
        Assert.Equal(15f, box.GetVisibleCharRect(0).Width);

        box.Buffer.UpdateCaret(3, 0, toLeft: false);
        box.Buffer.Backspace();
        Assert.Equal("bc\n", TextSerializer.Serialize(box.Content));
        Assert.Equal(15f, box.GetVisibleCharRect(0).Width);
        Assert.Equal(10f, box.GetVisibleCharRect(1).Width);

        box.Buffer.Undo(); // restores 'd'
        Assert.Equal("bcd\n", TextSerializer.Serialize(box.Content));
        Assert.Equal(15f, box.GetVisibleCharRect(2).Width);
        box.Buffer.Undo(); // restores 'a'
        Assert.Equal("abcd\n", TextSerializer.Serialize(box.Content));
        Assert.Equal(10f, box.GetVisibleCharRect(0).Width);
        Assert.Equal(40f, box.MeasureVisibleContentHeight());

        // 1-char forward selection via Delete and 1-char backward selection via Backspace.
        box.Buffer.UpdateCaret(1, 1, toLeft: false); // selects 'b' forward
        box.Buffer.Delete();
        Assert.Equal("acd\n", TextSerializer.Serialize(box.Content));

        box.Buffer.UpdateCaret(3, 1, toLeft: true); // selects 'd' backward (caret start=3, selection=-1)
        box.Buffer.Backspace();
        Assert.Equal("ac\n", TextSerializer.Serialize(box.Content));

        box.Buffer.Undo();
        Assert.Equal("acd\n", TextSerializer.Serialize(box.Content));
        Assert.Equal(15f, box.GetVisibleCharRect(2).Width);
        box.Buffer.Undo();
        Assert.Equal("abcd\n", TextSerializer.Serialize(box.Content));
        Assert.Equal(15f, box.GetVisibleCharRect(1).Width);

        // Multi-char multi-format selection via Backspace (delegates to Delete) + Undo/Redo.
        box.Buffer.UpdateCaret(1, 4, toLeft: false); // selects "bcd\n"
        box.Buffer.Backspace();
        Assert.Equal("a", TextSerializer.Serialize(box.Content));
        Assert.Equal(20f, box.MeasureVisibleContentHeight());

        box.Buffer.Undo();
        Assert.Equal("abcd\n", TextSerializer.Serialize(box.Content));
        Assert.Equal(10f, box.GetVisibleCharRect(0).Width);
        Assert.Equal(15f, box.GetVisibleCharRect(1).Width);
        Assert.Equal(10f, box.GetVisibleCharRect(2).Width);
        Assert.Equal(15f, box.GetVisibleCharRect(3).Width);
        Assert.Equal(40f, box.MeasureVisibleContentHeight());

        box.Buffer.Redo();
        Assert.Equal("a", TextSerializer.Serialize(box.Content));
        Assert.Equal(20f, box.MeasureVisibleContentHeight());

        // Multi-ref alternating-format RecordManager undo/redo exercises skipFormat in UndoRedoHelper.InsertRefsWithFormats.
        var buffer = new SourceBuffer();
        var rm = new RecordManager(capacity: 16);
        var formats = new IFormat[] { f1, f2, f1, f2, f1 };
        for (var i = 0; i < formats.Length; i++)
        {
            var ch = ((char)('A' + i)).ToString().AsSpan();
            var caret = new Caret(i, 0);
            buffer.Insert(i, ch, formats[i]);
            rm.Insert(caret, new Caret(i + 1, 0), ch, formats[i], forceNewRecord: i == 0);
        }

        // Force a second non-coalesced TextBufferRef in the same TextUnit via a non-adjacent Delete/Re-insert pair
        // or distinct caret jump through UndoRedoHelper directly: test multi-piece delete undo/redo.
        rm.Delete(new Caret(0, 0), new Caret(0, 0), "A".AsSpan(), new FormatPiece[] { new(f1, 1) }, forceNewRecord: true);
        buffer.Remove(0, 1);
        rm.Delete(new Caret(0, 0), new Caret(0, 0), "B".AsSpan(), new FormatPiece[] { new(f2, 1) }, forceNewRecord: false);
        buffer.Remove(0, 1);
        rm.Delete(new Caret(0, 0), new Caret(0, 0), "C".AsSpan(), new FormatPiece[] { new(f1, 1) }, forceNewRecord: false);
        buffer.Remove(0, 1);

        Assert.Equal("DE", TextSerializer.Serialize(buffer));
        Assert.True(rm.TryUndo(buffer, out var undoCaret));
        Assert.Equal(new Caret(0, 0), undoCaret.CaretAfter);
        Assert.Equal("ABCDE", TextSerializer.Serialize(buffer));
        for (var i = 0; i < formats.Length; i++)
        {
            Assert.True(buffer.TryGetFormatAt(i, out var actual));
            Assert.Same(formats[i], actual);
        }

        Assert.True(rm.TryRedo(buffer, out var redoCaret));
        Assert.Equal(new Caret(0, 0), redoCaret.CaretAfter);
        Assert.Equal("DE", TextSerializer.Serialize(buffer));
        Assert.True(rm.TryUndo(buffer, out _));
        Assert.Equal("ABCDE", TextSerializer.Serialize(buffer));
    }

    [Fact]
    public void AddBuffer_TryGetSpan_ReturnsTrueWithinChunk_FalseAcrossChunks_AndThrowsOutOfRange()
    {
        var buffer = new AddBuffer<char>(4);
        buffer.Append("ABCD".AsSpan()); // chunk 0: [0, 4)
        buffer.Append("EF".AsSpan());   // chunk 1: [4, 6)

        Assert.True(buffer.TryGetSpan(0, 0, out var emptySpan));
        Assert.True(emptySpan.IsEmpty);
        Assert.True(buffer.TryGetSpan(1, 3, out var chunk0Span));
        Assert.Equal("BCD", chunk0Span.ToString());
        Assert.True(buffer.TryGetSpan(4, 2, out var chunk1Span));
        Assert.Equal("EF", chunk1Span.ToString());

        Assert.False(buffer.TryGetSpan(3, 2, out var crossSpan));
        Assert.True(crossSpan.IsEmpty);

        Assert.Throws<ArgumentOutOfRangeException>("start", () => buffer.TryGetSpan(-1, 1, out _));
        Assert.Throws<ArgumentOutOfRangeException>("start", () => buffer.TryGetSpan(7, 0, out _));
        Assert.Throws<ArgumentOutOfRangeException>("length", () => buffer.TryGetSpan(0, -1, out _));
        Assert.Throws<ArgumentOutOfRangeException>("length", () => buffer.TryGetSpan(5, 2, out _));
    }

    private class OffsetAddBuffer : AddBuffer<char>
    {
        public OffsetAddBuffer(int chunkSize, int baseOffset = 0) : base(chunkSize)
        {
            if (baseOffset == 0)
                return;

            // A full prune leaves an empty buffer at the given global offset.
            AddNewChunk();
            LastChunkSum = baseOffset;
            Prune(baseOffset);
        }

        public int ChunkCount => Chunks.Count;

        public int LocateChunk(int start) => FindChunk(start);
    }
}
