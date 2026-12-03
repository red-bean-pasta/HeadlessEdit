using System.Diagnostics;
using System.Runtime.InteropServices;
using HarfBuzzSharp;
using HeadlessTextBox.Positioning.PositionCalculating;
using HeadlessTextBox.Utils;

namespace HeadlessTextBox.Positioning.LineManaging;

public class LineManager
{
    public int Height { get; private set; } = 0;
    
    private readonly List<Line> _lines = new(16);
    private readonly List<LineGlyph> _glyphs = new();

    private ref Line LastLine => ref CollectionsMarshal.AsSpan(_lines)[^1];
    public int LastLineWidth => LastLine.Width;
    public int LastLineGlyphCount => LastLine.GlyphLength;
    public IReadOnlyList<Line> Lines => _lines;
    public ReadOnlySpan<Line> LinesAsSpan => CollectionsMarshal.AsSpan(_lines);
    public IReadOnlyList<LineGlyph> Glyphs => _glyphs;
    public ReadOnlySpan<LineGlyph> GlyphsAsSpan => CollectionsMarshal.AsSpan(_glyphs);

    public LineView GetLine(int lineIndex)
    {
        if ((uint)lineIndex >= (uint)_lines.Count)
            throw new ArgumentOutOfRangeException(nameof(lineIndex));

        var line = _lines[lineIndex];
        return new LineView(line, CollectionsMarshal.AsSpan(_glyphs).Slice(line.GlyphStart, line.GlyphLength));
    }

    public void EnsureGlyphCapacity(int minimumCapacity)
    {
        if (minimumCapacity < 0)
            throw new ArgumentOutOfRangeException(nameof(minimumCapacity));

        _glyphs.EnsureCapacity(minimumCapacity);
    }
    
    public void AddNewLine()
    {
        _lines.Add(new Line(_glyphs.Count));
    }
    
    public void Append(FormatPieceExtent extent)
    {
        if (extent.CharLength > 0)
            Append(extent, LinePlacementHelper.GetStartOffset(extent, LastLineGlyphCount));
    }

    public void Append(FormatPieceExtent extent, int xOffset)
    {
        if (extent.CharLength <= 0)
            return;

        ref var lastLine = ref LastLine;
        var previousHeight = lastLine.Height;
        AssertException.ThrowIf(
            lastLine.GlyphStart + lastLine.GlyphLength != _glyphs.Count,
            "Last line glyph range is out of sync with LineManager glyph storage.");

        var newWidth = lastLine.Width;
        if (extent.GlyphLength > 0)
            newWidth = AppendGlyphs(extent, lastLine.CharLength, newWidth, xOffset);

        lastLine.AppendMetrics(newWidth, extent.CharLength, extent.GlyphLength, extent.FontExtents);
        Height += lastLine.Height - previousHeight;
    }

    public void Append(int newLineLength, FontExtents fontExtents)
    {
        ref var lastLine = ref LastLine;
        var previousHeight = lastLine.Height;
        lastLine.AppendNewLine(newLineLength, fontExtents);
        Height += lastLine.Height - previousHeight;
    }

    private int AppendGlyphs(FormatPieceExtent extent, int charOffset, int lineWidth, int xOffset)
    {
        _glyphs.EnsureCapacity(_glyphs.Count + extent.GlyphLength);
        lineWidth += xOffset;
        var baseCluster = (int)extent.GlyphInfos[0].Cluster;
        for (var i = 0; i < extent.GlyphLength; i++)
        {
            var info = extent.GlyphInfos[i];
            var position = extent.GlyphPositions[i];
            var cluster = (uint)(charOffset + (int)info.Cluster - baseCluster);
            _glyphs.Add(new LineGlyph(
                info.Codepoint,
                cluster,
                lineWidth,
                position.XOffset,
                position.YOffset));

            lineWidth += position.XAdvance;
        }

        return lineWidth;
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
    
    
    public void RemoveLinesFrom(int lineIndex)
    {
        if (lineIndex < 0 || lineIndex > _lines.Count)
            throw new ArgumentOutOfRangeException(nameof(lineIndex));

        if (lineIndex == _lines.Count)
            return;

        var firstRemovedGlyphIndex = _lines[lineIndex].GlyphStart;
        AssertException.ThrowIf(
            firstRemovedGlyphIndex < 0 || firstRemovedGlyphIndex > _glyphs.Count,
            "Line glyph start is out of sync with LineManager glyph storage.");

        var removedHeight = 0;
        for (var i = lineIndex; i < _lines.Count; i++)
            removedHeight += _lines[i].Height;

        _lines.RemoveRange(lineIndex, _lines.Count - lineIndex);
        _glyphs.RemoveRange(firstRemovedGlyphIndex, _glyphs.Count - firstRemovedGlyphIndex);
        Height -= removedHeight;

        AssertException.ThrowIf(Height < 0, "LineManager height became negative after removing lines.");
        AssertException.ThrowIf(
            _lines.Count == 0
                ? _glyphs.Count != 0
                : _lines[^1].GlyphStart + _lines[^1].GlyphLength != _glyphs.Count,
            "LineManager glyph buffer end is out of sync after removing lines.");
    }
}


public struct Line
{
    public int Width { get; private set; }
    
