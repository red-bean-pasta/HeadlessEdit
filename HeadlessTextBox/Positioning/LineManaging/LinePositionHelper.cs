using System.Diagnostics;
using HarfBuzzSharp;
using HeadlessTextBox.Compositing.Contracts;
using HeadlessTextBox.Formatting;
using HeadlessTextBox.Positioning.PositionCalculating;
using HeadlessTextBox.Positioning.SpanEnumerating;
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
        FloatValidation.ThrowIfNegativeOrNotFinite(width, nameof(width));
        if (scale <= 0)
            throw new ArgumentOutOfRangeException(nameof(scale), "Scale must be positive.");

        lines.AddNewLine();

        var newLineLength = source.GetTextSpan().TrailingNewLineLength();
        var visibleSource = source[..^newLineLength];
        Debug.Assert(visibleSource.GetTextSpan().IndexNewLine() < 0);

        if (visibleSource.Length > 0)
        {
            using var breakPoints = GetBreakPoints(locale, visibleSource);
            var scaledWidth = LayoutScale.ToScaledClamped(width, scale, int.MaxValue);

            var addedCharCount = 0;
            using var extentEnumerator = EnumeratePieceExtents(visibleSource, scale);
            while (extentEnumerator.MoveNext())
            {
                var extent = extentEnumerator.Current;
                ShapeExtentToLine(
                    scaledWidth,
                    extent,
                    lines,
                    breakPoints.AsSpan(),
                    addedCharCount
                );
                addedCharCount += extent.CharLength;
            }
        }

        if (newLineLength > 0 || visibleSource.Length == 0)
        {
            var trailingSource = source[^newLineLength..];
            var extents = trailingSource.TryGetFormat(out var format)
                ? CalculateFontExtents(format, scale)
                : default;
            lines.Append(newLineLength, extents);
        }
    }

    private static FontExtents CalculateFontExtents(IFormat format, int scale)
    {
        if (format is IFontFormat fontFormat)
            return FontFormatHelper.CalculateFontExtents(fontFormat, scale);

        if (format is IMeasurableFormat measurableFormat)
            return MeasurableFormatHelper.CalculateFontExtents(measurableFormat, scale);

        throw new ArgumentException($"Unknown format type: {format.GetType().Name}");
    }

    private static void ShapeExtentToLine(
        int width,
        FormatPieceExtent extent,
        LineManager lines,
        ReadOnlySpan<int> breakPoints,
        int startCharIndex)
    {
        if (extent.CharLength == 0)
            return;

        // A zero-glyph extent has zero visual width, so append it directly to preserve Line.CharLength
        // without triggering wrapping or FormatPieceExtent.Slice (which drops chars when GlyphLength == 0).
        if (extent.GlyphLength == 0)
        {
            lines.Append(extent);
            return;
        }

        var room = width - lines.LastLineWidth;
        if (room >= extent.Width)
        {
            lines.Append(extent);
            return;
        }

        var breakGlyphIndex = FindBreakPointGlyphIndex(room, startCharIndex, breakPoints, extent);
        var consumedAny = AppendSplitWithTrailingWhitespace(width, extent, breakGlyphIndex, lines, out var right);

        if (!consumedAny)
        {
            if (lines.LastLineWidth > 0)
            {
                lines.AddNewLine();
                ShapeExtentToLine(width, right, lines, breakPoints, startCharIndex);
                return;
            }

            // Fresh line still cannot fit the first unbreakable word: break mid-word at overflow.
            var emergencyBreakGlyph = FindEmergencyBreakGlyphIndex(width, right);
            AppendSplitWithTrailingWhitespace(width, right, emergencyBreakGlyph, lines, out right);
        }

        if (right.CharLength == 0)
            return;

        lines.AddNewLine();
        ShapeExtentToLine(width, right, lines, breakPoints, startCharIndex + extent.CharLength - right.CharLength);
    }

    private static bool AppendSplitWithTrailingWhitespace(
        int width,
        FormatPieceExtent extent,
        int glyphBreakIndex,
        LineManager lines,
        out FormatPieceExtent right)
    {
        SplitExtent(extent, glyphBreakIndex, out var left, out right);
        lines.Append(left);

        SplitByWhitespace(right, out var whitespace, out right);
        ClampWhitespaceExtent(Math.Max(0, width - lines.LastLineWidth), whitespace);
        lines.Append(whitespace);

        return left.GlyphLength > 0 || whitespace.GlyphLength > 0;
    }

    
    private static unsafe RentedArray<int> GetBreakPoints(
        Locale? locale,
        in SourceRef sourceRef)
    {
        var breakPoints = new RentedArray<int>(sourceRef.Length);
        fixed (char* ptr = sourceRef.GetTextSpan())
        {
            foreach (var slice in LineBreakerManager.Enumerate(locale, ptr, sourceRef.Length))
                breakPoints.Add(slice.End);
        }
        return breakPoints;
    }
    
    private static int FindBreakPointGlyphIndex(
        int room,
        int charStart,
        ReadOnlySpan<int> breakPoints,
        FormatPieceExtent extent)
    {
        var width = 0;
        var breakPointIndex = breakPoints.FindFirstGreater(charStart);
        var lastValidGlyphIndex = 0;
        
        while (breakPointIndex >= 0 && breakPointIndex < breakPoints.Length)
        {
            var currentBreakPoint = breakPoints[breakPointIndex];
            var localCharEnd = Math.Min(currentBreakPoint - charStart, extent.CharLength);
            var targetGlyphIndex = extent.FindGlyphIndexForChar(localCharEnd);

            width += extent.CalculateSliceWidth(lastValidGlyphIndex, targetGlyphIndex - lastValidGlyphIndex);

            if (width > room)
                return lastValidGlyphIndex;
            
            if (currentBreakPoint >= charStart + extent.CharLength)
                return extent.GlyphLength;
            
            lastValidGlyphIndex = targetGlyphIndex;
            breakPointIndex++;
        }
        
        return lastValidGlyphIndex;
    }

    private static int FindEmergencyBreakGlyphIndex(
        int width,
        FormatPieceExtent extent)
    {
        var glyphEnd = 0;
        var currentWidth = 0;

        while (glyphEnd < extent.GlyphLength)
        {
            var nextClusterGlyphEnd = extent.GetClusterEndGlyph(glyphEnd);
            var clusterWidth = extent.CalculateSliceWidth(glyphEnd, nextClusterGlyphEnd - glyphEnd);

            // Always consume at least one cluster so a single glyph wider than width still makes progress.
            if (glyphEnd > 0 && currentWidth + clusterWidth > width)
                break;

            currentWidth += clusterWidth;
            glyphEnd = nextClusterGlyphEnd;

            if (currentWidth > width)
                break;
        }

        return glyphEnd;
    }
    
    
    private static void SplitExtent(
        FormatPieceExtent extent, 
        int glyphBreakpoint,
        out FormatPieceExtent left, 
        out FormatPieceExtent right)
    {
        left = extent.Slice(0, glyphBreakpoint);
        right = extent.Slice(glyphBreakpoint);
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

        var glyphBreakpoint = extent.FindGlyphIndexForChar(charBreakpoint);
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
        
        // Intentionally omit GetEnumerator() => this: foreach copies value-type enumerators
        // and disposes the copy, risking double-return of the underlying pooled NodeEnumerator buffer.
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