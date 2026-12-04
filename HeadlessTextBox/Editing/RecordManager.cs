using System.Runtime.InteropServices;
using HeadlessTextBox.Compositing.Contracts;
using HeadlessTextBox.Editing.Recording;
using HeadlessTextBox.Formatting;
using HeadlessTextBox.Storage;
using HeadlessTextBox.Utils;

namespace HeadlessTextBox.Editing;

public class RecordManager
{
    private readonly TextRecorder _textRecorder = new();
    private readonly FormatRecorder _formatRecorder = new();
    
    private readonly CeiledStack<Record> _undoStack;
    private readonly CeiledStack<Record> _redoStack;

    private int _pruneCounter = 0;


    public RecordManager(int capacity)
    {
        _undoStack = new CeiledStack<Record>(capacity);
        _redoStack = new CeiledStack<Record>(capacity);
    }


    public bool TryUndo(SourceBuffer storage, out TextChange change)
    {
        if (!_undoStack.Pop(out var record))
        {
            change = default;
            return false;
        }

        change = DescribeChange(record, undo: true);
        UndoRedoHelper.Undo(record, _textRecorder, _formatRecorder, storage);
        _redoStack.Add(record);
        return true;
    }

    public bool TryRedo(SourceBuffer storage, out TextChange change)
    {
        if (!_redoStack.Pop(out var record))
        {
            change = default;
            return false;
        }

        change = DescribeChange(record, undo: false);
        UndoRedoHelper.Redo(record, _textRecorder, _formatRecorder, storage);
        _undoStack.Add(record);
        return true;
    }

    private TextChange DescribeChange(Record record, bool undo)
    {
        var removed = _textRecorder.GetSourceSlice(record.RemovedText, removed: true);
        var inserted = _textRecorder.GetSourceSlice(record.InsertedText, removed: false);
        var changedFormat = removed is null && inserted is null ? GetFormatSlice(record.AppliedFormat) : (Slice?)null;

        return undo
            ? new TextChange(inserted, removed, changedFormat, record.CaretAfter, record.CaretBefore)
            : new TextChange(removed, inserted, changedFormat, record.CaretBefore, record.CaretAfter);
    }

    private Slice GetFormatSlice(FormatUnit unit)
    {
        // A standalone format edit records one applied format over the whole slice.
        AssertException.ThrowIf(unit.Count != 1, "A format-only edit must have one applied format.");
        var chunks = _formatRecorder.EnumeratePieceChunks(unit.Start, unit.Count);
        AssertException.ThrowIf(!chunks.MoveNext(), "The applied format is missing from the record.");
        var format = chunks.Current[0];
        return new Slice(format.Position, format.Length);
    }


    public void Insert(
        Caret caretBefore,
        Caret caretAfter,
        ReadOnlySpan<char> text,
        IFormat format,
        bool forceNewRecord)
    {
        var formatPiece = new FormatPiece(format, text.Length);
        var formatSpan = MemoryMarshal.CreateSpan(ref formatPiece, 1);
        Insert(caretBefore, caretAfter, text, formatSpan, forceNewRecord);
    }
    
    public void Insert(
        Caret caretBefore,
        Caret caretAfter,
        ReadOnlySpan<char> text,
        ReadOnlySpan<FormatPiece> format,
        bool forceNewRecord)
    {
        if (forceNewRecord || !CheckInsertMergeable(caretBefore)) 
            AddNewEmptyRecord(caretBefore, caretAfter);
        
        AppendInsertToCurrentRecord(caretBefore, caretAfter, text, format);
    }

    private void AppendInsertToCurrentRecord(
        Caret caretBefore,
        Caret caretAfter,
        ReadOnlySpan<char> text,
        ReadOnlySpan<FormatPiece> format)
    {
        _undoStack.GetCurrentValue(out var record);
        var updatedRecord = record with
        {
            InsertedText = _textRecorder.ExtendInsert(caretBefore, text, record.InsertedText),
            AppliedFormat = _formatRecorder.ExtendApply(caretBefore.Left, format, record.AppliedFormat),
            CaretAfter = caretAfter
        };
        UpdateCurrentRecord(updatedRecord);
    }

