using HeadlessEdit.Storage;

namespace HeadlessEdit.TextStoring;

public class TextAddBuffer : AddBuffer<char>
{
    public TextAddBuffer(int chunkSize = 64 * 1024) : base(chunkSize) 
    { }
}