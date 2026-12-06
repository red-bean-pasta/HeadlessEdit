using HeadlessEdit.Compositing.Contracts;
using HeadlessEdit.Editing;
using HeadlessEdit.Formatting;
using HeadlessEdit.Serialization;
using HeadlessEdit.Tests.Fixtures;
using HeadlessEdit.Utils;
using Xunit;

namespace HeadlessEdit.Tests;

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
    public void Compact_PreservesTextFormatsAndCaretThroughUndoAndRedo()
    {
        var regular = DefaultTestFormat;
        var wide = new TestMeasurableFormat(charWidth: 20f);
        var storage = new SourceBuffer("XYZ", new FormatTree(new FormatPiece(regular, 3)));
        var manager = new TextManager(storage);
        manager.UpdateCaret(0, 0, toLeft: false);
        manager.Insert('A', regular);
        manager.Paste("BC", wide);
        manager.Backspace();
        manager.Delete();
        manager.Format(1, 1, regular);

        var changes = 0;
        manager.Changed += _ => changes++;
        manager.Compact();
        Assert.Equal(0, changes);
        Assert.True(storage.TryGetContiguousText(0, storage.Length, out _));
        AssertState("ABYZ", 2);

        manager.Undo();
        AssertState("ABYZ", 2, wideStart: 1, wideLength: 1);
        manager.Undo();
        AssertState("ABXYZ", 2, wideStart: 1, wideLength: 1);
        Assert.False(storage.TryGetContiguousText(0, storage.Length, out _));
        var beforeSecondCompact = changes;
        manager.Compact();
        Assert.Equal(beforeSecondCompact, changes);
        Assert.True(storage.TryGetContiguousText(0, storage.Length, out _));
        AssertState("ABXYZ", 2, wideStart: 1, wideLength: 1);
        manager.Undo();
        AssertState("ABCXYZ", 3, wideStart: 1, wideLength: 2);
        manager.Undo();
        AssertState("AXYZ", 1);
        manager.Undo();
        AssertState("XYZ", 0);

        manager.Redo();
        AssertState("AXYZ", 1);
        manager.Redo();
        AssertState("ABCXYZ", 3, wideStart: 1, wideLength: 2);
        manager.Redo();
        AssertState("ABXYZ", 2, wideStart: 1, wideLength: 1);
        manager.Redo();
        AssertState("ABYZ", 2, wideStart: 1, wideLength: 1);
        manager.Redo();
        AssertState("ABYZ", 2);

        void AssertState(string text, int caret, int wideStart = 0, int wideLength = 0)
        {
            Assert.Equal(text, TextSerializer.Serialize(manager.Content));
            Assert.Equal(new Caret(caret, 0), manager.Caret);
            for (var index = 0; index < text.Length; index++)
            {
                Assert.True(storage.TryGetFormatAt(index, out var format));
                Assert.Same(index >= wideStart && index < wideStart + wideLength ? wide : regular, format);
            }
        }
    }

    [Fact]
    public void Insert_AddsCharacters_AndUpdatesSerializedText()
    {
        var box = CreateTextBox("ABC");
        box.UpdateCaret(30f, 0f); // end of text
        box.Buffer.InsertInherit("D".AsSpan(), DefaultTestFormat);

        var text = TextSerializer.Serialize(box.Content);
        Assert.Equal("ABCD", text);
    }

    [Fact]
    public void Delete_RemovesCharacters()
    {
        var box = CreateTextBox("ABCD");
        box.UpdateCaret(10f, 0f); // position at 'B'
        box.Buffer.Delete();

        var text = TextSerializer.Serialize(box.Content);
        Assert.DoesNotContain("B", text);
    }

    [Fact]
    public void Backspace_RemovesPreviousCharacter()
    {
        var box = CreateTextBox("ABCD");
        box.UpdateCaret(20f, 0f); // after 'B'
        box.Buffer.Backspace();

        var text = TextSerializer.Serialize(box.Content);
        Assert.Equal("ACD", text);
    }

    [Fact]
    public void Undo_And_Redo_CyclesState()
    {
        var box = CreateTextBox("Original");
        box.Buffer.InsertInherit(" Added".AsSpan(), DefaultTestFormat);

        var afterInsert = TextSerializer.Serialize(box.Content);
        Assert.Equal("Original Added", afterInsert);

        box.Buffer.Undo();
        var afterUndo = TextSerializer.Serialize(box.Content);
        Assert.Equal("Original", afterUndo);

        box.Buffer.Redo();
        var afterRedo = TextSerializer.Serialize(box.Content);
        Assert.Equal("Original Added", afterRedo);
    }

    [Fact]
    public void InsertAndBackspace_InTrailingEmptyParagraph_PreservesTwoLineHeight()
    {
        var box = CreateTextBox("a\n");
        Assert.Equal(40f, box.MeasureVisibleContentHeight());

        box.UpdateCaret(0f, 25f);
        box.Buffer.InsertInherit("b".AsSpan(), DefaultTestFormat);

        var afterInsert = TextSerializer.Serialize(box.Content);
        Assert.Equal("a\nb", afterInsert);
        Assert.Equal(40f, box.MeasureVisibleContentHeight());

        box.Buffer.Backspace();

        var afterBackspace = TextSerializer.Serialize(box.Content);
        Assert.Equal("a\n", afterBackspace);
        Assert.Equal(40f, box.MeasureVisibleContentHeight());

        var trailingRect = box.GetVisibleCharRect(2);
        Assert.Equal(0f, trailingRect.X);
        Assert.Equal(20f, trailingRect.Y);
        Assert.Equal(20f, trailingRect.Height);
    }

    private static TextBox CreateFormattedBox(string text, params float[] charWidths)
    {
        Assert.Equal(text.Length, charWidths.Length);

        var formatTree = new FormatTree();
        for (var i = 0; i < charWidths.Length; i++)
        {
            var format = new TestMeasurableFormat(charWidth: charWidths[i]);
            formatTree = formatTree.Insert(i, new FormatPiece(format, 1));
        }

        return new TextBox(0f, 0f, width: 300f, height: 400f, text, formatTree);
    }

    private static void AssertCharWidths(TextBox box, params float[] expectedWidths)
    {
        var text = TextSerializer.Serialize(box.Content);
        Assert.Equal(expectedWidths.Length, text.Length);
        for (var i = 0; i < expectedWidths.Length; i++)
            Assert.Equal(expectedWidths[i], box.GetVisibleCharRect(i).Width);
    }

    private static List<TextRect> CollectSelectionRects(TextBox box)
    {
        var rects = new List<TextRect>();
        foreach (var rect in box.GetSelectionRects())
            rects.Add(rect);
        return rects;
    }

    [Fact]
    public void Insert_WithFormatSpans_PreservesPerSpanFormattingAndRoundTripsUndoRedo()
    {
        var box = CreateFormattedBox("AD", 10f, 10f);
        var f15 = new TestMeasurableFormat(charWidth: 15f);
        var f25 = new TestMeasurableFormat(charWidth: 25f);
        var formats = new FormatPiece[]
        {
            new(f15, 1),
            new(f25, 1)
        };

        box.Buffer.UpdateCaret(1, 0, toLeft: false);
        box.Buffer.Insert("BC".AsSpan(), formats);

        Assert.Equal("ABCD", TextSerializer.Serialize(box.Content));
        AssertCharWidths(box, 10f, 15f, 25f, 10f);
        Assert.Equal(50f, box.GetVisibleCharRect(3).X);

        box.Buffer.Undo();
        Assert.Equal("AD", TextSerializer.Serialize(box.Content));
        AssertCharWidths(box, 10f, 10f);
        var undoRect = Assert.Single(CollectSelectionRects(box));
        Assert.Equal(10f, undoRect.X);
        Assert.Equal(0f, undoRect.Width);

        box.Buffer.Redo();
        Assert.Equal("ABCD", TextSerializer.Serialize(box.Content));
        AssertCharWidths(box, 10f, 15f, 25f, 10f);
        var redoRect = Assert.Single(CollectSelectionRects(box));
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

        var emptyBox = new TextBox(0f, 0f, 300f, 400f);
        emptyBox.Buffer.Insert("AB".AsSpan(), formats);
        Assert.Equal("AB", TextSerializer.Serialize(emptyBox.Content));
        AssertCharWidths(emptyBox, 12f, 20f);
        emptyBox.Buffer.Undo();
        Assert.Equal(string.Empty, TextSerializer.Serialize(emptyBox.Content));
        emptyBox.Buffer.Redo();
        Assert.Equal("AB", TextSerializer.Serialize(emptyBox.Content));
        AssertCharWidths(emptyBox, 12f, 20f);

        var box = CreateFormattedBox("WXYZ", 10f, 10f, 10f, 10f);
        box.Buffer.UpdateCaret(1, 2, toLeft: false);
        box.Buffer.Insert("PQ".AsSpan(), formats);
        Assert.Equal("WPQZ", TextSerializer.Serialize(box.Content));
        AssertCharWidths(box, 10f, 12f, 20f, 10f);

        box.Buffer.Undo();
        Assert.Equal("WXYZ", TextSerializer.Serialize(box.Content));
        AssertCharWidths(box, 10f, 10f, 10f, 10f);

        box.Buffer.Redo();
        Assert.Equal("WPQZ", TextSerializer.Serialize(box.Content));
        AssertCharWidths(box, 10f, 12f, 20f, 10f);
    }

    [Fact]
    public void Insert_WithInvalidFormatPieces_ThrowsWithoutMutatingSelectionOrDocument()
    {
        var box = CreateFormattedBox("ABCD", 10f, 10f, 10f, 10f);
        var f15 = new TestMeasurableFormat(charWidth: 15f);
        box.Buffer.UpdateCaret(1, 2, toLeft: false);

        Assert.Throws<AssertException.AssertFailedException>(() =>
        {
            var shortFormats = new FormatPiece[] { new(f15, 1) };
            box.Buffer.Insert("XY".AsSpan(), shortFormats);
        });

        Assert.Throws<AssertException.AssertFailedException>(() =>
        {
            var negativeFormats = new FormatPiece[] { new(f15, -1), new(f15, 3) };
            box.Buffer.Insert("XY".AsSpan(), negativeFormats);
        });

        Assert.Equal("ABCD", TextSerializer.Serialize(box.Content));
        var selRect = Assert.Single(CollectSelectionRects(box));
        Assert.Equal(10f, selRect.X);
        Assert.Equal(20f, selRect.Width);
    }

    [Fact]
    public void Move_LeftToRight_ForwardAndBackward_PreservesTextFormatsAndLtrSelection()
    {
        var box = CreateFormattedBox("ABCDEF", 10f, 12f, 14f, 16f, 18f, 20f);

        // Select "BC" [1, 3) LTR and move forward to dest 5 -> "ADEBCF"
        box.Buffer.UpdateCaret(1, 2, toLeft: false);
        box.Buffer.Move(5);

        Assert.Equal("ADEBCF", TextSerializer.Serialize(box.Content));
        AssertCharWidths(box, 10f, 16f, 18f, 12f, 14f, 20f);
        var forwardSel = Assert.Single(CollectSelectionRects(box));
        Assert.Equal(44f, forwardSel.X);
        Assert.Equal(26f, forwardSel.Width);

        // LTR End is at 5; ExtendCaretRight extends [3, 5) -> [3, 6)
        box.Buffer.ExtendCaretRight();
        var expandedSel = Assert.Single(CollectSelectionRects(box));
        Assert.Equal(44f, expandedSel.X);
        Assert.Equal(46f, expandedSel.Width);

        // Select "CF" [4, 6) LTR and move backward to dest 1 -> "ACFDEB"
        box.Buffer.UpdateCaret(4, 2, toLeft: false);
        box.Buffer.Move(1);

        Assert.Equal("ACFDEB", TextSerializer.Serialize(box.Content));
        AssertCharWidths(box, 10f, 14f, 20f, 16f, 18f, 12f);
        var backwardSel = Assert.Single(CollectSelectionRects(box));
        Assert.Equal(10f, backwardSel.X);
        Assert.Equal(34f, backwardSel.Width);

        box.Buffer.ExtendCaretRight();
        var backwardExpanded = Assert.Single(CollectSelectionRects(box));
        Assert.Equal(10f, backwardExpanded.X);
        Assert.Equal(50f, backwardExpanded.Width);
    }

    [Fact]
    public void Move_RightToLeft_ForwardAndBackward_PreservesTextFormatsAndRtlSelection()
    {
        var box = CreateFormattedBox("ABCDEF", 10f, 12f, 14f, 16f, 18f, 20f);

        // Select "BC" RTL (Start=3, Selection=-2) and move forward to dest 5 -> "ADEBCF"
        box.Buffer.UpdateCaret(3, 2, toLeft: true);
        box.Buffer.Move(5);

        Assert.Equal("ADEBCF", TextSerializer.Serialize(box.Content));
        AssertCharWidths(box, 10f, 16f, 18f, 12f, 14f, 20f);
        var forwardSel = Assert.Single(CollectSelectionRects(box));
        Assert.Equal(44f, forwardSel.X);
        Assert.Equal(26f, forwardSel.Width);

        // RTL End is at Left (3); ExtendCaretRight moves End 3 -> 4, shrinking selection to "C" [4, 5)
        box.Buffer.ExtendCaretRight();
        var shrunkForward = Assert.Single(CollectSelectionRects(box));
        Assert.Equal(56f, shrunkForward.X);
        Assert.Equal(14f, shrunkForward.Width);

        // Select "CF" RTL (Start=6, Selection=-2) and move backward to dest 0 -> "CFADEB"
        box.Buffer.UpdateCaret(6, 2, toLeft: true);
        box.Buffer.Move(0);

        Assert.Equal("CFADEB", TextSerializer.Serialize(box.Content));
        AssertCharWidths(box, 14f, 20f, 10f, 16f, 18f, 12f);
        var backwardSel = Assert.Single(CollectSelectionRects(box));
        Assert.Equal(0f, backwardSel.X);
        Assert.Equal(34f, backwardSel.Width);

        box.Buffer.ExtendCaretRight();
        var shrunkBackward = Assert.Single(CollectSelectionRects(box));
        Assert.Equal(14f, shrunkBackward.X);
        Assert.Equal(20f, shrunkBackward.Width);
    }

    [Fact]
    public void Move_DestinationInsideSelection_IsStrictNoOp()
    {
        var box = CreateFormattedBox("ABCDEF", 10f, 10f, 10f, 10f, 10f, 10f);
        box.Buffer.UpdateCaret(6, 0, toLeft: false);
        box.Buffer.InsertInherit("Z".AsSpan(), DefaultTestFormat); // "ABCDEFZ" - prior undo entry

        box.Buffer.UpdateCaret(1, 3, toLeft: false); // "BCD" [1, 4)
        box.Buffer.Move(1);
        box.Buffer.Move(2);
        box.Buffer.Move(4);

        Assert.Equal("ABCDEFZ", TextSerializer.Serialize(box.Content));
        var selRect = Assert.Single(CollectSelectionRects(box));
        Assert.Equal(10f, selRect.X);
        Assert.Equal(30f, selRect.Width);

        // Undo reverts the earlier Insert("Z"), proving Move pushed no undo entries.
        box.Buffer.Undo();
        Assert.Equal("ABCDEF", TextSerializer.Serialize(box.Content));
    }

    [Fact]
    public void Move_InvalidSelectionOrDestination_ThrowsWithoutMutating()
    {
        var box = CreateFormattedBox("ABCDEF", 10f, 10f, 10f, 10f, 10f, 10f);
        box.Buffer.UpdateCaret(2, 0, toLeft: false);

        Assert.Throws<AssertException.AssertFailedException>(() => box.Buffer.Move(4));

        box.Buffer.UpdateCaret(1, 2, toLeft: false);
        Assert.Throws<ArgumentOutOfRangeException>(() => box.Buffer.Move(-1));
        Assert.Throws<ArgumentOutOfRangeException>(() => box.Buffer.Move(7));

        Assert.Equal("ABCDEF", TextSerializer.Serialize(box.Content));
        var selRect = Assert.Single(CollectSelectionRects(box));
        Assert.Equal(10f, selRect.X);
        Assert.Equal(20f, selRect.Width);
    }

    [Fact]
    public void Move_UndoAndRedo_RestoreTextFormatsAndCarets()
    {
        var box = CreateFormattedBox("ABCDEF", 10f, 12f, 14f, 16f, 18f, 20f);
        box.Buffer.UpdateCaret(1, 2, toLeft: false); // "BC"
        box.Buffer.Move(5);                          // "ADEBCF"

        box.Buffer.Undo(); // undo Move("BC") in one step
        Assert.Equal("ABCDEF", TextSerializer.Serialize(box.Content));
        AssertCharWidths(box, 10f, 12f, 14f, 16f, 18f, 20f);
        var afterUndo = Assert.Single(CollectSelectionRects(box));
        Assert.Equal(10f, afterUndo.X);
        Assert.Equal(26f, afterUndo.Width);

        box.Buffer.Redo(); // redo Move("BC") in one step
        Assert.Equal("ADEBCF", TextSerializer.Serialize(box.Content));
        AssertCharWidths(box, 10f, 16f, 18f, 12f, 14f, 20f);
        Assert.Equal(new Caret(3, 2), box.Caret);
        var afterRedo = Assert.Single(CollectSelectionRects(box));
        Assert.Equal(44f, afterRedo.X);
        Assert.Equal(26f, afterRedo.Width);

        // Backward move with RTL selection also undoes/redoes in one step.
        box.Buffer.UpdateCaret(5, 2, toLeft: true); // "BC" at [3, 5)
        box.Buffer.Move(0);                         // "BCADEF"

        box.Buffer.Undo();
        Assert.Equal("ADEBCF", TextSerializer.Serialize(box.Content));
        AssertCharWidths(box, 10f, 16f, 18f, 12f, 14f, 20f);
        var afterBackwardUndo = Assert.Single(CollectSelectionRects(box));
        Assert.Equal(44f, afterBackwardUndo.X);
        Assert.Equal(26f, afterBackwardUndo.Width);

        box.Buffer.Redo();
        Assert.Equal("BCADEF", TextSerializer.Serialize(box.Content));
        AssertCharWidths(box, 12f, 14f, 10f, 16f, 18f, 20f);
        Assert.Equal(new Caret(2, -2), box.Caret);
        var afterBackwardRedo = Assert.Single(CollectSelectionRects(box));
        Assert.Equal(0f, afterBackwardRedo.X);
        Assert.Equal(26f, afterBackwardRedo.Width);
    }

    [Fact]
    public void Undo_InsertAtEnd_RestoresCaretForImmediateEditAndCharRect()
    {
        var box = CreateFormattedBox("AB", 10f, 10f);
        box.Buffer.UpdateCaret(2, 0, toLeft: false);
        box.Buffer.InsertInherit("CDE".AsSpan(), DefaultTestFormat);
        Assert.Equal("ABCDE", TextSerializer.Serialize(box.Content));

        box.Buffer.Undo();
        Assert.Equal("AB", TextSerializer.Serialize(box.Content));

        var endRect = box.GetVisibleCharRect(2);
        Assert.Equal(20f, endRect.X);
        Assert.Equal(0f, endRect.Width);

        box.Buffer.InsertInherit("X".AsSpan(), DefaultTestFormat);
        Assert.Equal("ABX", TextSerializer.Serialize(box.Content));
    }

    [Fact]
    public void UndoAndRedo_OnEmptyStack_PreserveCaret()
    {
        var box = CreateFormattedBox("ABCD", 10f, 10f, 10f, 10f);
        box.Buffer.UpdateCaret(2, 0, toLeft: false);

        box.Buffer.Undo();
        box.Buffer.InsertInherit("X".AsSpan(), DefaultTestFormat);
        Assert.Equal("ABXCD", TextSerializer.Serialize(box.Content));

        box.Buffer.Undo();
        Assert.Equal("ABCD", TextSerializer.Serialize(box.Content));

        box.Buffer.Redo();
        Assert.Equal("ABXCD", TextSerializer.Serialize(box.Content));

        box.Buffer.Redo();
        box.Buffer.InsertInherit("Y".AsSpan(), DefaultTestFormat);
        Assert.Equal("ABXYCD", TextSerializer.Serialize(box.Content));
    }

    [Fact]
    public void Redo_AfterBackspaceAtEnd_RestoresValidEndCaret()
    {
        var box = CreateFormattedBox("ABCD", 10f, 10f, 10f, 10f);
        box.Buffer.UpdateCaret(4, 0, toLeft: false);
        box.Buffer.Backspace();
        Assert.Equal("ABC", TextSerializer.Serialize(box.Content));

        box.Buffer.Undo();
        Assert.Equal("ABCD", TextSerializer.Serialize(box.Content));

        box.Buffer.Redo();
        Assert.Equal("ABC", TextSerializer.Serialize(box.Content));

        var endRect = box.GetVisibleCharRect(3);
        Assert.Equal(30f, endRect.X);
        Assert.Equal(0f, endRect.Width);

        box.Buffer.InsertInherit("Z".AsSpan(), DefaultTestFormat);
        Assert.Equal("ABCZ", TextSerializer.Serialize(box.Content));
    }

    [Fact]
    public void Insert_ImmediatelyAfterUndo_WithPriorHistory_StartsCleanRecord()
    {
        var box = CreateFormattedBox("ABC", 10f, 10f, 10f);
        box.Buffer.UpdateCaret(3, 0, toLeft: false);
        box.Buffer.InsertInherit("D".AsSpan(), DefaultTestFormat);
        box.Buffer.PasteInherit("E".AsSpan(), DefaultTestFormat);
        box.Buffer.Undo();
        Assert.Equal("ABCD", TextSerializer.Serialize(box.Content));

        box.Buffer.InsertInherit("X".AsSpan(), DefaultTestFormat);
        Assert.Equal("ABCDX", TextSerializer.Serialize(box.Content));

        box.Buffer.Undo();
        Assert.Equal("ABCD", TextSerializer.Serialize(box.Content));
    }

    [Fact]
    public void UndoAndRedo_MergedBackspacesAcrossDistinctFormats_PreserveOrderAndFormats()
    {
        var box = CreateFormattedBox("ABCD", 10f, 12f, 14f, 16f);
        box.Buffer.UpdateCaret(4, 0, toLeft: false);
        box.Buffer.Backspace();
        box.Buffer.Backspace();
        box.Buffer.Backspace();
        Assert.Equal("A", TextSerializer.Serialize(box.Content));

        box.Buffer.Undo();
        Assert.Equal("ABCD", TextSerializer.Serialize(box.Content));
        AssertCharWidths(box, 10f, 12f, 14f, 16f);
        Assert.Equal(52f, box.GetVisibleCharRect(4).X);

        box.Buffer.Redo();
        Assert.Equal("A", TextSerializer.Serialize(box.Content));
        AssertCharWidths(box, 10f);

        box.Buffer.InsertInherit("W".AsSpan(), DefaultTestFormat);
        Assert.Equal("AW", TextSerializer.Serialize(box.Content));

        box.Buffer.Undo();
        box.Buffer.Undo();
        Assert.Equal("ABCD", TextSerializer.Serialize(box.Content));
        Assert.Equal(52f, box.GetVisibleCharRect(4).X);
        box.Buffer.InsertInherit("Z".AsSpan(), DefaultTestFormat);
        Assert.Equal("ABCDZ", TextSerializer.Serialize(box.Content));
    }

    [Fact]
    public void UndoAndRedo_MergedDeletesAcrossDistinctFormats_PreserveOrderAndFormats()
    {
        var box = CreateFormattedBox("ABCD", 10f, 12f, 14f, 16f);
        box.Buffer.UpdateCaret(1, 0, toLeft: false);
        box.Buffer.Delete();
        box.Buffer.Delete();
        box.Buffer.Delete();
        Assert.Equal("A", TextSerializer.Serialize(box.Content));

        box.Buffer.Undo();
        Assert.Equal("ABCD", TextSerializer.Serialize(box.Content));
        AssertCharWidths(box, 10f, 12f, 14f, 16f);
        var undoCaretRect = Assert.Single(CollectSelectionRects(box));
        Assert.Equal(10f, undoCaretRect.X);
        Assert.Equal(0f, undoCaretRect.Width);

        box.Buffer.Redo();
        Assert.Equal("A", TextSerializer.Serialize(box.Content));
        AssertCharWidths(box, 10f);

        box.Buffer.InsertInherit("W".AsSpan(), DefaultTestFormat);
        Assert.Equal("AW", TextSerializer.Serialize(box.Content));
    }

    [Fact]
    public void UndoAndRedo_SelectionReplaceThenType_PreservesTextFormatsAndCaret()
    {
        var box = CreateFormattedBox("ABCD", 10f, 12f, 14f, 16f);
        var f20 = new TestMeasurableFormat(charWidth: 20f);
        var f22 = new TestMeasurableFormat(charWidth: 22f);
        var replacementFormats = new FormatPiece[]
        {
            new(f20, 1),
            new(f22, 1)
        };

        box.Buffer.UpdateCaret(1, 2, toLeft: false); // "BC"
        box.Buffer.Insert("XY".AsSpan(), replacementFormats);
        box.Buffer.InsertInherit("Z".AsSpan(), DefaultTestFormat);

        Assert.Equal("AXYZD", TextSerializer.Serialize(box.Content));
        AssertCharWidths(box, 10f, 20f, 22f, 22f, 16f);

        box.Buffer.Undo();
        Assert.Equal("ABCD", TextSerializer.Serialize(box.Content));
        AssertCharWidths(box, 10f, 12f, 14f, 16f);
        var undoSel = Assert.Single(CollectSelectionRects(box));
        Assert.Equal(10f, undoSel.X);
        Assert.Equal(26f, undoSel.Width);

        box.Buffer.Redo();
        Assert.Equal("AXYZD", TextSerializer.Serialize(box.Content));
        AssertCharWidths(box, 10f, 20f, 22f, 22f, 16f);
        var redoRect = Assert.Single(CollectSelectionRects(box));
        Assert.Equal(74f, redoRect.X);
        Assert.Equal(0f, redoRect.Width);
    }

    [Fact]
    public void UndoAndRedo_FullDocumentDeleteWithMultipleFormats_RestoresFormats()
    {
        var box = CreateFormattedBox("AB", 12f, 18f);
        box.Buffer.UpdateCaret(0, 2, toLeft: false);
        box.Buffer.Delete();
        Assert.Equal(string.Empty, TextSerializer.Serialize(box.Content));

        box.Buffer.Undo();
        Assert.Equal("AB", TextSerializer.Serialize(box.Content));
        AssertCharWidths(box, 12f, 18f);
        var selRect = Assert.Single(CollectSelectionRects(box));
        Assert.Equal(0f, selRect.X);
        Assert.Equal(30f, selRect.Width);

        box.Buffer.Redo();
        Assert.Equal(string.Empty, TextSerializer.Serialize(box.Content));
        var f12 = new TestMeasurableFormat(charWidth: 12f);
        box.Buffer.Insert("Q".AsSpan(), new FormatPiece[] { new(f12, 1) });
        Assert.Equal("Q", TextSerializer.Serialize(box.Content));
        AssertCharWidths(box, 12f);
    }

    [Fact]
    public void UndoAndRedo_WhenStackWrapsPastCapacity_PreservesRecentHistory()
    {
        var formatTree = new FormatTree(new FormatPiece(new TestMeasurableFormat(10f), 1));
        var storage = new SourceBuffer("0", formatTree);
        var manager = new TextManager(storage, undoStackSize: 3);
        manager.PasteInherit("A".AsSpan(), DefaultTestFormat);
        manager.PasteInherit("B".AsSpan(), DefaultTestFormat);
        manager.PasteInherit("C".AsSpan(), DefaultTestFormat);
        manager.PasteInherit("D".AsSpan(), DefaultTestFormat);
        manager.PasteInherit("E".AsSpan(), DefaultTestFormat);
        Assert.Equal("0ABCDE", TextSerializer.Serialize(storage));

        manager.Undo();
        manager.Undo();
        manager.Undo();
        Assert.Equal("0AB", TextSerializer.Serialize(storage));

        // Capacity is 3, so a 4th Undo must be a no-op.
        manager.Undo();
        Assert.Equal("0AB", TextSerializer.Serialize(storage));

        manager.Redo();
        manager.Redo();
        manager.Redo();
        Assert.Equal("0ABCDE", TextSerializer.Serialize(storage));

        manager.Undo();
        manager.Undo();
        Assert.Equal("0ABC", TextSerializer.Serialize(storage));

        manager.PasteInherit("X".AsSpan(), DefaultTestFormat);
        Assert.Equal("0ABCX", TextSerializer.Serialize(storage));

        manager.Undo();
        manager.Undo();
        Assert.Equal("0AB", TextSerializer.Serialize(storage));
    }

    [Fact]
    public void Insert_BeforeRecentlyInsertedText_PreservesDocumentOrder()
    {
        var box = CreateFormattedBox("AD", 10f, 10f);
        box.Buffer.UpdateCaret(1, 0, toLeft: false);
        box.Buffer.InsertInherit("C".AsSpan(), DefaultTestFormat);
        box.Buffer.MoveCaretLeft();
        box.Buffer.InsertInherit("B".AsSpan(), DefaultTestFormat);

        Assert.Equal("ABCD", TextSerializer.Serialize(box.Content));
    }

    [Fact]
    public void InsertFormatted_WithInvalidFormatsOverSelection_ThrowsWithoutMutatingState()
    {
        var box = CreateFormattedBox("ABCD", 10f, 12f, 14f, 16f);
        box.Buffer.UpdateCaret(1, 2, toLeft: false); // "BC" selected

        var mismatchedFormats = new[] { new FormatPiece(new TestMeasurableFormat(20f), 1) };
        Assert.Throws<AssertException.AssertFailedException>(() =>
            box.Buffer.Insert("XY".AsSpan(), mismatchedFormats));

        var negativeFormats = new[]
        {
            new FormatPiece(new TestMeasurableFormat(20f), -1),
            new FormatPiece(new TestMeasurableFormat(20f), 3)
        };
        Assert.Throws<AssertException.AssertFailedException>(() =>
            box.Buffer.Insert("XY".AsSpan(), negativeFormats));

        // Selection, text, formats, and undo stack must all remain intact.
        Assert.Equal("ABCD", TextSerializer.Serialize(box.Content));
        AssertCharWidths(box, 10f, 12f, 14f, 16f);
        var selRect = Assert.Single(CollectSelectionRects(box));
        Assert.Equal(10f, selRect.X);
        Assert.Equal(26f, selRect.Width);
    }

    [Fact]
    public void Changed_ReportsCompletedEditsAndLocale()
    {
        var manager = new TextManager();
        var changes = new List<(TextManagerChange Change, string Text, Caret Caret)>();
        manager.Changed += change =>
            changes.Add((change, TextSerializer.Serialize(manager.Content), manager.Caret));

        manager.Insert("abcdefg", DefaultTestFormat);
        manager.UpdateCaret(6, 1, toLeft: false);
        manager.Insert(ReadOnlySpan<char>.Empty, DefaultTestFormat);

        manager.UpdateCaret(5, 4, toLeft: true);
        manager.Insert("XY", DefaultTestFormat);

        manager.UpdateCaret(1, 2, toLeft: false);
        manager.Move(4);

        manager.Format(1, 2, new TestMeasurableFormat(charWidth: 18f));

        var locale = new Icu.Locale("ja_JP");
        manager.ChangeLocale(locale);

        Assert.Collection(changes,
            entry => Assert.Equal((new TextManagerChange(InsertedText: new Slice(0, 7)), "abcdefg", new Caret(7, 0)), entry),
            entry => Assert.Equal((new TextManagerChange(RemovedText: new Slice(6, 1)), "abcdef", new Caret(6, 0)), entry),
            entry => Assert.Equal((new TextManagerChange(new Slice(1, 4), new Slice(1, 2)), "aXYf", new Caret(3, 0)), entry),
            entry => Assert.Equal((new TextManagerChange(new Slice(1, 2), new Slice(2, 2)), "afXY", new Caret(2, 2)), entry),
            entry => Assert.Equal((new TextManagerChange(ChangedFormat: new Slice(1, 2)), "afXY", new Caret(2, 2)), entry),
            entry => Assert.Equal((new TextManagerChange(Locale: locale), "afXY", new Caret(2, 2)), entry));
        Assert.Same(locale, manager.Locale);
    }

    [Fact]
    public void Changed_ReportsSlicesForReplacementMoveAndFormatReplay()
    {
        var manager = new TextManager("abcdef", new FormatTree(new FormatPiece(DefaultTestFormat, 6)));
        var changes = new List<TextManagerChange>();
        manager.Changed += changes.Add;

        manager.UpdateCaret(1, 3, toLeft: false);
        manager.Insert("XY", DefaultTestFormat);
        manager.Undo();
        manager.Redo();

        manager.UpdateCaret(1, 2, toLeft: false);
        manager.Move(5);
        manager.Undo();
        manager.Redo();

        manager.Format(1, 2, new TestMeasurableFormat(charWidth: 18f));
        manager.Undo();
        manager.Redo();

        var replacement = new TextManagerChange(new Slice(1, 3), new Slice(1, 2));
        var inverseReplacement = new TextManagerChange(new Slice(1, 2), new Slice(1, 3));
        var move = new TextManagerChange(new Slice(1, 2), new Slice(3, 2));
        var inverseMove = new TextManagerChange(new Slice(3, 2), new Slice(1, 2));
        var format = new TextManagerChange(ChangedFormat: new Slice(1, 2));
        Assert.Equal(new[]
        {
            replacement, inverseReplacement, replacement,
            move, inverseMove, move,
            format, format, format
        }, changes);
    }

    [Fact]
    public void InsertFormatted_OverSelection_ReplacesAtomicallyAndSupportsUndoRedo()
    {
        var box = CreateFormattedBox("ABCD", 10f, 12f, 14f, 16f);
        box.Buffer.UpdateCaret(1, 2, toLeft: false); // "BC" selected

        var newFormats = new[]
        {
            new FormatPiece(new TestMeasurableFormat(20f), 1),
            new FormatPiece(new TestMeasurableFormat(22f), 2)
        };
        box.Buffer.Insert("XYZ".AsSpan(), newFormats);

        Assert.Equal("AXYZD", TextSerializer.Serialize(box.Content));
        AssertCharWidths(box, 10f, 20f, 22f, 22f, 16f);

        box.Buffer.Undo();
        Assert.Equal("ABCD", TextSerializer.Serialize(box.Content));
        AssertCharWidths(box, 10f, 12f, 14f, 16f);
        var restoredSel = Assert.Single(CollectSelectionRects(box));
        Assert.Equal(10f, restoredSel.X);
        Assert.Equal(26f, restoredSel.Width);

        box.Buffer.Redo();
        Assert.Equal("AXYZD", TextSerializer.Serialize(box.Content));
        AssertCharWidths(box, 10f, 20f, 22f, 22f, 16f);
    }

    [Fact]
    public void InsertFormatted_EmptyTextOverSelection_DeletesSelectionAndSupportsUndoRedo()
    {
        var box = CreateFormattedBox("ABCD", 10f, 12f, 14f, 16f);
        box.Buffer.UpdateCaret(1, 2, toLeft: false); // "BC" selected

        box.Buffer.Insert(ReadOnlySpan<char>.Empty, ReadOnlySpan<FormatPiece>.Empty);

        Assert.Equal("AD", TextSerializer.Serialize(box.Content));
        AssertCharWidths(box, 10f, 16f);

        box.Buffer.Undo();
        Assert.Equal("ABCD", TextSerializer.Serialize(box.Content));
        AssertCharWidths(box, 10f, 12f, 14f, 16f);

        box.Buffer.Redo();
        Assert.Equal("AD", TextSerializer.Serialize(box.Content));
        AssertCharWidths(box, 10f, 16f);
    }

    [Fact]
    public void DeleteSelection_AcrossTwoParagraphs_MergesParagraphsAndSupportsUndoRedo()
    {
        var box = CreateTextBox("abcde\nf");
        Assert.Equal(40f, box.MeasureVisibleContentHeight());

        box.Buffer.UpdateCaret(5, 2, toLeft: false); // "\nf"
        box.Buffer.Delete();

        Assert.Equal("abcde", TextSerializer.Serialize(box.Content));
        Assert.Equal(20f, box.MeasureVisibleContentHeight());

        box.Buffer.Undo();
        Assert.Equal("abcde\nf", TextSerializer.Serialize(box.Content));
        Assert.Equal(40f, box.MeasureVisibleContentHeight());

        box.Buffer.Redo();
        Assert.Equal("abcde", TextSerializer.Serialize(box.Content));
        Assert.Equal(20f, box.MeasureVisibleContentHeight());
    }

    [Fact]
    public void DeleteSelection_AcrossThreeParagraphs_MergesFirstAndLastAndSupportsUndoRedo()
    {
        var box = CreateTextBox("abcde\nfg\nhij");
        Assert.Equal(60f, box.MeasureVisibleContentHeight());

        box.Buffer.UpdateCaret(3, 7, toLeft: false); // "de\nfg\nh"
        box.Buffer.Delete();

        Assert.Equal("abcij", TextSerializer.Serialize(box.Content));
        Assert.Equal(20f, box.MeasureVisibleContentHeight());

        box.Buffer.Undo();
        Assert.Equal("abcde\nfg\nhij", TextSerializer.Serialize(box.Content));
        Assert.Equal(60f, box.MeasureVisibleContentHeight());

        box.Buffer.Redo();
        Assert.Equal("abcij", TextSerializer.Serialize(box.Content));
        Assert.Equal(20f, box.MeasureVisibleContentHeight());
    }

    [Fact]
    public void Insert_AtIndexZeroOnFormattedDocument_ExtendsFirstFormatAndSupportsUndoRedo()
    {
        var box = CreateFormattedBox("Hello", 12f, 10f, 10f, 10f, 10f);
        box.Buffer.UpdateCaret(0, 0, toLeft: false);
        box.Buffer.InsertInherit("XY".AsSpan(), DefaultTestFormat);

        Assert.Equal("XYHello", TextSerializer.Serialize(box.Content));
        AssertCharWidths(box, 12f, 12f, 12f, 10f, 10f, 10f, 10f);

        box.Buffer.Undo();
        Assert.Equal("Hello", TextSerializer.Serialize(box.Content));
        AssertCharWidths(box, 12f, 10f, 10f, 10f, 10f);

        box.Buffer.Redo();
        Assert.Equal("XYHello", TextSerializer.Serialize(box.Content));
        AssertCharWidths(box, 12f, 12f, 12f, 10f, 10f, 10f, 10f);
    }

    [Fact]
    public void InsertInherit_IntoEmptyDocument_UsesFallbackFormatAndSupportsUndoRedo()
    {
        var f14 = new TestMeasurableFormat(charWidth: 14f);
        var f18 = new TestMeasurableFormat(charWidth: 18f);
        var f99 = new TestMeasurableFormat(charWidth: 99f);

        var box = new TextBox(0f, 0f, 300f, 400f);
        box.Buffer.InsertInherit('a', f14);
        box.Buffer.InsertInherit("bc".AsSpan(), f99);

        Assert.Equal("abc", TextSerializer.Serialize(box.Content));
        AssertCharWidths(box, 14f, 14f, 14f);

        box.Buffer.Undo();
        Assert.Equal(string.Empty, TextSerializer.Serialize(box.Content));

        box.Buffer.Redo();
        Assert.Equal("abc", TextSerializer.Serialize(box.Content));
        AssertCharWidths(box, 14f, 14f, 14f);

        box.Buffer.Backspace();
        box.Buffer.Backspace();
        box.Buffer.Backspace();
        Assert.Equal(string.Empty, TextSerializer.Serialize(box.Content));

        box.Buffer.InsertInherit("xy".AsSpan(), f18);
        Assert.Equal("xy", TextSerializer.Serialize(box.Content));
        AssertCharWidths(box, 18f, 18f);

        box.Buffer.Undo();
        Assert.Equal(string.Empty, TextSerializer.Serialize(box.Content));

        box.Buffer.Undo();
        Assert.Equal("abc", TextSerializer.Serialize(box.Content));
        AssertCharWidths(box, 14f, 14f, 14f);

        box.Buffer.Redo();
        Assert.Equal(string.Empty, TextSerializer.Serialize(box.Content));

        box.Buffer.Redo();
        Assert.Equal("xy", TextSerializer.Serialize(box.Content));
        AssertCharWidths(box, 18f, 18f);
    }

    [Fact]
    public void InsertInherit_And_PasteInherit_WithNullFallback_ThrowsOnEmptyAndSucceedsOnNonEmpty()
    {
        var emptyBox = new TextBox(0f, 0f, 300f, 400f);

        var charEx = Assert.Throws<InvalidOperationException>(() => emptyBox.Buffer.InsertInherit('a', null!));
        Assert.Contains("fallbackFormat", charEx.Message);
        var spanEx = Assert.Throws<InvalidOperationException>(() => emptyBox.Buffer.InsertInherit("abc".AsSpan(), null!));
        Assert.Contains("fallbackFormat", spanEx.Message);
        var pasteEx = Assert.Throws<InvalidOperationException>(() => emptyBox.Buffer.PasteInherit("abc".AsSpan(), null!));
        Assert.Contains("fallbackFormat", pasteEx.Message);

        Assert.Equal(string.Empty, TextSerializer.Serialize(emptyBox.Content));
        Assert.Equal(0f, emptyBox.MeasureVisibleContentHeight());

        emptyBox.Buffer.InsertInherit(ReadOnlySpan<char>.Empty, null!);
        emptyBox.Buffer.PasteInherit(ReadOnlySpan<char>.Empty, null!);
        Assert.Equal(string.Empty, TextSerializer.Serialize(emptyBox.Content));

        var nonEmptyBox = CreateFormattedBox("AB", 12f, 16f);
        nonEmptyBox.Buffer.InsertInherit("C".AsSpan(), null!);
        nonEmptyBox.Buffer.PasteInherit("D".AsSpan(), null!);

        Assert.Equal("ABCD", TextSerializer.Serialize(nonEmptyBox.Content));
        AssertCharWidths(nonEmptyBox, 12f, 16f, 16f, 16f);
    }

    [Fact]
    public void InsertInherit_OverPartialAndFullSelection_PreservesLeadingFormatAtomically()
    {
        var partialBox = CreateFormattedBox(
            "Hello World",
            10f, 10f, 10f, 10f, 10f, 10f, 20f, 20f, 20f, 20f, 20f);
        partialBox.Buffer.UpdateCaret(6, 5, toLeft: false); // "World"
        partialBox.Buffer.InsertInherit("X".AsSpan(), null!);

        Assert.Equal("Hello X", TextSerializer.Serialize(partialBox.Content));
        AssertCharWidths(partialBox, 10f, 10f, 10f, 10f, 10f, 10f, 20f);

        partialBox.Buffer.Undo();
        Assert.Equal("Hello World", TextSerializer.Serialize(partialBox.Content));
        AssertCharWidths(partialBox, 10f, 10f, 10f, 10f, 10f, 10f, 20f, 20f, 20f, 20f, 20f);

        partialBox.Buffer.Redo();
        Assert.Equal("Hello X", TextSerializer.Serialize(partialBox.Content));
        AssertCharWidths(partialBox, 10f, 10f, 10f, 10f, 10f, 10f, 20f);

        var fullBox = CreateFormattedBox("AB", 20f, 12f);
        fullBox.Buffer.UpdateCaret(0, 2, toLeft: false);
        fullBox.Buffer.InsertInherit("XY".AsSpan(), null!);

        Assert.Equal("XY", TextSerializer.Serialize(fullBox.Content));
        AssertCharWidths(fullBox, 20f, 20f);

        fullBox.Buffer.Undo();
        Assert.Equal("AB", TextSerializer.Serialize(fullBox.Content));
        AssertCharWidths(fullBox, 20f, 12f);

        fullBox.Buffer.Redo();
        Assert.Equal("XY", TextSerializer.Serialize(fullBox.Content));
        AssertCharWidths(fullBox, 20f, 20f);

        fullBox.Buffer.UpdateCaret(0, 2, toLeft: false);
        fullBox.Buffer.InsertInherit(ReadOnlySpan<char>.Empty, null!);
        Assert.Equal(string.Empty, TextSerializer.Serialize(fullBox.Content));

        fullBox.Buffer.Undo();
        Assert.Equal("XY", TextSerializer.Serialize(fullBox.Content));
        AssertCharWidths(fullBox, 20f, 20f);
    }

    [Fact]
    public void Insert_WithSingleFormat_EmptyDocSelectionReplacementAndNullGuard()
    {
        var f16 = new TestMeasurableFormat(charWidth: 16f);
        var f24 = new TestMeasurableFormat(charWidth: 24f);
        var box = new TextBox(0f, 0f, 300f, 400f);

        Assert.Throws<ArgumentNullException>(() => box.Buffer.Insert('a', null!));
        Assert.Throws<ArgumentNullException>(() => box.Buffer.Insert(ReadOnlySpan<char>.Empty, (IFormat)null!));
        Assert.Equal(string.Empty, TextSerializer.Serialize(box.Content));

        box.Buffer.Insert('a', f16);
        box.Buffer.Insert("bc".AsSpan(), f24);
        Assert.Equal("abc", TextSerializer.Serialize(box.Content));
        AssertCharWidths(box, 16f, 24f, 24f);

        box.Buffer.UpdateCaret(1, 2, toLeft: false); // "bc"
        box.Buffer.Insert("XY".AsSpan(), f16);
        Assert.Equal("aXY", TextSerializer.Serialize(box.Content));
        AssertCharWidths(box, 16f, 16f, 16f);

        box.Buffer.Undo();
        Assert.Equal("abc", TextSerializer.Serialize(box.Content));
        AssertCharWidths(box, 16f, 24f, 24f);

        box.Buffer.Redo();
        Assert.Equal("aXY", TextSerializer.Serialize(box.Content));
        AssertCharWidths(box, 16f, 16f, 16f);

        box.Buffer.UpdateCaret(1, 1, toLeft: false); // "X"
        box.Buffer.Insert(ReadOnlySpan<char>.Empty, f24);
        Assert.Equal("aY", TextSerializer.Serialize(box.Content));
        AssertCharWidths(box, 16f, 16f);

        box.Buffer.Undo();
        Assert.Equal("aXY", TextSerializer.Serialize(box.Content));
        AssertCharWidths(box, 16f, 16f, 16f);
    }

    [Fact]
    public void Paste_WithSingleFormatAndFormatSpans_CreatesStandaloneUndoRecords()
    {
        var f16 = new TestMeasurableFormat(charWidth: 16f);
        var f24 = new TestMeasurableFormat(charWidth: 24f);
        var box = new TextBox(0f, 0f, 300f, 400f);

        box.Buffer.Paste("A".AsSpan(), f16);
        box.Buffer.Paste("BC".AsSpan(), new FormatPiece[] { new(f16, 1), new(f24, 1) });
        Assert.Equal("ABC", TextSerializer.Serialize(box.Content));
        AssertCharWidths(box, 16f, 16f, 24f);

        box.Buffer.Undo();
        Assert.Equal("A", TextSerializer.Serialize(box.Content));
        AssertCharWidths(box, 16f);

        box.Buffer.Undo();
        Assert.Equal(string.Empty, TextSerializer.Serialize(box.Content));

        box.Buffer.Redo();
        Assert.Equal("A", TextSerializer.Serialize(box.Content));
        AssertCharWidths(box, 16f);

        box.Buffer.Redo();
        Assert.Equal("ABC", TextSerializer.Serialize(box.Content));
        AssertCharWidths(box, 16f, 16f, 24f);
    }

    [Fact]
    public void Insert_ReplacingSelectionWithMultilineText_UpdatesDocumentAndSupportsUndoRedo()
    {
        var singleBox = CreateFormattedBox("ABCDE", 10f, 10f, 10f, 10f, 10f);
        singleBox.Buffer.UpdateCaret(1, 2, toLeft: false); // "BC"
        singleBox.Buffer.Insert("\n".AsSpan(), new TestMeasurableFormat(charWidth: 12f));

        Assert.Equal("A\nDE", TextSerializer.Serialize(singleBox.Content));
        Assert.Equal(40f, singleBox.MeasureVisibleContentHeight());
        Assert.Equal(0f, singleBox.GetVisibleCharRect(0).Y);
        Assert.Equal(20f, singleBox.GetVisibleCharRect(2).Y);
        Assert.Equal(0f, singleBox.GetVisibleCharRect(2).X);

        singleBox.Buffer.Undo();
        Assert.Equal("ABCDE", TextSerializer.Serialize(singleBox.Content));
        Assert.Equal(20f, singleBox.MeasureVisibleContentHeight());

        singleBox.Buffer.Redo();
        Assert.Equal("A\nDE", TextSerializer.Serialize(singleBox.Content));
        Assert.Equal(40f, singleBox.MeasureVisibleContentHeight());

        var multiBox = CreateFormattedBox("AB\nCD", 10f, 10f, 10f, 10f, 10f);
        multiBox.Buffer.UpdateCaret(1, 3, toLeft: false); // "B\nC"
        multiBox.Buffer.Insert("X\nY\nZ".AsSpan(), new TestMeasurableFormat(charWidth: 10f));

        Assert.Equal("AX\nY\nZD", TextSerializer.Serialize(multiBox.Content));
        Assert.Equal(60f, multiBox.MeasureVisibleContentHeight());

        multiBox.Buffer.Undo();
        Assert.Equal("AB\nCD", TextSerializer.Serialize(multiBox.Content));
        Assert.Equal(40f, multiBox.MeasureVisibleContentHeight());

        multiBox.Buffer.Redo();
        Assert.Equal("AX\nY\nZD", TextSerializer.Serialize(multiBox.Content));
        Assert.Equal(60f, multiBox.MeasureVisibleContentHeight());

        var inheritMultiBox = CreateFormattedBox("ABCDE", 10f, 15f, 15f, 10f, 10f);
        inheritMultiBox.Buffer.UpdateCaret(1, 2, toLeft: false); // "BC"
        inheritMultiBox.Buffer.InsertInherit("X\nY".AsSpan(), null!);

        Assert.Equal("AX\nYDE", TextSerializer.Serialize(inheritMultiBox.Content));
        Assert.Equal(40f, inheritMultiBox.MeasureVisibleContentHeight());
        Assert.Equal(15f, inheritMultiBox.GetVisibleCharRect(1).Width);
        Assert.Equal(15f, inheritMultiBox.GetVisibleCharRect(3).Width);

        inheritMultiBox.Buffer.Undo();
        Assert.Equal("ABCDE", TextSerializer.Serialize(inheritMultiBox.Content));
        Assert.Equal(20f, inheritMultiBox.MeasureVisibleContentHeight());
        AssertCharWidths(inheritMultiBox, 10f, 15f, 15f, 10f, 10f);

        inheritMultiBox.Buffer.Redo();
        Assert.Equal("AX\nYDE", TextSerializer.Serialize(inheritMultiBox.Content));
        Assert.Equal(40f, inheritMultiBox.MeasureVisibleContentHeight());
        Assert.Equal(15f, inheritMultiBox.GetVisibleCharRect(1).Width);
        Assert.Equal(15f, inheritMultiBox.GetVisibleCharRect(3).Width);
    }

    [Fact]
    public void UpdateCaret_ValidBoundaryRanges_UpdatesPositionAndDirection()
    {
        var box = CreateFormattedBox("ABCD", 10f, 10f, 10f, 10f);

        box.Buffer.UpdateCaret(0, 0, toLeft: false);
        var startLtr = Assert.Single(CollectSelectionRects(box));
        Assert.Equal(0f, startLtr.X);
        Assert.Equal(0f, startLtr.Width);

        box.Buffer.UpdateCaret(0, 0, toLeft: true);
        var startRtl = Assert.Single(CollectSelectionRects(box));
        Assert.Equal(0f, startRtl.X);
        Assert.Equal(0f, startRtl.Width);

        box.Buffer.UpdateCaret(4, 0, toLeft: false);
        var endLtr = Assert.Single(CollectSelectionRects(box));
        Assert.Equal(40f, endLtr.X);
        Assert.Equal(0f, endLtr.Width);

        box.Buffer.UpdateCaret(4, 0, toLeft: true);
        var endRtl = Assert.Single(CollectSelectionRects(box));
        Assert.Equal(40f, endRtl.X);
        Assert.Equal(0f, endRtl.Width);

        box.Buffer.UpdateCaret(0, 4, toLeft: false);
        var fullLtr = Assert.Single(CollectSelectionRects(box));
        Assert.Equal(0f, fullLtr.X);
        Assert.Equal(40f, fullLtr.Width);

        box.Buffer.ExtendCaretLeft();
        var shrunkLtr = Assert.Single(CollectSelectionRects(box));
        Assert.Equal(0f, shrunkLtr.X);
        Assert.Equal(30f, shrunkLtr.Width);

        box.Buffer.UpdateCaret(4, 4, toLeft: true);
        var fullRtl = Assert.Single(CollectSelectionRects(box));
        Assert.Equal(0f, fullRtl.X);
        Assert.Equal(40f, fullRtl.Width);

        box.Buffer.ExtendCaretRight();
        var shrunkRtl = Assert.Single(CollectSelectionRects(box));
        Assert.Equal(10f, shrunkRtl.X);
        Assert.Equal(30f, shrunkRtl.Width);

        var emptyBox = new TextBox(0f, 0f, 300f, 400f);

        emptyBox.Buffer.UpdateCaret(0, 0, toLeft: false);
        var emptyLtr = Assert.Single(CollectSelectionRects(emptyBox));
        Assert.Equal(0f, emptyLtr.X);
        Assert.Equal(0f, emptyLtr.Width);

        emptyBox.Buffer.UpdateCaret(0, 0, toLeft: true);
        var emptyRtl = Assert.Single(CollectSelectionRects(emptyBox));
        Assert.Equal(0f, emptyRtl.X);
        Assert.Equal(0f, emptyRtl.Width);
    }

    [Fact]
    public void UpdateCaret_OutOfRangeArguments_ThrowWithoutMutatingCaretOrUndoCoalescing()
    {
        var box = CreateFormattedBox("ABCD", 10f, 10f, 10f, 10f);

        AssertStartOutOfRange(box, -1, 0, toLeft: false);
        AssertStartOutOfRange(box, -1, 0, toLeft: true);
        AssertStartOutOfRange(box, 5, 0, toLeft: false);
        AssertStartOutOfRange(box, 5, 0, toLeft: true);
        AssertStartOutOfRange(box, int.MinValue, 0, toLeft: false);
        AssertStartOutOfRange(box, int.MaxValue, 0, toLeft: false);
        AssertStartOutOfRange(box, -1, -1, toLeft: false);

        AssertLengthOutOfRange(box, 2, -1, toLeft: false);
        AssertLengthOutOfRange(box, 2, -1, toLeft: true);
        AssertLengthOutOfRange(box, 2, int.MinValue, toLeft: false);
        AssertLengthOutOfRange(box, 2, int.MinValue, toLeft: true);
        AssertLengthOutOfRange(box, 2, 3, toLeft: false);
        AssertLengthOutOfRange(box, 4, 1, toLeft: false);
        AssertLengthOutOfRange(box, 2, 3, toLeft: true);
        AssertLengthOutOfRange(box, 0, 1, toLeft: true);
        AssertLengthOutOfRange(box, 0, int.MaxValue, toLeft: false);
        AssertLengthOutOfRange(box, 2, int.MaxValue, toLeft: false);
        AssertLengthOutOfRange(box, 4, int.MaxValue, toLeft: true);
        AssertLengthOutOfRange(box, 2, int.MaxValue, toLeft: true);

        var emptyStorage = new SourceBuffer();
        var empty = new TextManager(emptyStorage);
        AssertStartOutOfRange((emptyStorage, empty), -1, 0, toLeft: false);
        AssertStartOutOfRange((emptyStorage, empty), 1, 0, toLeft: false);
        AssertLengthOutOfRange((emptyStorage, empty), 0, 1, toLeft: false);
        AssertLengthOutOfRange((emptyStorage, empty), 0, 1, toLeft: true);
        AssertLengthOutOfRange((emptyStorage, empty), 0, -1, toLeft: false);
        AssertLengthOutOfRange((emptyStorage, empty), 0, int.MaxValue, toLeft: false);
        AssertLengthOutOfRange((emptyStorage, empty), 0, int.MinValue, toLeft: true);

        var preservedBox = CreateFormattedBox("AB", 10f, 10f);
        preservedBox.Buffer.UpdateCaret(1, 1, toLeft: false);
        Assert.Throws<ArgumentOutOfRangeException>(() => preservedBox.Buffer.UpdateCaret(99, 0, toLeft: false));
        Assert.Throws<ArgumentOutOfRangeException>(() => preservedBox.Buffer.UpdateCaret(1, -1, toLeft: true));
        var preservedRect = Assert.Single(CollectSelectionRects(preservedBox));
        Assert.Equal(10f, preservedRect.X);
        Assert.Equal(10f, preservedRect.Width);

        var coalescingStorage = new SourceBuffer();
        var coalescing = new TextManager(coalescingStorage);
        coalescing.Insert('A', DefaultTestFormat);
        Assert.Throws<ArgumentOutOfRangeException>(() => coalescing.UpdateCaret(-1, 0, toLeft: false));
        Assert.Throws<ArgumentOutOfRangeException>(() => coalescing.UpdateCaret(1, 1, toLeft: false));
        Assert.Throws<ArgumentOutOfRangeException>(() => coalescing.UpdateCaret(1, -1, toLeft: true));
        coalescing.Insert('B', DefaultTestFormat);

        Assert.Equal("AB", TextSerializer.Serialize(coalescingStorage));
        coalescing.Undo();
        Assert.Equal(string.Empty, TextSerializer.Serialize(coalescingStorage));

        static void AssertStartOutOfRange(object target, int start, int length, bool toLeft)
        {
            var ex = Assert.Throws<ArgumentOutOfRangeException>(() => InvokeUpdateCaret(target, start, length, toLeft));
            Assert.Equal("start", ex.ParamName);
        }

        static void AssertLengthOutOfRange(object target, int start, int length, bool toLeft)
        {
            var ex = Assert.Throws<ArgumentOutOfRangeException>(() => InvokeUpdateCaret(target, start, length, toLeft));
            Assert.Equal("length", ex.ParamName);
        }

        static void InvokeUpdateCaret(object target, int start, int length, bool toLeft)
        {
            switch (target)
            {
                case TextBox tb:
                    tb.Buffer.UpdateCaret(start, length, toLeft);
                    break;
                case ValueTuple<SourceBuffer, TextManager> pair:
                    pair.Item2.UpdateCaret(start, length, toLeft);
                    break;
            }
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
            var box = new TextBox(0f, 0f, width: 50f, height: 400f, initial, tree);
            box.Buffer.UpdateCaret(caretStart, deleteLength, toLeft: false, snapToGrapheme: false);

            if (insert.Length == 0)
            {
                box.Buffer.Delete();
            }
            else
            {
                box.Buffer.Insert(insert.AsSpan(), format);
            }

            Assert.Equal(expected, TextSerializer.Serialize(box.Content));
            AssertMatchesFreshBuild(box);

            box.Buffer.Undo();
            Assert.Equal(initial, TextSerializer.Serialize(box.Content));
            AssertMatchesFreshBuild(box);

            box.Buffer.Redo();
            Assert.Equal(expected, TextSerializer.Serialize(box.Content));
            AssertMatchesFreshBuild(box);
        }

        static void AssertMatchesFreshBuild(TextBox box)
        {
            var expectedText = TextSerializer.Serialize(box.Content);
            var freshTree = new FormatTree(new FormatPiece(new TestMeasurableFormat(charWidth: 10f), expectedText.Length));
            var fresh = new TextBox(0f, 0f, width: 50f, height: 400f, expectedText, freshTree);

            Assert.Equal(fresh.MeasureVisibleContentHeight(), box.MeasureVisibleContentHeight());
            for (var i = 0; i <= expectedText.Length; i++)
            {
                var actualRect = box.GetVisibleCharRect(i);
                var expectedRect = fresh.GetVisibleCharRect(i);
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
        var box = new TextBox(0f, 0f, width: 200f, height: 400f, initial, new FormatTree(new FormatPiece(format, initial.Length)));

        Assert.Equal(initial, TextSerializer.Serialize(box.Content));
        Assert.Equal(70f, box.GetVisibleCharRect(7).X);

        box.Buffer.UpdateCaret(1, 2, toLeft: false); // "\tB"
        var rects = CollectSelectionRects(box);
        var selRect = Assert.Single(rects);
        Assert.Equal(10f, selRect.X);
        Assert.Equal(20f, selRect.Width);

        box.Buffer.Insert("\t".AsSpan(), format);
        Assert.Equal("A\t\0C\u0085D", TextSerializer.Serialize(box.Content));

        box.Buffer.Undo();
        Assert.Equal(initial, TextSerializer.Serialize(box.Content));
    }

    [Fact]
    public void CaretProperty_OnTextManagerAndTextBox_TracksEditsSelectionsAndUndoRedo()
    {
        var format = new TestMeasurableFormat(charWidth: 10f);
        var box = new TextBox(0f, 0f, 200f, 100f, "ABCD", new FormatTree(new FormatPiece(format, 4)));

        Assert.Equal(new Caret(4, 0), box.Caret);

        // Pointer selection (right-to-left)
        box.UpdateCaret(35f, 5f, 12f, 5f);
        Assert.Equal(new Caret(3, -2), box.Caret);

        // Move + Undo + Redo preserve Caret state
        box.Buffer.Move(0);
        Assert.Equal(new Caret(2, -2), box.Caret);

        box.Buffer.Undo();
        Assert.Equal(new Caret(3, -2), box.Caret);

        box.Buffer.Redo();
        Assert.Equal(new Caret(2, -2), box.Caret);

        // Edit collapses Caret at post-insert index
        box.Buffer.Insert("Z".AsSpan(), format);
        Assert.Equal(new Caret(1, 0), box.Caret);
        Assert.Equal("ZAD", TextSerializer.Serialize(box.Content));

        // Standalone TextManager tracks Caret identically
        var storage = new SourceBuffer("ABCD", new FormatTree(new FormatPiece(format, 4)));
        var manager = new TextManager(storage);
        Assert.Equal(new Caret(4, 0), manager.Caret);
        manager.UpdateCaret(3, 2, toLeft: true);
        manager.Move(0);
        Assert.Equal(new Caret(2, -2), manager.Caret);
        manager.Undo();
        Assert.Equal(new Caret(3, -2), manager.Caret);
        manager.Redo();
        Assert.Equal(new Caret(2, -2), manager.Caret);
    }

    [Fact]
    public void MergedEdits_AndMoveFollowedByInsert_RestoreCaretAfterOnRedo()
    {
        var format = new TestMeasurableFormat(charWidth: 10f);
        var storage = new SourceBuffer();
        var manager = new TextManager(storage);

        // Merged Insert: "a" + "b" + "c" -> Undo to 0, Redo to 3
        manager.Insert('a', format);
        manager.Insert('b', format);
        manager.Insert('c', format);
        Assert.Equal(new Caret(3, 0), manager.Caret);
        manager.Undo();
        Assert.Equal(new Caret(0, 0), manager.Caret);
        Assert.Equal(string.Empty, TextSerializer.Serialize(storage));
        manager.Redo();
        Assert.Equal(new Caret(3, 0), manager.Caret);
        Assert.Equal("abc", TextSerializer.Serialize(storage));

        // Merged Backspace: remove 'c', then 'b' -> Undo to 3, Redo to 1
        manager.UpdateCaret(3, 0, toLeft: false);
        manager.Backspace();
        manager.Backspace();
        Assert.Equal(new Caret(1, 0), manager.Caret);
        Assert.Equal("a", TextSerializer.Serialize(storage));
        manager.Undo();
        Assert.Equal(new Caret(3, 0), manager.Caret);
        Assert.Equal("abc", TextSerializer.Serialize(storage));
        manager.Redo();
        Assert.Equal(new Caret(1, 0), manager.Caret);
        Assert.Equal("a", TextSerializer.Serialize(storage));

        // Merged Delete: from index 0, delete 'a', then 'b' -> Undo to 0, Redo to 0
        manager.UpdateCaret(0, 0, toLeft: false);
        manager.Insert("bc".AsSpan(), format); // "bca", caret at 2
        manager.UpdateCaret(0, 0, toLeft: false);
        manager.Delete();
        manager.Delete();
        Assert.Equal(new Caret(0, 0), manager.Caret);
        Assert.Equal("a", TextSerializer.Serialize(storage));
        manager.Undo();
        Assert.Equal(new Caret(0, 0), manager.Caret);
        Assert.Equal("bca", TextSerializer.Serialize(storage));
        manager.Redo();
        Assert.Equal(new Caret(0, 0), manager.Caret);
        Assert.Equal("a", TextSerializer.Serialize(storage));

        // Move followed by Insert does not coalesce
        manager.UpdateCaret(1, 0, toLeft: false);
        manager.Insert("XYZ".AsSpan(), format); // "aXYZ"
        manager.UpdateCaret(1, 2, toLeft: false); // select "XY"
        manager.Move(4); // "aZXY", caret is [2, 4)
        Assert.Equal(new Caret(2, 2), manager.Caret);
        manager.Insert("!".AsSpan(), format); // replaces "XY" -> "aZ!", caret at 3
        Assert.Equal(new Caret(3, 0), manager.Caret);
        Assert.Equal("aZ!", TextSerializer.Serialize(storage));

        manager.Undo();
        Assert.Equal(new Caret(2, 2), manager.Caret);
        Assert.Equal("aZXY", TextSerializer.Serialize(storage));

        manager.Undo();
        Assert.Equal(new Caret(1, 2), manager.Caret);
        Assert.Equal("aXYZ", TextSerializer.Serialize(storage));

        manager.Redo();
        Assert.Equal(new Caret(2, 2), manager.Caret);
        Assert.Equal("aZXY", TextSerializer.Serialize(storage));

        manager.Redo();
        Assert.Equal(new Caret(3, 0), manager.Caret);
        Assert.Equal("aZ!", TextSerializer.Serialize(storage));
    }
}
