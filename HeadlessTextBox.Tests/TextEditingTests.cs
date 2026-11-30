using HeadlessTextBox.Editing;
using HeadlessTextBox.Formatting;
using HeadlessTextBox.Serialization;
using HeadlessTextBox.Tests.Fixtures;
using HeadlessTextBox.Utils;
using Xunit;

namespace HeadlessTextBox.Tests;

[Collection("ICU Collection")]
public class TextEditingTests
{
    private static readonly TestMeasurableFormat DefaultTestFormat = new(charWidth: 10f);

    private static TextBox CreateTextBox(string text)
    {
        var format = new TestMeasurableFormat(charWidth: 10f);
        var formatTree = new FormatTree(new FormatPiece(format, text.Length));
        return new TextBox(x: 0f, y: 0f, width: 300f, height: 100f, text, formatTree);
    }

    [Fact]
    public void Insert_AddsCharacters_AndUpdatesSerializedText()
    {
        var box = CreateTextBox("ABC");
        box.UpdateCaret(30f, 0f); // end of text
        box.Buffer.InsertInherit("D".AsSpan(), DefaultTestFormat);

        var text = TextSerializer.Serialize(box.Buffer);
        Assert.Equal("ABCD", text);
    }

    [Fact]
    public void Delete_RemovesCharacters()
    {
        var box = CreateTextBox("ABCD");
        box.UpdateCaret(10f, 0f); // position at 'B'
        box.Buffer.Delete();

        var text = TextSerializer.Serialize(box.Buffer);
        Assert.DoesNotContain("B", text);
    }

    [Fact]
    public void Backspace_RemovesPreviousCharacter()
    {
        var box = CreateTextBox("ABCD");
        box.UpdateCaret(20f, 0f); // after 'B'
        box.Buffer.Backspace();

        var text = TextSerializer.Serialize(box.Buffer);
        Assert.Equal("ACD", text);
    }

    [Fact]
    public void Undo_And_Redo_CyclesState()
    {
        var box = CreateTextBox("Original");
        box.Buffer.InsertInherit(" Added".AsSpan(), DefaultTestFormat);

        var afterInsert = TextSerializer.Serialize(box.Buffer);
        Assert.Equal("Original Added", afterInsert);

        box.Buffer.Undo();
        var afterUndo = TextSerializer.Serialize(box.Buffer);
        Assert.Equal("Original", afterUndo);

        box.Buffer.Redo();
        var afterRedo = TextSerializer.Serialize(box.Buffer);
        Assert.Equal("Original Added", afterRedo);
    }

    [Fact]
    public void InsertAndBackspace_InTrailingEmptyParagraph_PreservesTwoLineHeight()
    {
        var box = CreateTextBox("a\n");
        Assert.Equal(40f, box.Buffer.Height);

        box.UpdateCaret(0f, 25f);
        box.Buffer.InsertInherit("b".AsSpan(), DefaultTestFormat);

        var afterInsert = TextSerializer.Serialize(box.Buffer);
        Assert.Equal("a\nb", afterInsert);
        Assert.Equal(40f, box.Buffer.Height);

        box.Buffer.Backspace();

        var afterBackspace = TextSerializer.Serialize(box.Buffer);
        Assert.Equal("a\n", afterBackspace);
        Assert.Equal(40f, box.Buffer.Height);

        var trailingRect = box.GetCharRect(2);
        Assert.Equal(0f, trailingRect.X);
        Assert.Equal(20f, trailingRect.Y);
        Assert.Equal(20f, trailingRect.Height);
    }

    private static TextManager CreateFormattedManager(string text, params float[] charWidths)
    {
        Assert.Equal(text.Length, charWidths.Length);

        var formatTree = new FormatTree();
        for (var i = 0; i < charWidths.Length; i++)
        {
            var format = new TestMeasurableFormat(charWidth: charWidths[i]);
            formatTree = formatTree.Insert(i, new FormatPiece(format, 1));
        }

        return new TextManager(text, formatTree, width: 300f);
    }

    private static void AssertCharWidths(TextManager manager, params float[] expectedWidths)
    {
        var text = TextSerializer.Serialize(manager);
        Assert.Equal(expectedWidths.Length, text.Length);
        for (var i = 0; i < expectedWidths.Length; i++)
            Assert.Equal(expectedWidths[i], manager.GetCharRect(i).Width);
    }

    private static List<TextRect> CollectSelectionRects(TextManager manager)
    {
        var rects = new List<TextRect>();
        foreach (var rect in manager.GetSelectionRects())
            rects.Add(rect);
        return rects;
    }

    [Fact]
    public void Insert_WithFormatSpans_PreservesPerSpanFormattingAndRoundTripsUndoRedo()
    {
        var manager = CreateFormattedManager("AD", 10f, 10f);
        var f15 = new TestMeasurableFormat(charWidth: 15f);
        var f25 = new TestMeasurableFormat(charWidth: 25f);
        var formats = new FormatPiece[]
        {
            new(f15, 1),
            new(f25, 1)
        };

        manager.UpdateCaret(1, 0, toLeft: false);
        manager.Insert("BC".AsSpan(), formats);

        Assert.Equal("ABCD", TextSerializer.Serialize(manager));
        AssertCharWidths(manager, 10f, 15f, 25f, 10f);
        Assert.Equal(50f, manager.GetCharRect(3).X);

        manager.Undo();
        Assert.Equal("AD", TextSerializer.Serialize(manager));
        AssertCharWidths(manager, 10f, 10f);
        var undoRect = Assert.Single(CollectSelectionRects(manager));
        Assert.Equal(10f, undoRect.X);
        Assert.Equal(0f, undoRect.Width);

        manager.Redo();
        Assert.Equal("ABCD", TextSerializer.Serialize(manager));
        AssertCharWidths(manager, 10f, 15f, 25f, 10f);
        var redoRect = Assert.Single(CollectSelectionRects(manager));
        Assert.Equal(50f, redoRect.X);
        Assert.Equal(0f, redoRect.Width);
    }

    [Fact]
    public void Insert_WithFormatSpans_IntoEmptyAndOverSelection_PreservesFormats()
    {
        var f12 = new TestMeasurableFormat(charWidth: 12f);
        var f20 = new TestMeasurableFormat(charWidth: 20f);
        var formats = new FormatPiece[]
        {
            new(f12, 1),
            new(f20, 1)
        };

        var empty = new TextManager(300f);
        empty.Insert("AB".AsSpan(), formats);
        Assert.Equal("AB", TextSerializer.Serialize(empty));
        AssertCharWidths(empty, 12f, 20f);
        empty.Undo();
        Assert.Equal(string.Empty, TextSerializer.Serialize(empty));
        empty.Redo();
        Assert.Equal("AB", TextSerializer.Serialize(empty));
        AssertCharWidths(empty, 12f, 20f);

        var manager = CreateFormattedManager("WXYZ", 10f, 10f, 10f, 10f);
        manager.UpdateCaret(1, 2, toLeft: false);
        manager.Insert("PQ".AsSpan(), formats);
        Assert.Equal("WPQZ", TextSerializer.Serialize(manager));
        AssertCharWidths(manager, 10f, 12f, 20f, 10f);

        manager.Undo();
        Assert.Equal("WXYZ", TextSerializer.Serialize(manager));
        AssertCharWidths(manager, 10f, 10f, 10f, 10f);

        manager.Redo();
        Assert.Equal("WPQZ", TextSerializer.Serialize(manager));
        AssertCharWidths(manager, 10f, 12f, 20f, 10f);
    }

