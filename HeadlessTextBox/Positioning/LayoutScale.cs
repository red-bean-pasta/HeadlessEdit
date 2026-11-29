using System.Diagnostics;

namespace HeadlessTextBox.Positioning;

/// <summary>
/// Single fixed-point scale shared across <see cref="Document"/>, <see cref="Paragraph"/>,
/// and <see cref="VisualLine"/> so vertical tree arithmetic stays exact in scaled integers
/// and converts to <see langword="float"/> only at public boundaries.
/// </summary>
internal static class LayoutScale
{
    public const int Factor = 64;

    public static float ToFloat(int scaled) => (float)scaled / Factor;

    /// <summary>
    /// Converts a validated non-negative pixel coordinate into scaled integer units using floor
    /// (matching half-open <c>[top, bottom)</c> line intervals) and caps at <paramref name="maxScaled"/>.
    /// </summary>
    /// <remarks>
    /// Computing in <see langword="double"/> and comparing before casting avoids <see langword="int"/>
    /// overflow on large spans (e.g. <see cref="float.MaxValue"/> / <see cref="float.PositiveInfinity"/>)
    /// and absorbs IEEE-754 upward rounding of <see cref="ToFloat"/> above 2^24 scaled units.
    /// </remarks>
    public static int ToScaledClamped(double value, int maxScaled)
        => ToScaledClamped(value, Factor, maxScaled);

    /// <summary>
    /// Converts a validated non-negative pixel coordinate into scaled integer units using floor
    /// with an explicit <paramref name="scale"/> and caps at <paramref name="maxScaled"/>.
    /// </summary>
    public static int ToScaledClamped(double value, int scale, int maxScaled)
    {
        Debug.Assert(value >= 0d && scale > 0 && maxScaled >= 0);
        var scaled = Math.Floor(value * scale);
        return scaled >= maxScaled ? maxScaled : (int)scaled;
    }
}
