using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using Heracles.Editor;
using Heracles.Tests.Editor;
using Heracles.Whiteboard;

namespace Heracles.Tests.Whiteboard;

/// <summary>
/// A whiteboard's canvas and what is on it: the Mac's
/// WhiteboardCanvasTests.swift, over this app's surface. The Mac's canvas
/// is in a scroll view that magnifies; this one is seen through a place
/// and a zoom, so what is asked of scrolling there is asked of those here.
/// </summary>
public sealed class WhiteboardCanvasTests
{
    private const string Bare = """{"type":"doc"}""";

    [Fact]
    public void EveryThingHasAViewInTheOrderOfTheDocument() => Sta.Run(() =>
    {
        var harness = new BoardHarness(Things.Example);
        string[] ids = ["s1", "c1", "c2", "l1", "a1", "i1"];
        Assert.Equal(ids, harness.Board.Document.Items.Select(item => item.Id));
        Assert.Equal(6, harness.ThingViews.Count);
        for (var index = 0; index < ids.Length; index++) Assert.Same(harness.Board.ViewOf(ids[index]), harness.ThingViews[index]);
        // A card's view holds a real editor's page, showing its blocks.
        var card = harness.Card("c1");
        Assert.Equal(EditorSetting.Card, card.Editor.Setting);
        Assert.Same(card, VisualTreeHelper.GetParent(card.Editor.Page));
        Assert.Equal(["Friday", "Book the ferry"], card.Editor.Document.Blocks.Select(block => block.Text.String));
        Assert.NotNull(card.Editor.Page.BlockViewFor("p1"));
        // Nobody is typing in it yet.
        Assert.False(card.Editor.IsEditable);
    });

    [Fact]
    public void ACardsViewIsWhereTheDocumentSaysAndAsTallAsItsText() => Sta.Run(() =>
    {
        var harness = new BoardHarness(Things.Example);
        var card = harness.Card("c1");
        Assert.Equal(new Point(80, 90), card.Frame.TopLeft);
        Assert.Equal(320, card.Frame.Width);
        // As tall as the page of its editor: a heading and a line.
        Assert.Equal(card.Editor.Page.DesiredSize.Height, card.Frame.Height);
        Assert.True(card.Frame.Height > 50);
        Assert.Equal(card.Frame.Height - 24, harness.Board.Layout.CardHeights["c1"]);
        Assert.Equal(card.Frame, harness.Frame("c1"));
        // The view is put where its frame says.
        Assert.Equal(card.Frame.Size, card.RenderSize);
        Assert.Equal(new Vector(80, 90), VisualTreeHelper.GetOffset(card));
        // The sticky was made 200 tall and its text is shorter: it keeps its least height.
        Assert.Equal(new Rect(430, 90, 200, 200), harness.Board.ViewOf("c2")?.Frame);
        Assert.Equal(new Rect(40, 40, 520, 300), harness.Board.ViewOf("s1")?.Frame);
        Assert.Equal(new Rect(80, 420, 260, 40), harness.Board.ViewOf("l1")?.Frame);
    });

    [Fact]
    public void AStrokeLiesOverACardWhenItIsInFrontOfIt() => Sta.Run(() =>
    {
        var harness = new BoardHarness(
            MoreThings.Card("card", 0, 0, "Under"),
            Things.Ink("ink", [new Point(-20, 20), new Point(400, 30)]),
            Things.Shape("shape", new Rect(100, -20, 100, 100)));
        var views = harness.ThingViews.ToList();
        var card = views.IndexOf(harness.Board.ViewOf("card")!);
        var ink = views.IndexOf(harness.Board.ViewOf("ink")!);
        var shape = views.IndexOf(harness.Board.ViewOf("shape")!);
        // Later in the list is drawn in front.
        Assert.True(card >= 0 && card < ink && ink < shape);
        Assert.True(views[ink].Frame.IntersectsWith(views[card].Frame));
        // And the canvas has them in that order, under what shows the selection.
        var children = harness.Board.Surface.Canvas.Children;
        Assert.Equal(4, children.Count);
        Assert.Same(views[card], children[0]);
        Assert.Same(harness.Board.Surface.Overlay, children[3]);
        // Bring the card to the front and it is drawn last.
        harness.Board.Change(board => board.BringToFront(["card"]));
        Assert.Same(harness.Board.ViewOf("card"), harness.ThingViews[^1]);
        Assert.Same(harness.Board.ViewOf("card"), children[2]);
        Assert.Same(harness.Board.Surface.Overlay, children[3]);
    });

