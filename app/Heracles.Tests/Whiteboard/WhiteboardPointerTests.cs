using System.Windows;
using System.Windows.Input;
using Heracles.Tests.Editor;
using Heracles.Whiteboard;

namespace Heracles.Tests.Whiteboard;

/// <summary>
/// What the mouse does on a board: the Mac's WhiteboardPointerTests.swift.
/// Control stands where the Mac has Command, and Alt where it has Option.
/// </summary>
public sealed class WhiteboardPointerTests
{
    private const ModifierKeys Free = ModifierKeys.Control;

    /// <summary>Two shapes apart, a card, and a shape behind the card.</summary>
    private static BoardHarness Board() => new(
        Things.Shape("under", new Rect(380, 280, 300, 200)),
        Things.Shape("a", new Rect(0, 0, 100, 100)),
        Things.Shape("b", new Rect(200, 0, 100, 100)),
        MoreThings.Card("card", 400, 300, "Friday", width: 200));

    private static BoardHarness Empty() => new("""{"type":"doc"}""");

    private static string[] Selected(BoardHarness harness) => [.. harness.Board.Selection.Order()];

    [Fact]
    public void AClickSelectsShiftAddsAndTakesAwayAndEmptyCanvasSelectsNothing() => Sta.Run(() =>
    {
        var harness = Board();
        harness.Click(harness.Middle("a"));
        Assert.Equal(["a"], Selected(harness));
        // A click on another selects that one alone.
        harness.Click(harness.Middle("b"));
        Assert.Equal(["b"], Selected(harness));
        harness.Click(harness.Middle("a"), ModifierKeys.Shift);
        Assert.Equal(["a", "b"], Selected(harness));
        harness.Click(harness.Middle("a"), ModifierKeys.Shift);
        Assert.Equal(["b"], Selected(harness));
        harness.Click(new Point(150, 600));
        Assert.Empty(harness.Board.Selection);
        // Selecting is not a step.
        Assert.False(harness.Board.CanUndo);
        Assert.Equal(0, harness.Changes);
    });

    [Fact]
    public void AClickOnOneOfAGroupSelectsTheGroup() => Sta.Run(() =>
    {
        var harness = Board();
        harness.Board.Change(board => board.Group(["a", "b"], "g"));
        harness.Click(harness.Middle("a"));
        Assert.Equal(["a", "b"], Selected(harness));
        harness.Click(harness.Middle("card"), ModifierKeys.Shift);
        Assert.Equal(["a", "b", "card"], Selected(harness));
        // And Shift takes the whole group away.
        harness.Click(harness.Middle("b"), ModifierKeys.Shift);
        Assert.Equal(["card"], Selected(harness));
    });

    [Fact]
    public void AClickOnTwoThingsThatOverlapSelectsTheOneInFront() => Sta.Run(() =>
    {
        var harness = Board();
        harness.Click(harness.Middle("card"));
        Assert.Equal(["card"], Selected(harness));
        // Where only the shape behind is.
        harness.Click(new Point(390, 290));
        Assert.Equal(["under"], Selected(harness));
    });

    [Fact]
    public void ADragOnEmptyCanvasDrawsABoxAndSelectsWhatItTouches() => Sta.Run(() =>
    {
        var harness = Board();
        harness.Drag(new Point(-20, -20), new Point(250, 50), letGo: false);
        Assert.Equal(new Rect(-20, -20, 270, 70), harness.Board.Box);
        Assert.Equal(["a", "b"], Selected(harness));
        harness.Board.PointerUp(new Point(250, 50));
        Assert.Null(harness.Board.Box);
        Assert.Equal(["a", "b"], Selected(harness));
        // With Shift, what it touches is added to what was selected.
        harness.Drag(new Point(350, 250), new Point(420, 320), ModifierKeys.Shift);
        Assert.Equal(["a", "b", "card", "under"], Selected(harness));
        // A box that touches nothing selects nothing.
        harness.Drag(new Point(0, 700), new Point(40, 740));
        Assert.Empty(harness.Board.Selection);
        Assert.False(harness.Board.CanUndo);
    });

