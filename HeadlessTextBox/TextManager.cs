using System.Numerics;
using System.Runtime.InteropServices;
using HeadlessTextBox.Compositing.Contracts;
using HeadlessTextBox.Compositing.Serialization;
using HeadlessTextBox.Editing;
using HeadlessTextBox.Formatting;
using HeadlessTextBox.Positioning;
using HeadlessTextBox.Utils;
using Icu;
using JetBrains.Annotations;

namespace HeadlessTextBox;

public class TextManager
{
    private readonly SourceBuffer _storage;

    private Caret _caret;
    private bool _newRecordForced;
    private readonly RecordManager _undoRedoManager;

    private Document _document;
    public float Width { get; private set; }
    public Locale Locale { get; private set; }
    public float Height => _document.SubTreeHeightY;


    public TextManager(
        float width,
        int undoStackSize = 256,
        Locale? locale = null
    ) : this(string.Empty, new FormatTree(), width, undoStackSize, locale ?? new Locale())
    { }

    public TextManager(
        string text,
        FormatTree format,
        float width,
        int undoStackSize = 256,
        Locale? locale = null)
    {
        _storage = new SourceBuffer(text, format);
        _caret = new Caret(text.Length, 0);
        _undoRedoManager = new RecordManager(undoStackSize);

        Width = width;
        Locale = locale ?? new Locale();
        _document = Document.Build(width, _storage, locale);
    }

    public static TextManager Build<T>(
        string text,
        string format,
        float width,
        int undoStackSize = 256,
        Locale? locale = null
    ) where T : IFormat
    {
        var formatTree = FormatDeserializer<T>.Deserialize(format);
        return new TextManager(text, formatTree, width, undoStackSize, locale);
    }


    public (string Text, string Format) Serialize() => _storage.Serialize();

    
    [MustDisposeResource]
    public Document.DocumentGlyphEnumerator EnumerateVisualGlyphs(float startHeight, float spanHeight) 
        => _document.SliceEnumerateVisualGlyphs(startHeight, spanHeight);
    

    // Whole doc level change
    public void Resize(float newWidth)
    {
        Width = newWidth;
        _document = Document.Build(newWidth, _storage, Locale);
    }

    public void ChangeLocale(Locale newLocale)
    {
        Locale = newLocale;
        _document = Document.Build(Width, _storage, Locale);
    }


    // Caret management
    public int GetIndexAt(float x, float y) => VisualGlyphQuery.GetIndexAt(_document, x, y);

    public int GetIndexAt(Vector2 position) => GetIndexAt(position.X, position.Y);

    public TextRect GetCharRect(int charIndex) => VisualGlyphQuery.GetCharRect(_document, charIndex);

    public VisualGlyphQuery.SelectionRectEnumerator GetSelectionRects()
        => VisualGlyphQuery.GetSelectionRects(_document, _caret.Left, _caret.Length);

    public VisualGlyphQuery.SelectionRectEnumerator GetSelectionRects(int start, int length)
        => VisualGlyphQuery.GetSelectionRects(_document, start, length);

    public void UpdateCaret(float x, float y)
    {
        var index = GetIndexAt(x, y);
        OnCaretMoved(index, 0);
    }

    public void UpdateCaret(Vector2 position) => UpdateCaret(position.X, position.Y);

    public void UpdateCaret(float startX, float startY, float endX, float endY)
    {
        var start = GetIndexAt(startX, startY);
        var end = GetIndexAt(endX, endY);
        OnCaretMoved(start, end - start);
    }

    public void UpdateCaret(Vector2 startPosition, Vector2 endPosition)
        => UpdateCaret(startPosition.X, startPosition.Y, endPosition.X, endPosition.Y);

    public void UpdateCaret(int start, int length, bool toLeft)
    {
        OnCaretMoved(start, toLeft ? -length : length);
    }

    public void ExtendCaret(float x, float y)
    {
        var end = GetIndexAt(x, y);
        OnCaretMoved(_caret.Start, end - _caret.Start);
    }

    public void ExtendCaret(Vector2 position) => ExtendCaret(position.X, position.Y);

    public void ExtendCaretLeft()
    {
        if (_caret.End <= 0)
            return;

        OnCaretMoved(_caret.Start, _caret.Selection - 1);
    }

    public void ExtendCaretRight()
    {
        if (_caret.End >= _storage.Length)
            return;

        OnCaretMoved(_caret.Start, _caret.Selection + 1);
    }

    public void MoveCaretLeft()
    {
        if (_caret.Length > 0)
        {
            OnCaretMoved(_caret.Left, 0);
            return;
        }

        if (_caret.Start <= 0)
            return;

        OnCaretMoved(_caret.Start - 1, 0);
    }
    
    public void MoveCaretRight()
    {
        if (_caret.Length > 0)
        {
            OnCaretMoved(_caret.Right, 0);
            return;
        }
        
        if (_caret.Start >= _storage.Length)
            return;
        
        OnCaretMoved(_caret.Start + 1, 0);
    }
    
    private void OnCaretMoved(int start, int selection)
    {
        _caret = new Caret(start, selection);
        EnforceNextUndoNew();
    }
    
    
    // Text manipulation
    public void Insert(char character)
    {
        ReadOnlySpan<char> span = stackalloc char[] { character };
        Insert(span);
    }
    
