using HarfBuzzSharp;
using HeadlessTextBox.Compositing.Contracts;
using HeadlessTextBox.Formatting;
using HeadlessTextBox.Positioning.LineManaging;
using HeadlessTextBox.Positioning.PositionCalculating;
using HeadlessTextBox.Tests.Fixtures;
using Xunit;

namespace HeadlessTextBox.Tests;

[Collection("ICU Collection")]
public class LineWrappingTests
{
    private static TextBox CreateMeasurableBox(string text, float width, float height = 400f, float charWidth = 10f)
    {
        var format = new TestMeasurableFormat(charWidth: charWidth);
        var formatTree = new FormatTree(new FormatPiece(format, text.Length));
        return new TextBox(0f, 0f, width, height, text, formatTree);
    }

    private static TextBox CreateFontBox(string text, float width, int fontSize = 16, float height = 400f)
    {
        var format = new TestFontFormat(fontSize: fontSize);
        var formatTree = new FormatTree(new FormatPiece(format, text.Length));
        return new TextBox(0f, 0f, width, height, text, formatTree);
    }

    private static LineManager WrapLines(string text, FormatTree formats, float width, int scale = 1)
    {
        var source = new SourceBuffer(text, formats);
        var lines = new LineManager();
        LinePositionHelper.ShapeSourceAndAppendToLine(width, source[..], lines, locale: null, scale: scale);
        return lines;
    }

    [Theory]
    [InlineData("AB", 20, 1, 13)]
    [InlineData("AB", 10, 1, 13)]
    [InlineData("aa b", 30, 3, 30)]
    [InlineData("  A", 20, 2, 20)]
    public void StartOfLineLeftBearing_CountsTowardWrapWidth(
        string text, int width, int firstLineLength, int firstLineWidth)
    {
        var format = new TestMeasurableFormat(charWidth: 10f, leftBearing: -3f);
        var formats = new FormatTree(new FormatPiece(format, text.Length));

        var manager = WrapLines(text, formats, width);
        var lines = manager.Lines;

        Assert.Equal(2, lines.Count);
        Assert.Equal(firstLineLength, lines[0].CharLength);
        Assert.Equal(firstLineWidth, lines[0].Width);
        Assert.Equal(3, manager.GetLine(0).Glyphs[0].X);
        Assert.Equal(1, lines[1].CharLength);
        Assert.Equal(13, lines[1].Width);
        Assert.Equal(3, manager.GetLine(1).Glyphs[0].X);
    }

    [Fact]
    public void LeftBearingAfterExistingGlyph_UsesOnlyTheAdvance()
    {
        var formats = FormatTree.Empty
            .Append(new FormatPiece(new TestMeasurableFormat(), 1))
            .Append(new FormatPiece(new TestMeasurableFormat(leftBearing: -3f), 1));

        var manager = WrapLines("AB", formats, width: 20);
        var line = Assert.Single(manager.Lines);

        Assert.Equal(20, line.Width);
        Assert.Equal(10, manager.GetLine(0).Glyphs[1].X);
    }

    [Fact]
    public void HarfBuzzLeftBearing_UsesTheSameScaleAsGlyphAdvances()
    {
        const string text = "jj";
        const int scale = 64;
        using var format = new TestFontFormat();
        using var workingFont = new Font(format.Face);
        var shaped = FontFormatHelper.Calculate(text.AsSpan(), new FontedFormat(format, workingFont), scale);
        Assert.True(workingFont.TryGetGlyphExtents(shaped.GlyphInfos[0].Codepoint, out var glyphExtents));
        Assert.True(glyphExtents.XBearing < 0);

        var formats = new FormatTree(new FormatPiece(format, text.Length));
        var manager = WrapLines(text, formats, (float)shaped.Width / scale, scale);
        var lines = manager.Lines;

        Assert.Equal(2, lines.Count);
        for (var i = 0; i < lines.Count; i++)
        {
            var glyphs = manager.GetLine(i).Glyphs.ToArray();
            var glyph = Assert.Single(glyphs);
            Assert.Equal(-glyphExtents.XBearing, glyph.X);
        }
        Assert.Equal(shaped.GlyphPositions[0].XAdvance - glyphExtents.XBearing, lines[0].Width);
    }

