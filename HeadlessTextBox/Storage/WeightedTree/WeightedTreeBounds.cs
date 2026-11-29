namespace HeadlessTextBox.Storage.WeightedTree;

/// <summary>
/// Centralizes overflow-safe index, range, and slice validation for weighted trees and their containers.
/// </summary>
internal static class WeightedTreeBounds
{
    public static void ValidateIndex(int index, int totalLength, string paramName)
    {
        if (index < 0 || index > totalLength)
            throw new ArgumentOutOfRangeException(paramName);
    }

    public static void ValidateRange(
        int start,
        int length,
        int totalLength,
        string startParamName,
        string lengthParamName)
    {
        ValidateIndex(start, totalLength, startParamName);
        if (length < 0 || length > totalLength - start)
            throw new ArgumentOutOfRangeException(lengthParamName);
    }

    public static int NormalizeSliceLength(
        int start,
        int length,
        int totalLength,
        string startParamName,
        string lengthParamName)
    {
        ValidateIndex(start, totalLength, startParamName);
        if (length < -1)
            throw new ArgumentOutOfRangeException(lengthParamName);

        var effectiveLength = length == -1 ? totalLength - start : length;
        if (effectiveLength > totalLength - start)
            throw new ArgumentOutOfRangeException(lengthParamName);

        return effectiveLength;
    }
}