    private bool CheckInsertMergeable(Caret caretBefore)
    {
        if (!TryGetMergeableTextRecord(out var last))
            return false;

        return last.CaretBefore!.Value.Left + last.InsertedText.Length == caretBefore.Left;
    }


    /// <summary>
    /// Distinguish with <see cref="Backspace"/>
    /// </summary>
    /// <param name="caretBefore"></param>
    /// <param name="caretAfter"></param>
    /// <param name="textDeleted"></param>
    /// <param name="formatAttached"></param>
    /// <param name="forceNewRecord"></param>
    public void Delete(
        Caret caretBefore,
        Caret caretAfter,
        ReadOnlySpan<char> textDeleted,
        ReadOnlySpan<FormatPiece> formatAttached,
        bool forceNewRecord)
    {
        if (forceNewRecord || !CheckDeleteMergeable(caretBefore)) 
            AddNewEmptyRecord(caretBefore, caretAfter);
        
        _undoStack.GetCurrentValue(out var record);
        var removedLengthBefore = record.RemovedText.Length;
        var updatedRecord = record with
        {
            RemovedText = _textRecorder.ExtendDelete(caretBefore, textDeleted, record.RemovedText),
            RemovedFormat = _formatRecorder.ExtendRemove(
                caretBefore.Left + removedLengthBefore,
                formatAttached,
                record.RemovedFormat),
            CaretAfter = caretAfter
        };
        UpdateCurrentRecord(updatedRecord);
    }

    private bool CheckDeleteMergeable(Caret caretBefore)
    {
        if (!TryGetMergeableTextRecord(out var last, requireNoInsertedText: true))
            return false;

        return last.CaretBefore!.Value.Left == caretBefore.Left;
    }
    
    
    public void Backspace(
        Caret caretBefore,
        Caret caretAfter,
        ReadOnlySpan<char> textRemoved,
        ReadOnlySpan<FormatPiece> formatAttached,
        bool forceNewRecord)
    {
        if (forceNewRecord || !CheckBackspaceMergeable(caretBefore)) 
            AddNewEmptyRecord(caretBefore, caretAfter);
        
        _undoStack.GetCurrentValue(out var record);
        var position = caretBefore.Length > 0 ? caretBefore.Left : caretBefore.Start - textRemoved.Length;
        AssertException.ThrowIf(position < 0, "Backspace position cannot be negative.");
        var updatedRecord = record with
        {
            RemovedText = _textRecorder.ExtendBackspace(caretBefore, textRemoved, record.RemovedText),
            RemovedFormat = _formatRecorder.ExtendBackspace(position, formatAttached, record.RemovedFormat),
            CaretAfter = caretAfter
        };
        UpdateCurrentRecord(updatedRecord);
    }
    
    private bool CheckBackspaceMergeable(Caret caretBefore)
    {
        if (!TryGetMergeableTextRecord(out var last, requireNoInsertedText: true))
            return false;

        return caretBefore.Left + last.RemovedText.Length == last.CaretBefore!.Value.Right;
    }

    private bool TryGetMergeableTextRecord(out Record last, bool requireNoInsertedText = false)
    {
        if (!_undoStack.GetCurrentValue(out last))
            return false;

        if (requireNoInsertedText && last.InsertedText.Count > 0)
            return false;

        if (CheckIfFormatChangeOnly(last))
            return false;

        AssertException.ThrowIf(!last.CaretAfter.HasValue, "Text edit record is missing CaretAfter.");
        if (last.CaretAfter!.Value.Length > 0)
            return false;

        AssertException.ThrowIf(!last.CaretBefore.HasValue, "Text edit record is missing CaretBefore.");
        return true;
    }


    public void Replace(
        Caret caretBefore,
        Caret caretAfter,
        ReadOnlySpan<char> textDeleted,
        ReadOnlySpan<FormatPiece> formatDeleted,
        ReadOnlySpan<char> textInserted,
        IFormat formatInserted,
        bool forceNewRecord)
    {
        Delete(caretBefore, new Caret(caretBefore.Left, 0), textDeleted, formatDeleted, forceNewRecord);
        Insert(caretBefore, caretAfter, textInserted, formatInserted, forceNewRecord: false);
    }
    
