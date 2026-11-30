using System.Numerics;
using HeadlessTextBox.Editing;
using HeadlessTextBox.Formatting;
using HeadlessTextBox.Positioning;
using HeadlessTextBox.Utils;
using Icu;

namespace HeadlessTextBox;

// A thin wrapper around TextManager for more convenient consuming
// by handling position and scroll offset
public class TextBox
{
    public float X { get; private set; }
    public float Y { get; private set; }
    public float Height { get; private set; }

    public float Scrolled { get; private set; }
    
    public TextManager Buffer { get; }
    
    
    public float Width => Buffer.Width;
    public Locale Locale => Buffer.Locale;
    public Caret Caret => Buffer.Caret;


    private TextBox(
        float x,
        float y,
        float height,
        TextManager textManager)
    {
        FloatValidation.ThrowIfNotFinite(x, nameof(x));
        FloatValidation.ThrowIfNotFinite(y, nameof(y));
        FloatValidation.ThrowIfNegativeOrNotFinite(height, nameof(height));

        X = x;
        Y = y;
        Height = height;
        Buffer = textManager;
    }
    
    public TextBox(
        float x,
        float y,
        float width,
        float height,
        int undoStackSize = 256,
        Locale? locale = null
    ) : this(x, y, height, new TextManager(width, undoStackSize, locale))
    { }

    public TextBox(
        float x,
        float y,
        float width,
        float height,
        string text,
        FormatTree format,
        int undoStackSize = 256,
        Locale? locale = null
    ) : this(x, y, height, new TextManager(text, format, width, undoStackSize, locale))
    { }
    
    
    public TextBoxGlyphEnumerable EnumerateInScope()
        => new(X, Y, Scrolled, Buffer.EnumerateVisualGlyphs(Scrolled, Height));


    public void ChangeSize(float newWidth, float newHeight)
    {
        FloatValidation.ThrowIfNegativeOrNotFinite(newWidth, nameof(newWidth));
        FloatValidation.ThrowIfNegativeOrNotFinite(newHeight, nameof(newHeight));

        Buffer.Resize(newWidth);
        Height = newHeight;
        ClampScroll();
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

        Scrolled += offset;
        ClampScroll();
    }

    private void ClampScroll()
    {
        var maxScroll = Math.Max(0f, Buffer.Height - Height);
        Scrolled = Math.Clamp(Scrolled, 0f, maxScroll);
    }

    public int GetIndexAt(float x, float y) 
        => Buffer.GetIndexAt(x - X, y - Y + Scrolled);

    public int GetIndexAt(Vector2 position)
        => GetIndexAt(position.X, position.Y);

    public void UpdateCaret(float x, float y) 
        => Buffer.UpdateCaret(x - X, y - Y + Scrolled);

    public void UpdateCaret(Vector2 position)
        => UpdateCaret(position.X, position.Y);

    public void UpdateCaret(float startX, float startY, float endX, float endY)
        => Buffer.UpdateCaret(
            startX - X, startY - Y + Scrolled,
            endX - X, endY - Y + Scrolled);

    public void UpdateCaret(Vector2 startPosition, Vector2 endPosition)
        => UpdateCaret(startPosition.X, startPosition.Y, endPosition.X, endPosition.Y);

    public void ExtendCaret(float x, float y)
        => Buffer.ExtendCaret(x - X, y - Y + Scrolled);

    public void ExtendCaret(Vector2 position)
        => ExtendCaret(position.X, position.Y);

    public void ExtendCaretLeft() => Buffer.ExtendCaretLeft();

    public void ExtendCaretRight() => Buffer.ExtendCaretRight();

    public TextRect GetCharRect(int charIndex)
    {
        var rect = Buffer.GetCharRect(charIndex);
        return rect with
        {
            X = rect.X + X,
            Y = rect.Y + Y - Scrolled
        };
    }

    public TextBoxSelectionRectEnumerable GetSelectionRects()
        => new(X, Y, Scrolled, Buffer.GetSelectionRects());

    public TextBoxSelectionRectEnumerable GetSelectionRects(int start, int length)
        => new(X, Y, Scrolled, Buffer.GetSelectionRects(start, length));
}
