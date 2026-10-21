using HeadlessTextBox.Compositing.Contracts;
using HeadlessTextBox.Editing.Recording;
using HeadlessTextBox.Positioning;

namespace HeadlessTextBox.Editing;

public static class UndoRedoHelper
{
    public static Document Undo(
        Record record, 
        TextRecorder textRecorder, 
        FormatRecorder formatRecorder,
        SourceBuffer storage,
        Document document)
    {
        if (record.InsertedText.Count > 0 || record.RemovedText.Count > 0)
        {
            document = UndoInsert(record.InsertedText, textRecorder, storage, document);
            document = UndoRemove(record.RemovedText, textRecorder, storage, document);
            return document;
        }

        return UndoFormat(record.RemovedFormat, formatRecorder, storage, document);
    }
    
    public static Document Redo(
        Record record, 
        TextRecorder textRecorder, 
        FormatRecorder formatRecorder,
        SourceBuffer storage,
        Document document)
    {
        if (record.InsertedText.Count > 0 || record.RemovedText.Count > 0)
        {
            document = RedoRemove(record.RemovedText, textRecorder, storage, document);
            document = RedoInsert(record.InsertedText, textRecorder, storage, document);
            return document;
        }

        return RedoFormat(record.AppliedFormat, formatRecorder, storage, document);
    }
    
    
    private static Document UndoInsert(
        TextUnit insertUnit,
        TextRecorder textRecorder,
        SourceBuffer storage,
        Document document)
    {
        var refs = textRecorder.GetRefs(insertUnit.Start, insertUnit.Count);
        foreach (var r in refs)
        {
            var chars = textRecorder.GetChars(r.Start, r.Length);
            storage.Remove(r.Position, r.Length);
            document = document.Remove(r.Position, chars, storage);
        }
        return document;
    }

    private static Document UndoRemove(
        TextUnit removeUnit,
        TextRecorder textRecorder,
        SourceBuffer storage,
        Document document)
    {
        return RedoInsert(removeUnit, textRecorder, storage, document);
    }
    
    private static Document RedoInsert(
        TextUnit insertUnit,
        TextRecorder textRecorder,
        SourceBuffer storage,
        Document document)
    {
        var refs = textRecorder.GetRefs(insertUnit.Start, insertUnit.Count);
        foreach (var r in refs)
        {
            var chars = textRecorder.GetChars(r.Start, r.Length);
            storage.Insert(r.Position, chars);
            document = document.Insert(r.Position, chars.Length, storage);
        }
        return document;
    }
    
    private static Document RedoRemove(
        TextUnit removeUnit,
        TextRecorder textRecorder,
        SourceBuffer storage,
        Document document)
    {
        return UndoInsert(removeUnit, textRecorder, storage, document);
    }

    private static Document UndoFormat(
        FormatUnit removeUnit,
        FormatRecorder formatRecorder,
        SourceBuffer storage,
        Document document)
    {
        return ApplyFormat(removeUnit, formatRecorder, storage, document);
    }
    
    private static Document RedoFormat(
        FormatUnit applyUnit,
        FormatRecorder formatRecorder,
        SourceBuffer storage,
        Document document)
    {
        return ApplyFormat(applyUnit, formatRecorder, storage, document);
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