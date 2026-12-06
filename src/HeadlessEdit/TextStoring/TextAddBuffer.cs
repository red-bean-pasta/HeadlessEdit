using HeadlessEdit.Storage;

namespace HeadlessEdit.TextStoring;

public class TextAddBuffer : AddBuffer<char>
{
    public const int DefaultChunkSize = 8 * 1024;

    public TextAddBuffer(int chunkSize = DefaultChunkSize) : base(chunkSize)
    { }
}