    [Fact]
    public void Insert_WithInvalidFormatPieces_ThrowsWithoutMutatingSelectionOrDocument()
    {
        var manager = CreateFormattedManager("ABCD", 10f, 10f, 10f, 10f);
        var f15 = new TestMeasurableFormat(charWidth: 15f);
        manager.UpdateCaret(1, 2, toLeft: false);

        Assert.Throws<AssertException.AssertFailedException>(() =>
        {
            var shortFormats = new FormatPiece[] { new(f15, 1) };
            manager.Insert("XY".AsSpan(), shortFormats);
        });

        Assert.Throws<AssertException.AssertFailedException>(() =>
        {
            var negativeFormats = new FormatPiece[] { new(f15, -1), new(f15, 3) };
            manager.Insert("XY".AsSpan(), negativeFormats);
        });

        Assert.Equal("ABCD", TextSerializer.Serialize(manager));
        var selRect = Assert.Single(CollectSelectionRects(manager));
        Assert.Equal(10f, selRect.X);
        Assert.Equal(20f, selRect.Width);
    }

    [Fact]
    public void Move_LeftToRight_ForwardAndBackward_PreservesTextFormatsAndLtrSelection()
    {
        var manager = CreateFormattedManager("ABCDEF", 10f, 12f, 14f, 16f, 18f, 20f);

        // Select "BC" [1, 3) LTR and move forward to dest 5 -> "ADEBCF"
        manager.UpdateCaret(1, 2, toLeft: false);
        manager.Move(5);

        Assert.Equal("ADEBCF", TextSerializer.Serialize(manager));
        AssertCharWidths(manager, 10f, 16f, 18f, 12f, 14f, 20f);
        var forwardSel = Assert.Single(CollectSelectionRects(manager));
        Assert.Equal(44f, forwardSel.X);
        Assert.Equal(26f, forwardSel.Width);

        // LTR End is at 5; ExtendCaretRight extends [3, 5) -> [3, 6)
        manager.ExtendCaretRight();
        var expandedSel = Assert.Single(CollectSelectionRects(manager));
        Assert.Equal(44f, expandedSel.X);
        Assert.Equal(46f, expandedSel.Width);

        // Select "CF" [4, 6) LTR and move backward to dest 1 -> "ACFDEB"
        manager.UpdateCaret(4, 2, toLeft: false);
        manager.Move(1);

        Assert.Equal("ACFDEB", TextSerializer.Serialize(manager));
        AssertCharWidths(manager, 10f, 14f, 20f, 16f, 18f, 12f);
        var backwardSel = Assert.Single(CollectSelectionRects(manager));
        Assert.Equal(10f, backwardSel.X);
        Assert.Equal(34f, backwardSel.Width);

        manager.ExtendCaretRight();
        var backwardExpanded = Assert.Single(CollectSelectionRects(manager));
        Assert.Equal(10f, backwardExpanded.X);
        Assert.Equal(50f, backwardExpanded.Width);
    }

    [Fact]
    public void Move_RightToLeft_ForwardAndBackward_PreservesTextFormatsAndRtlSelection()
    {
        var manager = CreateFormattedManager("ABCDEF", 10f, 12f, 14f, 16f, 18f, 20f);

        // Select "BC" RTL (Start=3, Selection=-2) and move forward to dest 5 -> "ADEBCF"
        manager.UpdateCaret(3, 2, toLeft: true);
        manager.Move(5);

        Assert.Equal("ADEBCF", TextSerializer.Serialize(manager));
        AssertCharWidths(manager, 10f, 16f, 18f, 12f, 14f, 20f);
        var forwardSel = Assert.Single(CollectSelectionRects(manager));
        Assert.Equal(44f, forwardSel.X);
        Assert.Equal(26f, forwardSel.Width);

        // RTL End is at Left (3); ExtendCaretRight moves End 3 -> 4, shrinking selection to "C" [4, 5)
        manager.ExtendCaretRight();
        var shrunkForward = Assert.Single(CollectSelectionRects(manager));
        Assert.Equal(56f, shrunkForward.X);
        Assert.Equal(14f, shrunkForward.Width);

        // Select "CF" RTL (Start=6, Selection=-2) and move backward to dest 0 -> "CFADEB"
        manager.UpdateCaret(6, 2, toLeft: true);
        manager.Move(0);

        Assert.Equal("CFADEB", TextSerializer.Serialize(manager));
        AssertCharWidths(manager, 14f, 20f, 10f, 16f, 18f, 12f);
        var backwardSel = Assert.Single(CollectSelectionRects(manager));
        Assert.Equal(0f, backwardSel.X);
        Assert.Equal(34f, backwardSel.Width);

        manager.ExtendCaretRight();
        var shrunkBackward = Assert.Single(CollectSelectionRects(manager));
        Assert.Equal(14f, shrunkBackward.X);
        Assert.Equal(20f, shrunkBackward.Width);
    }

    [Fact]
    public void Move_DestinationInsideSelection_IsStrictNoOp()
    {
        var manager = CreateFormattedManager("ABCDEF", 10f, 10f, 10f, 10f, 10f, 10f);
        manager.UpdateCaret(6, 0, toLeft: false);
        manager.InsertInherit("Z".AsSpan(), DefaultTestFormat); // "ABCDEFZ" - prior undo entry

        manager.UpdateCaret(1, 3, toLeft: false); // "BCD" [1, 4)
        manager.Move(1);
        manager.Move(2);
        manager.Move(4);

        Assert.Equal("ABCDEFZ", TextSerializer.Serialize(manager));
        var selRect = Assert.Single(CollectSelectionRects(manager));
        Assert.Equal(10f, selRect.X);
        Assert.Equal(30f, selRect.Width);

        // Undo reverts the earlier Insert("Z"), proving Move pushed no undo entries.
        manager.Undo();
        Assert.Equal("ABCDEF", TextSerializer.Serialize(manager));
    }

    [Fact]
    public void Move_InvalidSelectionOrDestination_ThrowsWithoutMutating()
    {
        var manager = CreateFormattedManager("ABCDEF", 10f, 10f, 10f, 10f, 10f, 10f);
        manager.UpdateCaret(2, 0, toLeft: false);

        Assert.Throws<AssertException.AssertFailedException>(() => manager.Move(4));

        manager.UpdateCaret(1, 2, toLeft: false);
        Assert.Throws<ArgumentOutOfRangeException>(() => manager.Move(-1));
        Assert.Throws<ArgumentOutOfRangeException>(() => manager.Move(7));

        Assert.Equal("ABCDEF", TextSerializer.Serialize(manager));
        var selRect = Assert.Single(CollectSelectionRects(manager));
        Assert.Equal(10f, selRect.X);
        Assert.Equal(20f, selRect.Width);
    }

