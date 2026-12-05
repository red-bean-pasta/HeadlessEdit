using HeadlessEdit.Legacy.Editing.Inputs.Bases;
using HeadlessEdit.Legacy.Editing.Inputs.Interfaces;
using HeadlessEdit.Utils;
using HeadlessEdit.Utils.Extensions;

namespace HeadlessEdit.Legacy.Editing.Inputs;

public class TypeInput: UndoRedoInput, IAddableInput
{
    public TypeInput(
        int start, 
        char character, 
        IEnumerable<char>? replaced = null) 
    : base(start, character.Enumerate(), replaced)
    { }

    
    public void Add(char c) 
        => Content.Add(c);
    
    public void Add(IEnumerable<char> c) 
        => Content.AddRange(c);
}