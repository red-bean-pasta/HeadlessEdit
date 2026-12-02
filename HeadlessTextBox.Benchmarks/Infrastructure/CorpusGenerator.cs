using System.Text;
using HeadlessTextBox.Formatting;

namespace HeadlessTextBox.Benchmarks.Infrastructure;

public static class CorpusGenerator
{
    private static readonly string[] Sentences =
    {
        "Headless text engines separate buffer state and glyph shaping from rendering pipelines.",
        "Weighted balanced trees allow logarithmic indexing across millions of stored characters.",
        "Incremental paragraph invalidation avoids reshaping unaffected lines after a single keystroke.",
        "Word wrapping consults Unicode line break opportunities before splitting long tokens.",
        "Low-allocation enumerators stream visible glyphs directly from cached line segments.",
        "Undo and redo records preserve both character mutations and rich formatting spans.",
        "Careful memory pooling keeps per-frame garbage collection pressure near zero.",
        "Deterministic benchmarks reveal throughput limits across small, medium, and large documents."
    };

    public static string GenerateParagraphs(int paragraphCount, int targetCharsPerParagraph = 400, int seed = 42)
    {
        if (paragraphCount <= 0)
            throw new ArgumentOutOfRangeException(nameof(paragraphCount));
        if (targetCharsPerParagraph <= 0)
            throw new ArgumentOutOfRangeException(nameof(targetCharsPerParagraph));

        var rng = new Random(seed);
        var sb = new StringBuilder(paragraphCount * (targetCharsPerParagraph + 32));

        for (var p = 0; p < paragraphCount; p++)
        {
            if (p > 0)
                sb.Append('\n');

            var paraStart = sb.Length;
            while (sb.Length - paraStart < targetCharsPerParagraph)
            {
                if (sb.Length > paraStart)
                    sb.Append(' ');

                sb.Append(Sentences[rng.Next(Sentences.Length)]);
            }
        }

        return sb.ToString();
    }

    public static string GenerateTextOfLength(int totalChars, int targetCharsPerParagraph = 400, int seed = 42)
    {
        if (totalChars <= 0)
            throw new ArgumentOutOfRangeException(nameof(totalChars));

        var approxParagraphs = Math.Max(1, (totalChars / targetCharsPerParagraph) + 2);
        var raw = GenerateParagraphs(approxParagraphs, targetCharsPerParagraph, seed);
        if (raw.Length >= totalChars)
            return raw.Substring(0, totalChars);

        var sb = new StringBuilder(totalChars);
        while (sb.Length < totalChars)
        {
            var remaining = totalChars - sb.Length;
            if (remaining >= raw.Length)
                sb.Append(raw);
            else
                sb.Append(raw, 0, remaining);
        }

        return sb.ToString();
    }

    public static FormatTree BuildUniformFormatTree(int length, IFormat format)
    {
        ArgumentNullException.ThrowIfNull(format);
        return length == 0
            ? FormatTree.Empty
            : new FormatTree(new FormatPiece(format, length));
    }

    public static FormatTree BuildAlternatingFormatTree(
        int length,
        IFormat primary,
        IFormat secondary,
        int runLength = 64)
    {
        ArgumentNullException.ThrowIfNull(primary);
        ArgumentNullException.ThrowIfNull(secondary);
        if (runLength <= 0)
            throw new ArgumentOutOfRangeException(nameof(runLength));

        var tree = FormatTree.Empty;
        var offset = 0;
        var usePrimary = true;
        while (offset < length)
        {
            var chunk = Math.Min(runLength, length - offset);
            tree = tree.Append(new FormatPiece(usePrimary ? primary : secondary, chunk));
            offset += chunk;
            usePrimary = !usePrimary;
        }

        return tree;
    }

    public static int[] GenerateOffsets(int count, int maxExclusive, int seed = 1337)
    {
        if (count <= 0)
            throw new ArgumentOutOfRangeException(nameof(count));
        if (maxExclusive <= 0)
            throw new ArgumentOutOfRangeException(nameof(maxExclusive));

        var rng = new Random(seed);
        var offsets = new int[count];
        for (var i = 0; i < count; i++)
            offsets[i] = rng.Next(maxExclusive);

        return offsets;
    }
}
