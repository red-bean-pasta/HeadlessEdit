using HarfBuzzSharp;
using HeadlessTextBox.Compositing.Contracts;
using HeadlessTextBox.Formatting;
using HeadlessTextBox.Positioning;
using HeadlessTextBox.Positioning.LineManaging;
using HeadlessTextBox.Positioning.PositionCalculating;
using HeadlessTextBox.Tests.Fixtures;
using Xunit;

namespace HeadlessTextBox.Tests;

[Collection("ICU Collection")]
public class FontOwnershipTests
{
    private static Face LoadBundledFace()
    {
        var fontPath = Path.Combine(AppContext.BaseDirectory, "Assets", "LiberationSans-Regular.ttf");
        using var blob = Blob.FromFile(fontPath);
        return new Face(blob, 0);
    }

    private sealed class SharedFaceFontFormat : IFontFormat
    {
        public Face Face { get; }
        public int FontSize { get; }

        public SharedFaceFontFormat(Face face, int fontSize)
        {
            Face = face;
            FontSize = fontSize;
        }

        public bool Equals(IFontFormat? other)
            => other is SharedFaceFontFormat f && ReferenceEquals(Face, f.Face) && FontSize == f.FontSize;

        public bool Equals(IFormat? other) => Equals(other as IFontFormat);
        public override bool Equals(object? obj) => Equals(obj as IFontFormat);
        public override int GetHashCode() => HashCode.Combine(Face, FontSize);
    }

    private sealed record LineSnapshot(int Height, int Width, int CharLength, LineGlyph[] Glyphs);

    private static LineSnapshot[] CaptureSnapshot(LineManager manager)
    {
        var snapshots = new LineSnapshot[manager.Lines.Count];
        for (var i = 0; i < snapshots.Length; i++)
        {
            var line = manager.GetLine(i);
            snapshots[i] = new LineSnapshot(
                line.Height,
                line.Width,
                line.CharLength,
                line.Glyphs.ToArray());
        }

        return snapshots;
    }

    private static void AssertSnapshotsEqual(LineSnapshot[] expected, LineSnapshot[] actual)
    {
        Assert.Equal(expected.Length, actual.Length);
        for (var i = 0; i < expected.Length; i++)
        {
            Assert.Equal(expected[i].Height, actual[i].Height);
            Assert.Equal(expected[i].Width, actual[i].Width);
            Assert.Equal(expected[i].CharLength, actual[i].CharLength);
            Assert.Equal(expected[i].Glyphs, actual[i].Glyphs);
        }
    }

