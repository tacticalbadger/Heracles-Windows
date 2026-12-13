using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using Heracles.Editor;
using Heracles.Tests.Editor;
using Heracles.Whiteboard;

namespace Heracles.Tests.Whiteboard;

/// <summary>
/// Typing in a card: the Mac's WhiteboardCardTests.swift. The views are in
/// no window, so where the Mac's tests ask which view has the keyboard,
/// these ask which card the board says is being typed in, and where its
/// editor says the caret is.
/// </summary>
public sealed class WhiteboardCardTests
{
    private const string Bare = """{"type":"doc"}""";

    private static BoardHarness Board() => new(
        Things.Shape("shape", new Rect(0, 300, 100, 100)),
        MoreThings.Card("card", 0, 0, "Book the ferry"),
        MoreThings.Card("other", 400, 0, "Pack the lantern"),
        Things.Arrow("arrow", BoardEnd.On("card"), BoardEnd.At(160, 900)));

    private static string[] Selected(BoardHarness harness) => [.. harness.Board.Selection.Order()];

    private static bool IsIn(DependencyObject? what, DependencyObject within)
    {
        for (var at = what; at is not null; at = VisualTreeHelper.GetParent(at))
        {
            if (ReferenceEquals(at, within)) return true;
        }
        return false;
    }

    [Fact]
    public void ADoubleClickOnACardPutsTheKeyboardInItsText() => Sta.Run(() =>
    {
        var harness = Board();
        var inCard = harness.OnScreen(new Point(60, 24));
        // Until then the surface answers for the card.
        Assert.Same(harness.Board.Surface, harness.Front(inCard));

        harness.Click(new Point(60, 24), clicks: 2);
        Assert.Equal("card", harness.Board.EditingCard);
        Assert.Equal(["card"], Selected(harness));
        var card = harness.Card("card");
        Assert.NotNull(card.Editor.FocusedText);
        Assert.True(IsIn(card.Editor.FocusedText, card));
        Assert.True(card.Editor.IsEditable);
        Assert.False(harness.Card("other").Editor.IsEditable);
        // The caret is at the end of the line that was clicked.
        Assert.Equal(EditorSelection.Caret("card-p", 14), card.Editor.Selection);
        // And a click in the card now lands in its text.
        var hit = harness.Front(inCard);
        Assert.NotSame(harness.Board.Surface, hit);
        Assert.True(IsIn(hit, card));
        Assert.Same(harness.Board.Surface, harness.Front(harness.OnScreen(harness.Middle("other"))));
    });

    [Fact]
    public void EnterWithOneCardSelectedPutsTheCaretAtItsEnd() => Sta.Run(() =>
    {
        var harness = Board();
        harness.Board.Select(["card"]);
        Assert.True(harness.Board.KeyDown(Key.Enter));
        Assert.Equal("card", harness.Board.EditingCard);
        Assert.Equal(EditorSelection.Caret("card-p", 14), harness.Card("card").Editor.Selection);
        // Not with a shape selected, or two cards.
        harness.Board.EndEditingIfNeeded();
        harness.Board.Select(["shape"]);
        Assert.False(harness.Board.KeyDown(Key.Enter));
        harness.Board.Select(["card", "other"]);
        Assert.False(harness.Board.KeyDown(Key.Enter));
        Assert.Null(harness.Board.EditingCard);
    });

    [Fact]
    public void WhatIsTypedIsInTheBoardsJsonAndTheHostIsTold() => Sta.Run(() =>
    {
        var harness = Board();
        harness.Board.BeginEditing("card");
        var before = harness.Changes;
        harness.Typing.Type(" at nine");
        Assert.Equal("Book the ferry at nine", harness.Words("card"));
        Assert.Contains("Book the ferry at nine", harness.Board.Json);
        Assert.True(harness.Changes > before);
    });

    [Fact]
    public void EscapeEndsTheTypingAndLeavesTheCardSelected() => Sta.Run(() =>
    {
        var harness = Board();
        harness.Board.BeginEditing("card");
        harness.Typing.Press(Key.Escape);
        Assert.Null(harness.Board.EditingCard);
        Assert.Equal(["card"], Selected(harness));
        Assert.False(harness.Card("card").Editor.IsEditable);
        Assert.Null(harness.Card("card").Editor.FocusedText);
        Assert.False(harness.Card("card").IsHitTestVisible);
        // And Escape again lets go of the card, as it does of anything selected.
        harness.Board.KeyDown(Key.Escape);
        Assert.Empty(harness.Board.Selection);
    });

