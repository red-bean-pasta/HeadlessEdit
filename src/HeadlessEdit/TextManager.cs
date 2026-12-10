using System.Buffers;
using System.Runtime.InteropServices;
using HeadlessEdit.Compositing.Contracts;
using HeadlessEdit.Editing;
using HeadlessEdit.Formatting;
using HeadlessEdit.Storage.WeightedTree;
using HeadlessEdit.TextSegmentation;
using HeadlessEdit.Utils;
using JetBrains.Annotations;

namespace HeadlessEdit;

/// <summary>
/// Manages editing state (caret, selection, undo/redo history, and locale) and editing transactions
/// over an owned or caller-provided <see cref="SourceBuffer"/>.
/// </summary>
public class TextManager
{
    private readonly SourceBuffer _storage;
    private Caret _caret;
    private bool _newRecordForced;
    private readonly RecordManager _undoRedoManager;

    /// <summary>
    /// Returns a read-only snapshot view of the stored text and formatting for inspection and serialization.
    /// </summary>
    public SourceRef Content => _storage[..];

    /// <summary>The locale used for text segmentation. An empty string selects the ICU root locale.</summary>
    public string Locale { get; private set; }
    public Caret Caret => _caret;

    /// <summary>
    /// Raised once after an editing transaction updates text, formatting, or locale.
    /// </summary>
    public event Action<TextManagerChange>? Changed;


    public TextManager(
        int undoStackSize = 256,
        string? locale = null)
        : this(new SourceBuffer(), undoStackSize, locale)
    { }

    public TextManager(
        string text,
        FormatTree format,
        int undoStackSize = 256,
        string? locale = null)
        : this(new SourceBuffer(text, format), undoStackSize, locale)
    { }

    public TextManager(
        SourceBuffer storage,
        int undoStackSize = 256,
        string? locale = null)
    {
        ArgumentNullException.ThrowIfNull(storage);

        _storage = storage;
        _caret = new Caret(storage.Length, 0);
        _undoRedoManager = new RecordManager(undoStackSize);
        Locale = IcuBreakIterator.ResolveLocale(locale);
    }


    /// <summary>
    /// Compacts the backing text storage while preserving the caret and undo/redo history.
    /// Raises no change events.
    /// </summary>
    /// <remarks>Compacting fragmented storage copies the full document text.</remarks>
    public void Compact() => _storage.Compact();

    public void ChangeLocale(string newLocale)
    {
        ArgumentNullException.ThrowIfNull(newLocale);
        Locale = newLocale;
        Changed?.Invoke(new(Locale: newLocale));
    }

    private void ValidateCaretBounds()
    {
        if (_caret.Left < 0 || _caret.Right > _storage.Length)
            throw new InvalidOperationException(
                $"Caret [{_caret.Left}, {_caret.Right}) is outside SourceBuffer bounds [0, {_storage.Length}].");
    }