    [Fact]
    public void MixedSizesSharingOneFace_WrapAndPlaceBearingsIdenticallyToSeparateFaces()
    {
        using var sharedFace = LoadBundledFace();
        using var separateFaceA = LoadBundledFace();
        using var separateFaceB = LoadBundledFace();

        const string piece1 = "jj alphabeta ";
        const string piece2 = "jj betagamma ";
        const string piece3 = "jj gammadelta ";
        const string piece4 = "jj deltaepsilon";
        var fullText = piece1 + piece2 + piece3 + piece4;

        var sharedFormats = FormatTree.Empty
            .Append(new FormatPiece(new SharedFaceFontFormat(sharedFace, 12), piece1.Length))
            .Append(new FormatPiece(new SharedFaceFontFormat(sharedFace, 28), piece2.Length))
            .Append(new FormatPiece(new SharedFaceFontFormat(sharedFace, 12), piece3.Length))
            .Append(new FormatPiece(new SharedFaceFontFormat(sharedFace, 28), piece4.Length));

        var separateFormats = FormatTree.Empty
            .Append(new FormatPiece(new SharedFaceFontFormat(separateFaceA, 12), piece1.Length))
            .Append(new FormatPiece(new SharedFaceFontFormat(separateFaceB, 28), piece2.Length))
            .Append(new FormatPiece(new SharedFaceFontFormat(separateFaceA, 12), piece3.Length))
            .Append(new FormatPiece(new SharedFaceFontFormat(separateFaceB, 28), piece4.Length));

        // Width fits ~12pt piece1 on line 0 while forcing 28pt 'jj' of piece2 onto a fresh line start.
        const float wrapWidth = 65f;
        var sharedLines = new LineManager();
        var sharedSource = new SourceBuffer(fullText, sharedFormats);
        LinePositionHelper.ShapeSourceAndAppendToLine(wrapWidth, sharedSource[..], sharedLines, locale: null, LayoutScale.Factor);

        var separateLines = new LineManager();
        var separateSource = new SourceBuffer(fullText, separateFormats);
        LinePositionHelper.ShapeSourceAndAppendToLine(wrapWidth, separateSource[..], separateLines, locale: null, LayoutScale.Factor);

        Assert.Equal(separateLines.Height, sharedLines.Height);
        AssertSnapshotsEqual(CaptureSnapshot(separateLines), CaptureSnapshot(sharedLines));

        // Confirm line 0 starts with 12pt 'j' bearing and piece2's line starts with larger 28pt 'j' bearing.
        using var smallFont = new Font(separateFaceA);
        var smallExtent = FontFormatHelper.Calculate("j".AsSpan(), new FontedFormat(new SharedFaceFontFormat(separateFaceA, 12), smallFont), LayoutScale.Factor);
        Assert.True(smallFont.TryGetGlyphExtents(smallExtent.GlyphInfos[0].Codepoint, out var smallGlyphExtents));
        Assert.True(smallGlyphExtents.XBearing < 0);

        using var largeFont = new Font(separateFaceB);
        var largeExtent = FontFormatHelper.Calculate("j".AsSpan(), new FontedFormat(new SharedFaceFontFormat(separateFaceB, 28), largeFont), LayoutScale.Factor);
        Assert.True(largeFont.TryGetGlyphExtents(largeExtent.GlyphInfos[0].Codepoint, out var largeGlyphExtents));
        Assert.True(largeGlyphExtents.XBearing < smallGlyphExtents.XBearing);

        Assert.Equal(-smallGlyphExtents.XBearing, sharedLines.GetLine(0).Glyphs[0].X);
        var hasLargeStartBearing = false;
        for (var i = 0; i < sharedLines.Lines.Count; i++)
        {
            var sharedLine = sharedLines.GetLine(i);
            if (sharedLine.GlyphLength > 0 &&
                sharedLine.Glyphs[0].X == -largeGlyphExtents.XBearing)
            {
                hasLargeStartBearing = true;
                break;
            }
        }
        Assert.True(hasLargeStartBearing);
    }

    [Fact]
    public void ConcurrentLayoutsSharingOneFace_ProduceExactGoldenMetricsAcrossSizes()
    {
        using var sharedFace = LoadBundledFace();
        int[] sizes = { 12, 16, 24, 32 };
        const string text = "jj office waffle first flight adjusted across multiple lines\n";
        const float wrapWidth = 140f;

        var formats = sizes.Select(s => new SharedFaceFontFormat(sharedFace, s)).ToArray();
        var golden = new LineSnapshot[sizes.Length][];
        var goldenTotalHeight = new int[sizes.Length];

        for (var i = 0; i < sizes.Length; i++)
        {
            var source = new SourceBuffer(text, new FormatTree(new FormatPiece(formats[i], text.Length)));
            var lines = new LineManager();
            LinePositionHelper.ShapeSourceAndAppendToLine(wrapWidth, source[..], lines, locale: null, LayoutScale.Factor);
            golden[i] = CaptureSnapshot(lines);
            goldenTotalHeight[i] = lines.Height;
        }

        const int threadCount = 8;
        const int iterationsPerThread = 40;
        using var barrier = new Barrier(threadCount);
        var tasks = new Task[threadCount];

        for (var t = 0; t < threadCount; t++)
        {
            var threadIndex = t;
            tasks[t] = Task.Run(() =>
            {
                var sizeIndex = threadIndex % sizes.Length;
                var source = new SourceBuffer(text, new FormatTree(new FormatPiece(formats[sizeIndex], text.Length)));
                barrier.SignalAndWait();

                for (var iter = 0; iter < iterationsPerThread; iter++)
                {
                    var currentIndex = (sizeIndex + iter) % sizes.Length;
                    var currentSource = currentIndex == sizeIndex
                        ? source
                        : new SourceBuffer(text, new FormatTree(new FormatPiece(formats[currentIndex], text.Length)));
                    var lines = new LineManager();
                    LinePositionHelper.ShapeSourceAndAppendToLine(wrapWidth, currentSource[..], lines, locale: null, LayoutScale.Factor);

                    Assert.Equal(goldenTotalHeight[currentIndex], lines.Height);
                    AssertSnapshotsEqual(golden[currentIndex], CaptureSnapshot(lines));
                }
            });
        }

        Task.WaitAll(tasks);
    }