    [Fact]
    public void AClickElsewhereEndsTheTypingToo() => Sta.Run(() =>
    {
        var harness = Board();
        harness.Board.BeginEditing("card");
        harness.Typing.Type("!");
        harness.Click(harness.Middle("shape"));
        Assert.Null(harness.Board.EditingCard);
        Assert.Equal(["shape"], Selected(harness));
        Assert.Equal("Book the ferry!", harness.Words("card"));
        // Beginning on another card ends the first.
        harness.Board.BeginEditing("card");
        harness.Board.BeginEditing("other");
        Assert.Equal("other", harness.Board.EditingCard);
        Assert.False(harness.Card("card").Editor.IsEditable);
        Assert.True(IsIn(harness.Card("other").Editor.FocusedText, harness.Card("other")));
        Assert.Null(harness.Card("card").Editor.FocusedText);
    });

    [Fact]
    public void AClickInTheCardBeingTypedInWhereItHasNoTextGoesOnTyping() => Sta.Run(() =>
    {
        var harness = new BoardHarness(Things.Card("sticky", 0, 0, width: 200, least: 200, color: BoardColor.Yellow));
        harness.Board.BeginEditing("sticky");
        harness.Typing.Type("One");
        // Well below its one line, in the card.
        harness.Click(new Point(100, 170));
        Assert.Equal("sticky", harness.Board.EditingCard);
        harness.Typing.Type(" more");
        Assert.Equal("One more", harness.Words("sticky"));
    });

    [Fact]
    public void AllThatWasTypedIsOneStepOfTheBoardsOnceTheCaretHasLeft() => Sta.Run(() =>
    {
        var harness = Board();
        Assert.False(harness.Board.CanUndo);
        harness.Board.BeginEditing("card");
        harness.Typing.Type(" at nine");
        harness.Typing.Press(Key.Enter);
        harness.Typing.Type("Car and two adults");
        harness.Typing.Press(Key.Escape);
        Assert.Equal("Book the ferry at nine\nCar and two adults", harness.Words("card"));
        Assert.True(harness.Board.CanUndo);

        // One step takes all of it back, and the card shows it.
        harness.Board.Undo();
        Assert.Equal("Book the ferry", harness.Words("card"));
        Assert.Equal(["Book the ferry"], harness.Card("card").Editor.Document.Blocks.Select(block => block.Text.String));
        Assert.False(harness.Board.CanUndo);
        harness.Board.Redo();
        Assert.Equal("Book the ferry at nine\nCar and two adults", harness.Words("card"));
        Assert.Equal(2, harness.Card("card").Editor.Document.Blocks.Count);
    });

    [Fact]
    public void LeavingACardWithNothingTypedIsNoStep() => Sta.Run(() =>
    {
        var harness = Board();
        harness.Board.BeginEditing("card");
        harness.Typing.Press(Key.Escape);
        harness.Board.BeginEditing("other");
        harness.Click(new Point(700, 700));
        Assert.False(harness.Board.CanUndo);
        Assert.Equal(0, harness.Changes);
    });

    [Fact]
    public void ControlZInACardUndoesTheTypingAndThenTheBoard() => Sta.Run(() =>
    {
        var harness = Board();
        harness.Board.Select(["card"]);
        harness.Board.Change(board => board.Move(["card"], new Vector(0, 100)));
        harness.Board.BeginEditing("card");
        harness.Typing.Type("!");
        Assert.Equal("Book the ferry!", harness.Words("card"));
        // First what was typed in the card.
        harness.Typing.Press(Key.Z, ModifierKeys.Control);
        Assert.Equal("Book the ferry", harness.Words("card"));
        Assert.Equal(100, harness.Frame("card").Top);
        // Then the board's step before, and the card is still being typed in.
        harness.Typing.Press(Key.Z, ModifierKeys.Control);
        Assert.Equal(0, harness.Frame("card").Top);
        Assert.Equal("card", harness.Board.EditingCard);
        Assert.NotNull(harness.Card("card").Editor.FocusedText);
        harness.Typing.Press(Key.Y, ModifierKeys.Control);
        Assert.True(harness.Frame("card").Top == 100 || harness.Words("card") == "Book the ferry!");
    });

    [Fact]
    public void ALetterTypedInACardDoesNotChangeTheTool() => Sta.Run(() =>
    {
        var harness = Board();
        harness.Board.BeginEditing("card");
        harness.Typing.Type("pvcs");
        Assert.Equal(BoardTool.Select, harness.Board.Tool);
        Assert.Equal("Book the ferrypvcs", harness.Words("card"));
        Assert.Equal(4, harness.Board.Document.Items.Length);
    });