    public int CharLength { get; private set; }
    public int NewLineLength { get; private set; }
    public int VisibleCharLength => CharLength - NewLineLength;

    public int AboveBaseline { get; private set; }
    public int BelowBaseline { get; private set; }

    public int GlyphStart { get; }
    public int GlyphLength { get; private set; }
    
    public int Height => AboveBaseline + BelowBaseline;
    public bool IsEmpty => CharLength == 0;

    /// <summary>
    /// Initializes an empty line starting at <paramref name="glyphStart"/> in its owning
    /// <see cref="LineManager"/> glyph buffer. Intended for <see cref="LineManager"/> management.
    /// </summary>
    public Line(int glyphStart) : this()
    {
        AssertException.ThrowIf(glyphStart < 0, "Line glyph start cannot be negative.");
        GlyphStart = glyphStart;
    }

    /// <summary>
    /// Updates character/glyph counts, width, and vertical metrics after appending a shaped run.
    /// Intended for <see cref="LineManager"/> management.
    /// </summary>
    public void AppendMetrics(int newWidth, int addedChars, int addedGlyphs, FontExtents fontExtents)
    {
        AssertException.ThrowIf(addedChars <= 0, "Added character count must be positive.");
        AssertException.ThrowIf(addedGlyphs < 0, "Added glyph count cannot be negative.");

        Width = newWidth;
        CharLength += addedChars;
        GlyphLength += addedGlyphs;
        UpdateVerticalMetrics(fontExtents);
    }

    /// <summary>
    /// Updates trailing newline length and vertical metrics.
    /// Intended for <see cref="LineManager"/> management.
    /// </summary>
    public void AppendNewLine(int newLineLength, FontExtents fontExtents)
    {
        AssertException.ThrowIf(newLineLength is < 0 or > 2, "Newline length must be between 0 and 2.");

        CharLength += newLineLength;
        NewLineLength += newLineLength;
        UpdateVerticalMetrics(fontExtents);
    }

    private void UpdateVerticalMetrics(FontExtents fontExtents)
    {
        AboveBaseline = Math.Max(AboveBaseline, fontExtents.LineGap / 2 + Math.Abs(fontExtents.Ascender));
        BelowBaseline = Math.Max(BelowBaseline, fontExtents.LineGap / 2 + Math.Abs(fontExtents.Descender));
    }
}

public readonly ref struct LineView
{
    private readonly Line _line;

    public int Width => _line.Width;
    public int CharLength => _line.CharLength;
    public int NewLineLength => _line.NewLineLength;
    public int VisibleCharLength => _line.VisibleCharLength;
    public int AboveBaseline => _line.AboveBaseline;
    public int BelowBaseline => _line.BelowBaseline;
    public int GlyphStart => _line.GlyphStart;
    public int GlyphLength => _line.GlyphLength;
    public int Height => _line.Height;
    public bool IsEmpty => _line.IsEmpty;
    public ReadOnlySpan<LineGlyph> Glyphs { get; }

    public LineView(Line line, ReadOnlySpan<LineGlyph> glyphs)
    {
        if (glyphs.Length != line.GlyphLength)
            throw new ArgumentException("Glyph span length must match Line.GlyphLength.", nameof(glyphs));

        _line = line;
        Glyphs = glyphs;
    }
}