    [Fact]
    public void Move_UndoAndRedo_RestoreTextFormatsAndCarets()
    {
        var manager = CreateFormattedManager("ABCDEF", 10f, 12f, 14f, 16f, 18f, 20f);
        manager.UpdateCaret(1, 2, toLeft: false); // "BC"
        manager.Move(5);                          // "ADEBCF"

        manager.Undo(); // undo Move("BC") in one step
        Assert.Equal("ABCDEF", TextSerializer.Serialize(manager));
        AssertCharWidths(manager, 10f, 12f, 14f, 16f, 18f, 20f);
        var afterUndo = Assert.Single(CollectSelectionRects(manager));
        Assert.Equal(10f, afterUndo.X);
        Assert.Equal(26f, afterUndo.Width);

        manager.Redo(); // redo Move("BC") in one step
        Assert.Equal("ADEBCF", TextSerializer.Serialize(manager));
        AssertCharWidths(manager, 10f, 16f, 18f, 12f, 14f, 20f);
        Assert.Equal(new Caret(3, 2), manager.Caret);
        var afterRedo = Assert.Single(CollectSelectionRects(manager));
        Assert.Equal(44f, afterRedo.X);
        Assert.Equal(26f, afterRedo.Width);

        // Backward move with RTL selection also undoes/redoes in one step.
        manager.UpdateCaret(5, 2, toLeft: true); // "BC" at [3, 5)
        manager.Move(0);                         // "BCADEF"

        manager.Undo();
        Assert.Equal("ADEBCF", TextSerializer.Serialize(manager));
        AssertCharWidths(manager, 10f, 16f, 18f, 12f, 14f, 20f);
        var afterBackwardUndo = Assert.Single(CollectSelectionRects(manager));
        Assert.Equal(44f, afterBackwardUndo.X);
        Assert.Equal(26f, afterBackwardUndo.Width);

        manager.Redo();
        Assert.Equal("BCADEF", TextSerializer.Serialize(manager));
        AssertCharWidths(manager, 12f, 14f, 10f, 16f, 18f, 20f);
        Assert.Equal(new Caret(2, -2), manager.Caret);
        var afterBackwardRedo = Assert.Single(CollectSelectionRects(manager));
        Assert.Equal(0f, afterBackwardRedo.X);
        Assert.Equal(26f, afterBackwardRedo.Width);
    }

    [Fact]
    public void Undo_InsertAtEnd_RestoresCaretForImmediateEditAndCharRect()
    {
        var manager = CreateFormattedManager("AB", 10f, 10f);
        manager.UpdateCaret(2, 0, toLeft: false);
        manager.InsertInherit("CDE".AsSpan(), DefaultTestFormat);
        Assert.Equal("ABCDE", TextSerializer.Serialize(manager));

        manager.Undo();
        Assert.Equal("AB", TextSerializer.Serialize(manager));

        var endRect = manager.GetCharRect(2);
        Assert.Equal(20f, endRect.X);
        Assert.Equal(0f, endRect.Width);

        manager.InsertInherit("X".AsSpan(), DefaultTestFormat);
        Assert.Equal("ABX", TextSerializer.Serialize(manager));
    }

    [Fact]
    public void UndoAndRedo_OnEmptyStack_PreserveCaret()
    {
        var manager = CreateFormattedManager("ABCD", 10f, 10f, 10f, 10f);
        manager.UpdateCaret(2, 0, toLeft: false);

        manager.Undo();
        manager.InsertInherit("X".AsSpan(), DefaultTestFormat);
        Assert.Equal("ABXCD", TextSerializer.Serialize(manager));

        manager.Undo();
        Assert.Equal("ABCD", TextSerializer.Serialize(manager));

        manager.Redo();
        Assert.Equal("ABXCD", TextSerializer.Serialize(manager));

        manager.Redo();
        manager.InsertInherit("Y".AsSpan(), DefaultTestFormat);
        Assert.Equal("ABXYCD", TextSerializer.Serialize(manager));
    }

    [Fact]
    public void Redo_AfterBackspaceAtEnd_RestoresValidEndCaret()
    {
        var manager = CreateFormattedManager("ABCD", 10f, 10f, 10f, 10f);
        manager.UpdateCaret(4, 0, toLeft: false);
        manager.Backspace();
        Assert.Equal("ABC", TextSerializer.Serialize(manager));

        manager.Undo();
        Assert.Equal("ABCD", TextSerializer.Serialize(manager));

        manager.Redo();
        Assert.Equal("ABC", TextSerializer.Serialize(manager));

        var endRect = manager.GetCharRect(3);
        Assert.Equal(30f, endRect.X);
        Assert.Equal(0f, endRect.Width);

        manager.InsertInherit("Z".AsSpan(), DefaultTestFormat);
        Assert.Equal("ABCZ", TextSerializer.Serialize(manager));
    }

    [Fact]
    public void Insert_ImmediatelyAfterUndo_WithPriorHistory_StartsCleanRecord()
    {
        var manager = CreateFormattedManager("ABC", 10f, 10f, 10f);
        manager.UpdateCaret(3, 0, toLeft: false);
        manager.InsertInherit("D".AsSpan(), DefaultTestFormat);
        manager.PasteInherit("E".AsSpan(), DefaultTestFormat);
        manager.Undo();
        Assert.Equal("ABCD", TextSerializer.Serialize(manager));

        manager.InsertInherit("X".AsSpan(), DefaultTestFormat);
        Assert.Equal("ABCDX", TextSerializer.Serialize(manager));

        manager.Undo();
        Assert.Equal("ABCD", TextSerializer.Serialize(manager));
    }

    [Fact]
    public void UndoAndRedo_MergedBackspacesAcrossDistinctFormats_PreserveOrderAndFormats()
    {
        var manager = CreateFormattedManager("ABCD", 10f, 12f, 14f, 16f);
        manager.UpdateCaret(4, 0, toLeft: false);
        manager.Backspace();
        manager.Backspace();
        manager.Backspace();
        Assert.Equal("A", TextSerializer.Serialize(manager));

        manager.Undo();
        Assert.Equal("ABCD", TextSerializer.Serialize(manager));
        AssertCharWidths(manager, 10f, 12f, 14f, 16f);
        Assert.Equal(52f, manager.GetCharRect(4).X);

        manager.Redo();
        Assert.Equal("A", TextSerializer.Serialize(manager));
        AssertCharWidths(manager, 10f);

        manager.InsertInherit("W".AsSpan(), DefaultTestFormat);
        Assert.Equal("AW", TextSerializer.Serialize(manager));

        manager.Undo();
        manager.Undo();
        Assert.Equal("ABCD", TextSerializer.Serialize(manager));
        Assert.Equal(52f, manager.GetCharRect(4).X);
        manager.InsertInherit("Z".AsSpan(), DefaultTestFormat);
        Assert.Equal("ABCDZ", TextSerializer.Serialize(manager));
    }

    [Fact]
    public void UndoAndRedo_MergedDeletesAcrossDistinctFormats_PreserveOrderAndFormats()
    {
        var manager = CreateFormattedManager("ABCD", 10f, 12f, 14f, 16f);
        manager.UpdateCaret(1, 0, toLeft: false);
        manager.Delete();
        manager.Delete();
        manager.Delete();
        Assert.Equal("A", TextSerializer.Serialize(manager));

        manager.Undo();
        Assert.Equal("ABCD", TextSerializer.Serialize(manager));
        AssertCharWidths(manager, 10f, 12f, 14f, 16f);
        var undoCaretRect = Assert.Single(CollectSelectionRects(manager));
        Assert.Equal(10f, undoCaretRect.X);
        Assert.Equal(0f, undoCaretRect.Width);

        manager.Redo();
        Assert.Equal("A", TextSerializer.Serialize(manager));
        AssertCharWidths(manager, 10f);

        manager.InsertInherit("W".AsSpan(), DefaultTestFormat);
        Assert.Equal("AW", TextSerializer.Serialize(manager));
    }

    [Fact]
    public void UndoAndRedo_SelectionReplaceThenType_PreservesTextFormatsAndCaret()
    {
        var manager = CreateFormattedManager("ABCD", 10f, 12f, 14f, 16f);
        var f20 = new TestMeasurableFormat(charWidth: 20f);
        var f22 = new TestMeasurableFormat(charWidth: 22f);
        var replacementFormats = new FormatPiece[]
        {
            new(f20, 1),
            new(f22, 1)
        };

        manager.UpdateCaret(1, 2, toLeft: false); // "BC"
        manager.Insert("XY".AsSpan(), replacementFormats);
        manager.InsertInherit("Z".AsSpan(), DefaultTestFormat);

        Assert.Equal("AXYZD", TextSerializer.Serialize(manager));
        AssertCharWidths(manager, 10f, 20f, 22f, 22f, 16f);

        manager.Undo();
        Assert.Equal("ABCD", TextSerializer.Serialize(manager));
        AssertCharWidths(manager, 10f, 12f, 14f, 16f);
        var undoSel = Assert.Single(CollectSelectionRects(manager));
        Assert.Equal(10f, undoSel.X);
        Assert.Equal(26f, undoSel.Width);

        manager.Redo();
        Assert.Equal("AXYZD", TextSerializer.Serialize(manager));
        AssertCharWidths(manager, 10f, 20f, 22f, 22f, 16f);
        var redoRect = Assert.Single(CollectSelectionRects(manager));
        Assert.Equal(74f, redoRect.X);
        Assert.Equal(0f, redoRect.Width);
    }