    [Theory]
    [InlineData("\n")]
    [InlineData("\r\n")]
    public void NewlineOnlyParagraph_WithFontFormat_UsesFormatVerticalMetrics(string newline)
    {
        using var sharedFace = LoadBundledFace();
        var format = new SharedFaceFontFormat(sharedFace, 24);
        using var refFont = new Font(sharedFace);
        var expectedExtents = FontFormatHelper.CalculateFontExtents(new FontedFormat(format, refFont), LayoutScale.Factor);

        var referenceLines = new LineManager();
        referenceLines.AddNewLine();
        referenceLines.Append(newline.Length, expectedExtents);
        var expectedHeight = referenceLines.Height;
        Assert.True(expectedHeight > 0);

        var source = new SourceBuffer(newline, new FormatTree(new FormatPiece(format, newline.Length)));
        var lines = new LineManager();
        LinePositionHelper.ShapeSourceAndAppendToLine(200f, source[..], lines, locale: null, LayoutScale.Factor);

        var line = Assert.Single(lines.Lines);
        Assert.Equal(newline.Length, line.CharLength);
        Assert.Equal(newline.Length, line.NewLineLength);
        Assert.Equal(0, line.GlyphLength);
        Assert.Equal(expectedHeight, line.Height);
        Assert.Equal(expectedHeight, lines.Height);
    }

    [Fact]
    public void EmptyParagraphAndTrailingNewlineWithDifferentSize_UseExpectedFontExtents()
    {
        using var sharedFace = LoadBundledFace();
        var small = new SharedFaceFontFormat(sharedFace, 12);
        var large = new SharedFaceFontFormat(sharedFace, 28);

        using var refFont = new Font(sharedFace);
        var expectedLargeExtents = FontFormatHelper.CalculateFontExtents(new FontedFormat(large, refFont), LayoutScale.Factor);
        var referenceLines = new LineManager();
        referenceLines.AddNewLine();
        referenceLines.Append(1, expectedLargeExtents);
        var expectedLargeHeight = referenceLines.Height;
        Assert.True(expectedLargeHeight > 0);

        // Empty slice over formatted storage exercises visibleSource.Length == 0 with TryGetFormat == true.
        var backedSource = new SourceBuffer("x", new FormatTree(new FormatPiece(large, 1)));
        var emptyFormattedLines = new LineManager();
        LinePositionHelper.ShapeSourceAndAppendToLine(200f, backedSource[..0], emptyFormattedLines, locale: null, LayoutScale.Factor);
        var emptyFormattedLine = Assert.Single(emptyFormattedLines.Lines);
        Assert.Equal(0, emptyFormattedLine.CharLength);
        Assert.Equal(expectedLargeHeight, emptyFormattedLine.Height);

        // Truly unformatted empty SourceBuffer falls back to default (zero) extents.
        var unformattedSource = new SourceBuffer();
        var unformattedLines = new LineManager();
        LinePositionHelper.ShapeSourceAndAppendToLine(200f, unformattedSource[..], unformattedLines, locale: null, LayoutScale.Factor);
        Assert.Equal(0, unformattedLines.Height);

        // Trailing newline in a larger font size sharing the same Face updates line height accurately.
        var mixedFormats = FormatTree.Empty
            .Append(new FormatPiece(small, 2))
            .Append(new FormatPiece(large, 1));
        var mixedSource = new SourceBuffer("ab\n", mixedFormats);
        var mixedLines = new LineManager();
        LinePositionHelper.ShapeSourceAndAppendToLine(200f, mixedSource[..], mixedLines, locale: null, LayoutScale.Factor);
        var mixedLine = Assert.Single(mixedLines.Lines);
        Assert.Equal(expectedLargeHeight, mixedLine.Height);
    }