    [Fact]
    public void AnArrowsViewCoversBothItsEndsAndFollowsAMove() => Sta.Run(() =>
    {
        var harness = new BoardHarness(
            Things.Shape("a", new Rect(0, 0, 100, 100)),
            Things.Shape("b", new Rect(300, 0, 100, 100)),
            Things.Arrow("ab", BoardEnd.On("a"), BoardEnd.On("b")));
        var arrow = harness.View<BoardArrowView>("ab");
        Assert.True(arrow.Frame.Contains(new Point(100, 50)) && arrow.Frame.Contains(new Point(300, 50)));
        harness.Board.Change(board => board.Move(["b"], new Vector(0, 400)));
        var ends = harness.Board.Document.EndsOfArrow("ab", harness.Board.Layout)!.Value;
        // On the edge of the shape where it now is, and its view went with it.
        Assert.True(ends.To.Y >= 400);
        Assert.True(arrow.Frame.Contains(ends.From) && arrow.Frame.Contains(ends.To));
        Assert.Equal(ends.To, arrow.To);
        Assert.Same(arrow, harness.Board.ViewOf("ab"));
    });

    [Fact]
    public void ViewsAreKeptWhenTheDocumentChangesAroundThem() => Sta.Run(() =>
    {
        var harness = new BoardHarness(Things.Example);
        var card = harness.Card("c1");
        var editor = card.Editor;
        harness.Board.Change(board => board.Add(Things.Shape("new", new Rect(0, 0, 50, 50))));
        Assert.Same(card, harness.Board.ViewOf("c1"));
        // The editor being typed in is never thrown away.
        Assert.Same(editor, harness.Card("c1").Editor);
        Assert.Equal(7, harness.ThingViews.Count);
        harness.Board.Change(board => board.Remove(["new", "s1"], harness.Board.Layout));
        Assert.Equal(5, harness.ThingViews.Count);
        Assert.Null(harness.Board.ViewOf("s1"));
        Assert.Equal(6, harness.Board.Surface.Canvas.Children.Count);
    });

    [Fact]
    public void TheBoardHasNoEdge() => Sta.Run(() =>
    {
        var harness = new BoardHarness(MoreThings.Card("far", 5_000, 5_000, "Far"), MoreThings.Card("back", -3_000, -2_000, "Back"));
        // Each is where the document says, in the board's own measure.
        Assert.Equal(new Point(-3_000, -2_000), harness.Board.ViewOf("back")?.Frame.TopLeft);
        Assert.Equal(new Point(5_000, 5_000), harness.Board.ViewOf("far")?.Frame.TopLeft);
        // And there is always further to go, any way.
        harness.Board.ActualSize();
        harness.Board.Center(new Point(-1_000_000, 2_000_000));
        Assert.True(harness.Visible.Contains(new Point(-1_000_000, 2_000_000)));
        harness.Board.Pan(new Vector(250, -40));
        Assert.True(harness.Visible.Contains(new Point(-999_750, 1_999_960)));
        Assert.Equal(new Size(900, 700), harness.Visible.Size);
    });

    [Fact]
    public void TheSurfaceAnswersForEveryThingOnIt() => Sta.Run(() =>
    {
        var harness = new BoardHarness(Things.Example);
        // On a card, on nothing, and on a shape.
        foreach (var point in new[] { new Point(100, 110), new Point(600, 400), new Point(50, 50) })
        {
            Assert.Same(harness.Board.Surface, harness.Front(harness.OnScreen(point)));
        }
    });

    [Fact]
    public void WhatIsOnTheBoardIsSeenThroughItsPlaceAndItsZoom() => Sta.Run(() =>
    {
        var harness = new BoardHarness(Things.Example);
        harness.Board.ActualSize();
        harness.Board.Center(new Point(450, 350));
        var canvas = harness.Board.Surface.Canvas;
        Assert.Equal(new Point(0, 0), harness.Board.Origin);
        Assert.Equal(new Point(80, 90), canvas.TranslatePoint(new Point(80, 90), harness.Board.Surface));
        harness.Board.ZoomTo(2, new Point(0, 0));
        harness.Board.Pan(new Vector(10, 20));
        // A point of the board is twice as far from the corner that is now in view.
        Assert.Equal(new Point(140, 140), canvas.TranslatePoint(new Point(80, 90), harness.Board.Surface));
        Assert.Equal(new Point(80, 90), harness.Board.Surface.OnBoard(new Point(140, 140)));
        Assert.Equal(new Size(450, 350), harness.Visible.Size);
    });

