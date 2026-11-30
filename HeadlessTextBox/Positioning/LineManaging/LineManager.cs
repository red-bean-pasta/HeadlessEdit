using System.Diagnostics;
using System.Runtime.InteropServices;
using HarfBuzzSharp;
using HeadlessTextBox.Formatting;
using HeadlessTextBox.Positioning.PositionCalculating;

namespace HeadlessTextBox.Positioning.LineManaging;

public class LineManager
{
    public int Height { get; private set; } = 0;
    
    private readonly List<Line> _lines = new(16);

    private ref Line LastLine => ref CollectionsMarshal.AsSpan(_lines)[^1];
    public int LastLineWidth => LastLine.Width;
    public IReadOnlyList<Line> Lines => _lines;
    public ReadOnlySpan<Line> LinesAsSpan => CollectionsMarshal.AsSpan(_lines);

    
    public void AddNewLine()
    {
        _lines.Add(new Line());
    }
    
    public void Append(FormatPieceExtent extent)
    {
        if (extent.CharLength <= 0)
            return;

        var xOffset = 0;
        ref var lastLine = ref LastLine;
        var previousHeight = lastLine.Height;
        if (extent.GlyphLength > 0 && lastLine.GlyphLength == 0)
        {
            var leftBearing = GetFirstCharLeftBearing(extent);
            if (leftBearing < 0) xOffset = -leftBearing;
        }
        lastLine.Append(extent, xOffset);

        Height += lastLine.Height - previousHeight;
    }

    public void Append(int newLineLength, FontExtents fontExtents)
    {
        ref var lastLine = ref LastLine;
        var previousHeight = lastLine.Height;
        lastLine.Append(newLineLength, fontExtents);
        Height += lastLine.Height - previousHeight;
    }

    
    public (int LineIndex, int InLineIndex) FindIndex(int charIndex)
    {
        var (lineIndex, inLineIndex, _) = FindLineWithIndex(charIndex);
        return (lineIndex, inLineIndex);
    }

    public (int LineIndex, int InLineIndex, int TopY) FindLineWithIndex(int charIndex)
    {
        if (charIndex < 0)
            throw new IndexOutOfRangeException();

        var sum = 0;
        var topY = 0;
        for (var i = 0; i < _lines.Count; i++)
        {
            sum += _lines[i].CharLength;
            
            if (sum < charIndex || (sum == charIndex && i < _lines.Count - 1))
            {
                topY += _lines[i].Height;
                continue;
            }

            return (i, charIndex - sum + _lines[i].CharLength, topY);
        }
        
        throw new IndexOutOfRangeException();
    }

    public (int LineIndex, int StartCharIndex, int TopY) FindLineWithHeight(int y)
    {
        if (y < 0)
            throw new ArgumentOutOfRangeException(nameof(y));

        var startCharIndex = 0;
        var topY = 0;
        for (var i = 0; i < _lines.Count; i++)
        {
            var height = _lines[i].Height;
            if (topY + height > y || (topY + height == y && i == _lines.Count - 1))
                return (i, startCharIndex, topY);

            topY += height;
            startCharIndex += _lines[i].CharLength;
        }

        throw new ArgumentOutOfRangeException(nameof(y));
    }
    
    
    public void InvalidateAndRemoveLines(int lineIndex, int length = -1)
    {
        if (lineIndex < 0 || lineIndex > _lines.Count)
            throw new ArgumentOutOfRangeException(nameof(lineIndex));

        if (length < 0)
            length = _lines.Count - lineIndex;
        else if (length > _lines.Count - lineIndex)
            throw new ArgumentOutOfRangeException(nameof(length));

        var removedHeight = 0;
        for (var i = lineIndex; i < lineIndex + length; i++)
            removedHeight += _lines[i].Height;

        _lines.RemoveRange(lineIndex, length);
        Height -= removedHeight;
        Debug.Assert(Height >= 0);
    }


    private static int GetFirstCharLeftBearing(FormatPieceExtent extent)
    {
        var metadata = extent.Metadata;
        
        if (metadata.Format is IMeasurableFormat measurableFormat)
        {
            var character = metadata.SourceChars[0];
            var metrics = measurableFormat.GetGlyphMetrics(character);
            return (int)(metrics.LeftBearing * metadata.Scale);
        }

        if (metadata.Format is IFontFormat fontFormat)
        {
            var id = extent.GlyphInfos[0].Codepoint;
            if (!fontFormat.Font.TryGetGlyphExtents(id, out var extents))
                return 0;
            return extents.XBearing * metadata.Scale;
        }
        
        throw new ArgumentException($"Unknown format type: {metadata.Format.GetType().Name}");
    }
}


public struct Line
{
    public int Width { get; private set; } = 0;
    
    public int CharLength { get; private set; } = 0;
    public int NewLineLength { get; private set; } = 0;
    public int VisibleCharLength => CharLength - NewLineLength;
    
    private readonly List<LineGlyph> _glyphs = new(128);

    public int AboveBaseline { get; private set; } = 0;
    public int BelowBaseline { get; private set; } = 0;

    
    public int Height => AboveBaseline + BelowBaseline;
    public bool IsEmpty => CharLength == 0;
    public int GlyphLength => _glyphs.Count;
    public IReadOnlyList<LineGlyph> Glyphs => _glyphs;
    
    
    public Line()
    { }
    
    
    public void Append(
        FormatPieceExtent extent, 
        int xOffset = 0)
    {
        if (extent.CharLength <= 0)
            return;

        var charOffset = CharLength;
        CharLength += extent.CharLength;

        UpdateVerticalMetrics(extent.FontExtents);
        if (extent.GlyphLength == 0)
            return;

        Width += xOffset;
        var baseCluster = (int)extent.GlyphInfos[0].Cluster;
        for (var i = 0; i < extent.GlyphLength; i++)
        {
            var info = extent.GlyphInfos[i];
            var position = extent.GlyphPositions[i];
            var cluster = (uint)(charOffset + (int)info.Cluster - baseCluster);
            var glyph = new LineGlyph(
                info.Codepoint,
                cluster,
                Width,
                position.XOffset,
                position.YOffset
            );
            _glyphs.Add(glyph);
            
            Width += position.XAdvance;
        }
    }

    public void Append(int newLineLength, FontExtents fontExtents)
    {
        Debug.Assert(newLineLength is >= 0 and <= 2);
        CharLength += newLineLength;
        NewLineLength += newLineLength;
        UpdateVerticalMetrics(fontExtents);
    }

    private void UpdateVerticalMetrics(FontExtents fontExtents)
    {
        var above = fontExtents.LineGap / 2 + Math.Abs(fontExtents.Ascender);
        var below = fontExtents.LineGap / 2 + Math.Abs(fontExtents.Descender);
        if (above > AboveBaseline)
            AboveBaseline = above;
        if (below > BelowBaseline)
            BelowBaseline = below;
    }
}