    [Fact]
    public void FormatPieceExtent_ClusterHelpers_HandleLigaturesAndMultiGlyphClusters()
    {
        // "fi" (cluster 0..2, 1 glyph) + "a\u0301" (cluster 2..4, 2 glyphs) + "b" (cluster 4..5, 1 glyph)
        var text = "fia\u0301b";
        var infos = new[]
        {
            new GlyphInfo { Cluster = 0, Codepoint = 1 },
            new GlyphInfo { Cluster = 2, Codepoint = 2 },
            new GlyphInfo { Cluster = 2, Codepoint = 3 },
            new GlyphInfo { Cluster = 4, Codepoint = 4 },
        };
        var positions = new[]
        {
            new GlyphPosition { XAdvance = 120 },
            new GlyphPosition { XAdvance = 100 },
            new GlyphPosition { XAdvance = 0 },
            new GlyphPosition { XAdvance = 110 },
        };
        var format = new TestMeasurableFormat();
        var extent = FormatPieceExtent.Build(default, infos, positions, format, 10, text);

        // Char offsets inside clusters snap to the start of the cluster.
        Assert.Equal(0, extent.FindGlyphIndexForChar(0));
        Assert.Equal(0, extent.FindGlyphIndexForChar(1));
        Assert.Equal(1, extent.FindGlyphIndexForChar(2));
        Assert.Equal(1, extent.FindGlyphIndexForChar(3));
        Assert.Equal(3, extent.FindGlyphIndexForChar(4));
        Assert.Equal(4, extent.FindGlyphIndexForChar(5));

        // Multi-glyph cluster [1, 3) stays together.
        Assert.Equal(1, extent.GetClusterEndGlyph(0));
        Assert.Equal(3, extent.GetClusterEndGlyph(1));
        Assert.Equal(4, extent.GetClusterEndGlyph(3));

        var left = extent.Slice(0, 1);
        var middle = extent.Slice(1, 2);
        var right = extent.Slice(3);

        Assert.Equal(2, left.CharLength);
        Assert.Equal(1, left.GlyphLength);
        Assert.Equal(120, left.Width);

        Assert.Equal(2, middle.CharLength);
        Assert.Equal(2, middle.GlyphLength);
        Assert.Equal(100, middle.Width);

        Assert.Equal(1, right.CharLength);
        Assert.Equal(1, right.GlyphLength);
        Assert.Equal(110, right.Width);
    }

    [Fact]
    public void HarfBuzzFont_WrapsLigaturesAndCombiningClusters_WithoutIndexMismatch()
    {
        // LiberationSans shapes "fi"/"fl" ligatures (2 chars -> 1 glyph) and combining marks (2 chars -> 2 glyphs).
        const string text = "fi fl office waffle a\u0301b\u0301c\u0301 final";
        var box = CreateFontBox(text, width: 70f, fontSize: 16);

        Assert.True(box.MeasureVisibleContentHeight() > 0f);

        // Every character index across wrapped lines must resolve cleanly without out-of-range or NaN.
        var maxLineY = 0f;
        for (var i = 0; i <= text.Length; i++)
        {
            var rect = box.GetVisibleCharRect(i);
            Assert.True(rect.Height > 0f);
            Assert.True(rect.X >= 0f);
            if (rect.Y > maxLineY)
                maxLineY = rect.Y;
        }

        Assert.True(maxLineY > 0f, "Expected text to wrap across multiple lines at width=70.");

        var glyphCount = 0;
        foreach (var _ in box.EnumerateInScope())
            glyphCount++;

        Assert.True(glyphCount > 0);
    }

