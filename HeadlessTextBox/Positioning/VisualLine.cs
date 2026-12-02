using HeadlessTextBox.Positioning.LineManaging;

namespace HeadlessTextBox.Positioning;

public readonly ref struct VisualLine
{
    private readonly ReadOnlySpan<Line> _line;
    public int StartIndex { get; init; }

    /// <summary>
    /// Top Y coordinate of the line in <see cref="Scale"/> (<c>1/Scale</c> pixel) fixed-point units.
    /// </summary>
    public int ScaledTopY { get; init; }
    public int Scale { get; }

    public int CharLength => _line[0].CharLength;
    public int VisibleCharLength => _line[0].VisibleCharLength;
    public float TopY => (float)ScaledTopY / Scale;
    public float Width => (float)_line[0].Width / Scale;
    public float Height => (float)_line[0].Height / Scale;
    public IReadOnlyList<LineGlyph> Glyphs => _line[0].Glyphs;
    public ReadOnlySpan<LineGlyph> GlyphsAsSpan => _line[0].GlyphsAsSpan;

    public VisualLine(
        ReadOnlySpan<Line> line,
        int startIndex,
        int scaledTopY,
        int scale)
    {
        _line = line;
        StartIndex = startIndex;
        ScaledTopY = scaledTopY;
        Scale = scale;
    }

    public Paragraph.VisualGlyphEnumerator GetEnumerator() => new(_line);
}
