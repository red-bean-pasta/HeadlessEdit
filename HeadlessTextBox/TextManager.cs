using System.Buffers;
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

        if (text.IsEmpty)
            return;
        
        var format = _storage.Insert(_caret.Left, text);
        _document = _document.Insert(_caret.Left, text.Length, _storage);

        var formatPiece = new FormatPiece(format, text.Length);
        var formatSpan = MemoryMarshal.CreateReadOnlySpan(ref formatPiece, 1);
        RecordInsert(text, formatSpan);
        
        _caret = new Caret(_caret.Left + text.Length, 0);
    }
    
    public void Insert(ReadOnlySpan<char> text, ReadOnlySpan<FormatPiece> formats)
    {
        if (_caret.Length == 0)
        {
            _storage.Insert(_caret.Left, text, formats);
            if (text.IsEmpty)
                return;

            _document = _document.Insert(_caret.Left, text.Length, _storage);

            RecordInsert(text, formats);

            _caret = new Caret(_caret.Left + text.Length, 0);
            return;
        }

        var removedLength = _caret.Length;
        var rentedDeleted = ArrayPool<char>.Shared.Rent(removedLength);
        try
        {
            var deletedText = rentedDeleted.AsSpan(0, removedLength);
            _storage.CopyTextTo(_caret.Left, removedLength, deletedText);
            using var deletedFormats = FlattenFormatPieces(
                _storage.SliceEnumerateFormatPieces(_caret.Left, removedLength));

            // Validate and replace storage atomically before mutating _document,
            // undo history, or _caret.
            _storage.Replace(_caret.Left, removedLength, text, formats);

            _document = _document.Remove(_caret.Left, deletedText, _storage);
            if (!text.IsEmpty)
                _document = _document.Insert(_caret.Left, text.Length, _storage);

            var forceNewRecord = ConsumeForceNewRecord();
            if (text.IsEmpty)
                _undoRedoManager.Delete(_caret, deletedText, deletedFormats.AsSpan(), forceNewRecord);
            else
                _undoRedoManager.Replace(
                    _caret,
                    deletedText,
                    deletedFormats.AsSpan(),
                    text,
                    formats,
                    forceNewRecord);

            _caret = new Caret(_caret.Left + text.Length, 0);
        }
        finally
        {
            ArrayPool<char>.Shared.Return(rentedDeleted, clearArray: true);
        }
    }

    public void Delete()
    {
        if (_storage.Length - _caret.Left < 1)
            return;

        var removed = RecordDelete();
        _storage.Remove(_caret.Left, Math.Max(1, _caret.Length));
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

        var removed = RecordBackspace();
        _storage.Remove(_caret.Left - 1, 1);
        _document = _document.Remove(_caret.Left - 1, removed, _storage);
        
        _caret = new Caret(_caret.Left - 1, 0);
    }

    public void Move(int dest)
    {
        AssertException.ThrowIf(_caret.Length <= 0);
        if (dest < 0 || dest > _storage.Length)
            throw new ArgumentOutOfRangeException(nameof(dest));

        if (_caret.CheckInRange(dest))
            return;

        var originalCaret = _caret;
        var movedLength = originalCaret.Length;

        var rentedText = ArrayPool<char>.Shared.Rent(movedLength);
        try
        {
            var movedText = rentedText.AsSpan(0, movedLength);
            _storage.CopyTextTo(originalCaret.Left, movedLength, movedText);
            using var movedFormats = FlattenFormatPieces(
                _storage.SliceEnumerateFormatPieces(originalCaret.Left, movedLength));

            var adjustedDest = dest > originalCaret.Right
                ? dest - movedLength
                : dest;

            _undoRedoManager.Move(originalCaret, adjustedDest, movedText, movedFormats.AsSpan());

            _storage.Remove(originalCaret.Left, movedLength);
            _document = _document.Remove(originalCaret.Left, movedText, _storage);

            _storage.Insert(adjustedDest, movedText, movedFormats.AsSpan());
            _document = _document.Insert(adjustedDest, movedLength, _storage);

            // Preserve both moved range and original selection direction.
            var movedStart = adjustedDest + (originalCaret.Start - originalCaret.Left);
            _caret = new Caret(movedStart, originalCaret.Selection);
            EnforceNextUndoNew();
        }
        finally
        {
            ArrayPool<char>.Shared.Return(rentedText, clearArray: true);
        }
    }

    public void Paste(ReadOnlySpan<char> text)
    {
        EnforceNextUndoNew();
        Insert(text);
        
        EnforceNextUndoNew();
    }


    public void Undo()
    {
        if (!_undoRedoManager.TryUndo(_storage, _document, out var document, out var caret))
            return;

        _document = document;
        _caret = caret;
        EnforceNextUndoNew();
    }

    public void Redo()
    {
        if (!_undoRedoManager.TryRedo(_storage, _document, out var document, out var caret))
            return;

        _document = document;
        _caret = caret;
        EnforceNextUndoNew();
    }


    // Undo and redo management
    private void RecordInsert(ReadOnlySpan<char> inserted, ReadOnlySpan<FormatPiece> formats)
    {
        _undoRedoManager.Insert(_caret, inserted, formats, ConsumeForceNewRecord());
    }
    
    private ReadOnlySpan<char> RecordDelete()
    {
        var slice = _storage.Slice(_caret.Left, Math.Max(_caret.Length, 1));
        var deletedText = slice.GetTextSpan();
        using var deletedFormats = FlattenFormatPieces(slice);
        _undoRedoManager.Delete(_caret, deletedText, deletedFormats.AsSpan(), ConsumeForceNewRecord());
        return deletedText;
    }
    
    private ReadOnlySpan<char> RecordBackspace()
    {
        var slice = _caret.Length == 0 
            ? _storage.Slice(_caret.Left - 1, 1)
            : _storage.Slice(_caret.Left, _caret.Length);
        var backspacedText = slice.GetTextSpan();
        using var backspacedFormats = FlattenFormatPieces(slice);
        _undoRedoManager.Backspace(_caret, backspacedText, backspacedFormats.AsSpan(), ConsumeForceNewRecord());
        return backspacedText;
    }
    
    private bool ConsumeForceNewRecord()
    {
        if (!_newRecordForced)
            return false;

        _newRecordForced = false;
        return true;
    }
    
    private void EnforceNextUndoNew()
    {
        _newRecordForced = true;
    }


    [MustDisposeResource]
    private static RentedList<FormatPiece> FlattenFormatPieces(in SourceRef source)
        => FlattenFormatPieces(source.EnumerateFormatPieces());

    [MustDisposeResource]
    private static RentedList<FormatPiece> FlattenFormatPieces(FormatTree.NodeEnumerator enumerator)
    {
        var rented = new RentedList<FormatPiece>(8);
        using (enumerator)
        {
            foreach (var piece in enumerator)
                rented.Add(piece);
        }
        return rented;
    }
}