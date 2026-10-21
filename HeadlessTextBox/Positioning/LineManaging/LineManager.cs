using System.Runtime.InteropServices;
using HeadlessTextBox.Formatting;
using HeadlessTextBox.Positioning.PositionCalculating;

namespace HeadlessTextBox.Positioning.LineManaging;

public class LineManager
{
    public int Height { get; private set; } = 0;
    
    private readonly List<Line> _lines = new(16);

    private ref Line LastLine => ref CollectionsMarshal.AsSpan(_lines)[^1];
    public int LastLineWidth => _lines.Count == 0 ? 0 : LastLine.Width;
    public int TotalHeight => CalculateHeight();
    public IReadOnlyList<Line> Lines => _lines;
    public ReadOnlySpan<Line> LinesAsSpan => CollectionsMarshal.AsSpan(_lines);

    
    public void AddNewLine()
    {
        _lines.Add(new Line());
    }
    
    public void AppendExtent(FormatPieceExtent extent)
    {
        if (extent.GlyphLength <= 0)
            return;

        if (_lines.Count == 0)
            AddNewLine();

        var xOffset = 0;
        ref var lastLine = ref LastLine;
        if (lastLine.IsEmpty)
        {
            var leftBearing = GetFirstCharLeftBearing(extent);
            if (leftBearing < 0) xOffset = -leftBearing;
        }
        lastLine.Append(extent, xOffset);

        Height = CalculateHeight();
    }

    
    public (int LineIndex, int InLineIndex) FindIndex(int charIndex) => FindIndex(charIndex, out _);

    public (int LineIndex, int InLineIndex) FindIndex(int charIndex, out int topY)
    {
        if (charIndex < 0)
            throw new ArgumentOutOfRangeException(nameof(charIndex));

        var sum = 0;
        topY = 0;
        for (var i = 0; i < _lines.Count; i++)
        {
            sum += _lines[i].CharLength;
            
            if (sum < charIndex)
            {
                topY += _lines[i].Height;
                continue;
            }

            return (i, charIndex - sum + _lines[i].CharLength);
        }
        
        throw new IndexOutOfRangeException();
    }

    public int FindLineByHeight(int y, out int startCharIndex, out int topY)
    {
        if (y < 0)
            throw new ArgumentOutOfRangeException(nameof(y));

        startCharIndex = 0;
        topY = 0;
        for (var i = 0; i < _lines.Count; i++)
        {
            var height = _lines[i].Height;
            if (topY + height >= y)
                return i;

            topY += height;
            startCharIndex += _lines[i].CharLength;
        }

        throw new ArgumentOutOfRangeException(nameof(y));
    }
    
    
    public void InvalidateAndRemoveLines(int lineIndex, int length = -1)
    {
        if (length < 0) 
            length = _lines.Count - lineIndex;
        
        _lines.RemoveRange(lineIndex, length);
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
    
    
    private int CalculateHeight()
    {
        return _lines.Sum(l => l.Height);
    }
}


public struct Line
{
    public int Width { get; private set; } = 0;
    
    public int CharLength { get; private set; } = 0;
    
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
        CharLength += extent.CharLength;

        var above = extent.FontExtents.LineGap / 2 + Math.Abs(extent.FontExtents.Ascender);
        var below = extent.FontExtents.LineGap / 2 + Math.Abs(extent.FontExtents.Descender);
        if (above > AboveBaseline)
            AboveBaseline = above;
        if (below > BelowBaseline)
            BelowBaseline = below;
        
        Width += xOffset;
        var baseCluster = extent.GlyphLength > 0 ? (int)extent.GlyphInfos[0].Cluster : 0;
        for (var i = 0; i < extent.GlyphLength; i++)
        {
            var info = extent.GlyphInfos[i];
            var position = extent.GlyphPositions[i];
            var nextCluster = i + 1 < extent.GlyphLength
                ? (int)extent.GlyphInfos[i + 1].Cluster
                : baseCluster + extent.CharLength;
            var glyph = new LineGlyph(
                info.Codepoint,
                nextCluster - (int)info.Cluster,
                Width,
                position.XOffset,
                position.YOffset
            );
            _glyphs.Add(glyph);
            
            Width += position.XAdvance;
        }
    }
}