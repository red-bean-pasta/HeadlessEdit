using HeadlessEdit.Formatting;

namespace HeadlessEdit.Compositing.Contracts;

public readonly record struct TextElement(
    char Char, 
    IFormat Format
);