    [Fact]
    public void ADragOnASelectedThingMovesEverythingSelectedAndIsOneStep() => Sta.Run(() =>
    {
        var harness = Board();
        harness.Board.Select(["a", "b"]);
        harness.Drag(harness.Middle("a"), new Point(50, 250), Free);
        Assert.Equal(new Point(0, 200), harness.Frame("a").TopLeft);
        Assert.Equal(new Point(200, 200), harness.Frame("b").TopLeft);
        Assert.Equal(["a", "b"], Selected(harness));
        Assert.True(harness.Changes >= 1);
        // One step for the whole drag.
        harness.Board.Undo();
        Assert.Equal(new Point(0, 0), harness.Frame("a").TopLeft);
        Assert.Equal(new Point(200, 0), harness.Frame("b").TopLeft);
        Assert.False(harness.Board.CanUndo);
    });

    [Fact]
    public void ADragOnAThingThatIsNotSelectedSelectsItAndMovesIt() => Sta.Run(() =>
    {
        var harness = Board();
        harness.Board.Select(["b"]);
        harness.Drag(harness.Middle("a"), new Point(50, 650), Free);
        Assert.Equal(["a"], Selected(harness));
        Assert.Equal(new Point(0, 600), harness.Frame("a").TopLeft);
        Assert.Equal(new Point(200, 0), harness.Frame("b").TopLeft);
    });

    [Fact]
    public void ADragSnapsToAnotherThingsEdgeAndShowsTheLineAndControlTurnsItOff() => Sta.Run(() =>
    {
        var harness = Board();
        // Down by 277: three short of lining its top up with the shape behind, at 280.
        harness.Drag(harness.Middle("a"), new Point(50, 50 + 277), letGo: false);
        Assert.Equal(280, harness.Frame("a").Top);
        Assert.NotEmpty(harness.Board.Guides);
        // The line goes when the drag ends.
        harness.Board.PointerUp(new Point(50, 327));
        Assert.Empty(harness.Board.Guides);
        harness.Board.Undo();
        // With Control held it goes where the pointer says.
        harness.Drag(harness.Middle("a"), new Point(50, 327), Free);
        Assert.Equal(277, harness.Frame("a").Top);
    });

    [Fact]
    public void SnappingReachesSixOnTheScreenWhateverTheZoom() => Sta.Run(() =>
    {
        static double Dragged(double zoom)
        {
            var harness = new BoardHarness(Things.Shape("a", new Rect(0, 0, 100, 100)), Things.Shape("below", new Rect(0, 300, 100, 100)));
            harness.Board.ZoomTo(zoom, null);
            // Its bottom edge comes to ten of the board's units short of the other's top.
            harness.Drag(harness.Middle("a"), new Point(50, 240));
            return harness.Frame("a").Bottom;
        }

        // Ten on the screen is out of reach. At half size it is five on the screen, and catches.
        Assert.Equal(290, Dragged(1));
        Assert.Equal(300, Dragged(0.5));
    });

    [Fact]
    public void AltDragMovesACopyAndLeavesTheOriginal() => Sta.Run(() =>
    {
        var harness = Board();
        harness.Drag(harness.Middle("a"), new Point(50, 650), ModifierKeys.Alt | Free);
        Assert.Equal(5, harness.Board.Document.Items.Length);
        // The original stays.
        Assert.Equal(new Point(0, 0), harness.Frame("a").TopLeft);
        var copy = Assert.Single(harness.Board.Selection);
        Assert.NotEqual("a", copy);
        Assert.Equal(new Point(0, 600), harness.Frame(copy).TopLeft);
        // Making the copy and moving it are one step.
        harness.Board.Undo();
        Assert.Equal(4, harness.Board.Document.Items.Length);
    });

    [Fact]
    public void AClickThatDoesNotMoveIsNotAStep() => Sta.Run(() =>
    {
        var harness = Board();
        harness.Click(harness.Middle("a"));
        harness.Board.PointerDown(harness.Middle("a"));
        harness.Board.PointerDragged(new Point(51, 51));
        harness.Board.PointerUp(new Point(51, 51));
        // A shake of the hand is not a drag.
        Assert.Equal(new Point(0, 0), harness.Frame("a").TopLeft);
        Assert.False(harness.Board.CanUndo);
        Assert.Equal(0, harness.Changes);
    });

