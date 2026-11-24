using HeadlessTextBox.Formatting;
using HeadlessTextBox.Tests.Fixtures;
using Xunit;

namespace HeadlessTextBox.Tests;

[Collection("ICU Collection")]
public class TextEditingTests
{
    private static TextBox CreateTextBox(string text)
    {
        var format = new TestMeasurableFormat(charWidth: 10f);
        var formatTree = new FormatTree(new FormatPiece(format, text.Length), null, null);
        return new TextBox(x: 0f, y: 0f, width: 300f, height: 100f, text, formatTree);
    }

    [Fact]
    public void Insert_AddsCharacters_AndUpdatesSerializedText()
    {
        var box = CreateTextBox("ABC");
        box.UpdateCaret(30f, 0f); // end of text
        box.Buffer.Insert("D".AsSpan());

        var (text, _) = box.Buffer.Serialize();
        Assert.Equal("ABCD", text);
    }

    [Fact]
    public void Delete_RemovesCharacters()
    {
        var box = CreateTextBox("ABCD");
        box.UpdateCaret(10f, 0f); // position at 'B'
        box.Buffer.Delete();

        var (text, _) = box.Buffer.Serialize();
        Assert.DoesNotContain("B", text);
    }

    [Fact]
    public void Backspace_RemovesPreviousCharacter()
    {
        var box = CreateTextBox("ABCD");
        box.UpdateCaret(20f, 0f); // after 'B'
        box.Buffer.Backspace();

        var (text, _) = box.Buffer.Serialize();
        Assert.Equal("ACD", text);
    }

    [Fact]
    public void Undo_And_Redo_CyclesState()
    {
        var box = CreateTextBox("Original");
        box.Buffer.Insert(" Added".AsSpan());

        var (afterInsert, _) = box.Buffer.Serialize();
        Assert.Equal("Original Added", afterInsert);

        box.Buffer.Undo();
        var (afterUndo, _) = box.Buffer.Serialize();
        Assert.Equal("Original", afterUndo);

        box.Buffer.Redo();
        var (afterRedo, _) = box.Buffer.Serialize();
        Assert.Equal("Original Added", afterRedo);
    }

    [Fact]
    public void InsertAndBackspace_InTrailingEmptyParagraph_PreservesTwoLineHeight()
    {
        var box = CreateTextBox("a\n");
        Assert.Equal(40f, box.Buffer.Height);

        box.UpdateCaret(0f, 25f);
        box.Buffer.Insert("b".AsSpan());

        var (afterInsert, _) = box.Buffer.Serialize();
        Assert.Equal("a\nb", afterInsert);
        Assert.Equal(40f, box.Buffer.Height);

        box.Buffer.Backspace();

        var (afterBackspace, _) = box.Buffer.Serialize();
        Assert.Equal("a\n", afterBackspace);
        Assert.Equal(40f, box.Buffer.Height);

        var trailingRect = box.GetCharRect(2);
        Assert.Equal(0f, trailingRect.X);
        Assert.Equal(20f, trailingRect.Y);
        Assert.Equal(20f, trailingRect.Height);
    }
}