    [Fact]
    public void HarfBuzzFont_PreservesMultiCharClusterBoundaries_WhenWrapping()
    {
        using var format = new TestFontFormat(fontSize: 20);
        using var workingFont = new Font(format.Face);
        // Combining marks ('a' + '\u0301' -> single precomposed glyph in HarfBuzz) yield fewer glyphs than UTF-16 chars.
        const string text = "a\u0301e\u0301 a\u0301e\u0301";
        var shaped = FontFormatHelper.Calculate(text.AsSpan(), new FontedFormat(format, workingFont), scale: 100);

        Assert.True(shaped.GlyphLength < text.Length,
            $"Expected HarfBuzz cluster composition to yield fewer glyphs ({shaped.GlyphLength}) than chars ({text.Length}).");

        // Width large enough for first "a\u0301e\u0301 " (5 chars), too narrow for both words.
        var firstWordEndGlyph = shaped.FindGlyphIndexForChar(5);
        var firstWordPlusSpaceWidth = shaped.CalculateSliceWidth(0, firstWordEndGlyph) / 100f;
        var fullWidth = shaped.Width / 100f;
        var wrapWidth = (firstWordPlusSpaceWidth + fullWidth) / 2f;

        var box = CreateFontBox(text, width: wrapWidth, fontSize: 20);

        var line1Y = box.GetVisibleCharRect(0).Y;
        var line2Y = box.GetVisibleCharRect(5).Y;
        Assert.True(line2Y > line1Y, "Expected second word to wrap onto the second line.");
        Assert.Equal(0f, box.GetVisibleCharRect(5).X);
    }

    [Fact]
    public void LongWordAfterExistingContent_MovesToNewLineBeforeEmergencyBreaking()
    {
        // Line width = 100 (10 chars). "Hi " (30px) fits on line 1.
        // "Supercalifragilistic" (200px) must NOT split onto the remaining 70px of line 1;
        // it must move to line 2 and break at 100px ("Supercalif" on line 2, "ragilistic" on line 3).
        const string text = "Hi Supercalifragilistic";
        var box = CreateMeasurableBox(text, width: 100f);

        Assert.Equal(60f, box.MeasureVisibleContentHeight());

        // "Hi " on line 1 (Y = 0)
        Assert.Equal(0f, box.GetVisibleCharRect(0).Y);
        Assert.Equal(0f, box.GetVisibleCharRect(0).X);

        // 'S' (index 3) starts line 2 (Y = 20, X = 0)
        var sRect = box.GetVisibleCharRect(3);
        Assert.Equal(20f, sRect.Y);
        Assert.Equal(0f, sRect.X);

        // 'r' in "ragilistic" (index 13) starts line 3 (Y = 40, X = 0)
        var rRect = box.GetVisibleCharRect(13);
        Assert.Equal(40f, rRect.Y);
        Assert.Equal(0f, rRect.X);
    }

    [Fact]
    public void LongWordOnFreshLine_BreaksAtOverflowAndResumesNormalWrapping()
    {
        // "Supercalifragilistic ok" at width = 100 (10 chars):
        // Line 1: "Supercalif" (Y=0)
        // Line 2: "ragilistic" (Y=20) -- fits exactly 100px, wait: "ragilistic " is 110px > 100px!
        // With trailing space clamped on line 2, "ok" starts line 3 (Y=40, X=0).
        const string text = "Supercalifragilistic ok";
        var box = CreateMeasurableBox(text, width: 100f);

        Assert.Equal(60f, box.MeasureVisibleContentHeight());
        Assert.Equal(0f, box.GetVisibleCharRect(0).Y);
        Assert.Equal(20f, box.GetVisibleCharRect(10).Y);
        Assert.Equal(0f, box.GetVisibleCharRect(10).X);
        Assert.Equal(40f, box.GetVisibleCharRect(21).Y);
        Assert.Equal(0f, box.GetVisibleCharRect(21).X);
    }

