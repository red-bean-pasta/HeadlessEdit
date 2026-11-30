using HeadlessTextBox.Positioning;
using JetBrains.Annotations;

namespace HeadlessTextBox;

public readonly struct TextBoxGlyphEnumerable
{
    private readonly float _boxX;
    private readonly float _boxY;
    private readonly float _scrolledY;
    private readonly Document.DocumentGlyphEnumerable _glyphs;

    public TextBoxGlyphEnumerable(
        float boxX,
        float boxY,
        float scrolledY,
        Document.DocumentGlyphEnumerable glyphs)
    {
        _boxX = boxX;
        _boxY = boxY;
        _scrolledY = scrolledY;
        _glyphs = glyphs;
    }

    [MustDisposeResource]
    public TextBoxGlyphEnumerator GetEnumerator()
        => new(_boxX, _boxY, _scrolledY, _glyphs.GetEnumerator());
}


[MustDisposeResource]
public ref struct TextBoxGlyphEnumerator
{
    private readonly float _boxX;
    private readonly float _boxY;
    private readonly float _scrolledY;

    private Document.DocumentGlyphEnumerator _glyphEnumerator;

    public VisualGlyph Current => GetCurrentValue();

    public TextBoxGlyphEnumerator(
        float boxX,
        float boxY,
        float scrolledY,
        Document.DocumentGlyphEnumerator glyphEnumerator)
    {
        _boxX = boxX;
        _boxY = boxY;
        _scrolledY = scrolledY;
        _glyphEnumerator = glyphEnumerator;
    }

    // Intentionally omit GetEnumerator() => this: foreach copies value-type enumerators
    // and disposes the copy, risking double-return of the underlying pooled NodeEnumerator buffer.
    public bool MoveNext() => _glyphEnumerator.MoveNext();

    private VisualGlyph GetCurrentValue()
    {
        var raw = _glyphEnumerator.Current;
        return raw with
        {
            X = raw.X + _boxX,
            Y = raw.Y + _boxY - _scrolledY
        };
    }

    public void Dispose() => _glyphEnumerator.Dispose();
}


public readonly struct TextBoxSelectionRectEnumerable
{
    private readonly float _boxX;
    private readonly float _boxY;
    private readonly float _scrolledY;
    private readonly VisualGlyphQuery.SelectionRectEnumerable _rects;

    public TextBoxSelectionRectEnumerable(
        float boxX,
        float boxY,
        float scrolledY,
        VisualGlyphQuery.SelectionRectEnumerable rects)
    {
        _boxX = boxX;
        _boxY = boxY;
        _scrolledY = scrolledY;
        _rects = rects;
    }

    [MustDisposeResource]
    public TextBoxSelectionRectEnumerator GetEnumerator()
        => new(_boxX, _boxY, _scrolledY, _rects.GetEnumerator());
}


[MustDisposeResource]
public ref struct TextBoxSelectionRectEnumerator
{
    private readonly float _boxX;
    private readonly float _boxY;
    private readonly float _scrolledY;

    private VisualGlyphQuery.SelectionRectEnumerator _rectEnumerator;

    public TextRect Current => GetCurrentValue();

    public TextBoxSelectionRectEnumerator(
        float boxX,
        float boxY,
        float scrolledY,
        VisualGlyphQuery.SelectionRectEnumerator rectEnumerator)
    {
        _boxX = boxX;
        _boxY = boxY;
        _scrolledY = scrolledY;
        _rectEnumerator = rectEnumerator;
    }

    // Intentionally omit GetEnumerator() => this: foreach copies value-type enumerators
    // and disposes the copy, risking double-return of the underlying pooled NodeEnumerator buffer.
    public bool MoveNext() => _rectEnumerator.MoveNext();

    private TextRect GetCurrentValue()
    {
        var raw = _rectEnumerator.Current;
        return raw with
        {
            X = raw.X + _boxX,
            Y = raw.Y + _boxY - _scrolledY
        };
    }

    public void Dispose() => _rectEnumerator.Dispose();
}
