using HeadlessTextBox.Positioning;
using JetBrains.Annotations;

namespace HeadlessTextBox;

public readonly struct TextBoxGlyphEnumerable
{
    private readonly float _boxX;
    private readonly float _boxY;
    private readonly float _scrolledY;
    private readonly DocumentGlyphEnumerable _glyphs;

    public TextBoxGlyphEnumerable(
        float boxX,
        float boxY,
        float scrolledY,
        DocumentGlyphEnumerable glyphs)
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

    private DocumentGlyphEnumerator _glyphEnumerator;

    public VisualGlyph Current => GetCurrentValue();

    public TextBoxGlyphEnumerator(
        float boxX,
        float boxY,
        float scrolledY,
        DocumentGlyphEnumerator glyphEnumerator)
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
    private readonly float _height;
    private readonly VisualGlyphQuery.SelectionRectEnumerable _rects;

    public TextBoxSelectionRectEnumerable(
        float boxX,
        float boxY,
        float scrolledY,
        float height,
        VisualGlyphQuery.SelectionRectEnumerable rects)
    {
        _boxX = boxX;
        _boxY = boxY;
        _scrolledY = scrolledY;
        _height = height;
        _rects = rects;
    }

    [MustDisposeResource]
    public TextBoxSelectionRectEnumerator GetEnumerator()
        => _height == 0f
            ? default
            : new(_boxX, _boxY, _scrolledY, _height, _rects.GetEnumerator());
}


[MustDisposeResource]
public ref struct TextBoxSelectionRectEnumerator
{
    private readonly float _boxX;
    private readonly float _boxY;
    private readonly float _scrolledY;
    private readonly float _height;

    private VisualGlyphQuery.SelectionRectEnumerator _rectEnumerator;

    public TextRect Current => GetCurrentValue();

    public TextBoxSelectionRectEnumerator(
        float boxX,
        float boxY,
        float scrolledY,
        float height,
        VisualGlyphQuery.SelectionRectEnumerator rectEnumerator)
    {
        _boxX = boxX;
        _boxY = boxY;
        _scrolledY = scrolledY;
        _height = height;
        _rectEnumerator = rectEnumerator;
    }

    // Intentionally omit GetEnumerator() => this: foreach copies value-type enumerators
    // and disposes the copy, risking double-return of the underlying pooled NodeEnumerator buffer.
    public bool MoveNext()
    {
        if (_height == 0f)
            return false;

        while (_rectEnumerator.MoveNext())
        {
            var raw = _rectEnumerator.Current;
            if (ViewportGeometry.Intersects(raw.Y - _scrolledY, raw.Height, _height))
                return true;
        }

        return false;
    }

    private TextRect GetCurrentValue()
    {
        var raw = _rectEnumerator.Current;
        var top = raw.Y - _scrolledY;
        var clippedTop = Math.Max(0f, top);
        return new TextRect(
            _boxX + raw.X,
            _boxY + clippedTop,
            raw.Width,
            Math.Min(_height, top + raw.Height) - clippedTop);
    }

    public void Dispose() => _rectEnumerator.Dispose();
}

public static class ViewportGeometry
{
    public static bool Intersects(float top, float height, float viewportHeight)
        => viewportHeight > 0f && top < viewportHeight &&
            (height == 0f ? top >= 0f : top + height > 0f);
}
