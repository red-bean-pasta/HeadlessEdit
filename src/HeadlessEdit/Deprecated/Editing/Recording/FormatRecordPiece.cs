using HeadlessEdit.Formatting;

namespace HeadlessEdit.Editing.Recording;

public readonly record struct FormatRecordPiece(
    int Start,
    int Length,
    IFormat Format
);