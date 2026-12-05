using System.Numerics;
using HeadlessTextBox.Positioning;
using HeadlessTextBox.Utils;
using JetBrains.Annotations;

namespace HeadlessTextBox;

public readonly struct TextBoxGlyphEnumerable
{
    private readonly Document _document;
    private readonly int _charIndex;
    private readonly float _inset;
    private readonly Vector2 _position;
    private readonly float _height;

    public TextBoxGlyphEnumerable(Document document, int charIndex, float inset, Vector2 position, float height)
    {
        ArgumentNullException.ThrowIfNull(document);
        _document = document;
        _charIndex = charIndex;
        _inset = inset;
        _position = position;
        _height = height;
    }

    [MustDisposeResource]
    public TextBoxGlyphEnumerator GetEnumerator()
        => _height == 0f
            ? default
            : new(_document.EnumerateLines(_charIndex, (double)_inset + _height), _position, _inset, _height);
}

[MustDisposeResource]
public ref struct TextBoxGlyphEnumerator
{
    private readonly Vector2 _position;
    private readonly float _inset;
    private readonly float _height;

    private Document.VisualLineEnumerator _lines;
    private VisualLine _line;
    private int _glyphIndex;

    public VisualGlyph Current
    {
        get
        {
            if ((uint)_glyphIndex >= (uint)_line.Glyphs.Length)
                throw new InvalidOperationException("Enumerator is not positioned on a valid element.");

            var glyph = _line.Glyphs[_glyphIndex];
            var scale = (float)_line.Scale;
            return new VisualGlyph(
                glyph.Id,
                _position.X + glyph.X / scale,
                _position.Y + (_line.BaselineY - _inset),
                glyph.XOffset / scale,
                glyph.YOffset / scale);
        }
    }

    public TextBoxGlyphEnumerator(Document.VisualLineEnumerator lines, Vector2 position, float inset, float height)
    {
        _lines = lines;
        _position = position;
        _inset = inset;
        _height = height;
        _line = default;
        _glyphIndex = -1;
    }

    public bool MoveNext()
    {
        if (_glyphIndex >= 0 && ++_glyphIndex < _line.Glyphs.Length)
            return true;

        while (_lines.MoveNext())
        {
            var line = _lines.Current;
            if (line.Glyphs.IsEmpty || !ViewportGeometry.Intersects(line.TopY - _inset, line.Height, _height))
                continue;

            _line = line;
            _glyphIndex = 0;
            return true;
        }

        _line = default;
        _glyphIndex = -1;
        return false;
    }

    public void Dispose()
    {
        _line = default;
        _glyphIndex = -1;
        _lines.Dispose();
    }
}

public readonly struct TextBoxSelectionRectEnumerable
{
    private readonly Document _document;
    private readonly int _charIndex;
    private readonly float _inset;
    private readonly Vector2 _position;
    private readonly float _height;
    private readonly Slice _selection;

    public TextBoxSelectionRectEnumerable(
        Document document, int charIndex, float inset, Vector2 position, float height, Slice selection)
    {
        ArgumentNullException.ThrowIfNull(document);
        _document = document;
        _charIndex = charIndex;
        _inset = inset;
        _position = position;
        _height = height;
        _selection = selection;
    }

    [MustDisposeResource]
    public TextBoxSelectionRectEnumerator GetEnumerator()
        => _height == 0f
            ? default
            : new(_document.EnumerateLines(_charIndex, (double)_inset + _height),
                _position, _inset, _height, _selection, _document.Length);
}

[MustDisposeResource]
public ref struct TextBoxSelectionRectEnumerator
{
    private readonly Vector2 _position;
    private readonly float _inset;
    private readonly float _height;
    private readonly Slice _selection;
    private readonly int _documentLength;
    private Document.VisualLineEnumerator _lines;

    public TextRect Current { get; private set; }

    public TextBoxSelectionRectEnumerator(
        Document.VisualLineEnumerator lines, Vector2 position, float inset, float height, Slice selection, int documentLength)
    {
        _lines = lines;
        _position = position;
        _inset = inset;
        _height = height;
        _selection = selection;
        _documentLength = documentLength;
        Current = default;
    }

    public bool MoveNext()
    {
        while (_lines.MoveNext())
        {
            var line = _lines.Current;
            if (line.StartIndex > _selection.End)
                break;

            var top = line.TopY - _inset;
            if (!ViewportGeometry.Intersects(top, line.Height, _height) ||
                !TryGetHorizontalBounds(line, out var left, out var right))
            {
                continue;
            }

            var clippedTop = Math.Max(0f, top);
            var clippedBottom = Math.Min(_height, line.BottomY - _inset);
            Current = new TextRect(
                _position.X + left, _position.Y + clippedTop, right - left, clippedBottom - clippedTop);
            return true;
        }

        return false;
    }

    private bool TryGetHorizontalBounds(in VisualLine line, out float left, out float right)
    {
        left = right = 0f;
        if (_selection.Length == 0)
        {
            if (!ViewportGeometry.LineContainsIndex(line, _selection.Start, _documentLength))
                return false;

            left = right = VisualGlyphQuery.GetCharRectInLine(line, _selection.Start).X;
            return true;
        }

        if (_selection.Start >= line.EndIndex || _selection.End <= line.StartIndex || line.CharLength == 0)
            return false;

        left = _selection.Start <= line.StartIndex ? 0f : VisualGlyphQuery.GetCharRectInLine(line, _selection.Start).X;
        right = _selection.End >= line.EndIndex ? line.Width : VisualGlyphQuery.GetCharRectInLine(line, _selection.End).X;
        return true;
    }

    public void Dispose() => _lines.Dispose();
}

public static class ViewportGeometry
{
    public static bool Intersects(float top, float height, float viewportHeight)
        => viewportHeight > 0f && top < viewportHeight &&
            (height == 0f ? top >= 0f : top + height > 0f);

    // A trailing newline gives the end-of-document caret its own empty line.
    public static bool LineContainsIndex(in VisualLine line, int index, int documentLength)
        => index >= line.StartIndex && (index < line.EndIndex ||
            index == line.EndIndex && index == documentLength && line.VisibleCharLength == line.CharLength);
}
