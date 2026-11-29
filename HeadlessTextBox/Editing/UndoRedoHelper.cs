using HeadlessTextBox.Compositing.Contracts;
using HeadlessTextBox.Editing.Recording;
using HeadlessTextBox.Positioning;
using HeadlessTextBox.Utils;

namespace HeadlessTextBox.Editing;

public static class UndoRedoHelper
{
    public static (Document Document, Caret? Caret) Undo(
        Record record,
        TextRecorder textRecorder,
        FormatRecorder formatRecorder,
        SourceBuffer storage,
        Document document)
    {
        if (record.InsertedText.Count > 0 || record.RemovedText.Count > 0)
        {
            AssertException.ThrowIf(
                !record.CaretBefore.HasValue,
                "Text edit record must record CaretBefore.");

            if (record.InsertedText.Count > 0)
                document = RemoveRefs(record.InsertedText, textRecorder, storage, document, reverse: true);

            if (record.RemovedText.Count > 0)
                document = InsertRefsWithFormats(
                    record.RemovedText,
                    record.RemovedFormat,
                    textRecorder,
                    formatRecorder,
                    storage,
                    document,
                    reverse: true);

            AssertValidCaret(record.CaretBefore!.Value, storage.Length);
            return (document, record.CaretBefore);
        }

        AssertException.ThrowIf(
            record.RemovedFormat.Count <= 0 && record.AppliedFormat.Count <= 0,
            "Cannot undo an empty record.");

        document = ApplyFormat(record.RemovedFormat, formatRecorder, storage, document);
        if (record.CaretBefore.HasValue)
            AssertValidCaret(record.CaretBefore.Value, storage.Length);

        return (document, record.CaretBefore);
    }

    public static (Document Document, Caret? Caret) Redo(
        Record record,
        TextRecorder textRecorder,
        FormatRecorder formatRecorder,
        SourceBuffer storage,
        Document document)
    {
        if (record.InsertedText.Count > 0 || record.RemovedText.Count > 0)
        {
            if (record.RemovedText.Count > 0)
                document = RemoveRefs(record.RemovedText, textRecorder, storage, document, reverse: false);

            if (record.InsertedText.Count > 0)
                document = InsertRefsWithFormats(
                    record.InsertedText,
                    record.AppliedFormat,
                    textRecorder,
                    formatRecorder,
                    storage,
                    document,
                    reverse: false);

            var caretAfter = ComputeRedoTextCaret(record, textRecorder);
            AssertValidCaret(caretAfter, storage.Length);
            return (document, caretAfter);
        }

        AssertException.ThrowIf(
            record.RemovedFormat.Count <= 0 && record.AppliedFormat.Count <= 0,
            "Cannot redo an empty record.");

        document = ApplyFormat(record.AppliedFormat, formatRecorder, storage, document);
        if (record.CaretBefore.HasValue)
            AssertValidCaret(record.CaretBefore.Value, storage.Length);

        return (document, record.CaretBefore);
    }


    // Undo must replay multi-ref edits in reverse chronological order so earlier
    // positions stay valid as later refs are reverted.
    private static Document RemoveRefs(
        TextUnit unit,
        TextRecorder textRecorder,
        SourceBuffer storage,
        Document document,
        bool reverse)
    {
        var refs = textRecorder.GetRefs(unit.Start, unit.Count);
        if (reverse)
        {
            for (var i = refs.Length - 1; i >= 0; i--)
                document = RemoveRef(refs[i], textRecorder, storage, document);
        }
        else
        {
            foreach (var r in refs)
                document = RemoveRef(r, textRecorder, storage, document);
        }

        return document;
    }

    private static Document RemoveRef(
        TextBufferRef r,
        TextRecorder textRecorder,
        SourceBuffer storage,
        Document document)
    {
        var chars = textRecorder.GetChars(r.Start, r.Length);
        storage.Remove(r.Position, r.Length);
        return document.Remove(r.Position, chars, storage);
    }

    // Seed every inserted ref with formats[0].Format instead of storage.Insert(pos, chars)
    // so restoring onto an empty FormatTree never fails in FormatTree.Extend; then overlay
    // exact per-span formats when multiple FormatBufferPiece entries were recorded.
    private static Document InsertRefsWithFormats(
        TextUnit textUnit,
        FormatUnit formatUnit,
        TextRecorder textRecorder,
        FormatRecorder formatRecorder,
        SourceBuffer storage,
        Document document,
        bool reverse)
    {
        var refs = textRecorder.GetRefs(textUnit.Start, textUnit.Count);
        var formats = formatRecorder.GetPieces(formatUnit.Start, formatUnit.Count);
        AssertException.ThrowIf(formats.IsEmpty, "Text edit record is missing format pieces.");

        var initialFormat = formats[0].Format;
        if (reverse)
        {
            for (var i = refs.Length - 1; i >= 0; i--)
                document = InsertRef(refs[i], initialFormat, textRecorder, storage, document);
        }
        else
        {
            foreach (var r in refs)
                document = InsertRef(r, initialFormat, textRecorder, storage, document);
        }

        if (formats.Length > 1)
            document = ApplyFormat(formatUnit, formatRecorder, storage, document);

        return document;
    }

    private static Document InsertRef(
        TextBufferRef r,
        Formatting.IFormat initialFormat,
        TextRecorder textRecorder,
        SourceBuffer storage,
        Document document)
    {
        var chars = textRecorder.GetChars(r.Start, r.Length);
        storage.Insert(r.Position, chars, initialFormat);
        return document.Insert(r.Position, chars.Length, storage);
    }

    private static Caret ComputeRedoTextCaret(Record record, TextRecorder textRecorder)
    {
        if (record.InsertedText.Count > 0)
        {
            var insertedRefs = textRecorder.GetRefs(record.InsertedText.Start, record.InsertedText.Count);
            var lastInserted = insertedRefs[^1];
            return new Caret(lastInserted.Position + lastInserted.Length, 0);
        }

        AssertException.ThrowIf(record.RemovedText.Count <= 0);
        var removedRefs = textRecorder.GetRefs(record.RemovedText.Start, record.RemovedText.Count);
        var lastRemoved = removedRefs[^1];
        return new Caret(lastRemoved.Position, 0);
    }

    private static void AssertValidCaret(Caret caret, int storageLength)
    {
        AssertException.ThrowIf(
            caret.Left < 0 || caret.Right > storageLength,
            "Restored caret is outside storage bounds.");
    }

    private static Document ApplyFormat(
        FormatUnit unit,
        FormatRecorder formatRecorder,
        SourceBuffer storage,
        Document document)
    {
        var formats = formatRecorder.GetPieces(unit.Start, unit.Count);
        foreach (var f in formats)
        {
            storage.ChangeFormat(f.Position, f.Length, f.Format);
            document = document.UpdateFormat(f.Position, f.Length, storage);
        }
        return document;
    }
}