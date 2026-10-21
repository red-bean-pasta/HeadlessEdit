using System.Diagnostics;
using HeadlessTextBox.Compositing.Contracts;
using HeadlessTextBox.Formatting;
using HeadlessTextBox.Positioning.PositionCalculating;
using HeadlessTextBox.Positioning.WordBreaking;
using HeadlessTextBox.Utils;
using HeadlessTextBox.Utils.Extensions;
using Icu;

namespace HeadlessTextBox.Positioning.LineManaging;

public static class LinePositionHelper
{
    private static PieceExtentEnumerator EnumeratePieceExtents(in SourceRef sourceRef, int scale) => new(sourceRef, scale);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="width"></param>
    /// <param name="source"></param>
    /// <param name="lines"></param>
    /// <param name="locale"></param>
    /// <param name="scale">Useful for uniformly scaling width and glyph extents to avoid floating point precision</param>
    public static void ShapeSourceAndAppendToLine(
        float width,
        in SourceRef source,
        LineManager lines,
        Locale? locale,
        int scale)
    {
        using var breakPoints = GetBreakPoints(locale, source);
        
        var addedCharCount = 0;
        foreach (var extent in EnumeratePieceExtents(source, scale))
        {
            ShapeExtentToLine(
                (int)(width * scale),
                extent, 
                lines, 
                breakPoints.AsSpan(), 
                addedCharCount
            );
            addedCharCount += extent.CharLength;
        }
    }

    private static void ShapeExtentToLine(
        int width,
        FormatPieceExtent extent,
        LineManager lines,
        ReadOnlySpan<int> breakPoints,
        int startCharIndex)
    {
        var room = width - lines.LastLineWidth;
        if (room - extent.Width >= 0)
        {
            lines.AppendExtent(extent);
            return;
        }
        
        var breakpoint = FindBreakPoint(room, startCharIndex, breakPoints, extent);
        if (breakpoint == startCharIndex)
        {
            if (lines.LastLineWidth > 0)
            {
                lines.AddNewLine();
                ShapeExtentToLine(width, extent, lines, breakPoints, startCharIndex);
                return;
            }

            breakpoint = FindOverflowBreakPoint(startCharIndex, breakPoints, extent.CharLength);
        }

        var glyphBreakPoint = extent.GetGlyphIndex(breakpoint - startCharIndex);
        SplitExtent(extent, glyphBreakPoint, out var left, out var right);
        lines.AppendExtent(left);

        AppendTrailingWhitespace(ref right, lines, room);

        lines.AddNewLine();
        if (right.CharLength > 0)
            ShapeExtentToLine(width, right, lines, breakPoints, startCharIndex + extent.CharLength - right.CharLength);
    }

    private static int FindOverflowBreakPoint(
        int startCharIndex, 
        ReadOnlySpan<int> breakPoints, 
        int extentCharLength)
    {
        var nextBpIndex = breakPoints.FindFirstGreater(startCharIndex);
        return nextBpIndex >= 0 && nextBpIndex < breakPoints.Length
            ? Math.Min(breakPoints[nextBpIndex], startCharIndex + extentCharLength)
            : startCharIndex + extentCharLength;
    }

    private static void AppendTrailingWhitespace(
        ref FormatPieceExtent extent, 
        LineManager lines, 
        int room)
    {
        SplitByWhitespace(extent, out var whitespaceExtent, out extent);
        if (whitespaceExtent.CharLength > 0)
        {
            ClampWhitespaceExtent(room, whitespaceExtent);
            lines.AppendExtent(whitespaceExtent);
        }
    }

    
    private static unsafe RentedArray<int> GetBreakPoints(
        Locale? locale,
        in SourceRef sourceRef)
    {
        var lineBreaker = LineBreakerManager.Get(locale);
        var breakPoints = new RentedArray<int>(sourceRef.Length + 1);
        fixed (char* ptr = sourceRef.GetTextSpan())
        {
            foreach (var slice in lineBreaker.Enumerate(ptr, sourceRef.Length))
                breakPoints.Add(slice.Start + slice.Length);
        }
        return breakPoints;
    }
    
