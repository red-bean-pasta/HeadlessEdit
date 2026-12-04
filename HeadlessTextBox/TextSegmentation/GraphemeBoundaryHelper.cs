using System.Buffers;
using HeadlessTextBox.Compositing.Contracts;
using HeadlessTextBox.Storage.WeightedTree;
using Icu;

namespace HeadlessTextBox.TextSegmentation;

/// <summary>
/// Resolves UAX #29 extended grapheme cluster boundaries directly over a <see cref="SourceBuffer"/>
/// without requiring layout state.
/// </summary>
public static class GraphemeBoundaryHelper
{
    public static int FindNextBoundary(SourceBuffer source, int index, Locale? locale = null)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (index < 0 || index >= source.Length)
            throw new ArgumentOutOfRangeException(nameof(index));

        var lineRange = TextRangeResolver.FindHardLineRange(source, index);
        var lineText = TextRangeResolver.GetHardLineSpan(source, lineRange, out var rented);
        try
        {
            var iterator = CharacterBreakerManager.GetOrCreateForCurrentThread(locale);
            return lineRange.Start + iterator.Following(lineText, index - lineRange.Start);
        }
        finally
        {
            if (rented is not null)
                ArrayPool<char>.Shared.Return(rented, clearArray: true);
        }
    }

    public static int FindPreviousBoundary(SourceBuffer source, int index, Locale? locale = null)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (index <= 0 || index > source.Length)
            throw new ArgumentOutOfRangeException(nameof(index));

        // Anchor on index - 1 so index always falls within (lineRange.Start, lineRange.End],
        // even when index sits right at the start of a line or at source.Length.
        var lineRange = TextRangeResolver.FindHardLineRange(source, index - 1);
        var lineText = TextRangeResolver.GetHardLineSpan(source, lineRange, out var rented);
        try
        {
            var iterator = CharacterBreakerManager.GetOrCreateForCurrentThread(locale);
            return lineRange.Start + iterator.Preceding(lineText, index - lineRange.Start);
        }
        finally
        {
            if (rented is not null)
                ArrayPool<char>.Shared.Return(rented, clearArray: true);
        }
    }

    public static int SnapToBoundary(SourceBuffer source, int index, Locale? locale, bool toEnd)
    {
        ArgumentNullException.ThrowIfNull(source);
        WeightedTreeBounds.ValidateIndex(index, source.Length, nameof(index));

        if (index == 0 || index == source.Length)
            return index;

        var lineRange = TextRangeResolver.FindHardLineRange(source, index);
        var lineText = TextRangeResolver.GetHardLineSpan(source, lineRange, out var rented);
        try
        {
            var iterator = CharacterBreakerManager.GetOrCreateForCurrentThread(locale);
            return lineRange.Start + iterator.SnapToBoundary(lineText, index - lineRange.Start, toEnd);
        }
        finally
        {
            if (rented is not null)
                ArrayPool<char>.Shared.Return(rented, clearArray: true);
        }
    }
}
