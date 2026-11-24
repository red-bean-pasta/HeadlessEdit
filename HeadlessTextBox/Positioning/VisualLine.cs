using HeadlessTextBox.Positioning.LineManaging;

namespace HeadlessTextBox.Positioning;

public readonly ref struct VisualLine
{
    private readonly ReadOnlySpan<Line> _line;
    public int StartIndex { get; init; }
    public float TopY { get; init; }
    public int Scale { get; }

    public int CharLength => _line[0].CharLength;
    public int VisibleCharLength => _line[0].VisibleCharLength;
    public float Width => (float)_line[0].Width / Scale;
    public float Height => (float)_line[0].Height / Scale;
    public IReadOnlyList<LineGlyph> Glyphs => _line[0].Glyphs;

    public VisualLine(
        ReadOnlySpan<Line> line,
        int startIndex,
        float topY,
        int scale)
    {
        _line = line;
        StartIndex = startIndex;
        TopY = topY;
        Scale = scale;
    }

    public Paragraph.VisualGlyphEnumerator GetEnumerator() => new(_line);
}
