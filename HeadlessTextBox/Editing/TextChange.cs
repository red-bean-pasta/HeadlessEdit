using HeadlessTextBox.Utils;

namespace HeadlessTextBox.Editing;

/// <summary>Describes the source text slices and caret transition for a history replay.</summary>
/// <param name="RemovedText">The removed slice in the text before replay.</param>
/// <param name="InsertedText">The inserted slice in the text after any removal.</param>
/// <param name="ChangedFormat">The affected slice for a formatting-only replay.</param>
/// <param name="CaretBefore">The caret saved for the side of the edit replay starts from.</param>
/// <param name="CaretAfter">The caret replay restores, if the original edit recorded one.</param>
public readonly record struct TextChange(
    Slice? RemovedText,
    Slice? InsertedText,
    Slice? ChangedFormat,
    Caret? CaretBefore,
    Caret? CaretAfter);
