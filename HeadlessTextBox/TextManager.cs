using System.Buffers;
using System.Numerics;
using System.Runtime.InteropServices;
using HeadlessTextBox.Compositing.Contracts;
using HeadlessTextBox.Editing;
using HeadlessTextBox.Formatting;
using HeadlessTextBox.Positioning;
using HeadlessTextBox.Positioning.WordBreaking;
using HeadlessTextBox.Storage.WeightedTree;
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
    public Caret Caret => _caret;
    // White-box test seam: mutating _storage directly would desync _document, _caret, and _undoRedoManager.
    internal SourceBuffer Storage => _storage;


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
        FloatValidation.ThrowIfNegativeOrNotFinite(width, nameof(width));

        _storage = new SourceBuffer(text, format);
        _caret = new Caret(text.Length, 0);
        _undoRedoManager = new RecordManager(undoStackSize);

        Width = width;
        Locale = locale ?? new Locale();
        _document = Document.Build(width, _storage, Locale);
    }

    
    public Document.DocumentGlyphEnumerable EnumerateVisualGlyphs(float startHeight, float spanHeight)
        => _document.SliceEnumerateVisualGlyphs(startHeight, spanHeight);
    

    // Whole doc level change
    public void Resize(float newWidth)
    {
        FloatValidation.ThrowIfNegativeOrNotFinite(newWidth, nameof(newWidth));

        Width = newWidth;
        _document = Document.Build(newWidth, _storage, Locale);
    }

    public void ChangeLocale(Locale newLocale)
    {
        ArgumentNullException.ThrowIfNull(newLocale);

        Locale = newLocale;
        _document = Document.Build(Width, _storage, Locale);
    }


    // Caret management
    public int GetIndexAt(float x, float y) => VisualGlyphQuery.GetIndexAt(_document, _storage, Locale, x, y);

    public int GetIndexAt(Vector2 position) => GetIndexAt(position.X, position.Y);

    public TextRect GetCharRect(int charIndex) => VisualGlyphQuery.GetCharRect(_document, charIndex);

    public VisualGlyphQuery.SelectionRectEnumerable GetSelectionRects()
        => VisualGlyphQuery.GetSelectionRects(_document, _caret.Left, _caret.Length);

    public VisualGlyphQuery.SelectionRectEnumerable GetSelectionRects(int start, int length)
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

    /// <summary>
    /// Sets the caret anchor at <paramref name="start"/> with a non-negative selection <paramref name="length"/>
    /// extending left (<paramref name="toLeft"/> is <see langword="true"/>) or right (<see langword="false"/>),
    /// snapping to ICU extended grapheme cluster boundaries by default.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">
    /// Thrown when <paramref name="start"/> is outside <c>[0, Length]</c>, <paramref name="length"/> is negative,
    /// or the resulting selection end falls outside <c>[0, Length]</c>.
    /// </exception>
    public void UpdateCaret(int start, int length, bool toLeft, bool snapToGrapheme = true)
    {
        if (start < 0 || start > _storage.Length)
            throw new ArgumentOutOfRangeException(nameof(start));
        // Subtract from _storage.Length rather than adding start + length to avoid int overflow;
        // reject negative length explicitly so it cannot silently flip selection direction.
        if (length < 0 || (toLeft ? length > start : length > _storage.Length - start))
            throw new ArgumentOutOfRangeException(nameof(length));

        if (!snapToGrapheme || _storage.Length == 0)
        {
            OnCaretMoved(start, toLeft ? -length : length);
            return;
        }

        if (length == 0)
        {
            OnCaretMoved(SnapToGrapheme(start, toEnd: false), 0);
            return;
        }

        var rawLeft = toLeft ? start - length : start;
        var rawRight = toLeft ? start : start + length;
        var snappedLeft = SnapToGrapheme(rawLeft, toEnd: false);
        var snappedRight = SnapToGrapheme(rawRight, toEnd: true);
        var snappedLength = snappedRight - snappedLeft;
        var snappedStart = toLeft ? snappedRight : snappedLeft;
        OnCaretMoved(snappedStart, toLeft ? -snappedLength : snappedLength);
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

        var prevEnd = FindAdjacentGrapheme(_caret.End, forward: false);
        OnCaretMoved(_caret.Start, prevEnd - _caret.Start);
    }

    public void ExtendCaretRight()
    {
        if (_caret.End >= _storage.Length)
            return;

        var nextEnd = FindAdjacentGrapheme(_caret.End, forward: true);
        OnCaretMoved(_caret.Start, nextEnd - _caret.Start);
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

        OnCaretMoved(FindAdjacentGrapheme(_caret.Start, forward: false), 0);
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
        
        OnCaretMoved(FindAdjacentGrapheme(_caret.Start, forward: true), 0);
    }
    
    private void OnCaretMoved(int start, int selection)
    {
        _caret = new Caret(start, selection);
        EnforceNextUndoNew();
    }

    private int FindAdjacentGrapheme(int docIndex, bool forward)
    {
        var paraRange = _document.FindParagraphRange(forward ? docIndex : docIndex - 1);
        var rented = ArrayPool<char>.Shared.Rent(paraRange.Length);
        try
        {
            var paraText = rented.AsSpan(0, paraRange.Length);
            _storage.CopyTextTo(paraRange.Start, paraRange.Length, paraText);
            var iterator = CharacterBreakerManager.GetOrCreateForCurrentThread(Locale);
            var localOffset = forward
                ? iterator.Following(paraText, docIndex - paraRange.Start)
                : iterator.Preceding(paraText, docIndex - paraRange.Start);
            return paraRange.Start + localOffset;
        }
        finally
        {
            ArrayPool<char>.Shared.Return(rented, clearArray: true);
        }
    }

    private int SnapToGrapheme(int docIndex, bool toEnd)
    {
        if (docIndex == 0 || docIndex == _storage.Length)
            return docIndex;

        var paraRange = _document.FindParagraphRange(docIndex);
        if (docIndex == paraRange.Start)
            return docIndex;

        var rented = ArrayPool<char>.Shared.Rent(paraRange.Length);
        try
        {
            var paraText = rented.AsSpan(0, paraRange.Length);
            _storage.CopyTextTo(paraRange.Start, paraRange.Length, paraText);
            var iterator = CharacterBreakerManager.GetOrCreateForCurrentThread(Locale);
            return paraRange.Start + iterator.SnapToBoundary(paraText, docIndex - paraRange.Start, toEnd);
        }
        finally
        {
            ArrayPool<char>.Shared.Return(rented, clearArray: true);
        }
    }
    
    
    // Text manipulation
    /// <summary>
    /// Inserts <paramref name="character"/> with the explicit <paramref name="format"/>,
    /// replacing any active selection atomically.
    /// </summary>
    public void Insert(char character, IFormat format)
    {
        ReadOnlySpan<char> span = stackalloc char[] { character };
        Insert(span, format);
    }

    /// <summary>
    /// Inserts <paramref name="text"/> with the explicit <paramref name="format"/>,
    /// replacing any active selection atomically.
    /// </summary>
    public void Insert(ReadOnlySpan<char> text, IFormat format)
    {
        ArgumentNullException.ThrowIfNull(format);

        if (text.IsEmpty)
        {
            Insert(text, ReadOnlySpan<FormatPiece>.Empty);
            return;
        }

        var piece = new FormatPiece(format, text.Length);
        Insert(text, MemoryMarshal.CreateReadOnlySpan(ref piece, 1));
    }

    /// <summary>
    /// Inserts <paramref name="character"/> inheriting format from surrounding text (or the leading
    /// format of any active selection being replaced), using <paramref name="fallbackFormat"/> only
    /// when the document is empty.
    /// </summary>
    /// <remarks>
    /// <paramref name="fallbackFormat"/> may be <see langword="null"/> at runtime if the caller knows
    /// the document is non-empty, though the non-nullable parameter signature surfaces nullability warnings
    /// to callers.
    /// </remarks>
    /// <exception cref="InvalidOperationException">
    /// Thrown when the document is empty (with no active selection) and <paramref name="fallbackFormat"/> is <see langword="null"/>.
    /// </exception>
    public void InsertInherit(char character, IFormat fallbackFormat)
    {
        ReadOnlySpan<char> span = stackalloc char[] { character };
        InsertInherit(span, fallbackFormat);
    }

    /// <summary>
    /// Inserts <paramref name="text"/> inheriting format from surrounding text (or the leading
    /// format of any active selection being replaced), using <paramref name="fallbackFormat"/> only
    /// when the document is empty.
    /// </summary>
    /// <remarks>
    /// <paramref name="fallbackFormat"/> may be <see langword="null"/> at runtime if the caller knows
    /// the document is non-empty, though the non-nullable parameter signature surfaces nullability warnings
    /// to callers.
    /// </remarks>
    /// <exception cref="InvalidOperationException">
    /// Thrown when the document is empty (with no active selection) and <paramref name="fallbackFormat"/> is <see langword="null"/>.
    /// </exception>
    public void InsertInherit(ReadOnlySpan<char> text, IFormat fallbackFormat)
    {
        if (_caret.Length > 0)
        {
            if (text.IsEmpty)
            {
                ReplaceSelection(text, ReadOnlySpan<FormatPiece>.Empty);
                return;
            }

            // Preserve the leading format of the replaced selection (both partial and full-document).
            var hasFormat = _storage.TryGetFormatAt(_caret.Left, out var leadingFormat);
            AssertException.ThrowIf(!hasFormat || leadingFormat is null, "Active selection is missing format.");
            Insert(text, leadingFormat!);
            return;
        }

        if (text.IsEmpty)
            return;

        if (_storage.Length == 0)
        {
            if (fallbackFormat is null)
                throw new InvalidOperationException(
                    "Cannot inherit format when inserting into an empty document because fallbackFormat is null. " +
                    "Pass a non-null fallbackFormat to InsertInherit, or call Insert(text, format) for the initial text.");

            Insert(text, fallbackFormat);
            return;
        }

        var format = _storage.Insert(_caret.Left, text);
        _document = _document.Insert(_caret.Left, text.Length, _storage);

        var formatPiece = new FormatPiece(format, text.Length);
        var formatSpan = MemoryMarshal.CreateReadOnlySpan(ref formatPiece, 1);
        var caretAfter = new Caret(_caret.Left + text.Length, 0);
        RecordInsert(caretAfter, text, formatSpan);

        _caret = caretAfter;
    }

    /// <summary>
    /// Inserts <paramref name="text"/> with explicit per-span <paramref name="formats"/>,
    /// replacing any active selection atomically.
    /// </summary>
    public void Insert(ReadOnlySpan<char> text, ReadOnlySpan<FormatPiece> formats)
    {
        if (_caret.Length > 0)
        {
            ReplaceSelection(text, formats);
            return;
        }

        _storage.Insert(_caret.Left, text, formats);
        if (text.IsEmpty)
            return;

        _document = _document.Insert(_caret.Left, text.Length, _storage);

        var caretAfter = new Caret(_caret.Left + text.Length, 0);
        RecordInsert(caretAfter, text, formats);

        _caret = caretAfter;
    }

    private void ReplaceSelection(ReadOnlySpan<char> text, ReadOnlySpan<FormatPiece> formats)
    {
        var start = _caret.Left;
        var removedLength = _caret.Length;
        var rentedDeleted = ArrayPool<char>.Shared.Rent(removedLength);
        try
        {
            var deletedText = rentedDeleted.AsSpan(0, removedLength);
            _storage.CopyTextTo(start, removedLength, deletedText);
            using var deletedFormats = FlattenFormatPieces(
                _storage.SliceEnumerateFormatPieces(start, removedLength));

            // Validate and replace storage atomically before mutating _document,
            // undo history, or _caret. Document.Remove runs in onAfterRemove while
            // _storage holds the exact post-remove, pre-insert state.
            _storage.Replace(
                start,
                removedLength,
                text,
                formats,
                (Manager: this, Start: start, Deleted: rentedDeleted, Length: removedLength),
                static s => s.Manager._document = s.Manager._document.Remove(
                    s.Start,
                    s.Deleted.AsSpan(0, s.Length),
                    s.Manager._storage));

            if (!text.IsEmpty)
                _document = _document.Insert(start, text.Length, _storage);

            var forceNewRecord = ConsumeForceNewRecord();
            var caretAfter = new Caret(start + text.Length, 0);
            if (text.IsEmpty)
                _undoRedoManager.Delete(_caret, caretAfter, deletedText, deletedFormats.AsSpan(), forceNewRecord);
            else
                _undoRedoManager.Replace(
                    _caret,
                    caretAfter,
                    deletedText,
                    deletedFormats.AsSpan(),
                    text,
                    formats,
                    forceNewRecord);

            _caret = caretAfter;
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

        var removePos = _caret.Left;
        var removeLength = _caret.Length > 0
            ? _caret.Length
            : FindAdjacentGrapheme(removePos, forward: true) - removePos;
        RemoveRange(removePos, removeLength, isBackspace: false);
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

        var prevBoundary = FindAdjacentGrapheme(_caret.Left, forward: false);
        RemoveRange(prevBoundary, _caret.Left - prevBoundary, isBackspace: true);
    }

    private void RemoveRange(int removePos, int removeLength, bool isBackspace)
    {
        if (removeLength == 1)
        {
            RemoveSingleChar(removePos, isBackspace);
            return;
        }

        var rented = ArrayPool<char>.Shared.Rent(removeLength);
        try
        {
            var removed = rented.AsSpan(0, removeLength);
            _storage.CopyTextTo(removePos, removeLength, removed);
            using var deletedFormats = FlattenFormatPieces(
                _storage.SliceEnumerateFormatPieces(removePos, removeLength));

            _storage.Remove(removePos, removeLength);
            _document = _document.Remove(removePos, removed, _storage);

            var forceNewRecord = ConsumeForceNewRecord();
            var caretAfter = new Caret(removePos, 0);
            if (isBackspace)
                _undoRedoManager.Backspace(_caret, caretAfter, removed, deletedFormats.AsSpan(), forceNewRecord);
            else
                _undoRedoManager.Delete(_caret, caretAfter, removed, deletedFormats.AsSpan(), forceNewRecord);

            _caret = caretAfter;
        }
        finally
        {
            ArrayPool<char>.Shared.Return(rented, clearArray: true);
        }
    }

    private void RemoveSingleChar(int removePos, bool isBackspace)
    {
        Span<char> removed = stackalloc char[1];
        _storage.CopyTextTo(removePos, 1, removed);
        var hasFormat = _storage.TryGetFormatAt(removePos, out var format);
        AssertException.ThrowIf(!hasFormat || format is null, "Deleted character is missing format.");

        var formatPiece = new FormatPiece(format!, 1);
        var formatSpan = MemoryMarshal.CreateReadOnlySpan(ref formatPiece, 1);

        _storage.Remove(removePos, 1);
        _document = _document.Remove(removePos, removed, _storage);

        var forceNewRecord = ConsumeForceNewRecord();
        var caretAfter = new Caret(removePos, 0);
        if (isBackspace)
            _undoRedoManager.Backspace(_caret, caretAfter, removed, formatSpan, forceNewRecord);
        else
            _undoRedoManager.Delete(_caret, caretAfter, removed, formatSpan, forceNewRecord);

        _caret = caretAfter;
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

            _storage.Remove(originalCaret.Left, movedLength);
            _document = _document.Remove(originalCaret.Left, movedText, _storage);

            _storage.Insert(adjustedDest, movedText, movedFormats.AsSpan());
            _document = _document.Insert(adjustedDest, movedLength, _storage);

            // Preserve both moved range and original selection direction.
            var movedStart = adjustedDest + (originalCaret.Start - originalCaret.Left);
            var movedCaret = new Caret(movedStart, originalCaret.Selection);
            _undoRedoManager.Move(originalCaret, movedCaret, adjustedDest, movedText, movedFormats.AsSpan());

            _caret = movedCaret;
            EnforceNextUndoNew();
        }
        finally
        {
            ArrayPool<char>.Shared.Return(rentedText, clearArray: true);
        }
    }

    /// <summary>
    /// Pastes <paramref name="text"/> as a standalone undoable step with the explicit <paramref name="format"/>.
    /// </summary>
    public void Paste(ReadOnlySpan<char> text, IFormat format)
    {
        EnforceNextUndoNew();
        Insert(text, format);

        EnforceNextUndoNew();
    }

    /// <summary>
    /// Pastes <paramref name="text"/> as a standalone undoable step with explicit per-span <paramref name="formats"/>.
    /// </summary>
    public void Paste(ReadOnlySpan<char> text, ReadOnlySpan<FormatPiece> formats)
    {
        EnforceNextUndoNew();
        Insert(text, formats);

        EnforceNextUndoNew();
    }

    /// <summary>
    /// Paste without formatting: inserts <paramref name="text"/> as a standalone undoable step,
    /// inheriting format from surrounding text (or the leading format of any active selection being
    /// replaced) and using <paramref name="fallbackFormat"/> only when the document is empty.
    /// </summary>
    /// <remarks>
    /// <paramref name="fallbackFormat"/> may be <see langword="null"/> at runtime if the caller knows
    /// the document is non-empty, though the non-nullable parameter signature surfaces nullability warnings
    /// to callers.
    /// </remarks>
    /// <exception cref="InvalidOperationException">
    /// Thrown when the document is empty (with no active selection) and <paramref name="fallbackFormat"/> is <see langword="null"/>.
    /// </exception>
    public void PasteInherit(ReadOnlySpan<char> text, IFormat fallbackFormat)
    {
        EnforceNextUndoNew();
        InsertInherit(text, fallbackFormat);

        EnforceNextUndoNew();
    }


    // Formatting
    /// <summary>
    /// Formats the active caret selection with <paramref name="format"/> as a standalone undoable step.
    /// No-op if the selection is empty or already matches <paramref name="format"/>.
    /// </summary>
    public void Format(IFormat format)
    {
        ArgumentNullException.ThrowIfNull(format);
        if (_caret.Length == 0)
            return;

        ApplyFormatCore(_caret.Left, _caret.Length, format, _caret);
    }

    /// <summary>
    /// Formats [<paramref name="start"/>, <paramref name="start"/> + <paramref name="length"/>) with
    /// <paramref name="format"/> as a standalone undoable step without binding the current caret to undo/redo.
    /// </summary>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="format"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException">
    /// Thrown when <paramref name="start"/> or <paramref name="length"/> is negative or exceeds document bounds.
    /// </exception>
    public void Format(int start, int length, IFormat format)
    {
        ArgumentNullException.ThrowIfNull(format);
        WeightedTreeBounds.ValidateRange(start, length, _storage.Length, nameof(start), nameof(length));
        if (length == 0)
            return;

        ApplyFormatCore(start, length, format, caretBefore: null);
    }

    /// <summary>
    /// Formats the active selection if non-empty, or otherwise the word touching the caret
    /// (using <paramref name="preferLeft"/> when positioned between two adjacent words), as a standalone undoable step.
    /// </summary>
    public void FormatSelectionOrWord(IFormat format, bool preferLeft = true)
    {
        ArgumentNullException.ThrowIfNull(format);
        if (_caret.Length > 0)
        {
            Format(format);
            return;
        }

        if (!TryResolveRangeInCaretParagraph(
                preferLeft,
                static (ReadOnlySpan<char> text, int caret, Locale? locale, bool pref, out Slice resolved)
                    => TextRangeResolver.TryFindWordAt(text, caret, locale, pref, out resolved),
                out var wordRange))
            return;

        ApplyFormatCore(wordRange.Start, wordRange.Length, format, _caret);
    }

    /// <summary>
    /// Formats the active selection if non-empty, or otherwise the clause touching the caret
    /// (excluding outer whitespace and clause-ending punctuation), as a standalone undoable step.
    /// </summary>
    public void FormatSelectionOrClause(IFormat format)
    {
        ArgumentNullException.ThrowIfNull(format);
        if (_caret.Length > 0)
        {
            Format(format);
            return;
        }

        if (!TryResolveRangeInCaretParagraph<byte>(
                0,
                static (ReadOnlySpan<char> text, int caret, Locale? locale, byte _, out Slice resolved)
                    => TextRangeResolver.TryFindClauseAt(text, caret, locale, out resolved),
                out var clauseRange))
            return;

        ApplyFormatCore(clauseRange.Start, clauseRange.Length, format, _caret);
    }

    private delegate bool ParagraphRangeResolver<in TState>(
        ReadOnlySpan<char> paragraphText,
        int caretIndex,
        Locale? locale,
        TState state,
        out Slice range);

    private bool TryResolveRangeInCaretParagraph<TState>(
        TState state,
        ParagraphRangeResolver<TState> resolver,
        out Slice range)
    {
        var caretIndex = _caret.Left;
        var paraRange = _document.FindParagraphRange(caretIndex);
        if (paraRange.Length == 0)
        {
            range = default;
            return false;
        }

        var rented = ArrayPool<char>.Shared.Rent(paraRange.Length);
        try
        {
            var paraText = rented.AsSpan(0, paraRange.Length);
            _storage.CopyTextTo(paraRange.Start, paraRange.Length, paraText);

            if (!resolver(paraText, caretIndex - paraRange.Start, Locale, state, out var localRange))
            {
                range = default;
                return false;
            }

            range = localRange.Offset(paraRange.Start);
            return true;
        }
        finally
        {
            ArrayPool<char>.Shared.Return(rented, clearArray: true);
        }
    }

    private void ApplyFormatCore(int start, int length, IFormat format, Caret? caretBefore)
    {
        if (length == 0)
            return;

        using var previousFormats = FlattenFormatPieces(
            _storage.SliceEnumerateFormatPieces(start, length));
        if (AllPiecesMatchFormat(previousFormats.AsSpan(), format))
            return;

        EnforceNextUndoNew();

        _storage.ChangeFormat(start, length, format);
        _document = _document.UpdateFormat(start, length, _storage);
        _undoRedoManager.ChangeFormat(caretBefore, caretBefore, start, length, previousFormats.AsSpan(), format);

        EnforceNextUndoNew();
    }

    private static bool AllPiecesMatchFormat(ReadOnlySpan<FormatPiece> pieces, IFormat format)
    {
        AssertException.ThrowIf(pieces.IsEmpty, "Formatted slice is missing format pieces.");
        foreach (var piece in pieces)
        {
            if (!piece.Format.Equals(format))
                return false;
        }

        return true;
    }


    public void Undo()
    {
        if (!_undoRedoManager.TryUndo(_storage, _document, out var document, out var caret))
            return;

        ApplyUndoRedoResult(document, caret);
    }

    public void Redo()
    {
        if (!_undoRedoManager.TryRedo(_storage, _document, out var document, out var caret))
            return;

        ApplyUndoRedoResult(document, caret);
    }

    private void ApplyUndoRedoResult(Document document, Caret? caret)
    {
        _document = document;
        if (caret.HasValue)
            _caret = caret.Value;
        else
            AssertException.ThrowIf(
                _caret.Left < 0 || _caret.Right > _storage.Length,
                "Caret is outside storage bounds after caret-free undo/redo.");
        EnforceNextUndoNew();
    }


    // Undo and redo management
    private void RecordInsert(Caret caretAfter, ReadOnlySpan<char> inserted, ReadOnlySpan<FormatPiece> formats)
    {
        _undoRedoManager.Insert(_caret, caretAfter, inserted, formats, ConsumeForceNewRecord());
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
    private static RentedList<FormatPiece> FlattenFormatPieces(FormatTree.NodeEnumerator enumerator)
    {
        var rented = new RentedList<FormatPiece>(8);
        // Use explicit try/finally rather than `using (enumerator)` so the value-type ref struct is not copied before disposal.
        try
        {
            while (enumerator.MoveNext())
                rented.Add(enumerator.Current);
        }
        finally
        {
            enumerator.Dispose();
        }
        return rented;
    }
}