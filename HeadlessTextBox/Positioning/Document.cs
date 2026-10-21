using System.Diagnostics;
using HeadlessTextBox.Compositing.Contracts;
using HeadlessTextBox.Positioning.SpanEnumerating;
using HeadlessTextBox.Storage.WeightedTree;
using HeadlessTextBox.Utils;
using Icu;
using JetBrains.Annotations;

namespace HeadlessTextBox.Positioning;

// Changing locale and width is effectively the same as calculating a new Document,
// therefore not implemented
public class Document
{
    private DocumentNode? _root;
    private readonly float _width;
    private readonly Locale? _locale;

    /// <summary>
    /// Positional height in Y (pixels) across all paragraphs in the document
    /// </summary>
    public float SubTreeHeightY => _root?.SubTreeHeightY ?? 0f;

    public int SubTreeLength => _root?.SubTreeLength ?? 0;
    public int Length => SubTreeLength;

    public Document(
        DocumentNode? root,
        float width,
        Locale? locale)
    {
        _root = root;
        _width = width;
        _locale = locale;
    }

    public static Document Build(
        float width,
        SourceBuffer doc,
        Locale? locale = null)
    {
        DocumentNode? root = null;

        foreach (var slice in doc[..].GetTextSpan().EnumerateNewLines())
        {
            var paragraph = Paragraph.Build(width, doc.Slice(slice), locale);

            if (root is null)
                root = new DocumentNode(paragraph);
            else
                root = root.AppendAndBalance(paragraph);
        }

        Debug.Assert(root is not null);
        return new Document(root, width, locale);
    }

    [MustDisposeResource]
    public DocumentGlyphEnumerator SliceEnumerateVisualGlyphs(float startHeight, float spanHeight) 
        => new(this, startHeight, spanHeight);

    public Paragraph.VisualGlyphEnumerator SliceEnumerateParagraphVisualGlyphs(float y, out int startIndex, out float topY)
    {
        if (y < 0 || y > SubTreeHeightY)
            throw new ArgumentOutOfRangeException(nameof(y));

        var (paraStart, inParaY, paragraph) = FindParagraphWithHeight(y);
        startIndex = paraStart;
        topY = y - inParaY;
        return paragraph.GetEnumerator();
    }

    public Paragraph.VisualGlyphEnumerator SliceEnumerateLineVisualGlyphs(float y, out int startIndex, out float topY)
    {
        if (y < 0 || y > SubTreeHeightY)
            throw new ArgumentOutOfRangeException(nameof(y));

        var (paraStart, inParaY, paragraph) = FindParagraphWithHeight(y);
        var enumerator = paragraph.SliceEnumerateLineVisualGlyphs(inParaY, out var lineStart, out var lineTopY);
        startIndex = paraStart + lineStart;
        topY = (y - inParaY) + lineTopY;
        return enumerator;
    }

    public Paragraph.VisualGlyphEnumerator SliceEnumerateParagraphVisualGlyphs(int charIndex, out int startIndex, out float topY)
    {
        if (charIndex < 0 || charIndex > SubTreeLength)
            throw new ArgumentOutOfRangeException(nameof(charIndex));

        var (paragraph, inParaIndex, paraTopY) = FindParagraphWithIndex(charIndex);
        startIndex = charIndex - inParaIndex;
        topY = paraTopY;
        return paragraph.GetEnumerator();
    }

    public Paragraph.VisualGlyphEnumerator SliceEnumerateLineVisualGlyphs(int charIndex, out int startIndex, out float topY)
    {
        if (charIndex < 0 || charIndex > SubTreeLength)
            throw new ArgumentOutOfRangeException(nameof(charIndex));

        var (paragraph, inParaIndex, paraTopY) = FindParagraphWithIndex(charIndex);
        var enumerator = paragraph.SliceEnumerateLineVisualGlyphs(inParaIndex, out var lineStart, out var lineTopY);
        startIndex = (charIndex - inParaIndex) + lineStart;
        topY = paraTopY + lineTopY;
        return enumerator;
    }

    public Document Insert(int start, int length, SourceBuffer doc)
    {
        var inserted = doc.Slice(start, length);
        return !HasNewLine(inserted.GetTextSpan())
            ? InsertInLine(start, length, doc)
            : InsertMultiLines(start, length, doc);
    }

    private Document InsertInLine(int start, int length, SourceBuffer doc)
    {
        var (paragraph, index) = Find(start);
        var paraStart = start - index;
        var paraLength = length + paragraph.Length;
        var updatedParagraph = doc.Slice(paraStart, paraLength);

        paragraph.Update(_width, updatedParagraph, index, _locale);
        _root?.Recalculate();

        return this;
    }

