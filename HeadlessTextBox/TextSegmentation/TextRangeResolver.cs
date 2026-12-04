using System.Buffers;
using System.Text;
using HeadlessTextBox.Compositing.Contracts;
using HeadlessTextBox.Storage.WeightedTree;
using HeadlessTextBox.Utils;
using Icu;

namespace HeadlessTextBox.TextSegmentation;

/// <summary>
/// Resolves word and clause character ranges touching a caret position within a text span or hard-line slice.
/// </summary>
public static unsafe class TextRangeResolver
{
    public static bool TryFindWordAt(
        SourceBuffer source,
        int caretIndex,
        Locale? locale,
        bool preferLeft,
        out Slice wordRange)
    {
        ArgumentNullException.ThrowIfNull(source);
        WeightedTreeBounds.ValidateIndex(caretIndex, source.Length, nameof(caretIndex));

        var lineRange = FindHardLineRange(source, caretIndex);
        if (lineRange.Length == 0)
        {
            wordRange = default;
            return false;
        }

        var lineText = GetHardLineSpan(source, lineRange, out var rented);
        try
        {
            if (!TryFindWordAt(lineText, caretIndex - lineRange.Start, locale, preferLeft, out var localRange))
            {
                wordRange = default;
                return false;
            }

            wordRange = localRange.Offset(lineRange.Start);
            return true;
        }
        finally
        {
            if (rented is not null)
                ArrayPool<char>.Shared.Return(rented, clearArray: true);
        }
    }

    public static bool TryFindClauseAt(
        SourceBuffer source,
        int caretIndex,
        Locale? locale,
        out Slice clauseRange)
    {
        ArgumentNullException.ThrowIfNull(source);
        WeightedTreeBounds.ValidateIndex(caretIndex, source.Length, nameof(caretIndex));

        var lineRange = FindHardLineRange(source, caretIndex);
        if (lineRange.Length == 0)
        {
            clauseRange = default;
            return false;
        }

        var lineText = GetHardLineSpan(source, lineRange, out var rented);
        try
        {
            if (!TryFindClauseAt(lineText, caretIndex - lineRange.Start, locale, out var localRange))
            {
                clauseRange = default;
                return false;
            }

            clauseRange = localRange.Offset(lineRange.Start);
            return true;
        }
        finally
        {
            if (rented is not null)
                ArrayPool<char>.Shared.Return(rented, clearArray: true);
        }
    }

    internal static ReadOnlySpan<char> GetHardLineSpan(SourceBuffer source, Slice lineRange, out char[]? rented)
    {
        if (source.TryGetContiguousText(lineRange.Start, lineRange.Length, out var contiguous))
        {
            rented = null;
            return contiguous;
        }

        var buffer = ArrayPool<char>.Shared.Rent(lineRange.Length);
        try
        {
            var lineText = buffer.AsSpan(0, lineRange.Length);
            source.CopyTextTo(lineRange.Start, lineRange.Length, lineText);
            rented = buffer;
            return lineText;
        }
        catch
        {
            ArrayPool<char>.Shared.Return(buffer, clearArray: true);
            throw;
        }
    }

    internal static Slice FindHardLineRange(SourceBuffer source, int caretIndex)
    {
        if (source.Length == 0)
            return default;

        var lineStart = FindHardLineStart(source, caretIndex);
        var lineEnd = FindHardLineEnd(source, caretIndex);
        return new Slice(lineStart, lineEnd - lineStart);
    }

    private static int FindHardLineStart(SourceBuffer source, int caretIndex)
    {
        var scanPos = caretIndex;
        if (scanPos > 0 && scanPos < source.Length)
        {
            Span<char> pair = stackalloc char[2];
            source.CopyTextTo(scanPos - 1, 2, pair);
            if (pair[0] == '\r' && pair[1] == '\n')
                scanPos--;
        }

        Span<char> chunk = stackalloc char[256];
        while (scanPos > 0)
        {
            var chunkLength = Math.Min(scanPos, chunk.Length);
            var chunkStart = scanPos - chunkLength;
            var slice = chunk[..chunkLength];
            source.CopyTextTo(chunkStart, chunkLength, slice);

            var newLineIndex = slice.LastIndexOfAny('\r', '\n');
            if (newLineIndex >= 0)
                return chunkStart + newLineIndex + 1;

            scanPos = chunkStart;
        }

        return 0;
    }