    [Fact]
    public void ZoomStepsStopAtTheEndsAndFitShowsEverything() => Sta.Run(() =>
    {
        var harness = new BoardHarness(MoreThings.Card("a", 0, 0, "A"), MoreThings.Card("b", 3_000, 1_500, "B"));
        harness.Board.ActualSize();
        Assert.Equal(1, harness.Board.Zoom);
        harness.Board.ZoomIn();
        Assert.Equal(1.25, harness.Board.Zoom);
        for (var step = 0; step < 40; step++) harness.Board.ZoomIn();
        Assert.Equal(4, harness.Board.Zoom);
        for (var step = 0; step < 40; step++) harness.Board.ZoomOut();
        Assert.Equal(0.1, harness.Board.Zoom);

        harness.Board.ZoomToFit();
        Assert.True(harness.Board.Zoom < 1);
        Assert.True(harness.Visible.Contains(harness.Frame("a")) && harness.Visible.Contains(harness.Frame("b")), harness.Visible.ToString());
    });

    [Fact]
    public void ZoomingKeepsTheMiddleInTheMiddle() => Sta.Run(() =>
    {
        var harness = new BoardHarness(Things.Example);
        harness.Board.ActualSize();
        harness.Board.Center(new Point(300, 200));
        harness.Board.ZoomIn();
        harness.Board.ZoomIn();
        var visible = harness.Visible;
        Assert.Equal(300, visible.X + visible.Width / 2, 6);
        Assert.Equal(200, visible.Y + visible.Height / 2, 6);
    });

    [Fact]
    public void ANewBoardOpensWithItsOriginInTheMiddle() => Sta.Run(() =>
    {
        var harness = new BoardHarness(Bare);
        Assert.Equal(1, harness.Board.Zoom);
        var visible = harness.Visible;
        Assert.True(Math.Abs(visible.X + visible.Width / 2) < 1 && Math.Abs(visible.Y + visible.Height / 2) < 1, visible.ToString());
    });

    /// <summary>
    /// As the app does it: the board is given its document before its view
    /// is in a pane, or has a size.
    /// </summary>
    private static WhiteboardController LoadedBeforeItIsShown(string json)
    {
        var board = new WhiteboardController();
        board.Load(json);
        Views.Layout(board.Surface, 900, 700);
        return board;
    }

    [Fact]
    public void ABoardLoadedBeforeItsPaneHasASizeIsPlacedWhenItHasOne() => Sta.Run(() =>
    {
        var empty = LoadedBeforeItIsShown(Bare);
        var seen = empty.VisibleBoard;
        // A new board's origin is in the middle.
        Assert.True(Math.Abs(seen.X + seen.Width / 2) < 2 && Math.Abs(seen.Y + seen.Height / 2) < 2, seen.ToString());
        Assert.Equal(1, empty.Zoom);

        var wide = Things.Board(MoreThings.Card("a", 0, 0, "A"), MoreThings.Card("b", 3_000, 0, "B"));
        var old = LoadedBeforeItIsShown(wide.Json);
        // An old board is fitted to the pane.
        Assert.True(old.Zoom < 1);
        Assert.All(new[] { "a", "b" }, id => Assert.True(old.VisibleBoard.Contains(old.Document.FrameOf(id, old.Layout)!.Value), old.VisibleBoard.ToString()));
    });

    [Fact]
    public void APaneResizedLaterDoesNotMoveTheReader() => Sta.Run(() =>
    {
        var board = LoadedBeforeItIsShown(Bare);
        board.Center(new Point(500, 400));
        var before = board.Origin;
        // The window is made bigger, and the pane with it.
        Views.Layout(board.Surface, 1_100, 800);
        Assert.Equal(1_100, board.Surface.RenderSize.Width);
        // Placing happens once, and more of the board is in view.
        Assert.Equal(before, board.Origin);
        Assert.True(board.VisibleBoard.Width > 1_000);
    });

