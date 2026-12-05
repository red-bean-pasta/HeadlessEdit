using HeadlessTextBox.Storage.Avl;
using HeadlessTextBox.Storage.WeightedTree;
using JetBrains.Annotations;

namespace HeadlessTextBox.Positioning;

[MustDisposeResource]
public ref struct VisualLineEnumerator
{
    private readonly Document _document;
    private readonly double? _heightBelow;
    private AvlCursor<Paragraph, LengthSummary> _cursor;

    private Paragraph? _paragraph;
    private int _lineIndex;
    private int _lineStart;
    private long _lineTop;
    private bool _started;

    public VisualLine Current
    {
        get
        {
            if (!_started || _paragraph is null)
                throw new InvalidOperationException("Enumerator is not positioned on a valid element.");

            return new VisualLine(_paragraph.GetLine(_lineIndex), _lineStart, _lineTop, LayoutScale.Factor);
        }
    }

    internal VisualLineEnumerator(
        Document document,
        (Paragraph Paragraph, int Index, int Start, long ScaledTop) firstLine,
        double? heightBelow,
        AvlCursor<Paragraph, LengthSummary> cursor)
    {
        _document = document;
        _heightBelow = heightBelow;
        _cursor = cursor;
        (_paragraph, _lineIndex, _lineStart, _lineTop) = firstLine;
        _started = false;
    }

    // Use using and MoveNext directly. Foreach over this value would copy the pooled cursor.
    public bool MoveNext()
    {
        if (_paragraph is null)
            return false;

        if (_started)
        {
            var line = _paragraph.GetLine(_lineIndex);
            _lineStart += line.CharLength;
            _lineTop += line.Height;
            _lineIndex++;
        }

        if ((_heightBelow is { } limit && _lineTop / (double)LayoutScale.Factor >= limit) ||
            (_heightBelow is null && _started))
        {
            _paragraph = null;
            return false;
        }

        _started = true;
        if (_lineIndex < _paragraph.LineCount)
            return true;

        if (!_cursor.MoveNext())
        {
            _paragraph = null;
            return false;
        }

        _paragraph = _cursor.Current;
        _document.EnsureLayout(_paragraph, _lineStart);
        _lineIndex = 0;
        return true;
    }

    public void Dispose()
    {
        _paragraph = null;
        _cursor.Dispose();
    }
}
