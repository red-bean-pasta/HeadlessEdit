using HeadlessEdit.Utils;

namespace HeadlessEdit;

/// <summary>Describes a completed change reported by <see cref="TextManager.Changed"/>.</summary>
/// <param name="RemovedText">The removed slice in the text before the edit.</param>
/// <param name="InsertedText">The inserted slice in the text after any removal.</param>
/// <param name="ChangedFormat">The affected slice for a formatting-only edit.</param>
/// <param name="Locale">
/// The new locale, or <see langword="null"/> when the locale did not change.
/// An empty string selects the ICU root locale.
/// </param>
public readonly record struct TextManagerChange(
    Slice? RemovedText = null,
    Slice? InsertedText = null,
    Slice? ChangedFormat = null,
    string? Locale = null);
