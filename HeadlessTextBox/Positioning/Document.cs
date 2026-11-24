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
public class Document : Node<Paragraph>
{
    private readonly float _width;

    private readonly Locale? _locale;

    
    /// <summary>
    /// To distinguish with <see cref="Node{T}.SubTreeHeight"/>: <br/>
    /// <see cref="SubTreeHeightY"/>: positional height in Y <br/>
    /// <see cref="Node{T}.SubTreeHeight"/>: node tree "depth"
    /// </summary>
    public float SubTreeHeightY { get; private set; }
    

    private Document(
        Paragraph branch,
        float width,
        Locale? locale,
        Document? leftSubNode = null,
        Document? rightSubNode = null)
        : base(branch, leftSubNode, rightSubNode)
    {
        _width = width;
        _locale = locale;
        
        CalculateHeight();
    }

    public static Document Build(
        float width,
        SourceBuffer doc,
        Locale? locale = null)
    {
        Document? result = null;

        foreach (var slice in doc[..].GetTextSpan().EnumerateNewLines())
        {
            var paragraph = Paragraph.Build(width, doc.Slice(slice), locale);

            if (result is null)
                result = new Document(paragraph, width, locale);
            else
                result = (Document)result.AppendAndBalance(paragraph);
        }

        Debug.Assert(result is not null);
        return result;
    }


    [MustDisposeResource]
    public DocumentGlyphEnumerator SliceEnumerateVisualGlyphs(float startHeight, float spanHeight) 
        => new(this, startHeight, spanHeight);

    public VisualLine FindLineWithHeight(float y)
    {
        if (y < 0 || y > SubTreeHeightY)
            throw new ArgumentOutOfRangeException(nameof(y));

        var (paraStart, inParaY, paragraph) = FindParagraphWithHeight(y);
        var line = paragraph.FindLineWithHeight(inParaY);
        return line with
        {
            StartIndex = paraStart + line.StartIndex,
            TopY = (y - inParaY) + line.TopY
        };
    }

    public VisualLine FindLineWithIndex(int charIndex)
    {
        if (charIndex < 0 || charIndex > SubTreeLength)
            throw new ArgumentOutOfRangeException(nameof(charIndex));

        var (paragraph, inParaIndex, paraTopY) = FindParagraphWithIndex(charIndex);
        var line = paragraph.FindLineWithIndex(inParaIndex);
        return line with
        {
            StartIndex = (charIndex - inParaIndex) + line.StartIndex,
            TopY = paraTopY + line.TopY
        };
    }


    /// <summary>
    /// 
    /// </summary>
    /// <param name="start"></param>
    /// <param name="length"></param>
    /// <param name="doc">Result doc after inserting</param>
    /// <returns></returns>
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

