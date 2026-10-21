namespace HeadlessTextBox;

public readonly record struct VisualGlyph(
    uint Id,
    int CharCount,
    float X,
    float Y,
    float XOffset,
    float YOffset
);