    [Fact]
    public void UndoAndRedo_FullDocumentDeleteWithMultipleFormats_RestoresFormats()
    {
        var manager = CreateFormattedManager("AB", 12f, 18f);
        manager.UpdateCaret(0, 2, toLeft: false);
        manager.Delete();
        Assert.Equal(string.Empty, TextSerializer.Serialize(manager));

        manager.Undo();
        Assert.Equal("AB", TextSerializer.Serialize(manager));
        AssertCharWidths(manager, 12f, 18f);
        var selRect = Assert.Single(CollectSelectionRects(manager));
        Assert.Equal(0f, selRect.X);
        Assert.Equal(30f, selRect.Width);

        manager.Redo();
        Assert.Equal(string.Empty, TextSerializer.Serialize(manager));
        var f12 = new TestMeasurableFormat(charWidth: 12f);
        manager.Insert("Q".AsSpan(), new FormatPiece[] { new(f12, 1) });
        Assert.Equal("Q", TextSerializer.Serialize(manager));
        AssertCharWidths(manager, 12f);
    }

    [Fact]
    public void UndoAndRedo_WhenStackWrapsPastCapacity_PreservesRecentHistory()
    {
        var formatTree = new FormatTree(new FormatPiece(new TestMeasurableFormat(10f), 1));
        var manager = new TextManager("0", formatTree, width: 300f, undoStackSize: 3);
        manager.PasteInherit("A".AsSpan(), DefaultTestFormat);
        manager.PasteInherit("B".AsSpan(), DefaultTestFormat);
        manager.PasteInherit("C".AsSpan(), DefaultTestFormat);
        manager.PasteInherit("D".AsSpan(), DefaultTestFormat);
        manager.PasteInherit("E".AsSpan(), DefaultTestFormat);
        Assert.Equal("0ABCDE", TextSerializer.Serialize(manager));

        manager.Undo();
        manager.Undo();
        manager.Undo();
        Assert.Equal("0AB", TextSerializer.Serialize(manager));

        // Capacity is 3, so a 4th Undo must be a no-op.
        manager.Undo();
        Assert.Equal("0AB", TextSerializer.Serialize(manager));

        manager.Redo();
        manager.Redo();
        manager.Redo();
        Assert.Equal("0ABCDE", TextSerializer.Serialize(manager));

        manager.Undo();
        manager.Undo();
        Assert.Equal("0ABC", TextSerializer.Serialize(manager));

        manager.PasteInherit("X".AsSpan(), DefaultTestFormat);
        Assert.Equal("0ABCX", TextSerializer.Serialize(manager));

        manager.Undo();
        manager.Undo();
        Assert.Equal("0AB", TextSerializer.Serialize(manager));
    }

    [Fact]
    public void Insert_BeforeRecentlyInsertedText_PreservesDocumentOrder()
    {
        var manager = CreateFormattedManager("AD", 10f, 10f);
        manager.UpdateCaret(1, 0, toLeft: false);
        manager.InsertInherit("C".AsSpan(), DefaultTestFormat);
        manager.MoveCaretLeft();
        manager.InsertInherit("B".AsSpan(), DefaultTestFormat);

        Assert.Equal("ABCD", TextSerializer.Serialize(manager));
    }

    [Fact]
    public void InsertFormatted_WithInvalidFormatsOverSelection_ThrowsWithoutMutatingState()
    {
        var manager = CreateFormattedManager("ABCD", 10f, 12f, 14f, 16f);
        manager.UpdateCaret(1, 2, toLeft: false); // "BC" selected

        var mismatchedFormats = new[] { new FormatPiece(new TestMeasurableFormat(20f), 1) };
        Assert.Throws<AssertException.AssertFailedException>(() =>
            manager.Insert("XY".AsSpan(), mismatchedFormats));

        var negativeFormats = new[]
        {
            new FormatPiece(new TestMeasurableFormat(20f), -1),
            new FormatPiece(new TestMeasurableFormat(20f), 3)
        };
        Assert.Throws<AssertException.AssertFailedException>(() =>
            manager.Insert("XY".AsSpan(), negativeFormats));

        // Selection, text, formats, and undo stack must all remain intact.
        Assert.Equal("ABCD", TextSerializer.Serialize(manager));
        AssertCharWidths(manager, 10f, 12f, 14f, 16f);
        var selRect = Assert.Single(CollectSelectionRects(manager));
        Assert.Equal(10f, selRect.X);
        Assert.Equal(26f, selRect.Width);
    }

    [Fact]
    public void InsertFormatted_OverSelection_ReplacesAtomicallyAndSupportsUndoRedo()
    {
        var manager = CreateFormattedManager("ABCD", 10f, 12f, 14f, 16f);
        manager.UpdateCaret(1, 2, toLeft: false); // "BC" selected

        var newFormats = new[]
        {
            new FormatPiece(new TestMeasurableFormat(20f), 1),
            new FormatPiece(new TestMeasurableFormat(22f), 2)
        };
        manager.Insert("XYZ".AsSpan(), newFormats);

        Assert.Equal("AXYZD", TextSerializer.Serialize(manager));
        AssertCharWidths(manager, 10f, 20f, 22f, 22f, 16f);

        manager.Undo();
        Assert.Equal("ABCD", TextSerializer.Serialize(manager));
        AssertCharWidths(manager, 10f, 12f, 14f, 16f);
        var restoredSel = Assert.Single(CollectSelectionRects(manager));
        Assert.Equal(10f, restoredSel.X);
        Assert.Equal(26f, restoredSel.Width);

        manager.Redo();
        Assert.Equal("AXYZD", TextSerializer.Serialize(manager));
        AssertCharWidths(manager, 10f, 20f, 22f, 22f, 16f);
    }

    [Fact]
    public void InsertFormatted_EmptyTextOverSelection_DeletesSelectionAndSupportsUndoRedo()
    {
        var manager = CreateFormattedManager("ABCD", 10f, 12f, 14f, 16f);
        manager.UpdateCaret(1, 2, toLeft: false); // "BC" selected

        manager.Insert(ReadOnlySpan<char>.Empty, ReadOnlySpan<FormatPiece>.Empty);

        Assert.Equal("AD", TextSerializer.Serialize(manager));
        AssertCharWidths(manager, 10f, 16f);

        manager.Undo();
        Assert.Equal("ABCD", TextSerializer.Serialize(manager));
        AssertCharWidths(manager, 10f, 12f, 14f, 16f);

        manager.Redo();
        Assert.Equal("AD", TextSerializer.Serialize(manager));
        AssertCharWidths(manager, 10f, 16f);
    }