        return (Document)ReplaceAndBalance(paragraph, paraStart);
    }

    private Document InsertMultiLines(int start, int length, SourceBuffer doc)
    {
        var result = this;
        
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
                var leftSlice = lastSlice.Offset(start).Offset(-inParaIndex).Extend(originalLeftLength);
                var leftContent = doc.Slice(leftSlice);
                var leftParagraph = paragraph; 
                leftParagraph.Update(_width, leftContent, inParaIndex, _locale);
                result = (Document)result.ReplaceAndBalance(leftParagraph, leftSlice.Start);
                isFirst = false;
            }
            else
            {
                var middleSlice = lastSlice.Offset(start);
                var middleContent = doc.Slice(middleSlice);
                var middleParagraph = Paragraph.Build(_width, middleContent, _locale);
                result = (Document)result.InsertAndBalance(middleSlice.Start, middleParagraph);
            }

            lastSlice = slice;
        }
        var rightSlice = lastSlice.Offset(start).Extend(originalRightLength);
        var rightContent = doc.Slice(rightSlice);
        var rightParagraph = Paragraph.Build(_width, rightContent, _locale);
        result = (Document)result.InsertAndBalance(rightSlice.Start, rightParagraph);

        return result;
    }


    /// <summary>
    /// 
    /// </summary>
    /// <param name="start"></param>
    /// <param name="removed"></param>
    /// <param name="doc">Result doc after removing</param>
    /// <returns></returns>
    public Document Remove(
        int start,
        ReadOnlySpan<char> removed,
        SourceBuffer doc)
    {
        return !HasNewLine(removed)
            ? RemoveInLine(start, removed, doc)
            : RemoveMultiLines(start, removed, doc);
    }

    public Document UpdateFormat(int start, int length, SourceBuffer doc)
    {
        var result = this;
        var remaining = length;
        var pos = start;
        while (remaining > 0)
        {
            var (paragraph, inParaIndex) = result.Find(pos);
            var paraStart = pos - inParaIndex;
            paragraph.Update(_width, doc.Slice(paraStart, paragraph.Length), inParaIndex, _locale);
            result = (Document)result.ReplaceAndBalance(paragraph, paraStart);
            var consumed = paragraph.Length - inParaIndex;
            pos += consumed;
            remaining -= consumed;
        }
        return result;
    }

    private Document RemoveInLine(int start, ReadOnlySpan<char> removed, SourceBuffer doc)
    {
        var absoluteIndex = start;
        var (paragraph, relativeIndex) = Find(absoluteIndex);
        RemoveParagraphLine(doc, absoluteIndex, paragraph, relativeIndex, removed.Length);
        return (Document)ReplaceAndBalance(paragraph, absoluteIndex - relativeIndex);
    }

    private Document RemoveMultiLines(int start, ReadOnlySpan<char> removed, SourceBuffer doc)
    {
        var (document, first, last) = RemoveLinesAndPop(start, removed, doc);

        var firstStart = start - first.Length;
        var merged = MergeParagraph(doc, firstStart, first, last);
        return document is null
            ? new Document(merged, _width, _locale)
            : (Document)document.InsertAndBalance(firstStart, merged);
    }

    private (Document? Doc, Paragraph First, Paragraph Last) RemoveLinesAndPop(
        int start,
        ReadOnlySpan<char> removed,
        SourceBuffer doc)
    {
        Document? document = this;
        Paragraph? first = null;
        Paragraph? last = null;
        foreach (var slice in removed.EnumerateNewLines())
        {
            Debug.Assert(document is not null);
            var absoluteStart = start;
            var length = slice.Length;

            var (paragraph, relativeStart) = document.Find(absoluteStart);

            if (length > 0)
                RemoveParagraphLine(doc, absoluteStart, paragraph, relativeStart, length);
            if (first is null)
                first = paragraph;
            else
                last = paragraph;
            document = (Document?)document.PopAndBalance(absoluteStart);
        }

        Debug.Assert(first is not null && last is not null);
        return (document, first, last);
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


    protected override Node<Paragraph> BuildChildNode(
        Paragraph value,
        Node<Paragraph>? leftSubNode = null,
        Node<Paragraph>? rightSubNode = null)
    {
        return new Document(value, _width, _locale, (Document?)leftSubNode, (Document?)rightSubNode);
    }

    protected override void InsertToCurrentT(Paragraph value, int splitIndex)
    {
        RightSubNode = InsertToSubNode(RightSubNode, value, 0);
    }

    protected override void Recalculate()
    {
        base.Recalculate();
        CalculateHeight();
    }

    private void CalculateHeight()
    {
        SubTreeHeightY = 
            Value.Height
            + (((Document?)LeftSubNode)?.SubTreeHeightY ?? 0)
            + (((Document?)RightSubNode)?.SubTreeHeightY ?? 0);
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


    private (int Start, float InParagraphHeight, Paragraph Paragraph) FindParagraphWithHeight(float startY)
    {
        Debug.Assert(startY >= 0);
        
        var left = (Document?)LeftSubNode;
        var leftHeight = left?.SubTreeHeightY ?? 0;
        if (startY < leftHeight)
        {
            Debug.Assert(left is not null);
            return left.FindParagraphWithHeight(startY);
        }

        var right = (Document?)RightSubNode;
        var beforeRightHeight = Value.Height + leftHeight;
        if (right is not null && startY >= beforeRightHeight)
        {
            var (rightStart, inParaHeight, para) = right.FindParagraphWithHeight(startY - beforeRightHeight);
            return (BeforeRightLength + rightStart, inParaHeight, para);
        }

        return (LeftLength, startY - leftHeight, Value);
    }

    private (Paragraph Paragraph, int RelativeIndex, float TopY) FindParagraphWithIndex(int absoluteIndex)
    {
        var leftHeight = ((Document?)LeftSubNode)?.SubTreeHeightY ?? 0;
        switch (CheckLeftRight(absoluteIndex))
        {
            case < 0:
                Debug.Assert(LeftSubNode is not null);
                return ((Document)LeftSubNode).FindParagraphWithIndex(absoluteIndex);
            case 0:
                return (Value, absoluteIndex - LeftLength, leftHeight);
            case > 0:
                Debug.Assert(RightSubNode is not null);
                var (para, relIndex, rightTopY) = ((Document)RightSubNode).FindParagraphWithIndex(absoluteIndex - BeforeRightLength);
                return (para, relIndex, leftHeight + Value.Height + rightTopY);
        }
    }


    [MustDisposeResource]
    public ref struct DocumentGlyphEnumerator
    {
        private float _paraTopY;
        private float _currentParaHeight;
        private NodeEnumerator _paragraphEnumerator;
        private Paragraph.VisualGlyphEnumerator _paraGlyphEnumerator;
        
        public VisualGlyph Current
        {
            get
            {
                var raw = _paraGlyphEnumerator.Current;
                return raw with { Y = raw.Y + _paraTopY };
            }
        }
        
        public DocumentGlyphEnumerator(Document document, float startHeight, float spanHeight)
        {
            var (startIndex, inStartHeight, startParagraph) = document.FindParagraphWithHeight(startHeight);
            var (endIndex, inEndHeight, endParagraph) = document.FindParagraphWithHeight(startHeight + spanHeight);
            var start = startIndex;
            var length = endIndex + endParagraph.Length - start;

            _paraTopY = startHeight - inStartHeight;
            _paragraphEnumerator = document.GetEnumerator(start, length);
            if (_paragraphEnumerator.MoveNext())
            {
                var current = _paragraphEnumerator.Current;
                _currentParaHeight = current.Height;
                _paraGlyphEnumerator = current.GetEnumerator();
            }
            else
            {
                _currentParaHeight = 0f;
                _paraGlyphEnumerator = default;
            }
        }

        public bool MoveNext()
        {
            while (!_paraGlyphEnumerator.MoveNext())
            {
                if (!_paragraphEnumerator.MoveNext())
                    return false;

                _paraTopY += _currentParaHeight;
                var current = _paragraphEnumerator.Current;
                _currentParaHeight = current.Height;
                _paraGlyphEnumerator = current.GetEnumerator();
            }

            return true;
        }
        
        public void Dispose() => _paragraphEnumerator.Dispose();
    }
}