    [Fact]
    public void AnOldBoardOpensFittedAndNoCloserThanItsTrueSize() => Sta.Run(() =>
    {
        var wide = new BoardHarness(MoreThings.Card("a", 0, 0, "A"), MoreThings.Card("b", 3_000, 0, "B"));
        Assert.True(wide.Board.Zoom < 1);
        Assert.True(wide.Visible.Contains(wide.Frame("a")) && wide.Visible.Contains(wide.Frame("b")));

        var small = new BoardHarness(MoreThings.Card("a", 5_000, 5_000, "A"));
        // One small card is not blown up to fill the pane, but it is brought into view.
        Assert.Equal(1, small.Board.Zoom);
        Assert.True(small.Visible.Contains(small.Frame("a")));
    });

    [Fact]
    public void TheReaderIsPutBackWhereTheyWere() => Sta.Run(() =>
    {
        var harness = new BoardHarness(Things.Example);
        harness.Board.Restore(new BoardPlace(new Point(-120, 40), 1.5));
        Assert.Equal(new Point(-120, 40), harness.Board.Origin);
        Assert.Equal(1.5, harness.Board.Zoom);
        Assert.Equal(new BoardPlace(new Point(-120, 40), 1.5), harness.Board.Place);
        // A zoom nobody could have chosen is brought within what can be.
        harness.Board.Restore(new BoardPlace(new Point(0, 0), 90));
        Assert.Equal(4, harness.Board.Zoom);
    });

    [Fact]
    public void TheWheelWithControlZoomsAboutThePlaceUnderThePointer() => Sta.Run(() =>
    {
        var harness = new BoardHarness(Things.Example);
        harness.Board.ActualSize();
        harness.Board.Center(new Point(450, 350));
        var under = new Point(200, 100);
        var onScreen = harness.OnScreen(under);
        harness.Board.ScrollZoom(0.1, under);
        Assert.Equal(1.1, harness.Board.Zoom, 9);
        // The same place of the board is under the pointer still.
        Assert.True(Things.Close(onScreen, harness.OnScreen(under)));
        for (var turn = 0; turn < 60; turn++) harness.Board.ScrollZoom(0.1, under);
        Assert.Equal(4, harness.Board.Zoom);
        Assert.True(Things.Close(onScreen, harness.OnScreen(under)));
        for (var turn = 0; turn < 90; turn++) harness.Board.ScrollZoom(-0.1, under);
        Assert.Equal(0.1, harness.Board.Zoom, 9);
    });

    [Fact]
    public void ABoardThatIsNotABoardIsNotLoadedAndTheOldOneStays() => Sta.Run(() =>
    {
        var harness = new BoardHarness(Things.Example);
        Assert.False(harness.Board.Load("nonsense"));
        Assert.Equal(6, harness.Board.Document.Items.Length);
        Assert.Equal(6, harness.ThingViews.Count);
    });

    [Fact]
    public void AChangeIsOneStepAndTheHostIsToldOnce() => Sta.Run(() =>
    {
        var harness = new BoardHarness(Things.Example);
        Assert.False(harness.Board.CanUndo);
        // Opening a board changes nothing.
        Assert.Equal(0, harness.Changes);
        var before = harness.Board.Document;
        harness.Board.Change(board => board.Move(["s1"], new Vector(10, 0)).SetColor(BoardColor.Pink, ["s1"]));
        Assert.Equal(1, harness.Changes);
        Assert.True(harness.Board.CanUndo);
        Assert.Equal(50, harness.Board.ViewOf("s1")?.Frame.Left);
        Assert.Equal(BoardColor.Pink, harness.View<BoardShapeView>("s1").Color);

        harness.Board.Undo();
        Assert.Equal(before, harness.Board.Document);
        Assert.Equal(40, harness.Board.ViewOf("s1")?.Frame.Left);
        Assert.Equal(2, harness.Changes);
        Assert.True(!harness.Board.CanUndo && harness.Board.CanRedo);
        harness.Board.Redo();
        Assert.Equal(50, harness.Board.ViewOf("s1")?.Frame.Left);

        // A change that changes nothing is no step.
        var steps = harness.Changes;
        harness.Board.Change(board => board.Move(["nobody"], new Vector(5, 5)));
        Assert.Equal(steps, harness.Changes);
        // Loading a board forgets the steps of the one before.
        harness.Board.Load(Things.Example);
        Assert.True(!harness.Board.CanUndo && !harness.Board.CanRedo);
    });

