using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Heracles.Editor;
using Heracles.Tests.Editor;
using Heracles.Whiteboard;
using static Heracles.Tests.Editor.EditorTestSupport;

namespace Heracles.Tests.Whiteboard;

/// <summary>
/// What a second reader of the whiteboard found that no test had: things a
/// mouse meets in its first minutes on a board. The Mac's
/// WhiteboardSecondReadingTests.swift.
/// </summary>
public sealed class WhiteboardSecondReadingTests
{
    private const ModifierKeys Free = ModifierKeys.Control;

    private static Rect StoredFrame(BoardHarness harness, string id) =>
        harness.Kind(id) is BoardKind.Card card ? card.Frame : Rect.Empty;

    // Colour

    [Fact]
    public void AColourChosenWithNothingSelectedIsForWhatIsMadeNext() => Sta.Run(() =>
    {
        var harness = new BoardHarness(Things.Shape("s", new Rect(0, 0, 100, 100)));
        var before = harness.Board.Document;
        harness.Board.Tool = BoardTool.Pen;
        // The pen's colour is chosen before it draws.
        Assert.True(harness.Board.CanPerform(BoardCommand.Color(BoardColor.Red)));
        harness.Board.Perform(BoardCommand.Color(BoardColor.Red));
        Assert.Equal(BoardColor.Red, harness.Board.Color);
        // Nothing on the board is changed, and choosing it is no step.
        Assert.Equal(before, harness.Board.Document);
        Assert.False(harness.Board.CanUndo);
        harness.Drag(new Point(300, 300), new Point(400, 340));
        Assert.Equal(BoardColor.Red, Assert.IsType<BoardKind.Ink>(harness.Board.Document.Items[^1].Kind).Color);
        // With the sticky note in hand, the colour is the next sticky's, and not the pen's.
        harness.Board.Tool = BoardTool.Sticky;
        harness.Board.Perform(BoardCommand.Color(BoardColor.Green));
        Assert.Equal(BoardColor.Green, harness.Board.StickyColor);
        Assert.Equal(BoardColor.Red, harness.Board.Color);
        // No colour is for a card that is there.
        Assert.False(harness.Board.CanPerform(BoardCommand.Color(null)));
    });

    // A card's sides

    [Fact]
    public void ACardWidenedByItsSideIsStillAsTallAsItsTextAndNoTaller() => Sta.Run(() =>
    {
        var words = string.Concat(Enumerable.Repeat("Book the ferry at nine and pack the lantern. ", 8));
        var harness = new BoardHarness(MoreThings.Card("card", 0, 0, words, width: 200));
        harness.Click(harness.Middle("card"));
        var before = harness.Frame("card");
        Assert.Equal(0, StoredFrame(harness, "card").Height);
        // Its right side, dragged 400 to the right. Control, so that nothing catches it.
        harness.Drag(new Point(before.Right, before.Y + before.Height / 2), new Point(before.Right + 400, before.Y + before.Height / 2), Free);
        Assert.Equal(600, StoredFrame(harness, "card").Width);
        // A side sets the width, and the least height is as it was.
        Assert.Equal(0, StoredFrame(harness, "card").Height);
        // Wider, its text takes fewer lines and the card is shorter.
        Assert.True(harness.Frame("card").Height < before.Height, $"{before.Height} then {harness.Frame("card").Height}");
        // Its left side too.
        var wide = harness.Frame("card");
        harness.Drag(new Point(wide.Left, wide.Y + wide.Height / 2), new Point(wide.Left + 100, wide.Y + wide.Height / 2), Free);
        Assert.Equal(500, StoredFrame(harness, "card").Width);
        Assert.Equal(0, StoredFrame(harness, "card").Height);
        // Its bottom still sets the least it may be.
        var now = harness.Frame("card");
        harness.Drag(new Point(now.X + now.Width / 2, now.Bottom), new Point(now.X + now.Width / 2, now.Bottom + 200), Free);
        Assert.Equal(now.Height + 200, StoredFrame(harness, "card").Height);
    });

    // A click in the card being typed in

