using HeadlessEdit.Formatting;

namespace HeadlessEdit.Deprecated;

public readonly record struct VisualChar(
    char Char,
    IFormat Format,
    float X,
    float Y
);