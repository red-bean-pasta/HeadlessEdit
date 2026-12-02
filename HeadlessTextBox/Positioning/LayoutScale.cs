namespace HeadlessTextBox.Positioning;

/// <summary>
/// Single 1/64 (<c>26.6</c>) fixed-point scale shared across <see cref="Document"/>, <see cref="Paragraph"/>,
/// and <see cref="VisualLine"/> so vertical tree arithmetic stays exact in scaled integers
/// and converts to <see langword="float"/> only at public boundaries.
/// </summary>
public static class LayoutScale
{
    /// <summary>
    /// Fixed-point multiplier (<c>64</c>, i.e. <c>1/64</c> pixel per scaled unit).
    /// </summary>
    public const int Factor = 64;

    /// <summary>
    /// Converts a scaled integer coordinate in <see cref="Factor"/> (<c>1/64</c> pixel) units to <see langword="float"/> pixels.
    /// </summary>
    public static float ToFloat(int scaled) => (float)scaled / Factor;

    /// <summary>
    /// Converts a non-negative pixel coordinate into scaled integer units (<c>1/64</c> pixel) using floor
    /// (matching half-open <c>[top, bottom)</c> line intervals) and caps at <paramref name="maxScaled"/>.
    /// </summary>
    /// <remarks>
    /// Computing in <see langword="double"/> and comparing before casting avoids <see langword="int"/>
    /// overflow on large spans (e.g. <see cref="float.MaxValue"/> / <see cref="float.PositiveInfinity"/>)
    /// and absorbs IEEE-754 upward rounding of <see cref="ToFloat"/> above 2^24 scaled units.
    /// </remarks>
    /// <exception cref="ArgumentOutOfRangeException">
    /// Thrown when <paramref name="value"/> is negative or <see cref="double.NaN"/>, or when <paramref name="maxScaled"/> is negative.
    /// </exception>
    public static int ToScaledClamped(double value, int maxScaled)
        => ToScaledClamped(value, Factor, maxScaled);

    /// <summary>
    /// Converts a non-negative pixel coordinate into scaled integer units using floor
    /// with an explicit <paramref name="scale"/> (units per pixel) and caps at <paramref name="maxScaled"/>.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">
    /// Thrown when <paramref name="value"/> is negative or <see cref="double.NaN"/>,
    /// <paramref name="scale"/> is not positive, or <paramref name="maxScaled"/> is negative.
    /// </exception>
    public static int ToScaledClamped(double value, int scale, int maxScaled)
    {
        if (!(value >= 0d))
            throw new ArgumentOutOfRangeException(nameof(value), value, "Value must be non-negative and not NaN.");
        if (scale <= 0)
            throw new ArgumentOutOfRangeException(nameof(scale), scale, "Scale must be positive.");
        if (maxScaled < 0)
            throw new ArgumentOutOfRangeException(nameof(maxScaled), maxScaled, "Max scaled value must be non-negative.");

        var scaled = Math.Floor(value * scale);
        return scaled >= maxScaled ? maxScaled : (int)scaled;
    }
}