    [Fact]
    public void DeleteInACardDeletesTextAndNotTheCard() => Sta.Run(() =>
    {
        var harness = Board();
        harness.Board.BeginEditing("card");
        harness.Typing.Press(Key.Back);
        harness.Typing.Press(Key.Back);
        Assert.Equal("Book the fer", harness.Words("card"));
        Assert.NotNull(harness.Board.Document.Item("card"));
        // The arrow keys move the caret, not the card.
        harness.Typing.Press(Key.Left);
        Assert.Equal(new Point(0, 0), harness.Frame("card").TopLeft);
        // And Select All takes the card's text, not the board's things.
        harness.Typing.Press(Key.A, ModifierKeys.Control);
        Assert.Equal(["card"], Selected(harness));
    });

    [Fact]
    public void TheCardGrowsAsItIsTypedInAndItsArrowFollows() => Sta.Run(() =>
    {
        var harness = Board();
        var before = harness.Frame("card").Height;
        var end = harness.Board.Document.EndsOfArrow("arrow", harness.Board.Layout)!.Value.From;
        harness.Board.BeginEditing("card");
        for (var line = 0; line < 5; line++) harness.Typing.Press(Key.Enter);
        harness.Settle();
        Assert.True(harness.Frame("card").Height > before + 80, $"{before} then {harness.Frame("card").Height}");
        Assert.Equal(harness.Frame("card").Height, harness.Card("card").Frame.Height);
        Assert.Equal(harness.Frame("card").Height, harness.Card("card").RenderSize.Height);
        var after = harness.Board.Document.EndsOfArrow("arrow", harness.Board.Layout)!.Value.From;
        Assert.True(after.Y > end.Y + 80);
    });

    [Fact]
    public void ACardWithNoTextKeepsItsLeastHeight() => Sta.Run(() =>
    {
        var harness = new BoardHarness(Things.Card("sticky", 0, 0, least: 200, color: BoardColor.Yellow));
        harness.Board.BeginEditing("sticky");
        harness.Typing.Type("x");
        harness.Settle();
        Assert.Equal(200, harness.Frame("sticky").Height);
        Assert.Equal(200, harness.Card("sticky").Frame.Height);
        Assert.Equal("x", harness.Words("sticky"));
    });

    [Fact]
    public void TheSlashMenuIsAboveTheCanvasAndNotMagnified() => Sta.Run(() =>
    {
        var harness = new BoardHarness(Things.Card("card", 0, 0));
        harness.Board.ZoomTo(2, null);
        harness.Board.Center(new Point(160, 20));
        harness.Board.BeginEditing("card");
        harness.Typing.Type("/");
        harness.Settle();
        var menu = harness.Card("card").Editor.Page.SlashMenu;
        var floating = harness.Board.Surface.Floating;
        Assert.Equal(Visibility.Visible, menu.Visibility);
        Assert.Same(floating, VisualTreeHelper.GetParent(menu));
        // At its own size, whatever the zoom, and within the pane.
        Assert.Equal(menu.FittingSize.Width, menu.Width);
        Assert.Equal(menu.FittingSize.Width, menu.RenderSize.Width, 1);
        var corner = menu.TranslatePoint(new Point(0, 0), harness.Board.Surface);
        Assert.True(new Rect(0, 0, 900, 700).Contains(new Rect(corner, menu.RenderSize)), $"{corner} {menu.RenderSize}");
        // A click on it is the menu's, not the board's.
        var hit = harness.Front(new Point(corner.X + menu.RenderSize.Width / 2, corner.Y + menu.RenderSize.Height / 2));
        Assert.NotNull(hit);
        Assert.NotSame(harness.Board.Surface, hit);
        Assert.True(IsIn(hit, menu));
        // Escape closes the menu first, and the typing goes on.
        harness.Typing.Press(Key.Escape);
        Assert.NotEqual(Visibility.Visible, menu.Visibility);
        Assert.Equal("card", harness.Board.EditingCard);
        harness.Typing.Press(Key.Escape);
        Assert.Null(harness.Board.EditingCard);
    });

    [Fact]
    public void ACardMadeByTheToolIsTypedInAtOnce() => Sta.Run(() =>
    {
        var harness = new BoardHarness(Bare);
        harness.Board.Tool = BoardTool.Card;
        harness.Click(new Point(100, 100));
        var id = harness.Board.Document.Items[0].Id;
        Assert.Equal(id, harness.Board.EditingCard);
        harness.Typing.Type("Friday");
        Assert.Equal("Friday", harness.Words(id));
        // Made by a double-click on empty canvas, the same.
        harness.Board.EndEditingIfNeeded();
        harness.Click(new Point(600, 400), clicks: 2);
        Assert.NotNull(harness.Board.EditingCard);
        Assert.NotEqual(id, harness.Board.EditingCard);
        Assert.NotNull(harness.Typing.Focused);
    });