    public void Insert(ReadOnlySpan<char> text)
    {
        if (_caret.Length > 0)
        {
            // EnforceNextUndoNew(); // Selection already triggered OnCaretMoved() and EnforceNextUndoNew()
            Delete();
        }
        
        var format = _storage.Insert(_caret.Left, text);
        _document = _document.Insert(_caret.Left, text.Length, _storage);

        var formatPiece = new FormatPiece(format, text.Length);
        var formatSpan = MemoryMarshal.CreateReadOnlySpan(ref formatPiece, 1);
        RecordInsert(text, formatSpan);
        
        _caret = new Caret(_caret.Left + text.Length, 0);
    }
    
    public void Insert(ReadOnlySpan<char> text, ReadOnlySpan<FormatPiece> formats)
    {
        if (_caret.Length > 0)
        {
            // EnforceNextUndoNew(); // Selection already triggered OnCaretMoved() and EnforceNextUndoNew()
            Delete();
        }
        
        _storage.Insert(_caret.Left, text);
        _document = _document.Insert(_caret.Left, text.Length, _storage);

        RecordInsert(text, formats);
        
        _caret = new Caret(_caret.Left + text.Length, 0);
    }

    public void Delete()
    {
        if (_storage.Length - _caret.Left < 1)
            return;

        var deleteLength = Math.Max(1, _caret.Length);
        var slice = _storage.Slice(_caret.Left, deleteLength);
        var removed = slice.GetTextSpan();

        RecordDelete(slice);
        _storage.Remove(_caret.Left, deleteLength);
        _document = _document.Remove(_caret.Left, removed, _storage);
        
        _caret = new Caret(_caret.Left, 0);
    }

    public void Backspace()
    {
        if (_caret.Length > 0)
        {
            Delete();
            return;
        }

        if (_caret.Left <= 0)
            return;

        var removeIndex = _caret.Left - 1;
        var slice = _storage.Slice(removeIndex, 1);
        var removed = slice.GetTextSpan();

        RecordBackspace(slice);
        _storage.Remove(removeIndex, 1);
        _document = _document.Remove(removeIndex, removed, _storage);
        
        _caret = new Caret(removeIndex, 0);
    }

    public void Move(int dest)
    {
        AssertException.ThrowIf(_caret.Selection <= 0);
        
        EnforceNextUndoNew();
        var moved = _storage.Slice(_caret.Left, _caret.Length);
        Delete();
        _caret = new Caret(dest, 0);
        Insert(moved.GetTextSpan());
        
        EnforceNextUndoNew();
    }

    public void Paste(ReadOnlySpan<char> text)
    {
        EnforceNextUndoNew();
        Insert(text);
        
        EnforceNextUndoNew();
    }


    public void Undo()
    {
        _undoRedoManager.Undo(_storage);
        _document = Document.Build(Width, _storage, Locale);
    }

    public void Redo()
    {
        _undoRedoManager.Redo(_storage);
        _document = Document.Build(Width, _storage, Locale);
    }


    // Undo and redo management
    private void RecordInsert(ReadOnlySpan<char> inserted, ReadOnlySpan<FormatPiece> formats)
    {
        _undoRedoManager.Insert(_caret, inserted, formats, !CheckAppendInsertUndo(_caret));
    }
    
    private bool CheckAppendInsertUndo(Caret caretBefore)
    {
        if (!CheckAppendUndoBase())
            return false;

        _undoRedoManager.GetCurrentValue(out var record);
        if (record.CaretBefore.Left + record.InsertedText.Count != caretBefore.Left)
            return false;
        
        return true;
    }
    
    private void RecordDelete(in SourceRef slice)
    {
        var deletedText = slice.GetTextSpan();
        using var deletedFormats = FlattenFormatPieces(slice);
        _undoRedoManager.Delete(_caret, deletedText, deletedFormats.AsSpan(), !CheckAppendDeleteUndo(_caret));
    }
    
    private bool CheckAppendDeleteUndo(Caret caretBefore)
    {
        if (!CheckAppendUndoBase())
            return false;

        _undoRedoManager.GetCurrentValue(out var record);
        if (record.InsertedText.Count > 0)
            return false;
        
        if (record.CaretBefore.Left != caretBefore.Left)
            return false;
        
        return true;
    }
    
    private void RecordBackspace(in SourceRef slice)
    {
        var backspacedText = slice.GetTextSpan();
        using var backspacedFormats = FlattenFormatPieces(slice);
        _undoRedoManager.Backspace(_caret, backspacedText, backspacedFormats.AsSpan(), !CheckAppendBackspaceUndo(_caret));
    }

    private bool CheckAppendBackspaceUndo(Caret caretBefore)
    {
        if (!CheckAppendUndoBase())
            return false;
        
        _undoRedoManager.GetCurrentValue(out var record);
        if (record.InsertedText.Count > 0)
            return false;
    
        if (caretBefore.Left + record.RemovedText.Count != record.CaretBefore.Right)
            return false;
    
        return true;
    }
    
    private bool CheckAppendUndoBase()
    {
        if (_newRecordForced)
        {
            _newRecordForced = false;
            return false;
        }
    
        if (!_undoRedoManager.GetCurrentValue(out _))
            return false;

        return true;
    }
    
    private void EnforceNextUndoNew()
    {
        _newRecordForced = true;
    }


    [MustDisposeResource]
    private static RentedList<FormatPiece> FlattenFormatPieces(in SourceRef source)
    {
        var rented = new RentedList<FormatPiece>(8);
        using var enumerator = source.EnumerateFormatPieces();
        foreach (var piece in enumerator)
            rented.Add(piece);
        return rented;
    }
}