    private static int FindBreakPoint(
        float room,
        int charStart,
        ReadOnlySpan<int> breakPoints,
        FormatPieceExtent extent)
    {
        var breakPointIndex = breakPoints.FindFirstGreater(charStart);
        var lastValidBreakPoint = charStart;
        
        while (breakPointIndex >= 0 && breakPointIndex < breakPoints.Length)
        {
            var currentBreakPoint = breakPoints[breakPointIndex];
            if (currentBreakPoint > charStart + extent.CharLength)
            {
                var remainingGlyphs = extent.GlyphLength;
                if (extent.CalculateSliceWidth(0, remainingGlyphs) <= room)
                    return charStart + extent.CharLength;
                return lastValidBreakPoint;
            }

            var relCharEnd = currentBreakPoint - charStart;
            var glyphEnd = extent.GetGlyphIndex(relCharEnd);
            var width = extent.CalculateSliceWidth(0, glyphEnd);

            if (width > room)
                return lastValidBreakPoint;
            
            lastValidBreakPoint = currentBreakPoint;
            if (currentBreakPoint == charStart + extent.CharLength)
                return currentBreakPoint;

            breakPointIndex++;
        }
        
        return lastValidBreakPoint;
    }
    
    
    private static void SplitExtent(
        FormatPieceExtent extent, 
        int breakpoint,
        out FormatPieceExtent left, 
        out FormatPieceExtent right)
    {
        left = extent.Slice(0, breakpoint);
        right = extent.Slice(breakpoint);
    }
    
    private static void SplitByWhitespace(
        FormatPieceExtent extent, 
        out FormatPieceExtent left, 
        out FormatPieceExtent right)
    {
        var charBreakpoint = 0;
        for (var i = 0; i < extent.CharLength; i++)
        {
            if (char.IsWhiteSpace(extent.Metadata.SourceChars[i]))
                charBreakpoint = i + 1;
            else
                break;
        }

        var glyphBreakpoint = extent.GetGlyphIndex(charBreakpoint);
        SplitExtent(extent, glyphBreakpoint, out left, out right);
    }
    
    private static void ClampWhitespaceExtent(
        int room,
        FormatPieceExtent extent)
    {
        Debug.Assert(extent.Metadata.SourceChars.IsWhiteSpace());
        
        for (var i = 0; i < extent.GlyphLength; i++)
        {
            ref var pos = ref extent.GetGlyphPosition(i);
            var advance = Math.Min(pos.XAdvance, room);
            pos.XAdvance = advance;
            room -= advance;
        }
    }
    
    
    private ref struct PieceExtentEnumerator
    {
        private int _offset = 0;
        private readonly ReadOnlySpan<char> _text;
        private FormatTree.NodeEnumerator _pieceEnumerator;

        private readonly int _scale;
        
        public FormatPieceExtent Current => GetCurrentValue();
        
        public PieceExtentEnumerator(in SourceRef source, int scale)
        {
            _text = source.GetTextSpan();
            _pieceEnumerator = source.EnumerateFormatPieces();
            _scale = scale;
        }
        
        public PieceExtentEnumerator GetEnumerator() => this;

        public bool MoveNext()
        {
            return _pieceEnumerator.MoveNext();
        }

        private FormatPieceExtent GetCurrentValue()
        {
            var (format, length) = _pieceEnumerator.Current;

            var text = _text.Slice(_offset, length);
            var extent = CalculatePieceExtent(text, format, _scale);
            
            _offset += text.Length;
            
            return extent;
        }
        
        public void Dispose() => _pieceEnumerator.Dispose();
        
        private static FormatPieceExtent CalculatePieceExtent(
            ReadOnlySpan<char> text,
            IFormat format,
            int scale)
        {
            if (format is IFontFormat fontFormat)
                return FontFormatHelper.Calculate(text, fontFormat, scale);
        
            if (format is IMeasurableFormat measurableFormat)
                return MeasurableFormatHelper.Calculate(text, measurableFormat, scale);
        
            throw new ArgumentException($"Unknown format type: {format.GetType().Name}");
        }
    }
}