    [Fact]
    public void AClickInTheEmptyPartOfTheCardBeingTypedInGoesOnTyping() => Sta.Run(() =>
    {
        var paragraph = JsonValue.Parse("""{"type":"paragraph","attrs":{"blockId":"p"},"content":[{"type":"text","text":"Ferry"}]}""")!;
        var harness = new BoardHarness(
            new BoardItem("sticky", new BoardKind.Card(new Rect(0, 0, 200, 200), BoardColor.Yellow, [paragraph])),
            Things.Shape("s", new Rect(400, 0, 100, 100)));
        harness.Board.BeginEditing("sticky");
        harness.Typing.Type("!");
        // The caret is put at the start, so that where the click leaves it can be told.
        harness.Card("sticky").Editor.Select(EditorSelection.Caret("p", 0));
        // In the card, well below its one line of text.
        harness.Click(new Point(100, 150));
        // The typing goes on, with the keyboard still in the card.
        Assert.Equal("sticky", harness.Board.EditingCard);
        Assert.NotNull(harness.Typing.Focused);
        harness.Typing.Type("?");
        // After the last of its text.
        Assert.Equal("Ferry!?", harness.Words("sticky"));
        Assert.Equal(["sticky"], harness.Board.Selection);
        // A click anywhere else still ends it.
        harness.Click(new Point(300, 500));
        Assert.Null(harness.Board.EditingCard);
    });

    // Redo

    [Fact]
    public void WhatIsTypedInACardEndsWhatCouldBeRedone() => Sta.Run(() =>
    {
        var harness = new BoardHarness(Things.Shape("shape", new Rect(0, 300, 100, 100)), MoreThings.Card("card", 0, 0, "Book the ferry"));
        harness.Board.Change(board => board.Move(["shape"], new Vector(50, 0)));
        harness.Board.Undo();
        Assert.True(harness.Board.CanRedo);
        harness.Board.BeginEditing("card");
        // Going into a card changes nothing.
        Assert.True(harness.Board.CanRedo);
        harness.Typing.Type(" at nine");
        // Typing is a change, and what was undone before it is gone: so Edit, Redo is not offered.
        Assert.False(harness.Board.CanRedo);
        Assert.False(harness.Card("card").Editor.CanRedoAnywhere);
        // And the key takes nothing away.
        harness.Typing.Press(Key.Y, ModifierKeys.Control);
        Assert.Equal("Book the ferry at nine", harness.Words("card"));
        Assert.Equal(0, harness.Frame("shape").Left);
        // Undo still takes the typing back, however many presses its letters are.
        for (var press = 0; press < 12 && harness.Words("card") != "Book the ferry"; press++) harness.Typing.Press(Key.Z, ModifierKeys.Control);
        Assert.Equal("Book the ferry", harness.Words("card"));
        Assert.Equal(0, harness.Frame("shape").Left);
    });

    // Between a page and a board

    private const string Friday =
        """{"type":"doc","content":[{"type":"heading","attrs":{"blockId":"h","level":2},"content":[{"type":"text","text":"Friday"}]},{"type":"taskList","content":[{"type":"taskItem","attrs":{"blockId":"t","checked":true},"content":[{"type":"paragraph","attrs":{"blockId":"p"},"content":[{"type":"text","text":"Book the ferry"}]}]}]}]}""";

    [Fact]
    public void BlocksCopiedFromAPageArePastedOnABoardAsTheBlocksTheyAre() => Sta.Run(() =>
    {
        var page = new BlockEditorController();
        page.Load(Friday);
        page.SelectAllBlocks();
        var copied = page.CopySelection();
        Assert.NotNull(copied);
        var harness = new BoardHarness(Things.Shape("s", new Rect(0, 0, 100, 100)));
        harness.Clipboard.Put(copied);
        Assert.True(harness.Board.CanPerform(BoardCommand.Paste));
        harness.Board.Perform(BoardCommand.Paste);
        var made = harness.Board.Document.Items[^1];
        var card = Assert.IsType<BoardKind.Card>(made.Kind);
        // A heading and a checklist, not lines of Markdown.
        Assert.Equal(["heading", "taskList"], card.Blocks.Select(block => block["type"]?.StringValue));
        var text = BoardDocument.PlainText(card.Blocks);
        Assert.Contains("Friday", text);
        Assert.Contains("Book the ferry", text);
        Assert.DoesNotContain("#", text);
        Assert.DoesNotContain("[x]", text);
        // And its editor shows them as what they are.
        Assert.Equal(BlockKind.Heading, harness.Card(made.Id).Editor.Document.Blocks[0].Kind);
    });