    [Fact]
    public void StandaloneLineManagerAppend_WithFontFormatNegativeBearing_OffsetsOnlyEmptyLineStart()
    {
        const string text = "jj";
        using var format = new TestFontFormat(fontSize: 20);
        using var workingFont = new Font(format.Face);
        var fonted = new FontedFormat(format, workingFont);
        var shaped1 = FontFormatHelper.Calculate(text.AsSpan(), fonted, LayoutScale.Factor);
        var shaped2 = FontFormatHelper.Calculate(text.AsSpan(), fonted, LayoutScale.Factor);
        Assert.True(workingFont.TryGetGlyphExtents(shaped1.GlyphInfos[0].Codepoint, out var glyphExtents));
        Assert.True(glyphExtents.XBearing < 0);

        var manager = new LineManager();
        manager.AddNewLine();
        manager.Append(shaped1);

        var line = manager.Lines[0];
        var expectedOffset = -glyphExtents.XBearing;
        Assert.Equal(expectedOffset, manager.GetLine(0).Glyphs[0].X);
        Assert.Equal(shaped1.Width + expectedOffset, line.Width);

        // Appending onto a non-empty line must not add another start offset.
        var widthBeforeSecond = line.Width;
        manager.Append(shaped2);
        line = manager.Lines[0];
        Assert.Equal(widthBeforeSecond, manager.GetLine(0).Glyphs[2].X);
        Assert.Equal(widthBeforeSecond + shaped2.Width, line.Width);
    }

    [Fact]
    public void ScopedFontCache_KeysByReferenceIdentityAndDisposesIdempotently()
    {
        using var faceA = LoadBundledFace();
        using var faceB = LoadBundledFace();

        var cache = new ScopedFontCache();
        try
        {
            var fontA1 = cache.GetOrCreate(faceA);
            var fontA2 = cache.GetOrCreate(faceA);
            var fontB1 = cache.GetOrCreate(faceB);
            var fontB2 = cache.GetOrCreate(faceB);

            Assert.Same(fontA1, fontA2);
            Assert.Same(fontB1, fontB2);
            Assert.NotSame(fontA1, fontB1);
        }
        finally
        {
            cache.Dispose();
            cache.Dispose();
        }
    }

    [Fact]
    public void ScopedFontCache_NullFace_ThrowsArgumentNullException()
    {
        using var cache = new ScopedFontCache();
        try
        {
            cache.GetOrCreate(null!);
            Assert.True(false, "Expected ArgumentNullException.");
        }
        catch (ArgumentNullException)
        {
        }
    }

    [Fact]
    public void InvalidFontFormatContracts_FailLoudly()
    {
        using var sharedFace = LoadBundledFace();
        var nullFaceFormat = new SharedFaceFontFormat(null!, 16);
        var nonPositiveSizeFormat = new SharedFaceFontFormat(sharedFace, 0);

        Assert.Throws<InvalidOperationException>(() =>
            FontFormatHelper.CreateScaledFont(nullFaceFormat, LayoutScale.Factor));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            FontFormatHelper.CreateScaledFont(nonPositiveSizeFormat, LayoutScale.Factor));

        var nullFaceVisibleSource = new SourceBuffer("ab", new FormatTree(new FormatPiece(nullFaceFormat, 2)));
        Assert.Throws<InvalidOperationException>(() =>
            LinePositionHelper.ShapeSourceAndAppendToLine(100f, nullFaceVisibleSource[..], new LineManager(), null, LayoutScale.Factor));

        var nullFaceNewlineSource = new SourceBuffer("\n", new FormatTree(new FormatPiece(nullFaceFormat, 1)));
        Assert.Throws<InvalidOperationException>(() =>
            LinePositionHelper.ShapeSourceAndAppendToLine(100f, nullFaceNewlineSource[..], new LineManager(), null, LayoutScale.Factor));

        var badSizeSource = new SourceBuffer("ab", new FormatTree(new FormatPiece(nonPositiveSizeFormat, 2)));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            LinePositionHelper.ShapeSourceAndAppendToLine(100f, badSizeSource[..], new LineManager(), null, LayoutScale.Factor));

        using var validFormat = new TestFontFormat();
        using var workingFont = new Font(validFormat.Face);
        var fonted = new FontedFormat(validFormat, workingFont);
        var fontExtent = FontFormatHelper.Calculate("a".AsSpan(), fonted, LayoutScale.Factor);
        try
        {
            LinePlacementHelper.GetStartOffset(fontExtent, 0, default(FontedFormat));
            Assert.True(false, "Expected ArgumentNullException.");
        }
        catch (ArgumentNullException)
        {
        }

        var measurableExtent = MeasurableFormatHelper.Calculate("a".AsSpan(), new TestMeasurableFormat(), LayoutScale.Factor);
        try
        {
            LinePlacementHelper.GetStartOffset(measurableExtent, 0, fonted);
            Assert.True(false, "Expected ArgumentException.");
        }
        catch (ArgumentException)
        {
        }
    }
}
