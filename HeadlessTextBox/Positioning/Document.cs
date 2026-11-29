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

    
    private int _subTreeScaledHeight;

    /// <summary>
    /// To distinguish with <see cref="Node{T}.SubTreeHeight"/>: <br/>
    /// <see cref="SubTreeHeightY"/>: positional height in Y <br/>
    /// <see cref="Node{T}.SubTreeHeight"/>: node tree "depth"
    /// </summary>
    public float SubTreeHeightY => LayoutScale.ToFloat(_subTreeScaledHeight);
    public int Length => SubTreeLength;
    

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
        // Negated range check rejects NaN in addition to negative and > SubTreeHeightY values.
        if (!(y >= 0f && y <= SubTreeHeightY))
            throw new ArgumentOutOfRangeException(nameof(y));

        var scaledY = LayoutScale.ToScaledClamped(y, _subTreeScaledHeight);
        var (paraStart, paraTopScaledY, paragraph) = FindParagraphWithHeight(scaledY);
        var line = paragraph.FindLineWithScaledHeight(scaledY - paraTopScaledY);
        return line with
        {
            StartIndex = paraStart + line.StartIndex,
            ScaledTopY = paraTopScaledY + line.ScaledTopY
        };
    }

    public VisualLine FindLineWithIndex(int charIndex)
    {
        if (charIndex < 0 || charIndex > SubTreeLength)
            throw new ArgumentOutOfRangeException(nameof(charIndex));

        var (paragraph, inParaIndex, paraTopScaledY) = FindParagraphWithIndex(charIndex);
        var line = paragraph.FindLineWithIndex(inParaIndex);
        return line with
        {
            StartIndex = (charIndex - inParaIndex) + line.StartIndex,
            ScaledTopY = paraTopScaledY + line.ScaledTopY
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
        ArgumentNullException.ThrowIfNull(doc);
        AssertException.ThrowIf(
            doc.Length != SubTreeLength,
            "Document length does not match SourceBuffer length.");
        WeightedTreeBounds.ValidateRange(start, length, SubTreeLength, nameof(start), nameof(length));

        if (length == 0)
            return this;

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
            AssertException.ThrowIf(
                consumed <= 0,
                "Document.UpdateFormat failed to advance across paragraphs.");
            pos += consumed;
            remaining -= consumed;
        }

        if (start + length == result.SubTreeLength)
        {
            // A trailing empty paragraph after a final newline has length 0, so the loop above stops
            // before visiting it; refresh it because its line height comes from TryGetFormatAt(Length).
            var (trailingParagraph, trailingIndex) = result.Find(result.SubTreeLength);
            if (trailingParagraph.Length == 0)
            {
                AssertException.ThrowIf(
                    trailingIndex != 0,
                    "Trailing empty paragraph must have relative index 0.");
                trailingParagraph.Update(_width, doc.Slice(result.SubTreeLength, 0), 0, _locale);
                result = (Document)result.ReplaceAndBalance(trailingParagraph, result.SubTreeLength);
            }
        }

        return result;
    }

    internal Slice FindParagraphRange(int charIndex)
    {
        WeightedTreeBounds.ValidateIndex(charIndex, SubTreeLength, nameof(charIndex));
        var (paragraph, inParaIndex) = Find(charIndex);
        return new Slice(charIndex - inParaIndex, paragraph.Length);
    }

    private Document RemoveInLine(int start, ReadOnlySpan<char> removed, SourceBuffer doc)
    {
        var (paragraph, relativeIndex) = Find(start);
        var paraStart = start - relativeIndex;
        var paraLength = paragraph.Length - removed.Length;
        var updatedParagraph = doc.Slice(paraStart, paraLength);

        paragraph.Update(_width, updatedParagraph, relativeIndex, _locale);

        return (Document)ReplaceAndBalance(paragraph, paraStart);
    }

    private Document RemoveMultiLines(int start, ReadOnlySpan<char> removed, SourceBuffer doc)
    {
        var (document, firstStart, mergedLength) = RemoveLinesAndPop(start, removed);
        var merged = Paragraph.Build(_width, doc.Slice(firstStart, mergedLength), _locale);
        return document is null
            ? new Document(merged, _width, _locale)
            : (Document)document.InsertAndBalance(firstStart, merged);
    }

    private (Document? Doc, int FirstStart, int MergedLength) RemoveLinesAndPop(
        int start,
        ReadOnlySpan<char> removed)
    {
        Document? document = this;
        var firstStart = -1;
        var firstRemaining = 0;
        var lastRemaining = 0;

        foreach (var slice in removed.EnumerateNewLines())
        {
            Debug.Assert(document is not null);
            // After popping the first paragraph, each subsequent touched paragraph shifts left to firstStart.
            var lookupIndex = firstStart < 0 ? start : firstStart;
            var (paragraph, relativeStart) = document.Find(lookupIndex);

            if (firstStart < 0)
            {
                firstStart = start - relativeStart;
                firstRemaining = relativeStart;
            }
            else
            {
                lastRemaining = paragraph.Length - slice.Length;
                Debug.Assert(lastRemaining >= 0);
            }

            document = (Document?)document.PopAndBalance(lookupIndex);
        }

        Debug.Assert(firstStart >= 0);
        return (document, firstStart, firstRemaining + lastRemaining);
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
        _subTreeScaledHeight =
            Value.ScaledHeight
            + (((Document?)LeftSubNode)?._subTreeScaledHeight ?? 0)
            + (((Document?)RightSubNode)?._subTreeScaledHeight ?? 0);
    }
    

    private static bool HasNewLine(ReadOnlySpan<char> text) => text.IndexNewLine() >= 0;


    private (int Start, int ParaTopScaledY, Paragraph Paragraph) FindParagraphWithHeight(int scaledY)
    {
        Debug.Assert(scaledY >= 0 && scaledY <= _subTreeScaledHeight);

        var left = (Document?)LeftSubNode;
        var leftScaledHeight = left?._subTreeScaledHeight ?? 0;
        if (scaledY < leftScaledHeight)
        {
            Debug.Assert(left is not null);
            return left.FindParagraphWithHeight(scaledY);
        }

        var right = (Document?)RightSubNode;
        var beforeRightScaledHeight = leftScaledHeight + Value.ScaledHeight;
        if (right is not null && scaledY >= beforeRightScaledHeight)
        {
            var (rightStart, rightParaTopScaledY, para) = right.FindParagraphWithHeight(scaledY - beforeRightScaledHeight);
            return (BeforeRightLength + rightStart, beforeRightScaledHeight + rightParaTopScaledY, para);
        }

        return (LeftLength, leftScaledHeight, Value);
    }

    private (Paragraph Paragraph, int RelativeIndex, int ParaTopScaledY) FindParagraphWithIndex(int absoluteIndex)
    {
        var leftScaledHeight = ((Document?)LeftSubNode)?._subTreeScaledHeight ?? 0;
        switch (CheckLeftRight(absoluteIndex))
        {
            case < 0:
                Debug.Assert(LeftSubNode is not null);
                return ((Document)LeftSubNode).FindParagraphWithIndex(absoluteIndex);
            case 0:
                return (Value, absoluteIndex - LeftLength, leftScaledHeight);
            case > 0:
                Debug.Assert(RightSubNode is not null);
                var (para, relIndex, rightParaTopScaledY) = ((Document)RightSubNode).FindParagraphWithIndex(absoluteIndex - BeforeRightLength);
                return (para, relIndex, leftScaledHeight + Value.ScaledHeight + rightParaTopScaledY);
        }
    }


    [MustDisposeResource]
    public ref struct DocumentGlyphEnumerator
    {
        private int _paraTopScaledY;
        private int _currentParaScaledHeight;
        private NodeEnumerator _paragraphEnumerator;
        private Paragraph.VisualGlyphEnumerator _paraGlyphEnumerator;
        
        public VisualGlyph Current => _paraGlyphEnumerator.Current;
        
        public DocumentGlyphEnumerator(Document document, float startHeight, float spanHeight)
        {
            if (!(startHeight >= 0f))
                throw new ArgumentOutOfRangeException(nameof(startHeight));
            if (!(spanHeight >= 0f))
                throw new ArgumentOutOfRangeException(nameof(spanHeight));

            if (startHeight > document.SubTreeHeightY)
            {
                _paraTopScaledY = 0;
                _currentParaScaledHeight = 0;
                _paragraphEnumerator = default;
                _paraGlyphEnumerator = default;
                return;
            }

            var scaledStart = LayoutScale.ToScaledClamped(startHeight, document._subTreeScaledHeight);
            var scaledEnd = LayoutScale.ToScaledClamped((double)startHeight + spanHeight, document._subTreeScaledHeight);
            var (startIndex, startParaTopScaledY, _) = document.FindParagraphWithHeight(scaledStart);
            var (endIndex, _, endParagraph) = document.FindParagraphWithHeight(scaledEnd);
            var length = endIndex + endParagraph.Length - startIndex;

            _paraTopScaledY = startParaTopScaledY;
            _paragraphEnumerator = document.GetEnumerator(startIndex, length);
            if (_paragraphEnumerator.MoveNext())
            {
                var current = _paragraphEnumerator.Current;
                _currentParaScaledHeight = current.ScaledHeight;
                _paraGlyphEnumerator = current.GetEnumerator(_paraTopScaledY);
            }
            else
            {
                _currentParaScaledHeight = 0;
                _paraGlyphEnumerator = default;
            }
        }

        public bool MoveNext()
        {
            while (!_paraGlyphEnumerator.MoveNext())
            {
                if (!_paragraphEnumerator.MoveNext())
                    return false;

                _paraTopScaledY += _currentParaScaledHeight;
                var current = _paragraphEnumerator.Current;
                _currentParaScaledHeight = current.ScaledHeight;
                _paraGlyphEnumerator = current.GetEnumerator(_paraTopScaledY);
            }

            return true;
        }
        
        public void Dispose() => _paragraphEnumerator.Dispose();
    }
}