    [Fact]
    public void DeleteSelection_AcrossTwoParagraphs_MergesParagraphsAndSupportsUndoRedo()
    {
        var box = CreateTextBox("abcde\nf");
        Assert.Equal(40f, box.Buffer.Height);

        box.Buffer.UpdateCaret(5, 2, toLeft: false); // "\nf"
        box.Buffer.Delete();

        Assert.Equal("abcde", TextSerializer.Serialize(box.Buffer));
        Assert.Equal(20f, box.Buffer.Height);

        box.Buffer.Undo();
        Assert.Equal("abcde\nf", TextSerializer.Serialize(box.Buffer));
        Assert.Equal(40f, box.Buffer.Height);

        box.Buffer.Redo();
        Assert.Equal("abcde", TextSerializer.Serialize(box.Buffer));
        Assert.Equal(20f, box.Buffer.Height);
    }

    [Fact]
    public void DeleteSelection_AcrossThreeParagraphs_MergesFirstAndLastAndSupportsUndoRedo()
    {
        var box = CreateTextBox("abcde\nfg\nhij");
        Assert.Equal(60f, box.Buffer.Height);

        box.Buffer.UpdateCaret(3, 7, toLeft: false); // "de\nfg\nh"
        box.Buffer.Delete();

        Assert.Equal("abcij", TextSerializer.Serialize(box.Buffer));
        Assert.Equal(20f, box.Buffer.Height);

        box.Buffer.Undo();
        Assert.Equal("abcde\nfg\nhij", TextSerializer.Serialize(box.Buffer));
        Assert.Equal(60f, box.Buffer.Height);

        box.Buffer.Redo();
        Assert.Equal("abcij", TextSerializer.Serialize(box.Buffer));
        Assert.Equal(20f, box.Buffer.Height);
    }

    [Fact]
    public void Insert_AtIndexZeroOnFormattedDocument_ExtendsFirstFormatAndSupportsUndoRedo()
    {
        var manager = CreateFormattedManager("Hello", 12f, 10f, 10f, 10f, 10f);
        manager.UpdateCaret(0, 0, toLeft: false);
        manager.InsertInherit("XY".AsSpan(), DefaultTestFormat);

        Assert.Equal("XYHello", TextSerializer.Serialize(manager));
        AssertCharWidths(manager, 12f, 12f, 12f, 10f, 10f, 10f, 10f);

        manager.Undo();
        Assert.Equal("Hello", TextSerializer.Serialize(manager));
        AssertCharWidths(manager, 12f, 10f, 10f, 10f, 10f);

        manager.Redo();
        Assert.Equal("XYHello", TextSerializer.Serialize(manager));
        AssertCharWidths(manager, 12f, 12f, 12f, 10f, 10f, 10f, 10f);
    }

    [Fact]
    public void InsertInherit_IntoEmptyDocument_UsesFallbackFormatAndSupportsUndoRedo()
    {
        var f14 = new TestMeasurableFormat(charWidth: 14f);
        var f18 = new TestMeasurableFormat(charWidth: 18f);
        var f99 = new TestMeasurableFormat(charWidth: 99f);

        var manager = new TextManager(300f);
        manager.InsertInherit('a', f14);
        manager.InsertInherit("bc".AsSpan(), f99);

        Assert.Equal("abc", TextSerializer.Serialize(manager));
        AssertCharWidths(manager, 14f, 14f, 14f);

        manager.Undo();
        Assert.Equal(string.Empty, TextSerializer.Serialize(manager));

        manager.Redo();
        Assert.Equal("abc", TextSerializer.Serialize(manager));
        AssertCharWidths(manager, 14f, 14f, 14f);

        manager.Backspace();
        manager.Backspace();
        manager.Backspace();
        Assert.Equal(string.Empty, TextSerializer.Serialize(manager));

        manager.InsertInherit("xy".AsSpan(), f18);
        Assert.Equal("xy", TextSerializer.Serialize(manager));
        AssertCharWidths(manager, 18f, 18f);

        manager.Undo();
        Assert.Equal(string.Empty, TextSerializer.Serialize(manager));

        manager.Undo();
        Assert.Equal("abc", TextSerializer.Serialize(manager));
        AssertCharWidths(manager, 14f, 14f, 14f);

        manager.Redo();
        Assert.Equal(string.Empty, TextSerializer.Serialize(manager));

        manager.Redo();
        Assert.Equal("xy", TextSerializer.Serialize(manager));
        AssertCharWidths(manager, 18f, 18f);
    }

    [Fact]
    public void InsertInherit_And_PasteInherit_WithNullFallback_ThrowsOnEmptyAndSucceedsOnNonEmpty()
    {
        var empty = new TextManager(300f);

        var charEx = Assert.Throws<InvalidOperationException>(() => empty.InsertInherit('a', null!));
        Assert.Contains("fallbackFormat", charEx.Message);
        var spanEx = Assert.Throws<InvalidOperationException>(() => empty.InsertInherit("abc".AsSpan(), null!));
        Assert.Contains("fallbackFormat", spanEx.Message);
        var pasteEx = Assert.Throws<InvalidOperationException>(() => empty.PasteInherit("abc".AsSpan(), null!));
        Assert.Contains("fallbackFormat", pasteEx.Message);

        Assert.Equal(string.Empty, TextSerializer.Serialize(empty));
        Assert.Equal(0f, empty.Height);

        empty.InsertInherit(ReadOnlySpan<char>.Empty, null!);
        empty.PasteInherit(ReadOnlySpan<char>.Empty, null!);
        Assert.Equal(string.Empty, TextSerializer.Serialize(empty));

        var nonEmpty = CreateFormattedManager("AB", 12f, 16f);
        nonEmpty.InsertInherit("C".AsSpan(), null!);
        nonEmpty.PasteInherit("D".AsSpan(), null!);

        Assert.Equal("ABCD", TextSerializer.Serialize(nonEmpty));
        AssertCharWidths(nonEmpty, 12f, 16f, 16f, 16f);
    }

    [Fact]
    public void InsertInherit_OverPartialAndFullSelection_PreservesLeadingFormatAtomically()
    {
        var partial = CreateFormattedManager(
            "Hello World",
            10f, 10f, 10f, 10f, 10f, 10f, 20f, 20f, 20f, 20f, 20f);
        partial.UpdateCaret(6, 5, toLeft: false); // "World"
        partial.InsertInherit("X".AsSpan(), null!);

        Assert.Equal("Hello X", TextSerializer.Serialize(partial));
        AssertCharWidths(partial, 10f, 10f, 10f, 10f, 10f, 10f, 20f);

        partial.Undo();
        Assert.Equal("Hello World", TextSerializer.Serialize(partial));
        AssertCharWidths(partial, 10f, 10f, 10f, 10f, 10f, 10f, 20f, 20f, 20f, 20f, 20f);

        partial.Redo();
        Assert.Equal("Hello X", TextSerializer.Serialize(partial));
        AssertCharWidths(partial, 10f, 10f, 10f, 10f, 10f, 10f, 20f);

        var full = CreateFormattedManager("AB", 20f, 12f);
        full.UpdateCaret(0, 2, toLeft: false);
        full.InsertInherit("XY".AsSpan(), null!);

        Assert.Equal("XY", TextSerializer.Serialize(full));
        AssertCharWidths(full, 20f, 20f);

        full.Undo();
        Assert.Equal("AB", TextSerializer.Serialize(full));
        AssertCharWidths(full, 20f, 12f);

        full.Redo();
        Assert.Equal("XY", TextSerializer.Serialize(full));
        AssertCharWidths(full, 20f, 20f);

        full.UpdateCaret(0, 2, toLeft: false);
        full.InsertInherit(ReadOnlySpan<char>.Empty, null!);
        Assert.Equal(string.Empty, TextSerializer.Serialize(full));

        full.Undo();
        Assert.Equal("XY", TextSerializer.Serialize(full));
        AssertCharWidths(full, 20f, 20f);
    }

