using HeadlessTextBox.Formatting;
using HeadlessTextBox.Tests.Fixtures;
using HeadlessTextBox.Utils;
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
        var (text, _) = manager.Serialize();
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

        Assert.Equal("ABCD", manager.Serialize().Text);
        AssertCharWidths(manager, 10f, 15f, 25f, 10f);
        Assert.Equal(50f, manager.GetCharRect(3).X);

        manager.Undo();
        Assert.Equal("AD", manager.Serialize().Text);
        AssertCharWidths(manager, 10f, 10f);
        var undoRect = Assert.Single(CollectSelectionRects(manager));
        Assert.Equal(10f, undoRect.X);
        Assert.Equal(0f, undoRect.Width);

        manager.Redo();
        Assert.Equal("ABCD", manager.Serialize().Text);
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
        Assert.Equal("AB", empty.Serialize().Text);
        AssertCharWidths(empty, 12f, 20f);
        empty.Undo();
        Assert.Equal(string.Empty, empty.Serialize().Text);
        empty.Redo();
        Assert.Equal("AB", empty.Serialize().Text);
        AssertCharWidths(empty, 12f, 20f);

        var manager = CreateFormattedManager("WXYZ", 10f, 10f, 10f, 10f);
        manager.UpdateCaret(1, 2, toLeft: false);
        manager.Insert("PQ".AsSpan(), formats);
        Assert.Equal("WPQZ", manager.Serialize().Text);
        AssertCharWidths(manager, 10f, 12f, 20f, 10f);

        manager.Undo();
        Assert.Equal("WXYZ", manager.Serialize().Text);
        AssertCharWidths(manager, 10f, 10f, 10f, 10f);

        manager.Redo();
        Assert.Equal("WPQZ", manager.Serialize().Text);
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

        Assert.Equal("ABCD", manager.Serialize().Text);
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

        Assert.Equal("ADEBCF", manager.Serialize().Text);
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

        Assert.Equal("ACFDEB", manager.Serialize().Text);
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

        Assert.Equal("ADEBCF", manager.Serialize().Text);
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

        Assert.Equal("CFADEB", manager.Serialize().Text);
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
        manager.Insert("Z".AsSpan()); // "ABCDEFZ" - prior undo entry

        manager.UpdateCaret(1, 3, toLeft: false); // "BCD" [1, 4)
        manager.Move(1);
        manager.Move(2);
        manager.Move(4);

        Assert.Equal("ABCDEFZ", manager.Serialize().Text);
        var selRect = Assert.Single(CollectSelectionRects(manager));
        Assert.Equal(10f, selRect.X);
        Assert.Equal(30f, selRect.Width);

        // Undo reverts the earlier Insert("Z"), proving Move pushed no undo entries.
        manager.Undo();
        Assert.Equal("ABCDEF", manager.Serialize().Text);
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

        Assert.Equal("ABCDEF", manager.Serialize().Text);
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
        Assert.Equal("ABCDEF", manager.Serialize().Text);
        AssertCharWidths(manager, 10f, 12f, 14f, 16f, 18f, 20f);
        var afterUndo = Assert.Single(CollectSelectionRects(manager));
        Assert.Equal(10f, afterUndo.X);
        Assert.Equal(26f, afterUndo.Width);

        manager.Redo(); // redo Move("BC") in one step
        Assert.Equal("ADEBCF", manager.Serialize().Text);
        AssertCharWidths(manager, 10f, 16f, 18f, 12f, 14f, 20f);
        var afterRedo = Assert.Single(CollectSelectionRects(manager));
        Assert.Equal(70f, afterRedo.X);
        Assert.Equal(0f, afterRedo.Width);

        // Backward move with RTL selection also undoes/redoes in one step.
        manager.UpdateCaret(5, 2, toLeft: true); // "BC" at [3, 5)
        manager.Move(0);                         // "BCADEF"

        manager.Undo();
        Assert.Equal("ADEBCF", manager.Serialize().Text);
        AssertCharWidths(manager, 10f, 16f, 18f, 12f, 14f, 20f);
        var afterBackwardUndo = Assert.Single(CollectSelectionRects(manager));
        Assert.Equal(44f, afterBackwardUndo.X);
        Assert.Equal(26f, afterBackwardUndo.Width);

        manager.Redo();
        Assert.Equal("BCADEF", manager.Serialize().Text);
        AssertCharWidths(manager, 12f, 14f, 10f, 16f, 18f, 20f);
        var afterBackwardRedo = Assert.Single(CollectSelectionRects(manager));
        Assert.Equal(26f, afterBackwardRedo.X);
        Assert.Equal(0f, afterBackwardRedo.Width);
    }

    [Fact]
    public void Undo_InsertAtEnd_RestoresCaretForImmediateEditAndCharRect()
    {
        var manager = CreateFormattedManager("AB", 10f, 10f);
        manager.UpdateCaret(2, 0, toLeft: false);
        manager.Insert("CDE".AsSpan());
        Assert.Equal("ABCDE", manager.Serialize().Text);

        manager.Undo();
        Assert.Equal("AB", manager.Serialize().Text);

        var endRect = manager.GetCharRect(2);
        Assert.Equal(20f, endRect.X);
        Assert.Equal(0f, endRect.Width);

        manager.Insert("X".AsSpan());
        Assert.Equal("ABX", manager.Serialize().Text);
    }

    [Fact]
    public void UndoAndRedo_OnEmptyStack_PreserveCaret()
    {
        var manager = CreateFormattedManager("ABCD", 10f, 10f, 10f, 10f);
        manager.UpdateCaret(2, 0, toLeft: false);

        manager.Undo();
        manager.Insert("X".AsSpan());
        Assert.Equal("ABXCD", manager.Serialize().Text);

        manager.Undo();
        Assert.Equal("ABCD", manager.Serialize().Text);

        manager.Redo();
        Assert.Equal("ABXCD", manager.Serialize().Text);

        manager.Redo();
        manager.Insert("Y".AsSpan());
        Assert.Equal("ABXYCD", manager.Serialize().Text);
    }

    [Fact]
    public void Redo_AfterBackspaceAtEnd_RestoresValidEndCaret()
    {
        var manager = CreateFormattedManager("ABCD", 10f, 10f, 10f, 10f);
        manager.UpdateCaret(4, 0, toLeft: false);
        manager.Backspace();
        Assert.Equal("ABC", manager.Serialize().Text);

        manager.Undo();
        Assert.Equal("ABCD", manager.Serialize().Text);

        manager.Redo();
        Assert.Equal("ABC", manager.Serialize().Text);

        var endRect = manager.GetCharRect(3);
        Assert.Equal(30f, endRect.X);
        Assert.Equal(0f, endRect.Width);

        manager.Insert("Z".AsSpan());
        Assert.Equal("ABCZ", manager.Serialize().Text);
    }

    [Fact]
    public void Insert_ImmediatelyAfterUndo_WithPriorHistory_StartsCleanRecord()
    {
        var manager = CreateFormattedManager("ABC", 10f, 10f, 10f);
        manager.UpdateCaret(3, 0, toLeft: false);
        manager.Insert("D".AsSpan());
        manager.Paste("E".AsSpan());
        manager.Undo();
        Assert.Equal("ABCD", manager.Serialize().Text);

        manager.Insert("X".AsSpan());
        Assert.Equal("ABCDX", manager.Serialize().Text);

        manager.Undo();
        Assert.Equal("ABCD", manager.Serialize().Text);
    }

    [Fact]
    public void UndoAndRedo_MergedBackspacesAcrossDistinctFormats_PreserveOrderAndFormats()
    {
        var manager = CreateFormattedManager("ABCD", 10f, 12f, 14f, 16f);
        manager.UpdateCaret(4, 0, toLeft: false);
        manager.Backspace();
        manager.Backspace();
        manager.Backspace();
        Assert.Equal("A", manager.Serialize().Text);

        manager.Undo();
        Assert.Equal("ABCD", manager.Serialize().Text);
        AssertCharWidths(manager, 10f, 12f, 14f, 16f);
        Assert.Equal(52f, manager.GetCharRect(4).X);

        manager.Redo();
        Assert.Equal("A", manager.Serialize().Text);
        AssertCharWidths(manager, 10f);

        manager.Insert("W".AsSpan());
        Assert.Equal("AW", manager.Serialize().Text);

        manager.Undo();
        manager.Undo();
        Assert.Equal("ABCD", manager.Serialize().Text);
        Assert.Equal(52f, manager.GetCharRect(4).X);
        manager.Insert("Z".AsSpan());
        Assert.Equal("ABCDZ", manager.Serialize().Text);
    }

    [Fact]
    public void UndoAndRedo_MergedDeletesAcrossDistinctFormats_PreserveOrderAndFormats()
    {
        var manager = CreateFormattedManager("ABCD", 10f, 12f, 14f, 16f);
        manager.UpdateCaret(1, 0, toLeft: false);
        manager.Delete();
        manager.Delete();
        manager.Delete();
        Assert.Equal("A", manager.Serialize().Text);

        manager.Undo();
        Assert.Equal("ABCD", manager.Serialize().Text);
        AssertCharWidths(manager, 10f, 12f, 14f, 16f);
        var undoCaretRect = Assert.Single(CollectSelectionRects(manager));
        Assert.Equal(10f, undoCaretRect.X);
        Assert.Equal(0f, undoCaretRect.Width);

        manager.Redo();
        Assert.Equal("A", manager.Serialize().Text);
        AssertCharWidths(manager, 10f);

        manager.Insert("W".AsSpan());
        Assert.Equal("AW", manager.Serialize().Text);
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
        manager.Insert("Z".AsSpan());

        Assert.Equal("AXYZD", manager.Serialize().Text);
        AssertCharWidths(manager, 10f, 20f, 22f, 22f, 16f);

        manager.Undo();
        Assert.Equal("ABCD", manager.Serialize().Text);
        AssertCharWidths(manager, 10f, 12f, 14f, 16f);
        var undoSel = Assert.Single(CollectSelectionRects(manager));
        Assert.Equal(10f, undoSel.X);
        Assert.Equal(26f, undoSel.Width);

        manager.Redo();
        Assert.Equal("AXYZD", manager.Serialize().Text);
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
        Assert.Equal(string.Empty, manager.Serialize().Text);

        manager.Undo();
        Assert.Equal("AB", manager.Serialize().Text);
        AssertCharWidths(manager, 12f, 18f);
        var selRect = Assert.Single(CollectSelectionRects(manager));
        Assert.Equal(0f, selRect.X);
        Assert.Equal(30f, selRect.Width);

        manager.Redo();
        Assert.Equal(string.Empty, manager.Serialize().Text);
        var f12 = new TestMeasurableFormat(charWidth: 12f);
        manager.Insert("Q".AsSpan(), new FormatPiece[] { new(f12, 1) });
        Assert.Equal("Q", manager.Serialize().Text);
        AssertCharWidths(manager, 12f);
    }

    [Fact]
    public void UndoAndRedo_WhenStackWrapsPastCapacity_PreservesRecentHistory()
    {
        var formatTree = new FormatTree(new FormatPiece(new TestMeasurableFormat(10f), 1), null, null);
        var manager = new TextManager("0", formatTree, width: 300f, undoStackSize: 3);
        manager.Paste("A".AsSpan());
        manager.Paste("B".AsSpan());
        manager.Paste("C".AsSpan());
        manager.Paste("D".AsSpan());
        manager.Paste("E".AsSpan());
        Assert.Equal("0ABCDE", manager.Serialize().Text);

        manager.Undo();
        manager.Undo();
        manager.Undo();
        Assert.Equal("0AB", manager.Serialize().Text);

        // Capacity is 3, so a 4th Undo must be a no-op.
        manager.Undo();
        Assert.Equal("0AB", manager.Serialize().Text);

        manager.Redo();
        manager.Redo();
        manager.Redo();
        Assert.Equal("0ABCDE", manager.Serialize().Text);

        manager.Undo();
        manager.Undo();
        Assert.Equal("0ABC", manager.Serialize().Text);

        manager.Paste("X".AsSpan());
        Assert.Equal("0ABCX", manager.Serialize().Text);

        manager.Undo();
        manager.Undo();
        Assert.Equal("0AB", manager.Serialize().Text);
    }

    [Fact]
    public void Insert_BeforeRecentlyInsertedText_PreservesDocumentOrder()
    {
        var manager = CreateFormattedManager("AD", 10f, 10f);
        manager.UpdateCaret(1, 0, toLeft: false);
        manager.Insert("C".AsSpan());
        manager.MoveCaretLeft();
        manager.Insert("B".AsSpan());

        Assert.Equal("ABCD", manager.Serialize().Text);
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
        Assert.Equal("ABCD", manager.Serialize().Text);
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

        Assert.Equal("AXYZD", manager.Serialize().Text);
        AssertCharWidths(manager, 10f, 20f, 22f, 22f, 16f);

        manager.Undo();
        Assert.Equal("ABCD", manager.Serialize().Text);
        AssertCharWidths(manager, 10f, 12f, 14f, 16f);
        var restoredSel = Assert.Single(CollectSelectionRects(manager));
        Assert.Equal(10f, restoredSel.X);
        Assert.Equal(26f, restoredSel.Width);

        manager.Redo();
        Assert.Equal("AXYZD", manager.Serialize().Text);
        AssertCharWidths(manager, 10f, 20f, 22f, 22f, 16f);
    }

    [Fact]
    public void InsertFormatted_EmptyTextOverSelection_DeletesSelectionAndSupportsUndoRedo()
    {
        var manager = CreateFormattedManager("ABCD", 10f, 12f, 14f, 16f);
        manager.UpdateCaret(1, 2, toLeft: false); // "BC" selected

        manager.Insert(ReadOnlySpan<char>.Empty, ReadOnlySpan<FormatPiece>.Empty);

        Assert.Equal("AD", manager.Serialize().Text);
        AssertCharWidths(manager, 10f, 16f);

        manager.Undo();
        Assert.Equal("ABCD", manager.Serialize().Text);
        AssertCharWidths(manager, 10f, 12f, 14f, 16f);

        manager.Redo();
        Assert.Equal("AD", manager.Serialize().Text);
        AssertCharWidths(manager, 10f, 16f);
    }

    [Fact]
    public void DeleteSelection_AcrossTwoParagraphs_MergesParagraphsAndSupportsUndoRedo()
    {
        var box = CreateTextBox("abcde\nf");
        Assert.Equal(40f, box.Buffer.Height);

        box.Buffer.UpdateCaret(5, 2, toLeft: false); // "\nf"
        box.Buffer.Delete();

        Assert.Equal("abcde", box.Buffer.Serialize().Text);
        Assert.Equal(20f, box.Buffer.Height);

        box.Buffer.Undo();
        Assert.Equal("abcde\nf", box.Buffer.Serialize().Text);
        Assert.Equal(40f, box.Buffer.Height);

        box.Buffer.Redo();
        Assert.Equal("abcde", box.Buffer.Serialize().Text);
        Assert.Equal(20f, box.Buffer.Height);
    }

    [Fact]
    public void DeleteSelection_AcrossThreeParagraphs_MergesFirstAndLastAndSupportsUndoRedo()
    {
        var box = CreateTextBox("abcde\nfg\nhij");
        Assert.Equal(60f, box.Buffer.Height);

        box.Buffer.UpdateCaret(3, 7, toLeft: false); // "de\nfg\nh"
        box.Buffer.Delete();

        Assert.Equal("abcij", box.Buffer.Serialize().Text);
        Assert.Equal(20f, box.Buffer.Height);

        box.Buffer.Undo();
        Assert.Equal("abcde\nfg\nhij", box.Buffer.Serialize().Text);
        Assert.Equal(60f, box.Buffer.Height);

        box.Buffer.Redo();
        Assert.Equal("abcij", box.Buffer.Serialize().Text);
        Assert.Equal(20f, box.Buffer.Height);
    }

    [Fact]
    public void Insert_AtIndexZeroOnFormattedDocument_ExtendsFirstFormatAndSupportsUndoRedo()
    {
        var manager = CreateFormattedManager("Hello", 12f, 10f, 10f, 10f, 10f);
        manager.UpdateCaret(0, 0, toLeft: false);
        manager.Insert("XY".AsSpan());

        Assert.Equal("XYHello", manager.Serialize().Text);
        AssertCharWidths(manager, 12f, 12f, 12f, 10f, 10f, 10f, 10f);

        manager.Undo();
        Assert.Equal("Hello", manager.Serialize().Text);
        AssertCharWidths(manager, 12f, 10f, 10f, 10f, 10f);

        manager.Redo();
        Assert.Equal("XYHello", manager.Serialize().Text);
        AssertCharWidths(manager, 12f, 12f, 12f, 10f, 10f, 10f, 10f);
    }
}