    [Fact]
    public void ACardsSideHandleSetsItsWidthAndItsBottomHandleItsLeastHeight() => Sta.Run(() =>
    {
        var harness = Board();
        harness.Click(harness.Middle("card"));
        var frame = harness.Frame("card");
        Assert.Equal(8, harness.Board.HandlePoints().Count);
        var right = new Point(frame.Right, frame.Y + frame.Height / 2);
        Assert.Equal(BoardHandle.Side(BoardSide.Right), harness.Board.HandleAt(right));
        harness.Drag(right, new Point(frame.Right + 100, right.Y), Free);
        Assert.Equal(300, harness.Frame("card").Width);
        Assert.Equal(400, harness.Frame("card").Left);
        Assert.Equal(300, harness.Board.ViewOf("card")?.Frame.Width);

        var bottom = new Point(harness.Frame("card").X + 150, harness.Frame("card").Bottom);
        harness.Drag(bottom, new Point(bottom.X, 300 + 260), Free);
        Assert.Equal(260, harness.Frame("card").Height);
        // Kept as the least it may be.
        Assert.Equal(260, Assert.IsType<BoardKind.Card>(harness.Kind("card")).Frame.Height);
        // Pulled shorter than its text, it is as tall as its text.
        harness.Drag(new Point(bottom.X, 560), new Point(bottom.X, 305), Free);
        Assert.True(harness.Frame("card").Height > 30);
    });

    [Fact]
    public void AShapeIsSizedByACornerAndKeepsItsProportionsWithShift() => Sta.Run(() =>
    {
        var harness = Board();
        harness.Click(harness.Middle("b"));
        Assert.Equal(BoardHandle.Corner(top: false, left: false), harness.Board.HandleAt(new Point(300, 100)));
        harness.Drag(new Point(300, 100), new Point(400, 150), Free);
        Assert.Equal(new Rect(200, 0, 200, 150), harness.Frame("b"));
        // From the top left, the bottom right stays where it is.
        harness.Drag(new Point(200, 0), new Point(150, -50), Free);
        Assert.Equal(new Rect(150, -50, 250, 200), harness.Frame("b"));
        // With Shift it keeps its shape: five wide to four tall.
        harness.Drag(new Point(400, 150), new Point(650, 150), ModifierKeys.Shift | Free);
        Assert.Equal(new Rect(150, -50, 500, 400), harness.Frame("b"));
    });

    [Fact]
    public void AThingIsNeverSizedSmallerThanForty() => Sta.Run(() =>
    {
        var harness = Board();
        harness.Click(harness.Middle("a"));
        harness.Drag(new Point(100, 100), new Point(-300, -300), Free);
        Assert.Equal(new Rect(0, 0, 40, 40), harness.Frame("a"));
        // Nor turned inside out from the other side.
        harness.Drag(new Point(0, 0), new Point(500, 500), Free);
        Assert.Equal(new Rect(0, 0, 40, 40), harness.Frame("a"));
    });

    [Fact]
    public void TwoThingsSelectedHaveNoHandles() => Sta.Run(() =>
    {
        var harness = Board();
        harness.Board.Select(["a", "b"]);
        Assert.Empty(harness.Board.HandlePoints());
        Assert.Null(harness.Board.HandleAt(new Point(100, 100)));
        harness.Board.Select(["a"]);
        Assert.Equal(BoardHandle.Corner(top: false, left: false), harness.Board.HandleAt(new Point(100, 100)));
        Assert.Null(harness.Board.HandleAt(new Point(50, 50)));
    });