    [Fact]
    public void Insert_WithSingleFormat_EmptyDocSelectionReplacementAndNullGuard()
    {
        var f16 = new TestMeasurableFormat(charWidth: 16f);
        var f24 = new TestMeasurableFormat(charWidth: 24f);
        var manager = new TextManager(300f);

        Assert.Throws<ArgumentNullException>(() => manager.Insert('a', null!));
        Assert.Throws<ArgumentNullException>(() => manager.Insert(ReadOnlySpan<char>.Empty, (IFormat)null!));
        Assert.Equal(string.Empty, TextSerializer.Serialize(manager));

        manager.Insert('a', f16);
        manager.Insert("bc".AsSpan(), f24);
        Assert.Equal("abc", TextSerializer.Serialize(manager));
        AssertCharWidths(manager, 16f, 24f, 24f);

        manager.UpdateCaret(1, 2, toLeft: false); // "bc"
        manager.Insert("XY".AsSpan(), f16);
        Assert.Equal("aXY", TextSerializer.Serialize(manager));
        AssertCharWidths(manager, 16f, 16f, 16f);

        manager.Undo();
        Assert.Equal("abc", TextSerializer.Serialize(manager));
        AssertCharWidths(manager, 16f, 24f, 24f);

        manager.Redo();
        Assert.Equal("aXY", TextSerializer.Serialize(manager));
        AssertCharWidths(manager, 16f, 16f, 16f);

        manager.UpdateCaret(1, 1, toLeft: false); // "X"
        manager.Insert(ReadOnlySpan<char>.Empty, f24);
        Assert.Equal("aY", TextSerializer.Serialize(manager));
        AssertCharWidths(manager, 16f, 16f);

        manager.Undo();
        Assert.Equal("aXY", TextSerializer.Serialize(manager));
        AssertCharWidths(manager, 16f, 16f, 16f);
    }

    [Fact]
    public void Paste_WithSingleFormatAndFormatSpans_CreatesStandaloneUndoRecords()
    {
        var f16 = new TestMeasurableFormat(charWidth: 16f);
        var f24 = new TestMeasurableFormat(charWidth: 24f);
        var manager = new TextManager(300f);

        manager.Paste("A".AsSpan(), f16);
        manager.Paste("BC".AsSpan(), new FormatPiece[] { new(f16, 1), new(f24, 1) });
        Assert.Equal("ABC", TextSerializer.Serialize(manager));
        AssertCharWidths(manager, 16f, 16f, 24f);

        manager.Undo();
        Assert.Equal("A", TextSerializer.Serialize(manager));
        AssertCharWidths(manager, 16f);

        manager.Undo();
        Assert.Equal(string.Empty, TextSerializer.Serialize(manager));

        manager.Redo();
        Assert.Equal("A", TextSerializer.Serialize(manager));
        AssertCharWidths(manager, 16f);

        manager.Redo();
        Assert.Equal("ABC", TextSerializer.Serialize(manager));
        AssertCharWidths(manager, 16f, 16f, 24f);
    }

    [Fact]
    public void Insert_ReplacingSelectionWithMultilineText_UpdatesDocumentAndSupportsUndoRedo()
    {
        var single = CreateFormattedManager("ABCDE", 10f, 10f, 10f, 10f, 10f);
        single.UpdateCaret(1, 2, toLeft: false); // "BC"
        single.Insert("\n".AsSpan(), new TestMeasurableFormat(charWidth: 12f));

        Assert.Equal("A\nDE", TextSerializer.Serialize(single));
        Assert.Equal(40f, single.Height);
        Assert.Equal(0f, single.GetCharRect(0).Y);
        Assert.Equal(20f, single.GetCharRect(2).Y);
        Assert.Equal(0f, single.GetCharRect(2).X);

        single.Undo();
        Assert.Equal("ABCDE", TextSerializer.Serialize(single));
        Assert.Equal(20f, single.Height);

        single.Redo();
        Assert.Equal("A\nDE", TextSerializer.Serialize(single));
        Assert.Equal(40f, single.Height);

        var multi = CreateFormattedManager("AB\nCD", 10f, 10f, 10f, 10f, 10f);
        multi.UpdateCaret(1, 3, toLeft: false); // "B\nC"
        multi.Insert("X\nY\nZ".AsSpan(), new TestMeasurableFormat(charWidth: 10f));

        Assert.Equal("AX\nY\nZD", TextSerializer.Serialize(multi));
        Assert.Equal(60f, multi.Height);

        multi.Undo();
        Assert.Equal("AB\nCD", TextSerializer.Serialize(multi));
        Assert.Equal(40f, multi.Height);

        multi.Redo();
        Assert.Equal("AX\nY\nZD", TextSerializer.Serialize(multi));
        Assert.Equal(60f, multi.Height);

        var inheritMulti = CreateFormattedManager("ABCDE", 10f, 15f, 15f, 10f, 10f);
        inheritMulti.UpdateCaret(1, 2, toLeft: false); // "BC"
        inheritMulti.InsertInherit("X\nY".AsSpan(), null!);

        Assert.Equal("AX\nYDE", TextSerializer.Serialize(inheritMulti));
        Assert.Equal(40f, inheritMulti.Height);
        Assert.Equal(15f, inheritMulti.GetCharRect(1).Width);
        Assert.Equal(15f, inheritMulti.GetCharRect(3).Width);

        inheritMulti.Undo();
        Assert.Equal("ABCDE", TextSerializer.Serialize(inheritMulti));
        Assert.Equal(20f, inheritMulti.Height);
        AssertCharWidths(inheritMulti, 10f, 15f, 15f, 10f, 10f);

        inheritMulti.Redo();
        Assert.Equal("AX\nYDE", TextSerializer.Serialize(inheritMulti));
        Assert.Equal(40f, inheritMulti.Height);
        Assert.Equal(15f, inheritMulti.GetCharRect(1).Width);
        Assert.Equal(15f, inheritMulti.GetCharRect(3).Width);
    }

    [Fact]
    public void UpdateCaret_ValidBoundaryRanges_UpdatesPositionAndDirection()
    {
        var manager = CreateFormattedManager("ABCD", 10f, 10f, 10f, 10f);

        manager.UpdateCaret(0, 0, toLeft: false);
        var startLtr = Assert.Single(CollectSelectionRects(manager));
        Assert.Equal(0f, startLtr.X);
        Assert.Equal(0f, startLtr.Width);

        manager.UpdateCaret(0, 0, toLeft: true);
        var startRtl = Assert.Single(CollectSelectionRects(manager));
        Assert.Equal(0f, startRtl.X);
        Assert.Equal(0f, startRtl.Width);

        manager.UpdateCaret(4, 0, toLeft: false);
        var endLtr = Assert.Single(CollectSelectionRects(manager));
        Assert.Equal(40f, endLtr.X);
        Assert.Equal(0f, endLtr.Width);

        manager.UpdateCaret(4, 0, toLeft: true);
        var endRtl = Assert.Single(CollectSelectionRects(manager));
        Assert.Equal(40f, endRtl.X);
        Assert.Equal(0f, endRtl.Width);

        manager.UpdateCaret(0, 4, toLeft: false);
        var fullLtr = Assert.Single(CollectSelectionRects(manager));
        Assert.Equal(0f, fullLtr.X);
        Assert.Equal(40f, fullLtr.Width);

        manager.ExtendCaretLeft();
        var shrunkLtr = Assert.Single(CollectSelectionRects(manager));
        Assert.Equal(0f, shrunkLtr.X);
        Assert.Equal(30f, shrunkLtr.Width);

        manager.UpdateCaret(4, 4, toLeft: true);
        var fullRtl = Assert.Single(CollectSelectionRects(manager));
        Assert.Equal(0f, fullRtl.X);
        Assert.Equal(40f, fullRtl.Width);

        manager.ExtendCaretRight();
        var shrunkRtl = Assert.Single(CollectSelectionRects(manager));
        Assert.Equal(10f, shrunkRtl.X);
        Assert.Equal(30f, shrunkRtl.Width);

        var empty = new TextManager(300f);

        empty.UpdateCaret(0, 0, toLeft: false);
        var emptyLtr = Assert.Single(CollectSelectionRects(empty));
        Assert.Equal(0f, emptyLtr.X);
        Assert.Equal(0f, emptyLtr.Width);

        empty.UpdateCaret(0, 0, toLeft: true);
        var emptyRtl = Assert.Single(CollectSelectionRects(empty));
        Assert.Equal(0f, emptyRtl.X);
        Assert.Equal(0f, emptyRtl.Width);
    }