    [Fact]
    public void SelectingTakesWholeGroupsAndOnlyWhatIsThere() => Sta.Run(() =>
    {
        var harness = new BoardHarness(Things.Example);
        harness.Board.Change(board => board.Group(["c1", "s1"], "g"));
        harness.Board.Select(["c1", "nobody"]);
        Assert.Equal(["c1", "s1"], harness.Board.Selection.Order());
        harness.Board.Change(board => board.Remove(["s1"], harness.Board.Layout));
        // What is gone is no longer selected.
        Assert.Equal(["c1"], harness.Board.Selection);
        harness.Board.Select([]);
        Assert.Empty(harness.Board.Selection);
    });

    [Fact]
    public void TheJsonHasWhatIsBeingTypedInACard() => Sta.Run(() =>
    {
        var harness = new BoardHarness(Things.Example);
        var card = harness.Card("c1");
        card.Editor.IsEditable = true;
        card.Editor.Select(EditorSelection.Caret("p1", 14));
        new EditorHarness(card.Editor).Type(" at nine");
        Assert.Contains("Book the ferry at nine", harness.Board.Json);
        // And whoever saves it was told.
        Assert.True(harness.Changes >= 1);
        Assert.Equal(harness.Board.Document, BoardDocument.FromJson(harness.Board.Json));
    });

    [Fact]
    public void ACardGrowsWithItsTextAndWhatIsJoinedToItFollows() => Sta.Run(() =>
    {
        var harness = new BoardHarness(MoreThings.Card("c", 0, 0, "One"), Things.Arrow("a", BoardEnd.On("c"), BoardEnd.At(160, 900)));
        var card = harness.Card("c");
        var before = card.Frame.Height;
        var end = harness.Board.Document.EndsOfArrow("a", harness.Board.Layout)!.Value.From;
        card.Editor.IsEditable = true;
        card.Editor.Select(EditorSelection.Caret("c-p", 3));
        var typing = new EditorHarness(card.Editor);
        for (var line = 0; line < 4; line++) typing.Press(Key.Enter);
        harness.Settle();
        Assert.True(card.Frame.Height > before + 60, $"{before} then {card.Frame.Height}");
        Assert.Equal(card.Frame.Size, card.RenderSize);
        var after = harness.Board.Document.EndsOfArrow("a", harness.Board.Layout)!.Value.From;
        // The arrow leaves from the card's new bottom edge.
        Assert.True(after.Y > end.Y + 60);
        Assert.True(harness.Board.ViewOf("a")!.Frame.Contains(after));
    });

    [Fact]
    public void ABoardThatCannotBeChangedTakesNoChange() => Sta.Run(() =>
    {
        var harness = new BoardHarness(Things.Example);
        harness.Board.IsEditable = false;
        harness.Board.Change(board => board.Move(["s1"], new Vector(10, 0)));
        Assert.Equal(40, harness.Board.ViewOf("s1")?.Frame.Left);
        Assert.Equal(0, harness.Changes);
        Assert.False(harness.Board.CanUndo);
    });

    [Fact]
    public void ALinkShowsItsNotesNameAndSaysWhenItIsMissing() => Sta.Run(() =>
    {
        var harness = new BoardHarness(Things.Link("here", 0, 0, to: "note-1"), Things.Link("gone", 0, 100, to: "deleted"));
        var here = harness.View<BoardLinkView>("here");
        var gone = harness.View<BoardLinkView>("gone");
        Assert.Equal("Trip plan", here.Title);
        Assert.Equal("Missing note", gone.Title);
        Assert.True(gone.IsMissing && !here.IsMissing);
        harness.Titles["note-1"] = "Trip plan, final";
        harness.Board.RefreshLinks();
        Assert.Equal("Trip plan, final", here.Title);
    });

    [Fact]
    public void EveryColourHasOneForLightAndOneForDark() => Sta.Run(() =>
    {
        Assert.Equal(9, BoardPalette.All.Count);
        foreach (var colour in BoardPalette.All)
        {
            Assert.Equal(255, BoardPalette.Of(colour, dark: false).A);
            Assert.Equal(255, BoardPalette.Of(colour, dark: true).A);
            Assert.False(string.IsNullOrEmpty(BoardPalette.Title(colour)));
        }
        Assert.Equal("Grey", BoardPalette.Title(BoardColor.Gray));
        Assert.NotEqual(BoardPalette.Paper(dark: false), BoardPalette.Paper(dark: true));
        // A card stands out on the paper, in light and in dark.
        Assert.NotEqual(BoardPalette.Paper(dark: false), BoardPalette.Sheet(dark: false));
        Assert.NotEqual(BoardPalette.Paper(dark: true), BoardPalette.Sheet(dark: true));
    });
}