    private Document InsertMultiLines(int start, int length, SourceBuffer doc)
    {
        var (paragraph, inParaIndex) = Find(start);
        var originalLeftLength = inParaIndex - 0;
        var originalRightLength = paragraph.Length - inParaIndex;

        var isFirst = true;
        var lastSlice = new Slice(-1, 0); 
        foreach (var slice in doc.Slice(start, length).GetTextSpan().EnumerateNewLines())
        {
            if (lastSlice.Start == -1)
            {
                lastSlice = slice; // Delay append to insert last new line to right
                continue;
            }
            
            if (isFirst)
            {
                var leftSlice = slice.Offset(start).Offset(-inParaIndex).Extend(originalLeftLength);
                var leftContent = doc.Slice(leftSlice);
                var leftParagraph = paragraph; 
                leftParagraph.Update(_width, leftContent, inParaIndex, _locale);
                isFirst = false;
                continue;
            }

            var middleSlice = slice.Offset(start);
            var middleContent = doc.Slice(middleSlice);
            var middleParagraph = Paragraph.Build(_width, middleContent, _locale);
            _root = _root?.InsertAndBalance(middleSlice.Start, middleParagraph);
        }
        var rightSlice = lastSlice.Offset(start).Extend(originalRightLength);
        var rightContent = doc.Slice(rightSlice);
        var rightParagraph = Paragraph.Build(_width, rightContent, _locale);
        _root = _root?.InsertAndBalance(rightSlice.Start, rightParagraph);

        _root?.Recalculate();
        return this;
    }

    public Document Remove(
        int start,
        ReadOnlySpan<char> removed,
        SourceBuffer doc)
    {
        return !HasNewLine(removed)
            ? RemoveInLine(start, removed, doc)
            : RemoveMultiLines(start, removed, doc);
    }

    private Document RemoveInLine(int start, ReadOnlySpan<char> removed, SourceBuffer doc)
    {
        var absoluteIndex = start;
        var (paragraph, relativeIndex) = Find(absoluteIndex);
        RemoveParagraphLine(doc, absoluteIndex, paragraph, relativeIndex, removed.Length);
        _root?.Recalculate();
        return this;
    }

    private Document RemoveMultiLines(int start, ReadOnlySpan<char> removed, SourceBuffer doc)
    {
        var (first, last) = RemoveLinesAndPop(start, removed, doc);

        var firstStart = start - first.Length;
        var merged = MergeParagraph(doc, firstStart, first, last);
        _root = _root?.InsertAndBalance(firstStart, merged);
        _root?.Recalculate();
        
        return this;
    }

    private (Paragraph First, Paragraph Last) RemoveLinesAndPop(
        int start,
        ReadOnlySpan<char> removed,
        SourceBuffer doc)
    {
        Paragraph? first = null;
        Paragraph? last = null;
        foreach (var slice in removed.EnumerateNewLines())
        {
            var absoluteStart = start;
            var length = slice.Length;

            var (paragraph, relativeStart) = Find(absoluteStart);

            if (length > 0)
                RemoveParagraphLine(doc, absoluteStart, paragraph, relativeStart, length);
            if (first is null)
                first = paragraph;
            else
                last = paragraph;
            _root = _root?.PopAndBalance(absoluteStart);
        }

        Debug.Assert(first is not null && last is not null && _root is not null);
        return (first, last);
    }

    private void RemoveParagraphLine(
        SourceBuffer doc,
        int absoluteIndex,
        Paragraph paragraph,
        int relativeIndex,
        int removedLength)
    {
        Debug.Assert(removedLength > 0);

        var start = absoluteIndex - relativeIndex;
        var length = paragraph.Length - removedLength;
        var updated = doc.Slice(start, length);
        paragraph.Update(_width, updated, relativeIndex, _locale);
    }

    private Paragraph MergeParagraph(
        SourceBuffer doc,
        int start,
        Paragraph left, 
        Paragraph right)
    {
        var length = left.Length + right.Length;
        var content = doc.Slice(start, length);
        return Paragraph.Build(_width, content, _locale);
    }

    private static bool HasNewLine(ReadOnlySpan<char> text) => text.IndexNewLine() >= 0;

    public (int Start, float InParagraphHeight, Paragraph Paragraph) FindParagraphWithHeight(float startY)
    {
        Debug.Assert(_root is not null);
        return _root.FindParagraphWithHeight(startY);
    }

    public (Paragraph Paragraph, int RelativeIndex, float TopY) FindParagraphWithIndex(int absoluteIndex)
    {
        Debug.Assert(_root is not null);
        return _root.FindParagraphWithIndex(absoluteIndex);
    }

    public (Paragraph Paragraph, int RelativeIndex) Find(int absoluteIndex)
    {
        Debug.Assert(_root is not null);
        return _root.Find(absoluteIndex);
    }

    [MustDisposeResource]
    public DocumentNode.DocumentNodeEnumerator GetEnumerator() => _root is null ? default : _root.GetEnumerator();

    [MustDisposeResource]
    public ref struct DocumentGlyphEnumerator
    {
        private DocumentNode.DocumentNodeEnumerator _paragraphEnumerator;
        private Paragraph.VisualGlyphEnumerator _paraGlyphEnumerator;
        
        public VisualGlyph Current => _paraGlyphEnumerator.Current;
        
        public DocumentGlyphEnumerator(Document document, float startHeight, float spanHeight)
        {
            _paragraphEnumerator = document.GetEnumerator();
            if (_paragraphEnumerator.MoveNext())
            {
                _paraGlyphEnumerator = _paragraphEnumerator.Current.GetEnumerator();
            }
            else
            {
                _paraGlyphEnumerator = default;
            }
        }

        public bool MoveNext()
        {
            if (_paraGlyphEnumerator.MoveNext())
                return true;

            if (!_paragraphEnumerator.MoveNext())
                return false;

            _paraGlyphEnumerator = _paragraphEnumerator.Current.GetEnumerator();
            return _paraGlyphEnumerator.MoveNext();
        }
        
        public void Dispose() => _paragraphEnumerator.Dispose();
    }
}