    [Fact]
    public void AnArrowsEndIsDraggedOntoAThingAndOffIt() => Sta.Run(() =>
    {
        var harness = new BoardHarness(
            Things.Shape("a", new Rect(0, 0, 100, 100)),
            Things.Shape("b", new Rect(300, 0, 100, 100)),
            Things.Arrow("arrow", BoardEnd.On("a"), BoardEnd.At(200, 300)));
        harness.Board.Select(["arrow"]);
        Assert.Equal(BoardHandle.ArrowEnd(from: false), harness.Board.HandleAt(new Point(200, 300)));
        harness.Drag(new Point(200, 300), new Point(350, 50), letGo: false);
        // What it would join is outlined.
        Assert.Equal("b", harness.Board.JoinTarget);
        harness.Board.PointerUp(new Point(350, 50));
        Assert.Null(harness.Board.JoinTarget);
        Assert.Equal(new BoardKind.Arrow(BoardEnd.On("a"), BoardEnd.On("b"), BoardHeads.End, BoardColor.Gray), harness.Kind("arrow"));

        // And off again, onto nothing.
        var ends = harness.Board.Document.EndsOfArrow("arrow", harness.Board.Layout)!.Value;
        harness.Drag(ends.To, new Point(200, 400));
        Assert.Equal(new BoardKind.Arrow(BoardEnd.On("a"), BoardEnd.At(200, 400), BoardHeads.End, BoardColor.Gray), harness.Kind("arrow"));
        harness.Board.Undo();
        harness.Board.Undo();
        Assert.Equal(new BoardKind.Arrow(BoardEnd.On("a"), BoardEnd.At(200, 300), BoardHeads.End, BoardColor.Gray), harness.Kind("arrow"));
    });

    [Fact]
    public void ABoardThatCannotBeChangedIsSelectedInAndNotMoved() => Sta.Run(() =>
    {
        var harness = Board();
        harness.Board.IsEditable = false;
        harness.Drag(harness.Middle("a"), new Point(50, 650), Free);
        Assert.Equal(["a"], Selected(harness));
        Assert.Equal(new Point(0, 0), harness.Frame("a").TopLeft);
        // And offers no handles to size it by.
        Assert.Empty(harness.Board.HandlePoints());
    });

    [Fact]
    public void ADoubleClickOnALinkOpensItsNoteAndWithControlBesideIt() => Sta.Run(() =>
    {
        var harness = new BoardHarness(Things.Link("link", 0, 0, to: "note-1"));
        harness.Click(new Point(20, 20), clicks: 2);
        harness.Click(new Point(20, 20), ModifierKeys.Control, clicks: 2);
        Assert.Equal(["note-1", "note-1"], harness.Opened);
        Assert.Equal([false, true], harness.OpenedBeside);
        Assert.Equal(0, harness.Changes);
    });

    [Fact]
    public void SpaceHeldWithADragPansAndSelectsNothing() => Sta.Run(() =>
    {
        var harness = Board();
        var before = harness.Visible.TopLeft;
        harness.Board.IsSpaceDown = true;
        harness.Drag(harness.Middle("a"), new Point(150, 80), steps: 1);
        harness.Board.IsSpaceDown = false;
        Assert.Equal(new Point(before.X - 100, before.Y - 30), harness.Visible.TopLeft);
        Assert.Empty(harness.Board.Selection);
        Assert.Null(harness.Board.Box);
        Assert.Equal(new Point(0, 0), harness.Frame("a").TopLeft);
    });

    [Fact]
    public void TheWheelPressedAndDraggedPansWhateverToolIsInHand() => Sta.Run(() =>
    {
        var harness = Board();
        harness.Board.Tool = BoardTool.Pen;
        var before = harness.Visible.TopLeft;
        var start = new Point(500, 500);
        harness.Board.BeginPan(start);
        // The place that was under the pointer stays under it: seen from
        // the board, the pointer is where it began once the canvas has moved.
        harness.Board.PointerDragged(new Point(540, 470));
        harness.Board.PointerDragged(start);
        harness.Board.PointerUp(start);
        Assert.Equal(new Point(before.X - 40, before.Y + 30), harness.Visible.TopLeft);
        // No stroke of the pen came of it.
        Assert.Equal(4, harness.Board.Document.Items.Length);
        Assert.False(harness.Board.CanUndo);
    });

    [Fact]
    public void ControlWithTheWheelZoomsAboutThePointer() => Sta.Run(() =>
    {
        var harness = Board();
        harness.Board.ActualSize();
        var point = new Point(100, 100);
        var before = harness.OnScreen(point);
        harness.Board.ScrollZoom(0.5, point);
        Assert.Equal(1.5, harness.Board.Zoom);
        // The point under the pointer stays under it.
        Assert.True(Things.Close(before, harness.OnScreen(point)));
        harness.Board.ScrollZoom(-10, point);
        Assert.Equal(0.1, harness.Board.Zoom);
    });