    [Fact]
    public void ACardCopiedOnABoardIsPastedInAPageAsItsBlocks() => Sta.Run(() =>
    {
        var harness = new BoardHarness(
            new BoardItem("card", new BoardKind.Card(new Rect(0, 0, 320, 0), null, BoardDocument.BlocksOfCardDocument(Friday))),
            Things.Shape("s", new Rect(0, 300, 100, 100)));
        harness.Board.Select(["card", "s"]);
        harness.Board.Perform(BoardCommand.Copy);
        var page = new EditorHarness(P("first"));
        page.Caret("first", 0);
        Assert.True(page.Editor.CanPaste(harness.Clipboard.Read()));
        Assert.True(page.Editor.Paste(harness.Clipboard.Read()));
        // Its heading is a heading in the page.
        Assert.Contains(page.Editor.Document.Blocks, block => block.Kind == BlockKind.Heading && block.Text.String == "Friday");
        // A shape alone is nothing a page takes.
        harness.Board.Select(["s"]);
        harness.Board.Perform(BoardCommand.Copy);
        Assert.False(page.Editor.CanPaste(harness.Clipboard.Read()));
        // And back on a board, a copy of a board's things is still those things.
        harness.Board.Select(["card", "s"]);
        harness.Board.Perform(BoardCommand.Copy);
        harness.Board.Perform(BoardCommand.Paste);
        // A card and a shape, not one card of words.
        Assert.Equal(4, harness.Board.Document.Items.Length);
    });
}

/// <summary>
/// An editor set up for a card, its page inside a card 320 wide, on a
/// canvas that can be magnified, under a panel that is not, in no window.
/// </summary>
internal sealed class CardEditorHarness
{
    public BlockEditorController Editor { get; } = new(BlockIds.Sequential(), EditorSetting.Card);

    public Grid Root { get; } = new();

    /// <summary>Stands for a board's canvas.</summary>
    public Canvas Board { get; } = new();

    public Border Card { get; } = new() { Width = 320 };

    /// <summary>Lies over the canvas and is not magnified with it.</summary>
    public Canvas Floating { get; } = new();

    public int Escapes { get; private set; }

    public bool TakesEscape { get; set; } = true;

    public int OuterUndos { get; private set; }

    public int OuterRedos { get; private set; }

    public bool OuterCanUndo { get; set; }

    public EditorHarness Typing { get; }

    public CardEditorHarness(params Block[] blocks)
    {
        Card.Child = Editor.Page;
        Canvas.SetLeft(Card, 100);
        Canvas.SetTop(Card, 100);
        Board.Children.Add(Card);
        Root.Children.Add(Board);
        Root.Children.Add(Floating);
        Editor.OnEscape = () =>
        {
            Escapes++;
            return TakesEscape;
        };
        Editor.OuterUndo = new OuterUndo(() => OuterCanUndo, () => OuterUndos++, () => false, () => OuterRedos++);
        Editor.Load(new EditorDocument(blocks).Json);
        Typing = new EditorHarness(Editor);
        Layout();
    }

    public void Layout()
    {
        Views.Layout(Root, 900, 700);
        Views.Pump();
        Root.UpdateLayout();
    }

    /// <summary>Show the canvas, and the card on it, this many times its size.</summary>
    public void Magnify(double by)
    {
        Board.RenderTransform = new ScaleTransform(by, by);
        Layout();
    }

    public double PageHeight => Editor.Page.DesiredSize.Height;
}

