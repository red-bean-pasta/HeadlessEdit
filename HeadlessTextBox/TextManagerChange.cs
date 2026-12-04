using HeadlessTextBox.Utils;
using Icu;

namespace HeadlessTextBox;

/// <summary>Describes a completed change reported by <see cref="TextManager.Changed"/>.</summary>
/// <param name="RemovedText">The removed slice in the text before the edit.</param>
/// <param name="InsertedText">The inserted slice in the text after any removal.</param>
/// <param name="ChangedFormat">The affected slice for a formatting-only edit.</param>
/// <param name="Locale">The new locale for a locale change.</param>
public readonly record struct TextManagerChange(
    Slice? RemovedText = null,
    Slice? InsertedText = null,
    Slice? ChangedFormat = null,
    Locale? Locale = null);