    [Fact]
    public void UpdateCaret_OutOfRangeArguments_ThrowWithoutMutatingCaretOrUndoCoalescing()
    {
        var manager = CreateFormattedManager("ABCD", 10f, 10f, 10f, 10f);

        AssertStartOutOfRange(manager, -1, 0, toLeft: false);
        AssertStartOutOfRange(manager, -1, 0, toLeft: true);
        AssertStartOutOfRange(manager, 5, 0, toLeft: false);
        AssertStartOutOfRange(manager, 5, 0, toLeft: true);
        AssertStartOutOfRange(manager, int.MinValue, 0, toLeft: false);
        AssertStartOutOfRange(manager, int.MaxValue, 0, toLeft: false);
        AssertStartOutOfRange(manager, -1, -1, toLeft: false);

        AssertLengthOutOfRange(manager, 2, -1, toLeft: false);
        AssertLengthOutOfRange(manager, 2, -1, toLeft: true);
        AssertLengthOutOfRange(manager, 2, int.MinValue, toLeft: false);
        AssertLengthOutOfRange(manager, 2, int.MinValue, toLeft: true);
        AssertLengthOutOfRange(manager, 2, 3, toLeft: false);
        AssertLengthOutOfRange(manager, 4, 1, toLeft: false);
        AssertLengthOutOfRange(manager, 2, 3, toLeft: true);
        AssertLengthOutOfRange(manager, 0, 1, toLeft: true);
        AssertLengthOutOfRange(manager, 0, int.MaxValue, toLeft: false);
        AssertLengthOutOfRange(manager, 2, int.MaxValue, toLeft: false);
        AssertLengthOutOfRange(manager, 4, int.MaxValue, toLeft: true);
        AssertLengthOutOfRange(manager, 2, int.MaxValue, toLeft: true);

        var empty = new TextManager(300f);
        AssertStartOutOfRange(empty, -1, 0, toLeft: false);
        AssertStartOutOfRange(empty, 1, 0, toLeft: false);
        AssertLengthOutOfRange(empty, 0, 1, toLeft: false);
        AssertLengthOutOfRange(empty, 0, 1, toLeft: true);
        AssertLengthOutOfRange(empty, 0, -1, toLeft: false);
        AssertLengthOutOfRange(empty, 0, int.MaxValue, toLeft: false);
        AssertLengthOutOfRange(empty, 0, int.MinValue, toLeft: true);

        var preserved = CreateFormattedManager("AB", 10f, 10f);
        preserved.UpdateCaret(1, 1, toLeft: false);
        Assert.Throws<ArgumentOutOfRangeException>(() => preserved.UpdateCaret(99, 0, toLeft: false));
        Assert.Throws<ArgumentOutOfRangeException>(() => preserved.UpdateCaret(1, -1, toLeft: true));
        var preservedRect = Assert.Single(CollectSelectionRects(preserved));
        Assert.Equal(10f, preservedRect.X);
        Assert.Equal(10f, preservedRect.Width);

        var coalescing = new TextManager(300f);
        coalescing.Insert('A', DefaultTestFormat);
        Assert.Throws<ArgumentOutOfRangeException>(() => coalescing.UpdateCaret(-1, 0, toLeft: false));
        Assert.Throws<ArgumentOutOfRangeException>(() => coalescing.UpdateCaret(1, 1, toLeft: false));
        Assert.Throws<ArgumentOutOfRangeException>(() => coalescing.UpdateCaret(1, -1, toLeft: true));
        coalescing.Insert('B', DefaultTestFormat);

        Assert.Equal("AB", TextSerializer.Serialize(coalescing));
        coalescing.Undo();
        Assert.Equal(string.Empty, TextSerializer.Serialize(coalescing));

        static void AssertStartOutOfRange(TextManager target, int start, int length, bool toLeft)
        {
            var ex = Assert.Throws<ArgumentOutOfRangeException>(() => target.UpdateCaret(start, length, toLeft));
            Assert.Equal("start", ex.ParamName);
        }

        static void AssertLengthOutOfRange(TextManager target, int start, int length, bool toLeft)
        {
            var ex = Assert.Throws<ArgumentOutOfRangeException>(() => target.UpdateCaret(start, length, toLeft));
            Assert.Equal("length", ex.ParamName);
        }
    }

    [Fact]
    public void InsertAndRemove_CrlfSplitsJoinsAndParagraphBoundaries_MatchFreshDocumentBuild()
    {
        var format = new TestMeasurableFormat(charWidth: 10f);

        // 1. Insert non-newline between '\r' and '\n'.
        VerifyEdit("abc\r\ndef", caretStart: 4, deleteLength: 0, insert: "X", expected: "abc\rX\ndef");

        // 2. Insert newline / CRLF / multiline between '\r' and '\n'.
        VerifyEdit("abc\r\ndef", caretStart: 4, deleteLength: 0, insert: "\n", expected: "abc\r\n\ndef");
        VerifyEdit("abc\r\ndef", caretStart: 4, deleteLength: 0, insert: "\r", expected: "abc\r\r\ndef");
        VerifyEdit("abc\r\ndef", caretStart: 4, deleteLength: 0, insert: "X\nY", expected: "abc\rX\nY\ndef");

        // 3. Join '\r' + '\n' across existing paragraph boundaries on insert.
        VerifyEdit("abc\r", caretStart: 4, deleteLength: 0, insert: "\n", expected: "abc\r\n");
        VerifyEdit("abc\rdef", caretStart: 4, deleteLength: 0, insert: "\n", expected: "abc\r\ndef");
        VerifyEdit("\ndef", caretStart: 0, deleteLength: 0, insert: "\r", expected: "\r\ndef");
        VerifyEdit("abc\n", caretStart: 3, deleteLength: 0, insert: "x\r", expected: "abcx\r\n");

        // 4. Delete only '\r' or only '\n' from CRLF (including followed by another '\n' or at EOF).
        VerifyEdit("abc\r\ndef", caretStart: 3, deleteLength: 1, insert: "", expected: "abc\ndef");
        VerifyEdit("abc\r\ndef", caretStart: 4, deleteLength: 1, insert: "", expected: "abc\rdef");
        VerifyEdit("abc\r\n", caretStart: 4, deleteLength: 1, insert: "", expected: "abc\r");
        VerifyEdit("abc\r\n\ndef", caretStart: 4, deleteLength: 1, insert: "", expected: "abc\r\ndef");
        VerifyEdit("a\rX\n\nb", caretStart: 2, deleteLength: 2, insert: "", expected: "a\r\nb");

        // 5. Join '\r' and '\n' by deleting non-newline characters between them.
        VerifyEdit("abc\rX\ndef", caretStart: 4, deleteLength: 1, insert: "", expected: "abc\r\ndef");

        // 6. Middle line deletion and full trailing-newline deletion.
        VerifyEdit("a\nX\nb", caretStart: 2, deleteLength: 2, insert: "", expected: "a\nb");
        VerifyEdit("abc\n", caretStart: 0, deleteLength: 4, insert: "", expected: "");

        void VerifyEdit(string initial, int caretStart, int deleteLength, string insert, string expected)
        {
            var tree = new FormatTree(new FormatPiece(format, initial.Length));
            var manager = new TextManager(initial, tree, width: 50f);
            manager.UpdateCaret(caretStart, deleteLength, toLeft: false, snapToGrapheme: false);

            if (insert.Length == 0)
            {
                manager.Delete();
            }
            else
            {
                manager.Insert(insert.AsSpan(), format);
            }

            Assert.Equal(expected, TextSerializer.Serialize(manager));
            AssertMatchesFreshBuild(manager);

            manager.Undo();
            Assert.Equal(initial, TextSerializer.Serialize(manager));
            AssertMatchesFreshBuild(manager);

            manager.Redo();
            Assert.Equal(expected, TextSerializer.Serialize(manager));
            AssertMatchesFreshBuild(manager);
        }

        static void AssertMatchesFreshBuild(TextManager manager)
        {
            var expectedText = TextSerializer.Serialize(manager);
            var freshTree = new FormatTree(new FormatPiece(new TestMeasurableFormat(charWidth: 10f), expectedText.Length));
            var fresh = new TextManager(expectedText, freshTree, width: 50f);

            Assert.Equal(fresh.Height, manager.Height);
            for (var i = 0; i <= expectedText.Length; i++)
            {
                var actualRect = manager.GetCharRect(i);
                var expectedRect = fresh.GetCharRect(i);
                Assert.Equal(expectedRect.X, actualRect.X);
                Assert.Equal(expectedRect.Y, actualRect.Y);
                Assert.Equal(expectedRect.Width, actualRect.Width);
                Assert.Equal(expectedRect.Height, actualRect.Height);
            }
        }
    }