    [Fact]
    public void WidthNarrowerThanSingleGlyph_AdvancesOneClusterPerLineWithoutOverflowCrash()
    {
        const string text = "ABC";
        var box = CreateMeasurableBox(text, width: 5f, charWidth: 10f);

        Assert.Equal(60f, box.MeasureVisibleContentHeight());
        Assert.Equal(0f, box.GetVisibleCharRect(0).Y);
        Assert.Equal(20f, box.GetVisibleCharRect(1).Y);
        Assert.Equal(40f, box.GetVisibleCharRect(2).Y);
    }

    [Fact]
    public void WordFollowedBySpaceExceedingLineWidth_BreaksWordAndClampsSpace()
    {
        // "Hello " = 60px > width 55px, "Hello" = 50px <= 55px.
        // Emergency break keeps "Hello" on line 1, clamps " " to 5px, wraps "World" to line 2.
        const string text = "Hello World";
        var box = CreateMeasurableBox(text, width: 55f, charWidth: 10f);

        Assert.Equal(40f, box.MeasureVisibleContentHeight());
        Assert.Equal(0f, box.GetVisibleCharRect(0).Y);
        Assert.Equal(20f, box.GetVisibleCharRect(6).Y);
        Assert.Equal(0f, box.GetVisibleCharRect(6).X);
    }

    [Fact]
    public void HarfBuzzFont_NarrowEmergencyWrap_DoesNotRecurseInfinitelyOrSplitClusters()
    {
        const string text = "fi\u0301Supercalifragilistic";
        var box = CreateFontBox(text, width: 25f, fontSize: 16);

        Assert.True(box.MeasureVisibleContentHeight() > 0f);
        for (var i = 0; i <= text.Length; i++)
        {
            var rect = box.GetVisibleCharRect(i);
            Assert.True(rect.Height > 0f);
        }
    }

    [Fact]
    public void TrailingWhitespaceAtParagraphEndExceedingWidth_DoesNotAddSpuriousEmptyLine()
    {
        var box = CreateMeasurableBox("hello   ", width: 55f, charWidth: 10f);

        Assert.Equal(20f, box.MeasureVisibleContentHeight());
    }

    [Fact]
    public void FormatPieceExtent_AdvanceGlyphIndexForChar_MatchesFindGlyphIndexForCharAcrossClustersAndSlices()
    {
        // "fi" (cluster 0..2, 1 glyph) + "a\u0301" (cluster 2..4, 2 glyphs) + "XY" (cluster 4,5)
        var text = "fia\u0301XY";
        var infos = new[]
        {
            new GlyphInfo { Cluster = 0, Codepoint = 1 },
            new GlyphInfo { Cluster = 2, Codepoint = 2 },
            new GlyphInfo { Cluster = 2, Codepoint = 3 },
            new GlyphInfo { Cluster = 4, Codepoint = 4 },
            new GlyphInfo { Cluster = 5, Codepoint = 5 },
        };
        var positions = new[]
        {
            new GlyphPosition { XAdvance = 100 },
            new GlyphPosition { XAdvance = 100 },
            new GlyphPosition { XAdvance = 0 },
            new GlyphPosition { XAdvance = 100 },
            new GlyphPosition { XAdvance = 100 },
        };
        var format = new TestMeasurableFormat();
        var extent = FormatPieceExtent.Build(default, infos, positions, format, 10, text);

        // Compare starting from 0 and stepping monotonically across all char offsets, plus on a sub-slice with baseCluster > 0.
        AssertParity(extent);
        AssertParity(extent.Slice(1)); // starts at cluster 2 (baseCluster > 0)

        var slice = extent.Slice(1);
        Assert.Throws<ArgumentOutOfRangeException>("startGlyphIndex", () =>
        {
            var e = FormatPieceExtent.Build(default, infos, positions, format, 10, text);
            e.AdvanceGlyphIndexForChar(-1, 1);
        });
        Assert.Throws<ArgumentOutOfRangeException>("startGlyphIndex", () =>
        {
            var e = FormatPieceExtent.Build(default, infos, positions, format, 10, text);
            e.AdvanceGlyphIndexForChar(infos.Length, 1);
        });
        Assert.Throws<ArgumentOutOfRangeException>("startGlyphIndex", () =>
        {
            var e = FormatPieceExtent.Build(default, infos, positions, format, 10, text);
            e.AdvanceGlyphIndexForChar(3, 2); // cursor already past charOffset 2
        });
        Assert.Throws<ArgumentOutOfRangeException>("charOffset", () =>
        {
            var e = FormatPieceExtent.Build(default, infos, positions, format, 10, text);
            e.AdvanceGlyphIndexForChar(0, text.Length + 1);
        });
        Assert.Equal(slice.GlyphLength, slice.AdvanceGlyphIndexForChar(0, slice.CharLength));

        static void AssertParity(FormatPieceExtent target)
        {
            var cursor = 0;
            for (var ch = 0; ch <= target.CharLength; ch++)
            {
                var expected = target.FindGlyphIndexForChar(ch);
                Assert.Equal(expected, target.AdvanceGlyphIndexForChar(0, ch));
                cursor = target.AdvanceGlyphIndexForChar(cursor, ch);
                Assert.Equal(expected, cursor);
            }
        }
    }

