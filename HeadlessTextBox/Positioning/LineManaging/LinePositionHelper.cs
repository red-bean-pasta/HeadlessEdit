using System.Diagnostics;
using HarfBuzzSharp;
using HeadlessTextBox.Compositing.Contracts;
using HeadlessTextBox.Formatting;
using HeadlessTextBox.Positioning.PositionCalculating;
using HeadlessTextBox.Positioning.SpanEnumerating;
using HeadlessTextBox.Positioning.WordBreaking;
using HeadlessTextBox.TextSegmentation;
using HeadlessTextBox.Utils;
using Icu;

namespace HeadlessTextBox.Positioning.LineManaging;

public static class LinePositionHelper
{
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
        var fontCache = new ScopedFontCache();
        try
        {
            var newLineLength = source.GetTextSpan().TrailingNewLineLength();
            var visibleSource = source[..^newLineLength];
            Debug.Assert(visibleSource.GetTextSpan().IndexNewLine() < 0);

            if (visibleSource.Length > 0)
                ShapeVisibleSource(width, visibleSource, lines, locale, scale, ref fontCache);

            if (newLineLength > 0 || visibleSource.Length == 0)
            {
                var trailingSource = source[^newLineLength..];
                var extents = trailingSource.TryGetFormat(out var format)
                    ? CalculateFontExtents(format, scale, ref fontCache)
                    : default;
                lines.Append(newLineLength, extents);
            }
        }
        finally
        {
            fontCache.Dispose();
        }
    }

    private static void ShapeVisibleSource(
        float width,
        in SourceRef visibleSource,
        LineManager lines,
        Locale? locale,
        int scale,
        ref ScopedFontCache fontCache)
    {
        // Pre-size the paragraph glyph buffer upfront to avoid geometric doubling during shaping
        // while keeping empty and newline-only paragraphs at zero glyph allocation.
        lines.EnsureGlyphCapacity(lines.GlyphsAsSpan.Length + visibleSource.Length);
        using var breakPoints = GetBreakPoints(locale, visibleSource);
        var scaledWidth = LayoutScale.ToScaledClamped(width, scale, int.MaxValue);
        var visibleText = visibleSource.GetTextSpan();
        var context = new LineWrapContext(scaledWidth, lines, breakPoints.AsSpan());

        var addedCharCount = 0;
        using var pieceEnumerator = visibleSource.EnumerateFormatPieces();
        while (pieceEnumerator.MoveNext())
        {
            var (format, length) = pieceEnumerator.Current;
            var text = visibleText.Slice(addedCharCount, length);

            // Finish wrapping and reading glyph bearings for this piece before the next piece
            // can rescale the same cached working font.
            if (format is IFontFormat fontFormat)
            {
                var fonted = fontCache.Resolve(fontFormat);
                var extent = FontFormatHelper.Calculate(text, fonted, scale);
                ShapeExtentToLine(ref context, extent, addedCharCount, fonted);
            }
            else if (format is IMeasurableFormat measurableFormat)
            {
                var extent = MeasurableFormatHelper.Calculate(text, measurableFormat, scale);
                ShapeExtentToLine(ref context, extent, addedCharCount);
            }
            else
            {
                throw new ArgumentException($"Unknown format type: {format.GetType().Name}");
            }

            addedCharCount += length;
        }
    }

    private static FontExtents CalculateFontExtents(
        IFormat format,
        int scale,
        ref ScopedFontCache fontCache)
    {
        if (format is IFontFormat fontFormat)
            return FontFormatHelper.CalculateFontExtents(fontCache.Resolve(fontFormat), scale);

        if (format is IMeasurableFormat measurableFormat)
            return MeasurableFormatHelper.CalculateFontExtents(measurableFormat, scale);

        throw new ArgumentException($"Unknown format type: {format.GetType().Name}");
    }

    private static void ShapeExtentToLine(
        ref LineWrapContext context,
        FormatPieceExtent extent,
        int startCharIndex,
        FontedFormat format)
    {
        if (TryHandleTrivialExtent(context.Lines, extent))
            return;

        var remainingWidth = extent.Width;
        while (extent.CharLength > 0)
        {
            var xOffset = LinePlacementHelper.GetStartOffset(extent, context.Lines.LastLineGlyphCount, format);
            if (TryAppendOrWrapStep(ref context, ref extent, ref startCharIndex, ref remainingWidth, xOffset))
                return;
        }
    }

    private static void ShapeExtentToLine(
        ref LineWrapContext context,
        FormatPieceExtent extent,
        int startCharIndex)
    {
        if (TryHandleTrivialExtent(context.Lines, extent))
            return;

        var remainingWidth = extent.Width;
        while (extent.CharLength > 0)
        {
            var xOffset = LinePlacementHelper.GetStartOffset(extent, context.Lines.LastLineGlyphCount);
            if (TryAppendOrWrapStep(ref context, ref extent, ref startCharIndex, ref remainingWidth, xOffset))
                return;
        }
    }

    private static bool TryHandleTrivialExtent(LineManager lines, FormatPieceExtent extent)
    {
        if (extent.CharLength == 0)
            return true;

        // A zero-glyph extent has zero visual width, so append it directly to preserve Line.CharLength
        // without triggering wrapping or FormatPieceExtent.Slice (which drops chars when GlyphLength == 0).
        if (extent.GlyphLength == 0)
        {
            lines.Append(extent, xOffset: 0);
            return true;
        }

        return false;
    }

    private static bool TryAppendOrWrapStep(
        ref LineWrapContext context,
        ref FormatPieceExtent extent,
        ref int startCharIndex,
        ref int remainingWidth,
        int xOffset)
    {
        var lines = context.Lines;
        var room = context.Width - lines.LastLineWidth - xOffset;
        if (room >= remainingWidth)
        {
            lines.Append(extent, xOffset);
            return true;
        }

        // Advance the breakpoint cursor solely against actually consumed characters so
        // fresh-line retries and emergency mid-word breaks never skip unconsumed breakpoints.
        while (context.BreakPointIndex < context.BreakPoints.Length &&
               context.BreakPoints[context.BreakPointIndex] <= startCharIndex)
        {
            context.BreakPointIndex++;
        }

        var breakGlyphIndex = FindBreakPointGlyphIndex(
            room,
            startCharIndex,
            context.BreakPoints,
            context.BreakPointIndex,
            extent,
            out var leftWidth);
        var consumedAny = AppendSplitWithTrailingWhitespace(
            context.Width,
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
                return false;
            }

            // Fresh line still cannot fit the first unbreakable word: break mid-word at overflow.
            var emergencyBreakGlyph = FindEmergencyBreakGlyphIndex(room, right, out var emergencyLeftWidth);
            AppendSplitWithTrailingWhitespace(
                context.Width,
                right,
                emergencyBreakGlyph,
                emergencyLeftWidth,
                xOffset,
                lines,
                out right,
                out consumedOriginalWidth);
        }

        if (right.CharLength == 0)
            return true;

        var consumedChars = extent.CharLength - right.CharLength;
        AssertException.ThrowIf(
            consumedChars <= 0,
            "Line wrapping failed to advance past current extent.");

        startCharIndex += consumedChars;
        remainingWidth -= consumedOriginalWidth;
        extent = right;
        lines.AddNewLine();
        return false;
    }

    private ref struct LineWrapContext
    {
        public int Width { get; }
        public LineManager Lines { get; }
        public ReadOnlySpan<int> BreakPoints { get; }
        public int BreakPointIndex;

        public LineWrapContext(int width, LineManager lines, ReadOnlySpan<int> breakPoints)
        {
            Width = width;
            Lines = lines;
            BreakPoints = breakPoints;
            BreakPointIndex = 0;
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
}