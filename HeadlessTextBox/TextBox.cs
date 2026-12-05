using System.Numerics;
using HeadlessTextBox.Compositing.Contracts;
using HeadlessTextBox.Editing;
using HeadlessTextBox.Formatting;
using HeadlessTextBox.Positioning;
using HeadlessTextBox.Storage.WeightedTree;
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
    private readonly record struct ViewportAnchor(int CharIndex, float OffsetInLine);
    
    private readonly SourceBuffer _storage;
    public TextManager Buffer { get; }
    private readonly Document _document;
    
    private ViewportAnchor _viewportAnchor;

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
        Buffer.Changed += OnBufferChanged;
    }


    private void OnTextInserted(int start, int length)
        => _document.Insert(start, length, _storage, Width, Locale);

    private void OnTextRemoved(int start, int length)
        => _document.Remove(start, length, _storage, Width, Locale);

    private void OnFormatChanged(int start, int length)
        => _document.UpdateFormat(start, length, _storage, Width, Locale);

    private void ResolveViewportAnchor(int index, bool followNextLine = false)
    {
        var offset = _viewportAnchor.OffsetInLine;
        if (followNextLine)
        {
            _document.PrepareParagraphLayout(index, _storage, Width, Locale);
            var line = _document.FindLineInParagraph(index);
            if (line.StartIndex < index)
            {
                // A line starting before the deletion boundary belongs above the anchor.
                var nextIndex = line.StartIndex + line.CharLength;
                _document.PrepareParagraphLayout(nextIndex, _storage, Width, Locale);
                var next = _document.FindLineInParagraph(nextIndex);
                if (next.StartIndex > line.StartIndex)
                    line = next;
                else
                    offset = 0f;
            }

            index = line.StartIndex;
        }

        SetViewportTop(new(index, offset));
    }

    private void OnBufferChanged(TextManagerChange change)
    {
        if (change.Locale is not null)
            _document.InvalidateLayout();

        var index = _viewportAnchor.CharIndex;
        var followNextLine = false;
        if (change.RemovedText is { } removed && index >= removed.Start)
        {
            if (index >= removed.End)
                index -= removed.Length;
            else
            {
                index = removed.Start;
                // A replacement follows the surviving text after the insertion.
                // A deletion or move carries the offset to the next visual line.
                followNextLine = change.InsertedText?.Start != removed.Start;
            }
        }

        if (change.InsertedText is { } inserted && index >= inserted.Start)
            index += inserted.Length;

        ResolveViewportAnchor(index, followNextLine);
    }


    public TextBoxGlyphEnumerable EnumerateInScope()
    {
        var (first, last) = GetViewportLineStarts();
        var firstParagraph = _document.FindParagraphRange(first);
        var lastParagraph = _document.FindParagraphRange(last);
        var top = _viewportAnchor.OffsetInLine
            + _document.FindLineInParagraph(first).TopY
            - _document.FindLineRelativeTo(_viewportAnchor.CharIndex, first).TopY;
        var range = new Slice(firstParagraph.Start, lastParagraph.End - firstParagraph.Start);
        return new(X, Y, top, new DocumentGlyphEnumerable(_document, range));
    }


    public void ChangeSize(float newWidth, float newHeight)
    {
        FloatValidation.ThrowIfNegativeOrNotFinite(newWidth, nameof(newWidth));
        FloatValidation.ThrowIfNegativeOrNotFinite(newHeight, nameof(newHeight));

        var widthChanged = newWidth != Width;
        Width = newWidth;
        Height = newHeight;
        if (widthChanged)
            _document.InvalidateLayout();
        ResolveViewportAnchor(_viewportAnchor.CharIndex);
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
            SetViewportTop(_viewportAnchor, offset);
    }

    private void SetViewportTop(ViewportAnchor anchor, double distance = 0)
    {
        var top = distance == 0 && CanKeepAnchor(anchor)
            ? anchor
            : MoveAnchor(anchor, distance, out _);
        var bottom = MoveAnchor(top, Height, out var pastEnd);

        // At the end, fill the viewport with preceding text as far as the document allows.
        _viewportAnchor = pastEnd ? MoveAnchor(bottom, -Height, out _) : top;
    }

    private bool CanKeepAnchor(ViewportAnchor anchor)
    {
        // A rewrap can put the tracked character inside a line. Keep tracking it while the inset fits.
        _document.PrepareParagraphLayout(anchor.CharIndex, _storage, Width, Locale);
        return anchor.OffsetInLine < _document.FindLineInParagraph(anchor.CharIndex).Height;
    }

    private ViewportAnchor MoveAnchor(ViewportAnchor anchor, double distance, out bool pastEnd)
    {
        var (lineStart, offset, pastDocumentEnd) =
            _document.FindLineAtOffset(anchor.CharIndex, anchor.OffsetInLine + distance, _storage, Width, Locale);
        pastEnd = pastDocumentEnd;
        return new(lineStart, offset);
    }

    public int GetIndexAt(float x, float y)
    {
        if (float.IsNaN(x))
            throw new ArgumentOutOfRangeException(nameof(x));
        if (float.IsNaN(y))
            throw new ArgumentOutOfRangeException(nameof(y));

        var distance = (double)y - Y + _viewportAnchor.OffsetInLine;
        var index = double.IsNegativeInfinity(distance)
            ? _document.FindLineAtOffset(0, 0, _storage, Width, Locale).LineStart
            : double.IsPositiveInfinity(distance)
                ? _document.Length
                : _document.FindLineAtOffset(_viewportAnchor.CharIndex, distance, _storage, Width, Locale).LineStart;
        if (double.IsPositiveInfinity(distance))
            _document.PrepareParagraphLayout(index, _storage, Width, Locale);

        return VisualGlyphQuery.GetIndexAt(_document.FindLineInParagraph(index), _storage, Buffer.Locale, x - X);
    }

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


    /// <summary>Scrolls the containing line to the top, subject to the scroll limits.</summary>
    public void ScrollToCharacter(int charIndex)
    {
        _document.PrepareParagraphLayout(charIndex, _storage, Width, Locale);
        SetViewportTop(new(_document.FindLineInParagraph(charIndex).StartIndex, 0f));
    }

    /// <summary>Gets the character bounds in canvas coordinates if its line is visible.</summary>
    /// <remarks>A partly visible line retains its full bounds.</remarks>
    public bool TryGetCharRect(int charIndex, out TextRect rect)
    {
        WeightedTreeBounds.ValidateIndex(charIndex, _document.Length, nameof(charIndex));

        var (first, last) = GetViewportLineStarts();
        if (!IsInViewportLines(charIndex, first, _document.FindLineInParagraph(last)))
        {
            rect = default;
            return false;
        }

        var line = _document.FindLineRelativeTo(_viewportAnchor.CharIndex, charIndex);
        var top = line.TopY - _viewportAnchor.OffsetInLine;
        if (!ViewportGeometry.Intersects(top, line.Height, Height))
        {
            rect = default;
            return false;
        }

        var bounds = VisualGlyphQuery.GetCharRectInLine(line, charIndex);
        rect = bounds with { X = X + bounds.X, Y = Y + top };
        return true;
    }

    public TextBoxSelectionRectEnumerable GetSelectionRects()
        => GetSelectionRects(Caret.Left, Caret.Length);

    /// <summary>Enumerates selection rectangles clipped to the viewport's vertical bounds.</summary>
    public TextBoxSelectionRectEnumerable GetSelectionRects(int start, int length)
    {
        WeightedTreeBounds.ValidateRange(start, length, _document.Length, nameof(start), nameof(length));
        if (Height == 0f)
            return default;

        var (first, lastStart) = GetViewportLineStarts();
        var last = _document.FindLineInParagraph(lastStart);
        if (length > 0)
        {
            var end = Math.Min(start + length, last.StartIndex + last.CharLength);
            start = Math.Max(start, first);
            if (end <= start)
                return default;
            length = end - start;
        }
        else if (!IsInViewportLines(start, first, last))
        {
            return default;
        }

        var rects = new VisualGlyphQuery.SelectionRectEnumerable(_document, start, length, _viewportAnchor.CharIndex);
        return new(X, Y, _viewportAnchor.OffsetInLine, Height, rects);
    }

    private bool IsInViewportLines(int index, int first, in VisualLine last)
        => index >= first 
           && (
               index < last.StartIndex + last.CharLength
               || index == _document.Length 
                  && last.StartIndex + last.CharLength == index 
                  && _document.FindParagraphRange(index) == _document.FindParagraphRange(last.StartIndex)
           );

    private (int First, int Last) GetViewportLineStarts()
    {
        var index = _viewportAnchor.CharIndex;
        var inset = _viewportAnchor.OffsetInLine;
        return (_document.FindLineAtOffset(index, inset, _storage, Width, Locale).LineStart,
            _document.FindLineAtOffset(index, (double)inset + Height, _storage, Width, Locale).LineStart);
    }
}
