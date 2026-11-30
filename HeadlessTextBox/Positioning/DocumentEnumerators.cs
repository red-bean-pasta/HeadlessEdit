using HeadlessTextBox.Storage.WeightedTree;
using HeadlessTextBox.Utils;
using JetBrains.Annotations;

namespace HeadlessTextBox.Positioning;

public partial class Document
{
    public readonly struct DocumentGlyphEnumerable
    {
        private readonly Document _document;
        private readonly float _startHeight;
        private readonly float _spanHeight;

        public DocumentGlyphEnumerable(Document document, float startHeight, float spanHeight)
        {
            ValidateVisualGlyphRange(document, startHeight, spanHeight);
            _document = document;
            _startHeight = startHeight;
            _spanHeight = spanHeight;
        }

        [MustDisposeResource]
        public DocumentGlyphEnumerator GetEnumerator() => new(_document, _startHeight, _spanHeight);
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
            ValidateVisualGlyphRange(document, startHeight, spanHeight);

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

    [MustDisposeResource]
    internal ref struct VisualLineEnumerator
    {
        private Paragraph? _currentParagraph;
        private int _lineIndex;
        private int _lineStartIndex;
        private int _lineTopScaledY;
        private readonly int _endIndex;
        private bool _started;
        private NodeEnumerator _paragraphEnumerator;

        public VisualLine Current
        {
            get
            {
                if (!_started || _currentParagraph is null)
                    throw new InvalidOperationException("Enumerator is not positioned on a valid element.");

                return new VisualLine(
                    _currentParagraph.Lines.Slice(_lineIndex, 1),
                    _lineStartIndex,
                    _lineTopScaledY,
                    LayoutScale.Factor);
            }
        }

        public VisualLineEnumerator(Document document, int start, int length)
        {
            ArgumentNullException.ThrowIfNull(document);
            WeightedTreeBounds.ValidateRange(start, length, document.SubTreeLength, nameof(start), nameof(length));

            if (length == 0)
            {
                _currentParagraph = null;
                _lineIndex = 0;
                _lineStartIndex = 0;
                _lineTopScaledY = 0;
                _endIndex = 0;
                _started = false;
                _paragraphEnumerator = default;
                return;
            }

            var (startPara, inParaIndex, paraTopScaledY) = document.FindParagraphWithIndex(start);
            var paraStart = start - inParaIndex;
            var (startLineIndex, inLineIndex, lineTopInParaScaledY) = startPara.FindLineLocationWithIndex(inParaIndex);

            _currentParagraph = startPara;
            _lineIndex = startLineIndex;
            _lineStartIndex = start - inLineIndex;
            _lineTopScaledY = paraTopScaledY + lineTopInParaScaledY;
            _endIndex = start + length;
            _started = false;

            // Start the tree enumerator at the next paragraph boundary through the end of the document
            // so NodeEnumerator never sees a partial paragraph and never invokes Paragraph.Split.
            var nextParaStart = paraStart + startPara.Length;
            _paragraphEnumerator = nextParaStart < _endIndex
                ? document.GetEnumerator(nextParaStart, document.SubTreeLength - nextParaStart)
                : default;
        }

        // Intentionally omit GetEnumerator() => this: foreach copies value-type enumerators
        // and disposes the copy, risking double-return of the underlying pooled NodeEnumerator buffer.
        public bool MoveNext()
        {
            if (_currentParagraph is null)
                return false;

            if (!_started)
            {
                _started = true;
                return true;
            }

            var currentLine = _currentParagraph.Lines[_lineIndex];
            AssertException.ThrowIf(
                currentLine.CharLength <= 0,
                "Document line enumeration encountered a zero-length line mid-range.");

            _lineStartIndex += currentLine.CharLength;
            _lineTopScaledY += currentLine.Height;

            if (_lineStartIndex >= _endIndex)
            {
                _currentParagraph = null;
                return false;
            }

            _lineIndex++;
            if (_lineIndex < _currentParagraph.Lines.Length)
                return true;

            var moved = _paragraphEnumerator.MoveNext();
            AssertException.ThrowIf(!moved, "Document line enumeration ended before reaching range end.");
            var nextPara = _paragraphEnumerator.Current;
            AssertException.ThrowIf(nextPara.Lines.Length == 0, "Document paragraph contains no visual lines.");
            _currentParagraph = nextPara;
            _lineIndex = 0;
            return true;
        }

        public void Dispose()
        {
            _currentParagraph = null;
            _paragraphEnumerator.Dispose();
        }
    }
}
