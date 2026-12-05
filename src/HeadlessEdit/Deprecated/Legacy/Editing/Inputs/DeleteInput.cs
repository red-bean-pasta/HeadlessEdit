using HeadlessEdit.Legacy.Editing.Inputs.Bases;
using HeadlessEdit.Legacy.Editing.Inputs.Interfaces;
using HeadlessEdit.Utils;
using HeadlessEdit.Utils.Extensions;

namespace HeadlessEdit.Legacy.Editing.Inputs;

public class DeleteInput: UndoRedoInput, IAddableInput
{
    public DeleteInput(
        int start,
        char deleted)
    : this(start, deleted.Enumerate())
    { }

    public DeleteInput(
        int start,
        IEnumerable<char>? replaced = null)
    : base(start, null, replaced)
    { }

    
    public void Add(char deleted) 
        => Replaced.Add(deleted);
    
    public void Add(IEnumerable<char> c)
        => Replaced.AddRange(c);
}