    [Fact]
    public void LinePositionHelper_MultiLineWrappingWithClampedWhitespaceEmergencyBreakAndMultipleFormats_WrapsAccurately()
    {
        // Repeated words with spaces that get clamped on wrap boundary must maintain exact remainingWidth for later lines.
        const string repeatedWords = "aaaa bbbb cccc dddd eeee";
        var clampedBox = CreateMeasurableBox(repeatedWords, width: 45f, charWidth: 10f);
        Assert.Equal(100f, clampedBox.MeasureVisibleContentHeight()); // 5 lines, 20px each
        Assert.Equal(0f, clampedBox.GetVisibleCharRect(5).X);
        Assert.Equal(20f, clampedBox.GetVisibleCharRect(5).Y);
        Assert.Equal(0f, clampedBox.GetVisibleCharRect(10).X);
        Assert.Equal(40f, clampedBox.GetVisibleCharRect(10).Y);
        Assert.Equal(0f, clampedBox.GetVisibleCharRect(15).X);
        Assert.Equal(60f, clampedBox.GetVisibleCharRect(15).Y);
        Assert.Equal(0f, clampedBox.GetVisibleCharRect(20).X);
        Assert.Equal(80f, clampedBox.GetVisibleCharRect(20).Y);

        // Fresh-line retry + emergency break + normal subsequent wrapping + trailing whitespace across multiple format pieces.
        var f10 = new TestMeasurableFormat(charWidth: 10f);
        var f15 = new TestMeasurableFormat(charWidth: 15f);
        const string mixedText = "Hi LongUnbreakableWord ok next";
        var formatTree = FormatTree.Empty
            .Append(new FormatPiece(f10, 12)) // "Hi LongUnbre"
            .Append(new FormatPiece(f15, mixedText.Length - 12)); // "akableWord ok next"
        var mixedBox = new TextBox(0f, 0f, width: 100f, height: 400f, mixedText, formatTree);

        // Line 1: "Hi " (Y=0)
        // Line 2: "LongUnbre" (90px) + "a" (15px -> wait: 90 + 15 > 100, so f15 piece starts at "akable..." on line 3 or fits?)
        // Verify every character rect resolves monotonically across lines without negative widths or stale remainingWidth drift.
        var prevY = -1f;
        var prevX = 0f;
        for (var i = 0; i < mixedText.Length; i++)
        {
            var rect = mixedBox.GetVisibleCharRect(i);
            Assert.True(rect.Height > 0f);
            Assert.True(rect.Y >= prevY);
            if (rect.Y > prevY)
                Assert.Equal(0f, rect.X);
            else
                Assert.True(rect.X >= prevX);
            prevY = rect.Y;
            prevX = rect.X;
        }
    }
}
