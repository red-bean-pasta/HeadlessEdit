using HeadlessTextBox.Compositing.Contracts;
using HeadlessTextBox.Compositing.Storage;

namespace HeadlessTextBox.Serialization;

/// <summary>
/// Serializes text content from text storage and document buffers.
/// </summary>
public static class TextSerializer
{
    public static string Serialize(TextStorage storage)
    {
        ArgumentNullException.ThrowIfNull(storage);
        return string.Create(storage.Length, storage, CopyTextStorage);
    }

    public static string Serialize(SourceBuffer buffer)
    {
        ArgumentNullException.ThrowIfNull(buffer);
        return string.Create(
            buffer.Length,
            buffer,
            static (dest, source) => source.CopyTextTo(0, source.Length, dest));
    }

    public static string Serialize(TextManager manager)
    {
        ArgumentNullException.ThrowIfNull(manager);
        return Serialize(manager.Storage);
    }

    private static void CopyTextStorage(Span<char> dest, TextStorage storage)
    {
        var pos = 0;
        foreach (var span in storage)
        {
            span.CopyTo(dest[pos..]);
            pos += span.Length;
        }
    }
}
