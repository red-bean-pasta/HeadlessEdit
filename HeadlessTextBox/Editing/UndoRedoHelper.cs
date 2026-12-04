using HeadlessTextBox.Compositing.Contracts;
using HeadlessTextBox.Editing.Recording;
using HeadlessTextBox.Formatting;
using HeadlessTextBox.Utils;

namespace HeadlessTextBox.Editing;

public static class UndoRedoHelper
{
    public static Caret? Undo(
        Record record,
        TextRecorder textRecorder,
        FormatRecorder formatRecorder,
        SourceBuffer storage)
    {
        if (record.InsertedText.Count > 0 || record.RemovedText.Count > 0)
        {
            AssertException.ThrowIf(
                !record.CaretBefore.HasValue,
                "Text edit record must record CaretBefore.");

            if (record.InsertedText.Count > 0)
                RemoveRefs(record.InsertedText, textRecorder, storage, reverse: true);

            if (record.RemovedText.Count > 0)
                InsertRefsWithFormats(
                    record.RemovedText,
                    record.RemovedFormat,
                    textRecorder,
                    formatRecorder,
                    storage,
                    reverse: true);

            AssertValidCaret(record.CaretBefore!.Value, storage.Length);
            return record.CaretBefore;
        }

        AssertException.ThrowIf(
            record.RemovedFormat.Count <= 0 && record.AppliedFormat.Count <= 0,
            "Cannot undo an empty record.");

        ApplyFormat(record.RemovedFormat, formatRecorder, storage);
        if (record.CaretBefore.HasValue)
            AssertValidCaret(record.CaretBefore.Value, storage.Length);

        return record.CaretBefore;
    }

    public static Caret? Redo(
        Record record,
        TextRecorder textRecorder,
        FormatRecorder formatRecorder,
        SourceBuffer storage)
    {
        if (record.InsertedText.Count > 0 || record.RemovedText.Count > 0)
        {
            AssertException.ThrowIf(
                !record.CaretAfter.HasValue,
                "Text edit record must record CaretAfter.");

            if (record.RemovedText.Count > 0)
                RemoveRefs(record.RemovedText, textRecorder, storage, reverse: false);

            if (record.InsertedText.Count > 0)
                InsertRefsWithFormats(
                    record.InsertedText,
                    record.AppliedFormat,
                    textRecorder,
                    formatRecorder,
                    storage,
                    reverse: false);

            AssertValidCaret(record.CaretAfter!.Value, storage.Length);
            return record.CaretAfter;
        }

        AssertException.ThrowIf(
            record.RemovedFormat.Count <= 0 && record.AppliedFormat.Count <= 0,
            "Cannot redo an empty record.");

        ApplyFormat(record.AppliedFormat, formatRecorder, storage);
        if (record.CaretAfter.HasValue)
            AssertValidCaret(record.CaretAfter.Value, storage.Length);

        return record.CaretAfter;
    }


    // Undo must replay multi-ref edits in reverse chronological order so earlier
    // positions stay valid as later refs are reverted.
    private static void RemoveRefs(
        TextUnit unit,
        TextRecorder textRecorder,
        SourceBuffer storage,
        bool reverse)
    {
        if (reverse)
        {
            foreach (var chunk in textRecorder.EnumerateRefChunks(unit.Start, unit.Count, reverse: true))
            {
                for (var i = chunk.Length - 1; i >= 0; i--)
                    RemoveRef(chunk[i], storage);
            }
        }
        else
        {
            foreach (var chunk in textRecorder.EnumerateRefChunks(unit.Start, unit.Count))
            {
                foreach (var r in chunk)
                    RemoveRef(r, storage);
            }
        }
    }

    private static void RemoveRef(TextBufferRef r, SourceBuffer storage)
        => storage.Remove(r.Position, r.Length);

    // Seed every inserted ref with formats[0].Format instead of storage.Insert(pos, chars)
    // so restoring onto an empty FormatTree never fails in FormatTree.Extend; then overlay
    // exact per-span formats when multiple FormatBufferPiece entries were recorded.
    private static void InsertRefsWithFormats(
        TextUnit textUnit,
        FormatUnit formatUnit,
        TextRecorder textRecorder,
        FormatRecorder formatRecorder,
        SourceBuffer storage,
        bool reverse)
    {
        AssertException.ThrowIf(formatUnit.Count <= 0, "Text edit record is missing format pieces.");

        var formatChunks = formatRecorder.EnumeratePieceChunks(formatUnit.Start, formatUnit.Count);
        AssertException.ThrowIf(!formatChunks.MoveNext(), "Text edit record is missing format pieces.");
        var initialFormat = formatChunks.Current[0].Format;
        if (reverse)
        {
            foreach (var chunk in textRecorder.EnumerateRefChunks(textUnit.Start, textUnit.Count, reverse: true))
            {
                for (var i = chunk.Length - 1; i >= 0; i--)
                    InsertRef(chunk[i], initialFormat, textRecorder, storage);
            }
        }
        else
        {
            foreach (var chunk in textRecorder.EnumerateRefChunks(textUnit.Start, textUnit.Count))
            {
                foreach (var r in chunk)
                    InsertRef(r, initialFormat, textRecorder, storage);
            }
        }

        // All inserted refs were already seeded with initialFormat and text-edit FormatUnit pieces
        // are disjoint, so any piece matching initialFormat needs no redundant ChangeFormat.
        if (formatUnit.Count > 1)
            ApplyFormat(formatUnit, formatRecorder, storage, skipFormat: initialFormat);
    }

    private static void InsertRef(
        TextBufferRef r,
        IFormat initialFormat,
        TextRecorder textRecorder,
        SourceBuffer storage)
    {
        var chars = textRecorder.GetChars(r.Start, r.Length);
        storage.Insert(r.Position, chars, initialFormat);
    }

    private static void AssertValidCaret(Caret caret, int storageLength)
    {
        AssertException.ThrowIf(
            caret.Left < 0 || caret.Right > storageLength,
            "Restored caret is outside storage bounds.");
    }

    private static void ApplyFormat(
        FormatUnit unit,
        FormatRecorder formatRecorder,
        SourceBuffer storage,
        IFormat? skipFormat = null)
    {
        foreach (var chunk in formatRecorder.EnumeratePieceChunks(unit.Start, unit.Count))
        {
            foreach (var f in chunk)
            {
                if (skipFormat is not null && f.Format.Equals(skipFormat))
                    continue;

                storage.ChangeFormat(f.Position, f.Length, f.Format);
            }
        }
    }
}