    // The tools that make things

    [Fact]
    public void TheCardToolMakesACardAtAClickAndAsWideAsADrag() => Sta.Run(() =>
    {
        var harness = Empty();
        harness.Board.Tool = BoardTool.Card;
        harness.Click(new Point(100, 120));
        var first = harness.Board.Document.Items[0];
        Assert.Equal(new BoardKind.Card(new Rect(100, 120, 320, 0)), first.Kind);
        Assert.Equal([first.Id], Selected(harness));
        // One thing made, and the tool is put down.
        Assert.Equal(BoardTool.Select, harness.Board.Tool);
        Assert.IsType<WhiteboardCardView>(harness.Board.ViewOf(first.Id));

        harness.Board.Tool = BoardTool.Card;
        harness.Drag(new Point(0, 400), new Point(500, 430));
        Assert.Equal(2, harness.Board.Document.Items.Length);
        Assert.Equal(new BoardKind.Card(new Rect(0, 400, 500, 0)), harness.Board.Document.Items[1].Kind);
        // Dragged the other way, it is still where the drag was.
        harness.Board.Tool = BoardTool.Card;
        harness.Drag(new Point(900, 900), new Point(700, 880));
        Assert.Equal(new BoardKind.Card(new Rect(700, 880, 200, 0)), harness.Board.Document.Items[2].Kind);
    });

    [Fact]
    public void TheStickyToolMakesAYellowSquare() => Sta.Run(() =>
    {
        var harness = Empty();
        harness.Board.Tool = BoardTool.Sticky;
        harness.Click(new Point(50, 60));
        Assert.Equal(new BoardKind.Card(new Rect(50, 60, 200, 200), BoardColor.Yellow), harness.Board.Document.Items[0].Kind);
        Assert.Equal(BoardTool.Select, harness.Board.Tool);
        harness.Board.StickyColor = BoardColor.Pink;
        harness.Board.Tool = BoardTool.Sticky;
        harness.Click(new Point(400, 60));
        Assert.Equal(BoardColor.Pink, harness.Board.Document.Items[^1].Kind.CardColor);
        Assert.Equal(200, harness.Frame(harness.Board.Document.Items[0].Id).Height);
    });

    [Fact]
    public void AShapeIsMadeByADragOrAtItsUsualSizeByAClick() => Sta.Run(() =>
    {
        var harness = Empty();
        harness.Board.Color = BoardColor.Teal;
        harness.Board.Tool = BoardTool.Shape(BoardShape.Ellipse);
        // Up and to the left: its frame is still the right way round.
        harness.Drag(new Point(300, 300), new Point(100, 150), letGo: false);
        // It is seen as it is dragged out.
        Assert.Single(harness.Board.Document.Items);
        harness.Board.PointerUp(new Point(100, 150));
        var made = harness.Board.Document.Items[0];
        Assert.Equal(new BoardKind.Shape(new Rect(100, 150, 200, 150), BoardShape.Ellipse, BoardColor.Teal), made.Kind);
        Assert.Equal([made.Id], Selected(harness));
        Assert.Equal(BoardTool.Select, harness.Board.Tool);

        harness.Board.Tool = BoardTool.Shape(BoardShape.Diamond);
        harness.Click(new Point(500, 500));
        Assert.Equal(new BoardKind.Shape(new Rect(420, 450, 160, 100), BoardShape.Diamond, BoardColor.Teal), harness.Board.Document.Items[^1].Kind);
    });