/// <summary>
/// An editor in a card: as tall as its text, with narrow margins and no
/// handle, its slash menu shown by whoever holds the card, and Escape and
/// Undo handed on. The Mac's EditorCardSettingTests.swift.
/// </summary>
public sealed class EditorCardSettingTests
{
    [Fact]
    public void ACardsPageIsAsTallAsItsTextAndNoTaller() => Sta.Run(() =>
    {
        var one = new CardEditorHarness(P("a", "Pack the lantern"));
        Assert.Same(one.Card, VisualTreeHelper.GetParent(one.Editor.Page));
        Assert.Equal(320, one.Editor.Page.RenderSize.Width);
        // A line and its margins, though the pane is 700 tall.
        Assert.True(one.PageHeight < 60, one.PageHeight.ToString());
        Assert.True(one.PageHeight > 24);
        // Whoever holds the page is as tall as it.
        Assert.Equal(one.PageHeight, one.Card.RenderSize.Height);

        var three = new CardEditorHarness(P("a", "One"), P("b", "Two"), P("c", "Three"));
        Assert.True(three.PageHeight > one.PageHeight + 30);
        // A line that wraps makes it taller too.
        var wrapped = new CardEditorHarness(P("a", string.Concat(Enumerable.Repeat("ferry times and tides ", 12))));
        Assert.True(wrapped.PageHeight > one.PageHeight + 30);
    });

    [Fact]
    public void ACardsTextRunsFromTwelveInToTwelveFromTheOtherSide() => Sta.Run(() =>
    {
        var harness = new CardEditorHarness(P("a", "Pack the lantern"));
        var text = harness.Editor.Page.FrameOf("a");
        Assert.NotNull(text);
        Assert.Equal(12, text.Value.Left);
        Assert.Equal(296, text.Value.Width);
        // And twelve from the top, and from the bottom.
        Assert.Equal(12, text.Value.Top);
        Assert.Equal(text.Value.Bottom + 12, harness.PageHeight);
        Assert.Equal(BoardLayout.CardPadding, BlockEditorView.CardMargin);
    });

    [Fact]
    public void APagesPageIsAsItWas() => Sta.Run(() =>
    {
        var harness = new EditorHarness(P("a", "Pack the lantern"));
        harness.Layout(900);
        Assert.Equal(EditorSetting.Page, harness.Editor.Setting);
        Assert.Same(harness.Page, harness.Editor.ScrollView.Content);
        var text = harness.Frame("a");
        // A column in the middle of what the pane shows, with room beside it.
        Assert.Equal(EditorTheme.ContentWidth, text.Width);
        Assert.Equal(Math.Round((900 - EditorTheme.ContentWidth) / 2), text.Left);
        Assert.True(text.Left >= EditorTheme.Gutter);
        // Never shorter than its pane.
        Assert.True(harness.Page.RenderSize.Height >= 600);
    });

    [Fact]
    public void ItIsTypedInAtHalfSizeTrueSizeAndTwice() => Sta.Run(() =>
    {
        var harness = new CardEditorHarness(P("a", "Ferry"));
        var height = harness.PageHeight;
        var expected = "Ferry";
        foreach (var zoom in new[] { 0.5, 1, 2 })
        {
            harness.Magnify(zoom);
            harness.Editor.Select(EditorSelection.Caret("a", expected.Length));
            Assert.Equal("a", harness.Typing.Focused?.BlockId);
            harness.Typing.Type("x");
            expected += "x";
            Assert.Equal(expected, harness.Editor.Document.Block("a")?.Text.String);
            harness.Layout();
            // Its height in its own measure does not change with the zoom.
            Assert.Equal(height, harness.PageHeight);
            Assert.Equal(320, harness.Editor.Page.RenderSize.Width);
        }
    });

