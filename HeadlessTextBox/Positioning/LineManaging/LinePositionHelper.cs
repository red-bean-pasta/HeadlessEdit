using System.Diagnostics;
using HarfBuzzSharp;
using HeadlessTextBox.Compositing.Contracts;
using HeadlessTextBox.Formatting;
using HeadlessTextBox.Positioning.PositionCalculating;
using HeadlessTextBox.Positioning.SpanEnumerating;
using HeadlessTextBox.Positioning.WordBreaking;
using HeadlessTextBox.Utils;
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
            var breakPointIndex = 0;
            using var extentEnumerator = EnumeratePieceExtents(visibleSource, scale);
            while (extentEnumerator.MoveNext())
            {
                var extent = extentEnumerator.Current;
                ShapeExtentToLine(
                    scaledWidth,
                    extent,
                    lines,
                    breakPoints.AsSpan(),
                    ref breakPointIndex,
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
        ref int breakPointIndex,
        int startCharIndex)
    {
        if (extent.CharLength == 0)
            return;

        // A zero-glyph extent has zero visual width, so append it directly to preserve Line.CharLength
        // without triggering wrapping or FormatPieceExtent.Slice (which drops chars when GlyphLength == 0).
        if (extent.GlyphLength == 0)
        {
            lines.Append(extent, xOffset: 0);
            return;
        }

        var remainingWidth = extent.Width;
        while (extent.CharLength > 0)
        {
            var xOffset = LinePlacementHelper.GetStartOffset(extent, lines.LastLineGlyphCount);
            var room = width - lines.LastLineWidth - xOffset;
            if (room >= remainingWidth)
            {
                lines.Append(extent, xOffset);
                return;
            }

            // Advance the breakpoint cursor solely against actually consumed characters so
            // fresh-line retries and emergency mid-word breaks never skip unconsumed breakpoints.
            while (breakPointIndex < breakPoints.Length && breakPoints[breakPointIndex] <= startCharIndex)
                breakPointIndex++;

            var breakGlyphIndex = FindBreakPointGlyphIndex(
                room,
                startCharIndex,
                breakPoints,
                breakPointIndex,
                extent,
                out var leftWidth);
            var consumedAny = AppendSplitWithTrailingWhitespace(
                width,
                extent,
                breakGlyphIndex,
                leftWidth,
                xOffset,
                lines,
                out var right,
                out var consumedOriginalWidth);

            if (!consumedAny)
            {
                if (lines.LastLineWidth > 0)
                {
                    lines.AddNewLine();
                    extent = right;
                    continue;
                }

                // Fresh line still cannot fit the first unbreakable word: break mid-word at overflow.
                var emergencyBreakGlyph = FindEmergencyBreakGlyphIndex(room, right, out var emergencyLeftWidth);
                AppendSplitWithTrailingWhitespace(
                    width,
                    right,
                    emergencyBreakGlyph,
                    emergencyLeftWidth,
                    xOffset,
                    lines,
                    out right,
                    out consumedOriginalWidth);
            }

            if (right.CharLength == 0)
                return;

            var consumedChars = extent.CharLength - right.CharLength;
            AssertException.ThrowIf(
                consumedChars <= 0,
                "Line wrapping failed to advance past current extent.");

            startCharIndex += consumedChars;
            remainingWidth -= consumedOriginalWidth;
            extent = right;
            lines.AddNewLine();
        }
    }

    private static bool AppendSplitWithTrailingWhitespace(
        int width,
        FormatPieceExtent extent,
        int glyphBreakIndex,
        int leftOriginalWidth,
        int xOffset,
        LineManager lines,
        out FormatPieceExtent right,
        out int consumedOriginalWidth)
    {
        SplitExtent(extent, glyphBreakIndex, out var left, out right);
        lines.Append(left, xOffset);

        SplitByWhitespace(right, out var whitespace, out right);
        // If the left side was empty, the whitespace starts at the same glyph as the original extent.
        var whitespaceOffset = left.GlyphLength == 0 ? xOffset : 0;
        var whitespaceRoom = Math.Max(0, width - lines.LastLineWidth - whitespaceOffset);
        var whitespaceOriginalWidth = ClampWhitespaceExtent(whitespaceRoom, whitespace);
        lines.Append(whitespace, whitespaceOffset);

        consumedOriginalWidth = leftOriginalWidth + whitespaceOriginalWidth;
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
        int breakPointIndex,
        FormatPieceExtent extent,
        out int consumedWidth)
    {
        var width = 0;
        var lastValidWidth = 0;
        var lastValidGlyphIndex = 0;

        while (breakPointIndex < breakPoints.Length)
        {
            var currentBreakPoint = breakPoints[breakPointIndex];
            var localCharEnd = Math.Min(currentBreakPoint - charStart, extent.CharLength);
            var targetGlyphIndex = extent.AdvanceGlyphIndexForChar(lastValidGlyphIndex, localCharEnd);

            width += extent.CalculateSliceWidth(lastValidGlyphIndex, targetGlyphIndex - lastValidGlyphIndex);

            if (width > room)
            {
                consumedWidth = lastValidWidth;
                return lastValidGlyphIndex;
            }
            
            if (currentBreakPoint >= charStart + extent.CharLength)
            {
                consumedWidth = width;
                return extent.GlyphLength;
            }
            
            lastValidWidth = width;
            lastValidGlyphIndex = targetGlyphIndex;
            breakPointIndex++;
        }

        consumedWidth = lastValidWidth;
        return lastValidGlyphIndex;
    }

    private static int FindEmergencyBreakGlyphIndex(
        int width,
        FormatPieceExtent extent,
        out int consumedWidth)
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

        consumedWidth = currentWidth;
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

        var glyphBreakpoint = extent.AdvanceGlyphIndexForChar(0, charBreakpoint);
        SplitExtent(extent, glyphBreakpoint, out left, out right);
    }
    
    private static int ClampWhitespaceExtent(
        int room,
        FormatPieceExtent extent)
    {
        Debug.Assert(extent.Metadata.SourceChars.IsWhiteSpace());
        
        var originalWidth = 0;
        for (var i = 0; i < extent.GlyphLength; i++)
        {
            ref var pos = ref extent.GetGlyphPosition(i);
            var originalAdvance = pos.XAdvance;
            originalWidth += originalAdvance;
            var advance = Math.Min(originalAdvance, room);
            pos.XAdvance = advance;
            room -= advance;
        }

        return originalWidth;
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