    [Fact]
    public void AnArrowIsDrawnFromOneThingToAnotherAndJoinsThem() => Sta.Run(() =>
    {
        var harness = new BoardHarness(Things.Shape("a", new Rect(0, 0, 100, 100)), Things.Shape("b", new Rect(300, 0, 100, 100)));
        harness.Board.Color = BoardColor.Purple;
        harness.Board.Tool = BoardTool.Arrow;
        harness.Drag(harness.Middle("a"), harness.Middle("b"), letGo: false);
        Assert.Equal("b", harness.Board.JoinTarget);
        harness.Board.PointerUp(harness.Middle("b"));
        Assert.Null(harness.Board.JoinTarget);
        var arrow = harness.Board.Document.Items[^1];
        Assert.Equal(new BoardKind.Arrow(BoardEnd.On("a"), BoardEnd.On("b"), BoardHeads.End, BoardColor.Purple), arrow.Kind);
        Assert.Equal([arrow.Id], Selected(harness));
        Assert.Equal(BoardTool.Select, harness.Board.Tool);
        // It is drawn from edge to edge.
        var ends = harness.Board.Document.EndsOf(arrow, harness.Board.Layout)!.Value;
        Assert.Equal(new Point(100, 50), ends.From);
        Assert.Equal(new Point(300, 50), ends.To);
    });

    [Fact]
    public void AnArrowLetGoOnNothingEndsAtAPoint() => Sta.Run(() =>
    {
        var harness = new BoardHarness(Things.Shape("a", new Rect(0, 0, 100, 100)));
        harness.Board.Tool = BoardTool.Arrow;
        harness.Drag(harness.Middle("a"), new Point(600, 600));
        Assert.Equal(new BoardKind.Arrow(BoardEnd.On("a"), BoardEnd.At(600, 600), BoardHeads.End, BoardColor.Gray), harness.Board.Document.Items[^1].Kind);
        harness.Board.Tool = BoardTool.Arrow;
        harness.Drag(new Point(200, 700), new Point(400, 750));
        Assert.Equal(new BoardKind.Arrow(BoardEnd.At(200, 700), BoardEnd.At(400, 750), BoardHeads.End, BoardColor.Gray), harness.Board.Document.Items[^1].Kind);
        // An arrow does not join a thing to itself.
        harness.Board.Tool = BoardTool.Arrow;
        harness.Drag(new Point(20, 20), new Point(80, 80));
        Assert.Equal(new BoardKind.Arrow(BoardEnd.On("a"), BoardEnd.At(80, 80), BoardHeads.End, BoardColor.Gray), harness.Board.Document.Items[^1].Kind);
    });

    [Fact]
    public void AnArrowTooShortToSeeIsNotMade() => Sta.Run(() =>
    {
        var harness = Empty();
        harness.Board.Tool = BoardTool.Arrow;
        harness.Click(new Point(50, 50));
        Assert.Empty(harness.Board.Document.Items);
        // Nothing is left to undo, and the tool is still in hand for another try.
        Assert.False(harness.Board.CanUndo);
        Assert.Equal(BoardTool.Arrow, harness.Board.Tool);
        harness.Drag(new Point(50, 50), new Point(54, 53));
        Assert.Empty(harness.Board.Document.Items);
        Assert.False(harness.Board.CanUndo);
    });

    [Fact]
    public void ThePenDrawsAStrokeThinnedWhenItIsLiftedAndStaysThePen() => Sta.Run(() =>
    {
        var harness = Empty();
        harness.Board.Color = BoardColor.Red;
        harness.Board.Tool = BoardTool.Pen;
        harness.Drag(new Point(0, 0), new Point(200, 0), steps: 40, letGo: false);
        // A stroke is there while it is drawn.
        Assert.Equal(41, Assert.IsType<BoardKind.Ink>(harness.Board.Document.Items[0].Kind).Points.Length);
        harness.Board.PointerUp(new Point(200, 0));
        Assert.Equal(new BoardKind.Ink([new Point(0, 0), new Point(200, 0)], 3, BoardColor.Red), harness.Board.Document.Items[0].Kind);
        // The pen stays in hand.
        Assert.Equal(BoardTool.Pen, harness.Board.Tool);
        Assert.Empty(harness.Board.Selection);
        harness.Drag(new Point(0, 50), new Point(200, 90), steps: 10);
        Assert.Equal(2, harness.Board.Document.Items.Length);
        // A touch of the pen is a dot.
        harness.Click(new Point(300, 300));
        Assert.Equal(new BoardKind.Ink([new Point(300, 300)], 3, BoardColor.Red), harness.Board.Document.Items[^1].Kind);
        // Each stroke is a step.
        harness.Board.Undo();
        harness.Board.Undo();
        Assert.Single(harness.Board.Document.Items);
    });

