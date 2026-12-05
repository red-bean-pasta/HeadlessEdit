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
    public float Width => _document.Width;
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
        Height = height;

        _storage = new SourceBuffer(text, format);
        Buffer = new TextManager(_storage, undoStackSize, locale);
        _document = Document.Build(width, _storage, Buffer.Locale);

        _storage.TextInserted += OnTextInserted;
        _storage.TextRemoved += OnTextRemoved;
        _storage.FormatChanged += OnFormatChanged;
        Buffer.Changed += OnBufferChanged;
    }


    private void OnTextInserted(int start, int length) => _document.Insert(start, length);

    private void OnTextRemoved(int start, int length) => _document.Remove(start, length);

    private void OnFormatChanged(int start, int length) => _document.UpdateFormat(start, length);

    private void OnBufferChanged(TextManagerChange change)
    {
        if (change.Locale is { } locale)
            _document.Locale = locale;

        var index = _viewportAnchor.CharIndex;
        if (change.RemovedText is { } removed && index >= removed.Start)
            index = Math.Max(removed.Start, index - removed.Length);

        if (change.InsertedText is { } inserted && index >= inserted.Start)
            index += inserted.Length;

        SetViewportTop(new(index, _viewportAnchor.OffsetInLine));
    }


    public TextBoxGlyphEnumerable EnumerateInScope()
        => new(_document, _viewportAnchor.CharIndex, _viewportAnchor.OffsetInLine, new(X, Y), Height);


    public void ChangeSize(float newWidth, float newHeight)
    {
        FloatValidation.ThrowIfNegativeOrNotFinite(newWidth, nameof(newWidth));
        FloatValidation.ThrowIfNegativeOrNotFinite(newHeight, nameof(newHeight));

        _document.Width = newWidth;
        Height = newHeight;
        SetViewportTop(_viewportAnchor);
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
        var targetY = anchor.OffsetInLine + distance;
        if (targetY < 0)
        {
            anchor = AnchorAt(FindLineAt(anchor.CharIndex, targetY), targetY);
            targetY = anchor.OffsetInLine;
        }

        var bottomY = targetY + Height;
        // Include the line at targetY even when the viewport has zero height.
        using var lines = _document.EnumerateLines(anchor.CharIndex, Math.Max(bottomY, Math.BitIncrement(targetY)));
        AssertException.ThrowIf(!lines.MoveNext(), "Expected a line at the viewport anchor.");

        var top = anchor;
        int lastLineStart;
        float lastLineHeight;
        double endY;
        do
        {
            var line = lines.Current;
            var lineTop = line.ScaledTopY / (double)line.Scale;
            if (lineTop <= targetY)
            {
                top = AnchorAt(line, targetY);
                // Reflow can move the tracked character into the middle of its new line.
                if (distance == 0 && ViewportGeometry.LineContainsIndex(line, anchor.CharIndex, _document.Length))
                    top = top with { CharIndex = anchor.CharIndex };
            }

            endY = lineTop + line.Height;
            lastLineStart = line.StartIndex;
            lastLineHeight = line.Height;
        }
        while (lines.MoveNext());

        // Fill the viewport from EOF, using preceding lines if needed.
        _viewportAnchor = endY < bottomY ? AnchorAtEnd(lastLineStart, lastLineHeight) : top;
    }

    private ViewportAnchor AnchorAtEnd(int lastLineStart, double lastLineHeight)
    {
        var y = lastLineHeight - Height;
        return AnchorAt(FindLineAt(lastLineStart, y), y);
    }

    private static ViewportAnchor AnchorAt(in VisualLine line, double y)
        => new(line.StartIndex, (float)Math.Clamp(y - line.ScaledTopY / (double)line.Scale, 0, line.Height));

    private VisualLine FindLineAt(int charIndex, double y)
    {
        // The window's lower edge is inclusive. Extend its upper edge just past the
        // point so a hit exactly on a line boundary reaches the following line.
        using var lines = y < 0
            ? _document.EnumerateLines(charIndex, 0, -y)
            : _document.EnumerateLines(charIndex, Math.BitIncrement(y));
        AssertException.ThrowIf(!lines.MoveNext(), "Expected a line in the document.");
        var line = lines.Current;
        if (y >= 0)
        {
            while (lines.MoveNext())
                line = lines.Current;
        }

        return line;
    }

    public int GetIndexAt(float x, float y)
    {
        FloatValidation.ThrowIfNotFinite(x, nameof(x));
        FloatValidation.ThrowIfNotFinite(y, nameof(y));

        var targetY = (double)y - Y + _viewportAnchor.OffsetInLine;
        var line = FindLineAt(_viewportAnchor.CharIndex, targetY);
        return VisualGlyphQuery.GetIndexAt(line, _storage, Locale, x - X);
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
        using var lines = _document.EnumerateLines(charIndex, 0);
        AssertException.ThrowIf(!lines.MoveNext(), "Expected a line containing the character.");
        SetViewportTop(new(lines.Current.StartIndex, 0f));
    }

    /// <summary>Gets the character bounds in canvas coordinates if its line is visible.</summary>
    /// <remarks>A partly visible line retains its full bounds.</remarks>
    public bool TryGetCharRect(int charIndex, out TextRect rect)
    {
        WeightedTreeBounds.ValidateIndex(charIndex, _document.Length, nameof(charIndex));

        if (Height > 0f)
        {
            var anchor = _viewportAnchor;
            using var lines = _document.EnumerateLines(anchor.CharIndex, (double)anchor.OffsetInLine + Height);
            while (lines.MoveNext())
            {
                var line = lines.Current;
                if (line.StartIndex > charIndex)
                    break;

                var top = line.TopY - anchor.OffsetInLine;
                if (ViewportGeometry.LineContainsIndex(line, charIndex, _document.Length) &&
                    ViewportGeometry.Intersects(top, line.Height, Height))
                {
                    var bounds = VisualGlyphQuery.GetCharRectInLine(line, charIndex);
                    rect = bounds with { X = X + bounds.X, Y = Y + top };
                    return true;
                }
            }
        }

        rect = default;
        return false;
    }

    public TextBoxSelectionRectEnumerable GetSelectionRects()
        => GetSelectionRects(Caret.Left, Caret.Length);

    /// <summary>Enumerates selection rectangles clipped to the viewport's vertical bounds.</summary>
    public TextBoxSelectionRectEnumerable GetSelectionRects(int start, int length)
    {
        WeightedTreeBounds.ValidateRange(start, length, _document.Length, nameof(start), nameof(length));
        return new(_document, _viewportAnchor.CharIndex, _viewportAnchor.OffsetInLine, new(X, Y), Height, new(start, length));
    }
}
