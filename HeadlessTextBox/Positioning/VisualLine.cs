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
    public double TopY => ScaledTopY / (double)Scale;
    public double BaselineY => (ScaledTopY + _line.AboveBaseline) / (double)Scale;
    public double BottomY => (ScaledTopY + _line.Height) / (double)Scale;
    public float Width => (float)_line.Width / Scale;
    public float Height => (float)_line.Height / Scale;
    public ReadOnlySpan<LineGlyph> Glyphs => _line.Glyphs;

    public bool ContainsIndex(int index, int documentLength)
        => index >= StartIndex &&
            (index < EndIndex || index == EndIndex && index == documentLength && _line.NewLineLength == 0);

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
