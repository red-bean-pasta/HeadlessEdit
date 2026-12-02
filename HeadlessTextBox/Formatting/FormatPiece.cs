using HeadlessTextBox.Storage.WeightedTree;
using HeadlessTextBox.Utils;

namespace HeadlessTextBox.Formatting;

public readonly record struct FormatPiece(
    IFormat Format,
    int Length
) : IMergeable<FormatPiece>
{
    public (FormatPiece, FormatPiece) Split(int index)
    {
        var left = new FormatPiece(Format, index);
        var right = new FormatPiece(Format, Length - index);
        return (left, right);
    }

    public bool TryMerge(FormatPiece right, out FormatPiece merged)
    {
        if (!Format.Equals(right.Format))
        {
            merged = default;
            return false;
        }

        merged = this with { Length = Length + right.Length };
        return true;
    }

    internal static void ValidateSpan(ReadOnlySpan<FormatPiece> pieces, int expectedLength, string paramName)
    {
        long totalLength = 0;
        foreach (var piece in pieces)
        {
            AssertException.ThrowIf(piece.Length < 0, "FormatPiece length cannot be negative.");
            if (piece.Length > 0)
                ArgumentNullException.ThrowIfNull(piece.Format, paramName);
            totalLength += piece.Length;
        }

        AssertException.ThrowIf(
            totalLength != expectedLength,
            "Total FormatPiece length must match expected length.");
    }
}