    [Fact]
    public void MeasurableFormat_ControlCharacters_LayoutEditAndUndoLosslessly()
    {
        var format = new TestMeasurableFormat(charWidth: 10f);
        var initial = "A\tB\0C\u0085D";
        var manager = new TextManager(initial, new FormatTree(new FormatPiece(format, initial.Length)), width: 200f);

        Assert.Equal(initial, TextSerializer.Serialize(manager));
        Assert.Equal(70f, manager.GetCharRect(7).X);

        manager.UpdateCaret(1, 2, toLeft: false); // "\tB"
        var rects = CollectSelectionRects(manager);
        var selRect = Assert.Single(rects);
        Assert.Equal(10f, selRect.X);
        Assert.Equal(20f, selRect.Width);

        manager.Insert("\t".AsSpan(), format);
        Assert.Equal("A\t\0C\u0085D", TextSerializer.Serialize(manager));

        manager.Undo();
        Assert.Equal(initial, TextSerializer.Serialize(manager));
    }

    [Fact]
    public void CaretProperty_OnTextManagerAndTextBox_TracksEditsSelectionsAndUndoRedo()
    {
        var format = new TestMeasurableFormat(charWidth: 10f);
        var box = new TextBox(0f, 0f, 200f, 100f, "ABCD", new FormatTree(new FormatPiece(format, 4)));
        var manager = box.Buffer;

        Assert.Equal(new Caret(4, 0), manager.Caret);
        Assert.Equal(manager.Caret, box.Caret);

        // Pointer selection (right-to-left)
        box.UpdateCaret(35f, 5f, 12f, 5f);
        Assert.Equal(new Caret(3, -2), box.Caret);

        // Move + Undo + Redo preserve Caret state
        manager.Move(0);
        Assert.Equal(new Caret(2, -2), manager.Caret);
        Assert.Equal(manager.Caret, box.Caret);

        manager.Undo();
        Assert.Equal(new Caret(3, -2), box.Caret);

        manager.Redo();
        Assert.Equal(new Caret(2, -2), box.Caret);

        // Edit collapses Caret at post-insert index
        manager.Insert("Z".AsSpan(), format);
        Assert.Equal(new Caret(1, 0), manager.Caret);
        Assert.Equal("ZAD", TextSerializer.Serialize(manager));
    }

    [Fact]
    public void MergedEdits_AndMoveFollowedByInsert_RestoreCaretAfterOnRedo()
    {
        var format = new TestMeasurableFormat(charWidth: 10f);
        var manager = new TextManager(200f);

        // Merged Insert: "a" + "b" + "c" -> Undo to 0, Redo to 3
        manager.Insert('a', format);
        manager.Insert('b', format);
        manager.Insert('c', format);
        Assert.Equal(new Caret(3, 0), manager.Caret);
        manager.Undo();
        Assert.Equal(new Caret(0, 0), manager.Caret);
        Assert.Equal(string.Empty, TextSerializer.Serialize(manager));
        manager.Redo();
        Assert.Equal(new Caret(3, 0), manager.Caret);
        Assert.Equal("abc", TextSerializer.Serialize(manager));

        // Merged Backspace: remove 'c', then 'b' -> Undo to 3, Redo to 1
        manager.UpdateCaret(3, 0, toLeft: false);
        manager.Backspace();
        manager.Backspace();
        Assert.Equal(new Caret(1, 0), manager.Caret);
        Assert.Equal("a", TextSerializer.Serialize(manager));
        manager.Undo();
        Assert.Equal(new Caret(3, 0), manager.Caret);
        Assert.Equal("abc", TextSerializer.Serialize(manager));
        manager.Redo();
        Assert.Equal(new Caret(1, 0), manager.Caret);
        Assert.Equal("a", TextSerializer.Serialize(manager));

        // Merged Delete: from index 0, delete 'a', then 'b' -> Undo to 0, Redo to 0
        manager.UpdateCaret(0, 0, toLeft: false);
        manager.Insert("bc".AsSpan(), format); // "bca", caret at 2
        manager.UpdateCaret(0, 0, toLeft: false);
        manager.Delete();
        manager.Delete();
        Assert.Equal(new Caret(0, 0), manager.Caret);
        Assert.Equal("a", TextSerializer.Serialize(manager));
        manager.Undo();
        Assert.Equal(new Caret(0, 0), manager.Caret);
        Assert.Equal("bca", TextSerializer.Serialize(manager));
        manager.Redo();
        Assert.Equal(new Caret(0, 0), manager.Caret);
        Assert.Equal("a", TextSerializer.Serialize(manager));

        // Move followed by Insert does not coalesce
        manager.UpdateCaret(1, 0, toLeft: false);
        manager.Insert("XYZ".AsSpan(), format); // "aXYZ"
        manager.UpdateCaret(1, 2, toLeft: false); // select "XY"
        manager.Move(4); // "aZXY", caret is [2, 4)
        Assert.Equal(new Caret(2, 2), manager.Caret);
        manager.Insert("!".AsSpan(), format); // replaces "XY" -> "aZ!", caret at 3
        Assert.Equal(new Caret(3, 0), manager.Caret);
        Assert.Equal("aZ!", TextSerializer.Serialize(manager));

        manager.Undo();
        Assert.Equal(new Caret(2, 2), manager.Caret);
        Assert.Equal("aZXY", TextSerializer.Serialize(manager));

        manager.Undo();
        Assert.Equal(new Caret(1, 2), manager.Caret);
        Assert.Equal("aXYZ", TextSerializer.Serialize(manager));

        manager.Redo();
        Assert.Equal(new Caret(2, 2), manager.Caret);
        Assert.Equal("aZXY", TextSerializer.Serialize(manager));

        manager.Redo();
        Assert.Equal(new Caret(3, 0), manager.Caret);
        Assert.Equal("aZ!", TextSerializer.Serialize(manager));
    }
}
