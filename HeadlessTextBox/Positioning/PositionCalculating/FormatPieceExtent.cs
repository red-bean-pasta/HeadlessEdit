using System.Diagnostics;
using HarfBuzzSharp;
using HeadlessTextBox.Formatting;
using HeadlessTextBox.Positioning.LineManaging;

namespace HeadlessTextBox.Positioning.PositionCalculating;


public ref struct FormatPieceExtent
{
    public FontExtents FontExtents { get; }
    public ReadOnlySpan<GlyphInfo> GlyphInfos { get; }
    private readonly Span<GlyphPosition> _glyphPositions;
    
    public Headings Metadata { get; }


    private int _height = -1;
    public int Height => CalculateHeight();
    private int _width = -1;
    public int Width => CalculateWidth();
    public int GlyphLength => GlyphInfos.Length;
    public int CharLength => Metadata.SourceChars.Length;
    public ReadOnlySpan<GlyphPosition> GlyphPositions => _glyphPositions;
    
    
    private FormatPieceExtent(
        FontExtents fontExtents,
        ReadOnlySpan<GlyphInfo> glyphInfos, 
        Span<GlyphPosition> glyphPositions,
        Headings metadata)
    {
        FontExtents = fontExtents;

        GlyphInfos = glyphInfos;
        _glyphPositions = glyphPositions;
        
        Metadata = metadata;
    }

    public static FormatPieceExtent Build(
        FontExtents fontExtents,
        ReadOnlySpan<GlyphInfo> glyphInfos, 
        Span<GlyphPosition> glyphPositions,
        IFormat format,
        int scale,
        ReadOnlySpan<char> sourceChars)
    {
        return new FormatPieceExtent(fontExtents,
            glyphInfos, glyphPositions, new Headings(sourceChars, format, scale));
    }
    

    private FormatPieceExtent Empty() => new(FontExtents, default, default, Metadata.Empty());


    public ref GlyphPosition GetGlyphPosition(int index) => ref _glyphPositions[index];


    private int CalculateWidth()
    {
        if (_width < 0)
            _width = CalculateSliceWidth(0, GlyphInfos.Length);
        return _width;
    }

    private int CalculateHeight()
    {
        if (_height < 0)
            _height = FontExtents.CalculateHeight();
        return _height;
    }

    public int CalculateSliceWidth(int glyphStart, int glyphLength)
    {
        var sum = 0;
        for (var i = glyphStart; i < glyphStart + glyphLength; i++) 
            sum += GlyphPositions[i].XAdvance;
        return sum;
    }


    /// <summary>
    /// Maps a local character offset in <c>[0, CharLength]</c> to the cluster-aligned glyph index
    /// whose cluster starts at or before <paramref name="charOffset"/>.
    /// </summary>
    public int FindGlyphIndexForChar(int charOffset)
    {
        if (charOffset < 0 || charOffset > CharLength)
            throw new ArgumentOutOfRangeException(nameof(charOffset));

        if (charOffset == 0 || GlyphInfos.Length == 0)
            return 0;

        if (charOffset == CharLength)
            return GlyphInfos.Length;

        var baseCluster = (int)GlyphInfos[0].Cluster;
        var low = 0;
        var high = GlyphInfos.Length - 1;
        var result = 0;

        while (low <= high)
        {
            var mid = low + (high - low) / 2;
            var glyphCharStart = (int)GlyphInfos[mid].Cluster - baseCluster;

            if (glyphCharStart <= charOffset)
            {
                result = mid;
                low = mid + 1;
            }
            else
            {
                high = mid - 1;
            }
        }

        // Snap to the start of the matched cluster so multi-glyph clusters are never split.
        var targetCluster = GlyphInfos[result].Cluster;
        while (result > 0 && GlyphInfos[result - 1].Cluster == targetCluster)
            result--;

        return result;
    }

    /// <summary>
    /// Advances a cluster-aligned <paramref name="startGlyphIndex"/> forward to the cluster-aligned
    /// glyph index matching <paramref name="charOffset"/> without binary-searching the full extent.
    /// </summary>
    internal int AdvanceGlyphIndexForChar(int startGlyphIndex, int charOffset)
    {
        if (startGlyphIndex < 0 || startGlyphIndex > GlyphInfos.Length)
            throw new ArgumentOutOfRangeException(nameof(startGlyphIndex));
        if (charOffset < 0 || charOffset > CharLength)
            throw new ArgumentOutOfRangeException(nameof(charOffset));

        if (charOffset == 0 || GlyphInfos.Length == 0)
            return 0;

        if (charOffset == CharLength)
            return GlyphInfos.Length;

        if (startGlyphIndex == GlyphInfos.Length)
            throw new ArgumentOutOfRangeException(nameof(startGlyphIndex));

        Debug.Assert(startGlyphIndex == 0 || GlyphInfos[startGlyphIndex].Cluster != GlyphInfos[startGlyphIndex - 1].Cluster);

        var baseCluster = (int)GlyphInfos[0].Cluster;
        if ((int)GlyphInfos[startGlyphIndex].Cluster - baseCluster > charOffset)
            throw new ArgumentOutOfRangeException(nameof(startGlyphIndex));

        var cursor = startGlyphIndex;
        while (true)
        {
            var nextClusterGlyph = GetClusterEndGlyph(cursor);
            if (nextClusterGlyph >= GlyphInfos.Length || (int)GlyphInfos[nextClusterGlyph].Cluster - baseCluster > charOffset)
                return cursor;

            cursor = nextClusterGlyph;
        }
    }

    /// <summary>
    /// Returns the exclusive glyph index marking the end of the cluster starting at <paramref name="glyphIndex"/>.
    /// </summary>
    public int GetClusterEndGlyph(int glyphIndex)
    {
        if (glyphIndex < 0 || glyphIndex >= GlyphInfos.Length)
            throw new ArgumentOutOfRangeException(nameof(glyphIndex));

        var cluster = GlyphInfos[glyphIndex].Cluster;
        var end = glyphIndex + 1;
        while (end < GlyphInfos.Length && GlyphInfos[end].Cluster == cluster)
            end++;

        return end;
    }

    public FormatPieceExtent Slice(int start, int length = -1)
    {
        if (length < 0) 
            length = GlyphLength - start;
        
        if (length == 0)
            return Empty();

        Debug.Assert(start == 0 || GlyphInfos[start].Cluster != GlyphInfos[start - 1].Cluster);
        Debug.Assert(start + length >= GlyphInfos.Length || GlyphInfos[start + length].Cluster != GlyphInfos[start + length - 1].Cluster);
        
        var baseCluster = (int)GlyphInfos[0].Cluster;
        var charStart = (int)GlyphInfos[start].Cluster - baseCluster;
        var charLength = start + length >= GlyphInfos.Length
            ? CharLength - charStart
            : (int)GlyphInfos[start + length].Cluster - baseCluster - charStart;
        
        return new FormatPieceExtent(FontExtents,
            GlyphInfos.Slice(start, length), _glyphPositions.Slice(start, length), new Headings(Metadata.SourceChars.Slice(charStart, charLength), Metadata.Format, Metadata.Scale));
    }
    
    
    public readonly ref struct Headings
    {
        public ReadOnlySpan<char> SourceChars { get; }
        public IFormat Format { get; }
        public int Scale { get; }
        
        public Headings(
            ReadOnlySpan<char> sourceChars,
            IFormat format, 
            int scale)
        {
            Format = format;
            SourceChars = sourceChars;
            Scale = scale;
        }
        
        public Headings Empty() => new(default, Format, Scale);
    }
}