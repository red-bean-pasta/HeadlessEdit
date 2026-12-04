using System.Numerics;
using HeadlessTextBox.Compositing.Contracts;
using HeadlessTextBox.Editing;
using HeadlessTextBox.Formatting;
using HeadlessTextBox.Positioning;
using HeadlessTextBox.Utils;
using Icu;

namespace HeadlessTextBox;

/// <summary>
/// Owns viewport geometry, text storage (<see cref="SourceBuffer"/>), editing state (<see cref="TextManager"/>),
/// and layout tree (<see cref="Document"/>), synchronizing layout with primitive storage mutations and clamping
/// scroll after each editing transaction.
/// </summary>
public class TextBox
{
    private readonly SourceBuffer _storage;
    private Document _document;
    private ViewportAnchor _viewportAnchor;

    private readonly record struct ViewportAnchor(int CharIndex, float OffsetInLine, bool AnchorTextRemoved = false)
    {
        public ViewportAnchor Insert(int start, int length)
            => start <= CharIndex
                ? this with { CharIndex = CharIndex + length }
                : this;

        public ViewportAnchor Remove(int start, int length)
        {
            if (CharIndex < start)
                return this;

            return CharIndex >= start + length
                ? this with { CharIndex = CharIndex - length }
                : this with { CharIndex = start, AnchorTextRemoved = true };
        }
    }

    private float ViewportTop
        => _document.FindLineWithIndex(_viewportAnchor.CharIndex).TopY + _viewportAnchor.OffsetInLine;

    public TextManager Buffer { get; }

    public float X { get; private set; }
    public float Y { get; private set; }
    public float Width { get; private set; }
    public float Height { get; private set; }

    /// <summary>
    /// Returns a read-only snapshot view of the stored text and formatting for inspection and serialization.
    /// </summary>
    public SourceRef Content => _storage[..];

    public Locale Locale => Buffer.Locale;
    public Caret Caret => Buffer.Caret;


    public TextBox(
        float x,
        float y,
        float width,
        float height,
        int undoStackSize = 256,
        Locale? locale = null
    ) : this(x, y, width, height, string.Empty, new FormatTree(), undoStackSize, locale)
    { }

    public TextBox(
        float x,
        float y,
        float width,
        float height,
        string text,
        FormatTree format,
        int undoStackSize = 256,
        Locale? locale = null)
    {
        FloatValidation.ThrowIfNotFinite(x, nameof(x));
        FloatValidation.ThrowIfNotFinite(y, nameof(y));
        FloatValidation.ThrowIfNegativeOrNotFinite(width, nameof(width));
        FloatValidation.ThrowIfNegativeOrNotFinite(height, nameof(height));

        X = x;
        Y = y;
        Width = width;
        Height = height;

        _storage = new SourceBuffer(text, format);
        Buffer = new TextManager(_storage, undoStackSize, locale);
        _document = Document.Build(width, _storage, Buffer.Locale);

        _storage.TextInserted += OnTextInserted;
        _storage.TextRemoved += OnTextRemoved;
        _storage.FormatChanged += OnFormatChanged;
        Buffer.Changed += ResolveViewportAnchor;
        Buffer.LocaleChanged += OnLocaleChanged;
    }


    private void OnTextInserted(int start, int length)
    {
        _document = _document.Insert(start, length, _storage);
        _viewportAnchor = _viewportAnchor.Insert(start, length);
    }

    private void OnTextRemoved(int start, int length)
    {
        _document = _document.Remove(start, length, _storage);
        _viewportAnchor = _viewportAnchor.Remove(start, length);
    }

    private void OnFormatChanged(int start, int length)
        => _document = _document.UpdateFormat(start, length, _storage);

    private void ResolveViewportAnchor()
    {
        var line = _document.FindLineWithIndex(_viewportAnchor.CharIndex);
        var offset = _viewportAnchor.OffsetInLine;

        if (_viewportAnchor.AnchorTextRemoved && line.StartIndex < _viewportAnchor.CharIndex)
        {
            // A line starting before the deletion boundary belongs above the anchor.
            var next = _document.FindLineWithIndex(line.StartIndex + line.CharLength);
            if (next.StartIndex > line.StartIndex)
                line = next;
            else
                offset = 0f;
        }

        var top = line.TopY + offset;
        if (offset >= line.Height || top > MaxViewportTop)
        {
            SetViewportTop(top);
            return;
        }

        // Keep tracking the same character through rewrap, even inside a visual line.
        var index = _viewportAnchor.AnchorTextRemoved ? line.StartIndex : _viewportAnchor.CharIndex;
        _viewportAnchor = new(index, offset);
    }