    public void Replace(
        Caret caretBefore,
        Caret caretAfter,
        ReadOnlySpan<char> textDeleted,
        ReadOnlySpan<FormatPiece> formatDeleted,
        ReadOnlySpan<char> textInserted,
        ReadOnlySpan<FormatPiece> formatInserted,
        bool forceNewRecord)
    {
        Delete(caretBefore, new Caret(caretBefore.Left, 0), textDeleted, formatDeleted, forceNewRecord);
        Insert(caretBefore, caretAfter, textInserted, formatInserted, forceNewRecord: false);
    }

    public void Move(
        Caret caretBefore,
        Caret caretAfter,
        int destination,
        ReadOnlySpan<char> movedText,
        ReadOnlySpan<FormatPiece> movedFormats)
    {
        AssertException.ThrowIf(
            caretAfter.Length != movedText.Length,
            "Move CaretAfter selection length must match moved text length.");

        // Move is a single undoable operation whose insert happens at a different index than
        // the delete, so bypass CheckInsertMergeable while keeping CaretBefore at the source.
        Delete(caretBefore, new Caret(caretBefore.Left, 0), movedText, movedFormats, forceNewRecord: true);
        AppendInsertToCurrentRecord(new Caret(destination, 0), caretAfter, movedText, movedFormats);
    }


    /// <summary>
    /// Records a standalone format-only undo step covering [<paramref name="start"/>, <paramref name="start"/> + <paramref name="length"/>).
    /// Pass <see langword="null"/> for <paramref name="caretBefore"/> and <paramref name="caretAfter"/> for caret-free formatting.
    /// </summary>
    public void ChangeFormat(
        Caret? caretBefore,
        Caret? caretAfter,
        int start,
        int length,
        ReadOnlySpan<FormatPiece> formatOverridden,
        IFormat formatApplied)
    {
        ArgumentNullException.ThrowIfNull(formatApplied);
        if (start < 0)
            throw new ArgumentOutOfRangeException(nameof(start));
        if (length <= 0)
            throw new ArgumentOutOfRangeException(nameof(length), "Format change length must be positive.");

        FormatPiece.ValidateSpan(formatOverridden, length, nameof(formatOverridden));

        AddNewEmptyRecord(caretBefore, caretAfter);

        _undoStack.GetCurrentValue(out var record);
        var appliedPiece = new FormatPiece(formatApplied, length);
        var appliedSpan = MemoryMarshal.CreateReadOnlySpan(ref appliedPiece, 1);
        var updatedRecord = record with
        {
            RemovedFormat = _formatRecorder.ExtendRemove(start, formatOverridden, record.RemovedFormat),
            AppliedFormat = _formatRecorder.ExtendApply(start, appliedSpan, record.AppliedFormat)
        };
        UpdateCurrentRecord(updatedRecord);
    }


    private void AddNewEmptyRecord(Caret? caretBefore, Caret? caretAfter)
    {
        var (removedTextUnit, insertedTextUnit) = _textRecorder.GetNewUnits();
        var (removedFormatUnit, appliedFormatUnit) = _formatRecorder.GetNewUnits();
        var newRecord = new Record(caretBefore, removedTextUnit, removedFormatUnit, insertedTextUnit, appliedFormatUnit, caretAfter);
        _undoStack.Add(newRecord);
        
        CountAndPrune();
    }
    
    private void UpdateCurrentRecord(Record newRecord)
    {
        _undoStack.ReplaceCurrentValue(newRecord);
        
        _redoStack.Clear();
    }


    private void CountAndPrune()
    {
        _pruneCounter++;
        var pruneThreshold = (long)_undoStack.Capacity + Math.Max(1, _undoStack.Capacity / 10);
        if (_pruneCounter < pruneThreshold)
            return;

        Prune();
        _pruneCounter = 0;
    }
    
    private void Prune()
    {
        if (!_undoStack.GetFirstValue(out var first))
            throw new InvalidOperationException("Cannot prune undo buffers when no records are present.");

        _textRecorder.Prune(first.RemovedText);
        _formatRecorder.Prune(first.RemovedFormat);
    }

    private static bool CheckIfFormatChangeOnly(Record record)
    {
        if (record.InsertedText.Count > 0 || record.RemovedText.Count > 0)
            return false;

        if (record.RemovedFormat.Count > 0 || record.AppliedFormat.Count > 0)
            return true;

        return false;
    }
}