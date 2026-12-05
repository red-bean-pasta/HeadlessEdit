using HeadlessTextBox.Positioning.LineManaging;

namespace HeadlessTextBox.Positioning;

public readonly ref struct VisualLine
{
    private readonly LineView _line;
    public int StartIndex { get; init; }

    /// <summary>
    /// Top Y coordinate of the line in <see cref="Scale"/> (<c>1/Scale</c> pixel) fixed-point units.
    /// </summary>
    public long ScaledTopY { get; init; }
    public int Scale { get; }

    public int CharLength => _line.CharLength;
    public int VisibleCharLength => _line.VisibleCharLength;
    public int EndIndex => StartIndex + CharLength;
    public float TopY => (float)ScaledTopY / Scale;
    public float BaselineY => (float)(ScaledTopY + _line.AboveBaseline) / Scale;
    public float BottomY => (float)(ScaledTopY + _line.Height) / Scale;
    public float Width => (float)_line.Width / Scale;
    public float Height => (float)_line.Height / Scale;
    public ReadOnlySpan<LineGlyph> Glyphs => _line.Glyphs;

    public VisualLine(
        LineView line,
        int startIndex,
        long scaledTopY,
        int scale)
    {
        if (scale <= 0)
            throw new ArgumentOutOfRangeException(nameof(scale), "Scale must be positive.");

        _line = line;
        StartIndex = startIndex;
        ScaledTopY = scaledTopY;
        Scale = scale;
    }
}