    [Fact]
    public void TheHandleDoesNotShowInACard() => Sta.Run(() =>
    {
        var harness = new CardEditorHarness(P("a", "Pack the lantern"));
        var frame = harness.Editor.Page.FrameOf("a")!.Value;
        harness.Editor.Page.ShowHandle(new Point(frame.X + frame.Width / 2, frame.Y + frame.Height / 2));
        Assert.Null(harness.Editor.Page.HandleBlock);
        // In a page it does.
        var page = new EditorHarness(P("a", "Pack the lantern"));
        var inPage = page.Frame("a");
        page.Page.ShowHandle(new Point(inPage.X + inPage.Width / 2, inPage.Y + inPage.Height / 2));
        Assert.Equal("a", page.Page.HandleBlock);
    });

    [Fact]
    public void TheSlashMenuIsPutWhereItIsToldAndNotInThePage() => Sta.Run(() =>
    {
        var harness = new CardEditorHarness(P("a"));
        harness.Editor.FloatingHost = () => harness.Floating;
        harness.Magnify(2);
        harness.Editor.Select(EditorSelection.Caret("a", 0));
        harness.Typing.Type("/");
        harness.Layout();
        var menu = harness.Editor.Page.SlashMenu;
        Assert.Equal(Visibility.Visible, menu.Visibility);
        Assert.Same(harness.Floating, VisualTreeHelper.GetParent(menu));
        // All of it can be seen and clicked, at its own size, whatever the zoom.
        var frame = new Rect(Canvas.GetLeft(menu), Canvas.GetTop(menu), menu.Width, menu.Height);
        Assert.True(new Rect(0, 0, 900, 700).Contains(frame), frame.ToString());
        Assert.Equal(menu.FittingSize.Width, menu.Width);
        // Under the caret, in the host's own measure: the card is at (100, 100), twice its size.
        var box = harness.Typing.Focused!;
        var line = box.TransformToAncestor(harness.Root).TransformBounds(new Rect(box.RenderSize));
        Assert.True(frame.Top >= line.Bottom - 1, $"{frame} under {line}");
        Assert.True(frame.Top < line.Bottom + 20);
        Assert.True(Math.Abs(frame.Left - line.Left) < 40);
        // The text box reaches five past its text on each side, as every text box of the editor does.
        Assert.Equal((100 + 12 - 5) * 2, line.Left, 1);

        // With nowhere told, it is in the page as it always was.
        var plain = new EditorHarness(P("a"));
        plain.Caret("a", 0);
        plain.Type("/");
        Assert.Same(plain.Page, VisualTreeHelper.GetParent(plain.Page.SlashMenu));
        Assert.Equal(Visibility.Visible, plain.Page.SlashMenu.Visibility);
    });

    [Fact]
    public void TheSlashMenuLeavesWithItsCardAndWhenItCloses() => Sta.Run(() =>
    {
        var harness = new CardEditorHarness(P("a"));
        harness.Editor.FloatingHost = () => harness.Floating;
        harness.Editor.Select(EditorSelection.Caret("a", 0));
        harness.Typing.Type("/");
        Assert.Single(harness.Floating.Children);
        // Closed, nothing of it is left over the canvas.
        harness.Typing.Press(Key.Escape);
        Assert.Empty(harness.Floating.Children);
        Assert.Same(harness.Editor.Page, VisualTreeHelper.GetParent(harness.Editor.Page.SlashMenu));
        // Nor of a card that is gone.
        var gone = new CardEditorHarness(P("a"));
        gone.Editor.FloatingHost = () => gone.Floating;
        gone.Editor.Select(EditorSelection.Caret("a", 0));
        gone.Typing.Type("/");
        Assert.Single(gone.Floating.Children);
        gone.Card.Child = null;
        Assert.Empty(gone.Floating.Children);
    });

    [Fact]
    public void EscapeIsOfferedAfterTheSlashMenuAndBeforeTheBlock() => Sta.Run(() =>
    {
        var harness = new CardEditorHarness(P("a"));
        harness.Editor.Select(EditorSelection.Caret("a", 0));
        harness.Typing.Type("/");
        Assert.Equal(Visibility.Visible, harness.Editor.Page.SlashMenu.Visibility);
        // The first Escape closes the menu.
        harness.Typing.Press(Key.Escape);
        Assert.NotEqual(Visibility.Visible, harness.Editor.Page.SlashMenu.Visibility);
        Assert.Equal(0, harness.Escapes);

        // The second is offered to whoever holds the card, who took it: so the block is not selected.
        harness.Typing.Press(Key.Escape);
        Assert.Equal(1, harness.Escapes);
        Assert.Equal(EditorSelection.Caret("a", 1), harness.Editor.Selection);

        // Not taken, it does what it does in a page.
        harness.TakesEscape = false;
        harness.Typing.Press(Key.Escape);
        Assert.Equal(2, harness.Escapes);
        Assert.Equal(EditorSelection.Blocks(["a"]), harness.Editor.Selection);
    });

