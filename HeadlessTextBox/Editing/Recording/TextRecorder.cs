using System.Diagnostics;
using HeadlessTextBox.Storage;
using HeadlessTextBox.Utils;

namespace HeadlessTextBox.Editing.Recording;

public class TextRecorder
{
    private readonly TextRefBuffer _refBuffer = new();
    private readonly TextBuffer _textBuffer = new();

    
    public AddBuffer<TextBufferRef>.ChunkEnumerator EnumerateRefChunks(int start, int length, bool reverse = false)
        => _refBuffer.EnumerateChunks(start, length, reverse);

    internal Slice? GetSourceSlice(TextUnit unit, bool removed)
    {
        if (unit.Count == 0)
        {
            AssertException.ThrowIf(unit.Length != 0, "Empty text unit has a nonzero length.");
            return null;
        }

        var start = 0;
        var length = 0;
        foreach (var chunk in EnumerateRefChunks(unit.Start, unit.Count))
        {
            foreach (var reference in chunk)
            {
                if (length == 0)
                    start = reference.Position;

                // Consecutive deletes touch the cut left by the preceding delete.
                // Consecutive inserts touch or extend the span already inserted.
                var contiguous = removed
                    ? reference.Position <= start && start <= reference.Position + reference.Length
                    : start <= reference.Position && reference.Position <= start + length;
                AssertException.ThrowIf(!contiguous || reference.Length <= 0, "Text unit must describe one contiguous edit.");

                start = Math.Min(start, reference.Position);
                length += reference.Length;
            }
        }

        AssertException.ThrowIf(length != unit.Length, "Text unit length does not match its references.");
        return new Slice(start, length);
    }

    // Each TextBufferRef is guaranteed single-chunk by _textBuffer.Append and CheckIfExtendable.
    public ReadOnlySpan<char> GetChars(int start, int length) => _textBuffer.GetSpan(start, length);
    

    public (TextUnit Removed, TextUnit Inserted) GetNewUnits()
    {
        TextUnit removed; TextUnit inserted;
        removed = inserted = new TextUnit(_refBuffer.Length, 0, 0);
        return (removed, inserted);
    }
    
    
    public TextUnit ExtendInsert(
        Caret caretBefore,
        ReadOnlySpan<char> textInserted, 
        TextUnit insertUnit)
    {
        return ExtendUnit(caretBefore, textInserted, insertUnit);
    }
    
    public TextUnit ExtendDelete(
        Caret caretBefore,
        ReadOnlySpan<char> textDeleted, 
        TextUnit deleteUnit)
    {
        return ExtendUnit(caretBefore, textDeleted, deleteUnit);
    }
    
    // For backspace, ref can't be extended, because _textBuffer is append-only.
    // For example:
    //  Backspace 'f', 'e' and 'd' from "abcdef"
    //  Buffer will be "fed"
    //  Simply extend buffer will undo to "abcfed"
    public TextUnit ExtendBackspace(
        Caret caretBefore,
        ReadOnlySpan<char> textRemoved, 
        TextUnit backspaceUnit)
    {
        if (backspaceUnit.Count > 0)
            Debug.Assert(backspaceUnit.Start + backspaceUnit.Count == _refBuffer.Length);

        var (addStart, addLength) = _textBuffer.Append(textRemoved);
        
        var position = caretBefore.Length > 0 ? caretBefore.Left : caretBefore.Start - textRemoved.Length;
        AssertException.ThrowIf(position < 0, "Backspace position cannot be negative.");
        var (refStart, refCount) = _refBuffer.Append(new TextBufferRef(position, addStart, addLength));

        if (backspaceUnit.Count <= 0)
        {
            Debug.Assert(backspaceUnit.Length == 0);
            return new TextUnit(refStart, refCount, addLength);
        }
        
        return backspaceUnit with
        {
            Count = backspaceUnit.Count + refCount,
            Length = backspaceUnit.Length + addLength
        };
    }
    
    
    public void Prune(TextUnit baseUnit)
    {
        var firstRefIndex = baseUnit.Start;
        AssertException.ThrowIf(firstRefIndex > _refBuffer.Length, "TextUnit start exceeds TextRefBuffer length.");
        if (firstRefIndex == _refBuffer.Length)
        {
            _refBuffer.Prune(_refBuffer.Length);
            _textBuffer.Prune(_textBuffer.Length);
            return;
        }

        var firstCharIndex = _refBuffer.GetSpan(firstRefIndex, 1)[0].Start;
        _refBuffer.Prune(firstRefIndex);
        _textBuffer.Prune(firstCharIndex);
    }
    

    private TextUnit ExtendUnit(
        Caret caretBefore,
        ReadOnlySpan<char> text, 
        TextUnit unit)
    {
        if (unit.Count > 0)
            Debug.Assert(unit.Start + unit.Count == _refBuffer.Length);
        
        var (addStart, addLength) = _textBuffer.Append(text);
        
        if (unit.Count > 0 && CheckIfExtendable(caretBefore, addStart, addLength))
        {
            _refBuffer.ExtendLastRef(text.Length);
            return unit with { Length = unit.Length + addLength };
        }
    
        var position = caretBefore.Left;
        var (refStart, refCount) = _refBuffer.Append(new TextBufferRef(position, addStart, addLength));

        if (unit.Count <= 0)
        {
            Debug.Assert(unit.Length == 0);
            return new TextUnit(refStart, refCount, addLength);
        }
        
        return unit with
        {
            Count = unit.Count + refCount,
            Length = unit.Length + addLength
        };
    }

    private bool CheckIfExtendable(Caret caret, int addStart, int addLength)
    {
        var last = _refBuffer.LastRef;
        if (last.Position + last.Length != caret.Left)
            return false;
        if (last.Start + last.Length != addStart)
            return false;
        if (!_textBuffer.IsContiguous(last.Start, last.Length + addLength))
            return false;
        return true;
    }
}