    private void OnLocaleChanged(Locale newLocale)
    {
        _document = Document.Build(Width, _storage, newLocale);
        ResolveViewportAnchor();
    }


    public TextBoxGlyphEnumerable EnumerateInScope()
    {
        var top = ViewportTop;
        return new(X, Y, top, _document.SliceEnumerateVisualGlyphs(top, Height));
    }


    public void ChangeSize(float newWidth, float newHeight)
    {
        FloatValidation.ThrowIfNegativeOrNotFinite(newWidth, nameof(newWidth));
        FloatValidation.ThrowIfNegativeOrNotFinite(newHeight, nameof(newHeight));

        var widthChanged = newWidth != Width;
        Width = newWidth;
        Height = newHeight;
        if (widthChanged)
            _document = Document.Build(newWidth, _storage, Buffer.Locale);
        ResolveViewportAnchor();
    }

    public void ChangePosition(float x, float y)
    {
        FloatValidation.ThrowIfNotFinite(x, nameof(x));
        FloatValidation.ThrowIfNotFinite(y, nameof(y));

        X = x;
        Y = y;
    }

    public void ChangePosition(Vector2 position) => ChangePosition(position.X, position.Y);

    public void Scroll(float offset)
    {
        FloatValidation.ThrowIfNotFinite(offset, nameof(offset));

        if (offset != 0f)
            SetViewportTop(ViewportTop + offset);
    }

    private float MaxViewportTop => Math.Max(0f, _document.SubTreeHeightY - Height);

    private void SetViewportTop(float top)
    {
        top = Math.Clamp(top, 0f, MaxViewportTop);
        var line = _document.FindLineWithHeight(top);
        _viewportAnchor = new(line.StartIndex, top - line.TopY);
    }

    public int GetIndexAt(float x, float y)
        => VisualGlyphQuery.GetIndexAt(_document, _storage, Buffer.Locale, x - X, y - Y + ViewportTop);

    public int GetIndexAt(Vector2 position)
        => GetIndexAt(position.X, position.Y);

    public void UpdateCaret(float x, float y)
    {
        var index = GetIndexAt(x, y);
        Buffer.UpdateCaret(index, 0, toLeft: false, snapToGrapheme: false);
    }

    public void UpdateCaret(Vector2 position)
        => UpdateCaret(position.X, position.Y);

    public void UpdateCaret(float startX, float startY, float endX, float endY)
    {
        var start = GetIndexAt(startX, startY);
        var end = GetIndexAt(endX, endY);
        Buffer.UpdateCaret(start, Math.Abs(end - start), toLeft: end < start, snapToGrapheme: false);
    }

    public void UpdateCaret(Vector2 startPosition, Vector2 endPosition)
        => UpdateCaret(startPosition.X, startPosition.Y, endPosition.X, endPosition.Y);

    public void ExtendCaret(float x, float y)
    {
        var end = GetIndexAt(x, y);
        var start = Buffer.Caret.Start;
        Buffer.UpdateCaret(start, Math.Abs(end - start), toLeft: end < start, snapToGrapheme: false);
    }

    public void ExtendCaret(Vector2 position)
        => ExtendCaret(position.X, position.Y);


    // Visual queries
    public TextRect GetCharRect(int charIndex)
    {
        var rect = VisualGlyphQuery.GetCharRect(_document, charIndex);
        return rect with
        {
            X = rect.X + X,
            Y = rect.Y + Y - ViewportTop
        };
    }

    public TextBoxSelectionRectEnumerable GetSelectionRects()
        => GetSelectionRects(Caret.Left, Caret.Length);

    public TextBoxSelectionRectEnumerable GetSelectionRects(int start, int length)
        => new(X, Y, ViewportTop, VisualGlyphQuery.GetSelectionRects(_document, start, length));
}
