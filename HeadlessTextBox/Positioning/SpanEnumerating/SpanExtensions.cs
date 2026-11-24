using HeadlessTextBox.Utils;

namespace HeadlessTextBox.Positioning.SpanEnumerating;

public static class SpanExtensions
{
    public static ReadOnlySpan<T> Slice<T>(this ReadOnlySpan<T> span, Slice slice)
    {
        return span.Slice(slice.Start, slice.End - slice.Start);
    }


    public static int IndexNewLine(this ReadOnlySpan<char> text)
    {
        return text.IndexOfAny('\r', '\n');
    }

    public static int TrailingNewLineLength(this ReadOnlySpan<char> text)
    {
        if (text.Length == 0)
            return 0;

        var last = text[^1];
        if (last == '\n')
            return text.Length >= 2 && text[^2] == '\r' ? 2 : 1;

        return last == '\r' ? 1 : 0;
    }
    
    
    public static OffsetEnumerator EnumerateNewLines(this ReadOnlySpan<char> span)
    {
        return new OffsetEnumerator(span, EnumerateNewLine);
    }
    
    /// <summary>
    /// Example:
    /// "\nhello\r\nworld\n" => "\n" "hello\r\n" "world\n" ""
    /// </summary>
    /// <param name="context"></param>
    /// <returns></returns>
    private static OffsetResult EnumerateNewLine(ref OffsetContext context)
    {
        if (context.IsFinished) 
            return OffsetResult.Finish;

        var index = context.Remains.IndexNewLine();
        
        if (index == -1)
        {
            var lastSlice = new Slice(
                context.AbsoluteOffset, 
                context.Remains.Length
            );
            context.Finish();
            return new OffsetResult(true, lastSlice);
        }

        var stride = 
            context.Remains[index] == '\r' 
            && index + 1 < context.Remains.Length 
            && context.Remains[index + 1] == '\n'
                ? 2 : 1;
        var offset = new Slice(
            context.AbsoluteOffset,
            index + stride
        );
        context.Update(
            context.AbsoluteOffset + index + stride,
            context.Remains[(index + stride)..]
        );
        return new OffsetResult(true, offset);
    }
}