    // Caret management
    /// <summary>
    /// Sets the caret anchor at <paramref name="start"/> with a non-negative selection <paramref name="length"/>
    /// extending left (<paramref name="toLeft"/> is <see langword="true"/>) or right (<paramref name="toLeft"/> is <see langword="false"/>),
    /// snapping to ICU extended grapheme cluster boundaries by default.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">
    /// Thrown when <paramref name="start"/> is outside <c>[0, Content.Length]</c>, <paramref name="length"/> is negative,
    /// or the resulting selection end falls outside <c>[0, Content.Length]</c>.
    /// </exception>
    public void UpdateCaret(
        int start,
        int length,
        bool toLeft,
        bool snapToGrapheme = true)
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
            OnCaretMoved(GraphemeBoundaryHelper.SnapToBoundary(_storage, start, Locale, toEnd: false), 0);
            return;
        }

        var rawLeft = toLeft ? start - length : start;
        var rawRight = toLeft ? start : start + length;
        var snappedLeft = GraphemeBoundaryHelper.SnapToBoundary(_storage, rawLeft, Locale, toEnd: false);
        var snappedRight = GraphemeBoundaryHelper.SnapToBoundary(_storage, rawRight, Locale, toEnd: true);
        var snappedLength = snappedRight - snappedLeft;
        var snappedStart = toLeft ? snappedRight : snappedLeft;
        OnCaretMoved(snappedStart, toLeft ? -snappedLength : snappedLength);
    }

    public void ExtendCaretLeft()
    {
        ValidateCaretBounds();
        if (_caret.End <= 0)
            return;

        var prevEnd = GraphemeBoundaryHelper.FindPreviousBoundary(_storage, _caret.End, Locale);
        OnCaretMoved(_caret.Start, prevEnd - _caret.Start);
    }

    public void ExtendCaretRight()
    {
        ValidateCaretBounds();
        if (_caret.End >= _storage.Length)
            return;

        var nextEnd = GraphemeBoundaryHelper.FindNextBoundary(_storage, _caret.End, Locale);
        OnCaretMoved(_caret.Start, nextEnd - _caret.Start);
    }

    public void MoveCaretLeft()
    {
        ValidateCaretBounds();
        if (_caret.Length > 0)
        {
            OnCaretMoved(_caret.Left, 0);
            return;
        }

        if (_caret.Start <= 0)
            return;

        OnCaretMoved(GraphemeBoundaryHelper.FindPreviousBoundary(_storage, _caret.Start, Locale), 0);
    }

    public void MoveCaretRight()
    {
        ValidateCaretBounds();
        if (_caret.Length > 0)
        {
            OnCaretMoved(_caret.Right, 0);
            return;
        }

        if (_caret.Start >= _storage.Length)
            return;

        OnCaretMoved(GraphemeBoundaryHelper.FindNextBoundary(_storage, _caret.Start, Locale), 0);
    }

    private void OnCaretMoved(int start, int selection)
    {
        _caret = new Caret(start, selection);
        EnforceNextUndoNew();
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
        ValidateCaretBounds();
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
        ValidateCaretBounds();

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

        var start = _caret.Left;
        var format = _storage.Insert(start, text);

        var formatPiece = new FormatPiece(format, text.Length);
        var formatSpan = MemoryMarshal.CreateReadOnlySpan(ref formatPiece, 1);
        var caretAfter = new Caret(start + text.Length, 0);
        RecordInsert(caretAfter, text, formatSpan);

        _caret = caretAfter;
        Changed?.Invoke(new(InsertedText: new Slice(start, text.Length)));
    }

    /// <summary>
    /// Inserts <paramref name="text"/> with explicit per-span <paramref name="formats"/>,
    /// replacing any active selection atomically.
    /// </summary>
    public void Insert(ReadOnlySpan<char> text, ReadOnlySpan<FormatPiece> formats)
    {
        ValidateCaretBounds();

        if (_caret.Length > 0)
        {
            ReplaceSelection(text, formats);
            return;
        }

        var start = _caret.Left;
        _storage.Insert(start, text, formats);
        if (text.IsEmpty)
            return;

        var caretAfter = new Caret(start + text.Length, 0);
        RecordInsert(caretAfter, text, formats);

        _caret = caretAfter;
        Changed?.Invoke(new(InsertedText: new Slice(start, text.Length)));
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

            // Validate and replace storage atomically before mutating undo history or _caret.
            _storage.Replace(start, removedLength, text, formats);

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
            Changed?.Invoke(new(
                RemovedText: new Slice(start, removedLength),
                InsertedText: text.IsEmpty ? null : new Slice(start, text.Length)));
        }
        finally
        {
            ArrayPool<char>.Shared.Return(rentedDeleted, clearArray: true);
        }
    }

    public void Delete()
    {
        ValidateCaretBounds();
        if (_storage.Length - _caret.Left < 1)
            return;

        var removePos = _caret.Left;
        var removeLength = _caret.Length > 0
            ? _caret.Length
            : GraphemeBoundaryHelper.FindNextBoundary(_storage, removePos, Locale) - removePos;
        RemoveRange(removePos, removeLength, isBackspace: false);
    }

    public void Backspace()
    {
        ValidateCaretBounds();
        if (_caret.Length > 0)
        {
            Delete();
            return;
        }

        if (_caret.Left <= 0)
            return;

        var prevBoundary = GraphemeBoundaryHelper.FindPreviousBoundary(_storage, _caret.Left, Locale);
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

            var forceNewRecord = ConsumeForceNewRecord();
            var caretAfter = new Caret(removePos, 0);
            if (isBackspace)
                _undoRedoManager.Backspace(_caret, caretAfter, removed, deletedFormats.AsSpan(), forceNewRecord);
            else
                _undoRedoManager.Delete(_caret, caretAfter, removed, deletedFormats.AsSpan(), forceNewRecord);

            _caret = caretAfter;
            Changed?.Invoke(new(RemovedText: new Slice(removePos, removeLength)));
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

        var forceNewRecord = ConsumeForceNewRecord();
        var caretAfter = new Caret(removePos, 0);
        if (isBackspace)
            _undoRedoManager.Backspace(_caret, caretAfter, removed, formatSpan, forceNewRecord);
        else
            _undoRedoManager.Delete(_caret, caretAfter, removed, formatSpan, forceNewRecord);

        _caret = caretAfter;
        Changed?.Invoke(new(RemovedText: new Slice(removePos, 1)));
    }

    public void Move(int dest)
    {
        ValidateCaretBounds();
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
            _storage.Insert(adjustedDest, movedText, movedFormats.AsSpan());

            // Preserve both moved range and original selection direction.
            var movedStart = adjustedDest + (originalCaret.Start - originalCaret.Left);
            var movedCaret = new Caret(movedStart, originalCaret.Selection);
            _undoRedoManager.Move(originalCaret, movedCaret, adjustedDest, movedText, movedFormats.AsSpan());

            _caret = movedCaret;
            EnforceNextUndoNew();
            Changed?.Invoke(new(
                RemovedText: new Slice(originalCaret.Left, movedLength),
                InsertedText: new Slice(adjustedDest, movedLength)));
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
        ValidateCaretBounds();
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
        ValidateCaretBounds();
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
        ValidateCaretBounds();
        ArgumentNullException.ThrowIfNull(format);
        if (_caret.Length > 0)
        {
            Format(format);
            return;
        }

        if (!TextRangeResolver.TryFindWordAt(_storage, _caret.Left, Locale, preferLeft, out var wordRange))
            return;

        ApplyFormatCore(wordRange.Start, wordRange.Length, format, _caret);
    }

    /// <summary>
    /// Formats the active selection if non-empty, or otherwise the clause touching the caret
    /// (excluding outer whitespace and clause-ending punctuation), as a standalone undoable step.
    /// </summary>
    public void FormatSelectionOrClause(IFormat format)
    {
        ValidateCaretBounds();
        ArgumentNullException.ThrowIfNull(format);
        if (_caret.Length > 0)
        {
            Format(format);
            return;
        }

        if (!TextRangeResolver.TryFindClauseAt(_storage, _caret.Left, Locale, out var clauseRange))
            return;

        ApplyFormatCore(clauseRange.Start, clauseRange.Length, format, _caret);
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
        _undoRedoManager.ChangeFormat(caretBefore, caretBefore, start, length, previousFormats.AsSpan(), format);

        EnforceNextUndoNew();
        Changed?.Invoke(new(ChangedFormat: new Slice(start, length)));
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
        ValidateCaretBounds();
        if (!_undoRedoManager.TryUndo(_storage, out var change))
            return;

        ApplyUndoRedoResult(change);
    }

    public void Redo()
    {
        ValidateCaretBounds();
        if (!_undoRedoManager.TryRedo(_storage, out var change))
            return;

        ApplyUndoRedoResult(change);
    }

    private void ApplyUndoRedoResult(TextChange change)
    {
        if (change.CaretAfter is { } caret)
            _caret = caret;
        else
            AssertException.ThrowIf(
                _caret.Left < 0 || _caret.Right > _storage.Length,
                "Caret is outside storage bounds after caret-free undo/redo.");
        EnforceNextUndoNew();
        Changed?.Invoke(new(change.RemovedText, change.InsertedText, change.ChangedFormat));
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