    [Fact]
    public void UndoGoesOutwardWhenTheCardHasNoneOfItsOwn() => Sta.Run(() =>
    {
        var harness = new CardEditorHarness(P("a", "Ferry"));
        harness.Editor.Select(EditorSelection.Caret("a", 5));
        // Nothing to undo anywhere, then nothing in the card and something outside it.
        Assert.False(harness.Editor.CanUndoAnywhere);
        harness.OuterCanUndo = true;
        Assert.True(harness.Editor.CanUndoAnywhere);
        harness.Typing.Press(Key.Z, ModifierKeys.Control);
        Assert.Equal(1, harness.OuterUndos);

        harness.Typing.Type("x");
        Assert.Equal("Ferryx", harness.Editor.Document.Block("a")?.Text.String);
        // What was typed in the card is undone first, and then it goes outward again.
        harness.Typing.Press(Key.Z, ModifierKeys.Control);
        Assert.Equal("Ferry", harness.Editor.Document.Block("a")?.Text.String);
        Assert.Equal(1, harness.OuterUndos);
        harness.Typing.Press(Key.Z, ModifierKeys.Control);
        Assert.Equal(2, harness.OuterUndos);
        // Redo comes back the same way: the card's own first.
        harness.Typing.Press(Key.Y, ModifierKeys.Control);
        Assert.Equal("Ferryx", harness.Editor.Document.Block("a")?.Text.String);
        Assert.Equal(0, harness.OuterRedos);
        harness.Typing.Press(Key.Y, ModifierKeys.Control);
        Assert.Equal(1, harness.OuterRedos);
    });

    [Fact]
    public void AClickUnderACardsTextPutsTheCaretAfterItAndAddsNoLine() => Sta.Run(() =>
    {
        var harness = new CardEditorHarness(P("a", "Ferry"));
        harness.Editor.CaretAtEnd();
        Assert.Equal(EditorSelection.Caret("a", 5), harness.Editor.Selection);
        Assert.Single(harness.Editor.Document.Blocks);
        // A page's own way to its end begins a new line to write on.
        var page = new EditorHarness(P("a", "Ferry"));
        page.Editor.FocusEnd();
        Assert.Equal(2, page.Editor.Document.Blocks.Count);
    });

    [Fact]
    public void ATableInACardShowsAllItsCells() => Sta.Run(() =>
    {
        // A card's page is not scrolled, so nothing tells a table which of
        // its cells have come into sight: it has a view for each.
        var rows = Enumerable.Range(0, 40).Select(row => new[] { $"r{row}", "x" }).ToArray();
        var harness = new CardEditorHarness(Table("t", rows));
        var table = Assert.IsType<TableBlockView>(harness.Editor.Page.BlockViewFor("t"));
        Assert.Equal(80, table.CellsShown);
    });

    [Fact]
    public void APageEditorHasNoOuterUndoAndAsksNobodyAboutEscape() => Sta.Run(() =>
    {
        var harness = new EditorHarness(P("a", "Ferry"));
        harness.Caret("a", 5);
        harness.Press(Key.Escape);
        Assert.Equal(EditorSelection.Blocks(["a"]), harness.Editor.Selection);
        harness.Editor.Undo();
        Assert.Equal("Ferry", harness.Editor.Document.Block("a")?.Text.String);
        Assert.Null(harness.Editor.OuterUndo);
        Assert.Null(harness.Editor.OnEscape);
        Assert.Null(harness.Editor.FloatingHost);
    });
}