    [Fact]
    public void AStrokesViewFollowsThePenAndCoversIt() => Sta.Run(() =>
    {
        var harness = Empty();
        harness.Board.Tool = BoardTool.Pen;
        harness.Drag(new Point(10, 10), new Point(110, 60), steps: 5, letGo: false);
        var id = harness.Board.Document.Items[0].Id;
        var view = harness.View<BoardInkView>(id);
        Assert.Equal(6, view.Points.Length);
        Assert.True(view.Frame.Contains(new Point(10, 10)) && view.Frame.Contains(new Point(110, 60)));
        harness.Board.PointerUp(new Point(110, 60));
        Assert.Same(view, harness.Board.ViewOf(id));
        Assert.Equal(2, view.Points.Length);
    });

    [Fact]
    public void ADoubleClickOnEmptyCanvasMakesACard() => Sta.Run(() =>
    {
        var harness = Empty();
        harness.Click(new Point(240, 160), clicks: 2);
        var card = harness.Board.Document.Items[0];
        Assert.Equal(new BoardKind.Card(new Rect(240, 160, 320, 0)), card.Kind);
        Assert.Equal([card.Id], Selected(harness));
    });

    [Fact]
    public void EachThingMadeIsOneStep() => Sta.Run(() =>
    {
        var harness = Empty();
        harness.Board.Tool = BoardTool.Shape(BoardShape.Rectangle);
        harness.Drag(new Point(0, 0), new Point(200, 100), steps: 8);
        harness.Board.Undo();
        Assert.Empty(harness.Board.Document.Items);
        Assert.False(harness.Board.CanUndo);
        harness.Board.Tool = BoardTool.Arrow;
        harness.Drag(new Point(0, 0), new Point(200, 100), steps: 8);
        harness.Board.Undo();
        Assert.True(harness.Board.Document.Items.IsEmpty && !harness.Board.CanUndo);
        harness.Board.Tool = BoardTool.Sticky;
        harness.Click(new Point(10, 10));
        harness.Board.Undo();
        Assert.True(harness.Board.Document.Items.IsEmpty && !harness.Board.CanUndo);
        harness.Board.Redo();
        Assert.Single(harness.Board.Document.Items);
    });

    [Fact]
    public void ABoardThatCannotBeChangedMakesNothing() => Sta.Run(() =>
    {
        var harness = Empty();
        harness.Board.Tool = BoardTool.Card;
        harness.Board.IsEditable = false;
        harness.Click(new Point(10, 10));
        harness.Click(new Point(10, 10), clicks: 2);
        harness.Board.Tool = BoardTool.Pen;
        harness.Drag(new Point(0, 0), new Point(100, 100));
        Assert.Empty(harness.Board.Document.Items);
    });

    // For whoever cannot point

    [Fact]
    public void AClickInTheMiddleMakesWhatTheToolInHandMakes() => Sta.Run(() =>
    {
        var harness = Empty();
        harness.Board.Tool = BoardTool.Shape(BoardShape.Ellipse);
        harness.Board.ClickInTheMiddle();
        var shape = Assert.IsType<BoardKind.Shape>(Assert.Single(harness.Board.Document.Items).Kind);
        // Its middle is the middle of what is in view.
        Assert.Equal(new Rect(-80, -50, 160, 100), shape.Frame);
        Assert.Equal(BoardTool.Select, harness.Board.Tool);
        Assert.Equal(1, harness.Uses);
    });

    [Fact]
    public void ActivatingAThingDoesWhatADoubleClickOnItDoes() => Sta.Run(() =>
    {
        var harness = new BoardHarness(
            MoreThings.Card("card", 0, 0, "Friday"), Things.Link("link", 0, 200, to: "note-1"), Things.Shape("shape", new Rect(400, 0, 100, 100)));
        harness.Board.Activate("shape");
        Assert.Equal(["shape"], Selected(harness));
        harness.Board.Activate("link");
        Assert.Equal(["note-1"], harness.Opened);
        harness.Board.Activate("card");
        Assert.Equal("card", harness.Board.EditingCard);
        Assert.Equal(["card"], Selected(harness));
        harness.Board.Activate("nobody");
        Assert.Equal("card", harness.Board.EditingCard);
    });
}
