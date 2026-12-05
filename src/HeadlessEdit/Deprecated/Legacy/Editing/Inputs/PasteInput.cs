using HeadlessEdit.Legacy.Editing.Inputs.Bases;

namespace HeadlessEdit.Legacy.Editing.Inputs;

public class PasteInput: UndoRedoInput
{
    public PasteInput(
        int start,
        IEnumerable<char> pasted, 
        IEnumerable<char>? replaced = null)
        : base(start, pasted, replaced)
    { }
}