    private static int FindHardLineEnd(SourceBuffer source, int caretIndex)
    {
        var pieceOffset = caretIndex;
        using var enumerator = source.SliceEnumerateText(caretIndex, source.Length - caretIndex);
        while (enumerator.MoveNext())
        {
            var piece = enumerator.Current;
            var newLineIndex = piece.IndexOfAny('\r', '\n');
            if (newLineIndex >= 0)
            {
                var breakPos = pieceOffset + newLineIndex;
                if (piece[newLineIndex] != '\r' || breakPos + 1 >= source.Length) 
                    return breakPos + 1;
                if (newLineIndex + 1 < piece.Length)
                {
                    if (piece[newLineIndex + 1] == '\n')
                        return breakPos + 2;
                }
                else
                {
                    Span<char> next = stackalloc char[1];
                    source.CopyTextTo(breakPos + 1, 1, next);
                    if (next[0] == '\n')
                        return breakPos + 2;
                }

                return breakPos + 1;
            }

            pieceOffset += piece.Length;
        }

        return source.Length;
    }
    public static bool TryFindWordAt(
        ReadOnlySpan<char> text,
        int caretIndex,
        Locale? locale,
        bool preferLeft,
        out Slice wordRange)
    {
        WeightedTreeBounds.ValidateIndex(caretIndex, text.Length, nameof(caretIndex));
        if (text.IsEmpty)
        {
            wordRange = default;
            return false;
        }

        Slice? leftWord = null;
        Slice? rightWord = null;
        var expectedStart = 0;

        fixed (char* ptr = text)
        {
            foreach (var segment in WordBreakerManager.Enumerate(locale, ptr, text.Length))
            {
                var slice = segment.Slice;
                AssertException.ThrowIf(
                    slice.Start != expectedStart || slice.Length <= 0,
                    "Unexpected ICU word segment.");
                expectedStart = slice.End;

                if (slice.Start < caretIndex && caretIndex < slice.End)
                {
                    if (segment.IsWord)
                    {
                        wordRange = slice;
                        return true;
                    }

                    wordRange = default;
                    return false;
                }

                if (slice.End == caretIndex && segment.IsWord)
                    leftWord = slice;

                if (slice.Start == caretIndex)
                {
                    if (segment.IsWord)
                        rightWord = slice;
                    break;
                }
            }
        }

        if (leftWord.HasValue && rightWord.HasValue)
        {
            wordRange = preferLeft ? leftWord.Value : rightWord.Value;
            return true;
        }

        if (leftWord.HasValue)
        {
            wordRange = leftWord.Value;
            return true;
        }

        if (rightWord.HasValue)
        {
            wordRange = rightWord.Value;
            return true;
        }

        wordRange = default;
        return false;
    }

    public static bool TryFindClauseAt(
        ReadOnlySpan<char> text,
        int caretIndex,
        Locale? locale,
        out Slice clauseRange)
    {
        WeightedTreeBounds.ValidateIndex(caretIndex, text.Length, nameof(caretIndex));
        if (text.IsEmpty)
        {
            clauseRange = default;
            return false;
        }

        var bindings = IcuBreakBindings.GetCurrent();
        var rawStart = 0;
        var rawEnd = text.Length;
        var expectedStart = 0;

        fixed (char* ptr = text)
        {
            foreach (var segment in WordBreakerManager.Enumerate(locale, ptr, text.Length))
            {
                var slice = segment.Slice;
                AssertException.ThrowIf(
                    slice.Start != expectedStart || slice.Length <= 0,
                    "Unexpected ICU word segment.");
                expectedStart = slice.End;

                // ICU Word fuses MidLetter/MidNum/MidNumLet inside words (e.g., "don't", "1,000.50");
                // only non-word segments containing line breaks or Unicode Terminal_Punctuation break clauses.
                if (segment.IsWord || !IsClauseDelimiter(text.Slice(slice.Start, slice.Length), bindings))
                    continue;

                if (slice.End <= caretIndex)
                {
                    rawStart = slice.End;
                }
                else if (slice.Start < caretIndex)
                {
                    clauseRange = default;
                    return false;
                }
                else
                {
                    rawEnd = slice.Start;
                    break;
                }
            }
        }

        var trimmedStart = rawStart;
        while (trimmedStart < rawEnd && char.IsWhiteSpace(text[trimmedStart]))
            trimmedStart++;

        var trimmedEnd = rawEnd;
        while (trimmedEnd > trimmedStart && char.IsWhiteSpace(text[trimmedEnd - 1]))
            trimmedEnd--;

        if (trimmedStart == trimmedEnd || caretIndex < trimmedStart || caretIndex > trimmedEnd)
        {
            clauseRange = default;
            return false;
        }

        clauseRange = new Slice(trimmedStart, trimmedEnd - trimmedStart);
        return true;
    }

    private static bool IsClauseDelimiter(ReadOnlySpan<char> segmentText, IcuBreakBindings bindings)
    {
        var remaining = segmentText;
        while (!remaining.IsEmpty)
        {
            Rune.DecodeFromUtf16(remaining, out var rune, out var charsConsumed);
            if (IsLineBreak(rune.Value) || bindings.IsTerminalPunctuation(rune.Value))
                return true;

            remaining = remaining.Slice(charsConsumed);
        }

        return false;
    }

    private static bool IsLineBreak(int codePoint)
        => codePoint is '\n' or '\r' or '\u0085' or '\u2028' or '\u2029';
}