    [Fact]
    public void UndoWhileTypingThatRemovesTheCardEndsTheTyping() => Sta.Run(() =>
    {
        var harness = new BoardHarness(Bare);
        harness.Board.Tool = BoardTool.Sticky;
        harness.Click(new Point(100, 100));
        Assert.NotNull(harness.Board.EditingCard);
        var typing = harness.Typing;
        typing.Type("x");
        // The letter goes first.
        typing.Press(Key.Z, ModifierKeys.Control);
        Assert.Single(harness.Board.Document.Items);
        // Then the card itself.
        typing.Press(Key.Z, ModifierKeys.Control);
        Assert.Empty(harness.Board.Document.Items);
        Assert.Null(harness.Board.EditingCard);
        Assert.Empty(harness.ThingViews);
        harness.Board.Redo();
        Assert.Single(harness.Board.Document.Items);
    });

    [Fact]
    public void ABoardThatCannotBeChangedIsNotTypedIn() => Sta.Run(() =>
    {
        var harness = Board();
        harness.Board.BeginEditing("card");
        harness.Board.IsEditable = false;
        // What was being typed in stops being.
        Assert.Null(harness.Board.EditingCard);
        harness.Click(harness.Middle("card"), clicks: 2);
        harness.Board.BeginEditing("card");
        Assert.Null(harness.Board.EditingCard);
        Assert.False(harness.Card("card").Editor.IsEditable);
    });

    [Fact]
    public void AClickOnACardThatIsNotBeingTypedInSelectsItAndChangesNothingInIt() => Sta.Run(() =>
    {
        var list = JsonValue.Parse(
            """{"type":"taskList","content":[{"type":"taskItem","attrs":{"blockId":"t","checked":false},"content":[{"type":"paragraph","attrs":{"blockId":"p"},"content":[{"type":"text","text":"Book the ferry"}]}]}]}""")!;
        var harness = new BoardHarness(new BoardItem("list", new BoardKind.Card(new Rect(0, 0, 320, 0), null, [list])));
        var before = harness.Board.Document;
        // Where the checkbox is: the left of the card's one line.
        harness.Click(new Point(20, 22));
        Assert.Equal(["list"], Selected(harness));
        // The box is not ticked by a click that selects: nothing in the card answers the pointer.
        Assert.Equal(before, harness.Board.Document);
        Assert.Equal(0, harness.Changes);
        Assert.Same(harness.Board.Surface, harness.Front(harness.OnScreen(new Point(20, 22))));
    });

    [Fact]
    public void WhatIsTypedBeforeAChangeToTheBoardIsAStepOfItsOwn() => Sta.Run(() =>
    {
        var harness = Board();
        harness.Board.BeginEditing("card");
        harness.Typing.Type("!");
        // Something is done to the board while the caret is still in the card.
        harness.Board.Perform(BoardCommand.Color(BoardColor.Pink));
        harness.Board.EndEditingIfNeeded();
        Assert.Equal(BoardColor.Pink, harness.Kind("card")?.CardColor);
        harness.Board.Undo();
        Assert.Null(harness.Kind("card")?.CardColor);
        // Undoing the colour leaves what was typed before it.
        Assert.Equal("Book the ferry!", harness.Words("card"));
        harness.Board.Undo();
        Assert.Equal("Book the ferry", harness.Words("card"));
    });

    [Fact]
    public void ACardsEditorAsksTheAppThroughTheBoard() => Sta.Run(() =>
    {
        var harness = Board();
        var card = harness.Card("card");
        card.OpenLink(card.Editor, "https://example.com/");
        Assert.Equal(["https://example.com/"], harness.Cards.Opened);
        Assert.Equal("heracles-image://local/image1", card.StoreImage(card.Editor, [1, 2, 3], "image/png"));
        card.CopyLinkToBlock(card.Editor, "card-p");
        Assert.Equal(["card-p"], harness.Cards.CopiedLinks);
        // Taking the keyboard in a card says the board is about to be worked on, and that it has the focus.
        var focuses = harness.Focuses;
        var uses = harness.Uses;
        card.EditorDidFocus(card.Editor);
        Assert.Equal(focuses + 1, harness.Focuses);
        Assert.Equal(uses + 1, harness.Uses);
    });
}
