using System.Text;
using HeadlessTextBox.Storage.WeightedTree;
using HeadlessTextBox.Utils;
using Icu;

namespace HeadlessTextBox.Positioning.WordBreaking;

/// <summary>
/// Resolves word and clause character ranges touching a caret position within a paragraph slice.
/// </summary>
internal static unsafe class TextRangeResolver
{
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
