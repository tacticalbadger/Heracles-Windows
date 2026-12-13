using System.Collections.Immutable;
using System.Windows;
using Heracles.Editor;
using Heracles.Whiteboard;

namespace Heracles.Tests.Whiteboard;

/// <summary>Things for a board, written shortly.</summary>
internal static class Things
{
    public static BoardItem Card(string id, double x, double y, double width = 320, double least = 0, BoardColor? color = null, string? group = null) =>
        new(id, new BoardKind.Card(new Rect(x, y, width, least), color), group);

    public static BoardItem Shape(string id, Rect frame, BoardShape shape = BoardShape.Rectangle, BoardColor color = BoardColor.Blue, string? group = null) =>
        new(id, new BoardKind.Shape(frame, shape, color), group);

    public static BoardItem Arrow(string id, BoardEnd from, BoardEnd to, string? group = null) =>
        new(id, new BoardKind.Arrow(from, to, BoardHeads.End, BoardColor.Gray), group);

    public static BoardItem Ink(string id, IEnumerable<Point> points, string? group = null) =>
        new(id, new BoardKind.Ink([.. points], 3, BoardColor.Red), group);

    public static BoardItem Link(string id, double x, double y, string to = "note") =>
        new(id, new BoardKind.Link(new Point(x, y), 260, to));

    public static BoardDocument Board(params BoardItem[] items) => new(items);

    public static bool Close(Point a, Point b) => Math.Abs(a.X - b.X) < 0.01 && Math.Abs(a.Y - b.Y) < 0.01;

    public static Func<string> Ids(string prefix = "new")
    {
        var made = 0;
        return () => prefix + ++made;
    }

    /// <summary>A board with one of each kind of thing, as the design writes it.</summary>
    public const string Example = """
        {"type": "doc", "content": [
          {"type": "boardShape", "attrs": {"id": "s1", "x": 40, "y": 40, "width": 520, "height": 300,
                                           "shape": "rectangle", "color": "blue"}},
          {"type": "boardCard", "attrs": {"id": "c1", "x": 80, "y": 90, "width": 320, "height": 0, "color": null},
           "content": [
             {"type": "heading", "attrs": {"blockId": "h1", "level": 2}, "content": [{"type": "text", "text": "Friday"}]},
             {"type": "paragraph", "attrs": {"blockId": "p1"}, "content": [{"type": "text", "text": "Book the ferry"}]}]},
          {"type": "boardCard", "attrs": {"id": "c2", "x": 430, "y": 90, "width": 200, "height": 200, "color": "yellow", "group": "g1"},
           "content": [{"type": "paragraph", "attrs": {"blockId": "p2"}, "content": [{"type": "text", "text": "Ferry 07:40"}]}]},
          {"type": "boardLink", "attrs": {"id": "l1", "x": 80, "y": 420, "width": 260, "noteId": "note-1"}},
          {"type": "boardArrow", "attrs": {"id": "a1", "from": {"item": "c1"}, "to": {"x": 700, "y": 300.5},
                                           "ends": "end", "color": "gray"}},
          {"type": "boardInk", "attrs": {"id": "i1", "points": [10, 10, 14, 12.5, 19, 16], "width": 3, "color": "red"}}
        ]}
        """;
}

/// <summary>A whiteboard's document, read and written: the Mac's BoardDocumentTests.swift.</summary>
public sealed class BoardDocumentTests
{
    [Fact]
    public void TheSpecsExampleIsReadAndWrittenBackTheSame()
    {
        var board = BoardDocument.FromJson(Things.Example);
        Assert.NotNull(board);
        // Back to front, as written.
        Assert.Equal(["s1", "c1", "c2", "l1", "a1", "i1"], board.Items.Select(item => item.Id));

        Assert.Equal(new BoardKind.Shape(new Rect(40, 40, 520, 300), BoardShape.Rectangle, BoardColor.Blue), board.Items[0].Kind);
        var card = Assert.IsType<BoardKind.Card>(board.Items[1].Kind);
        Assert.Equal(new Rect(80, 90, 320, 0), card.Frame);
        Assert.Null(card.Color);
        Assert.Equal(2, card.Blocks.Length);
        Assert.Equal("heading", card.Blocks[0]["type"]?.StringValue);
        var sticky = Assert.IsType<BoardKind.Card>(board.Items[2].Kind);
        Assert.Equal(BoardColor.Yellow, sticky.Color);
        Assert.Equal("g1", board.Items[2].Group);
        Assert.Null(board.Items[1].Group);
        Assert.Equal(new BoardKind.Link(new Point(80, 420), 260, "note-1"), board.Items[3].Kind);
        Assert.Equal(new BoardKind.Arrow(BoardEnd.On("c1"), BoardEnd.At(700, 300.5), BoardHeads.End, BoardColor.Gray), board.Items[4].Kind);
        Assert.Equal(new BoardKind.Ink([new Point(10, 10), new Point(14, 12.5), new Point(19, 16)], 3, BoardColor.Red), board.Items[5].Kind);

        Assert.Equal(JsonValue.Parse(Things.Example), JsonValue.Parse(board.Json));
        Assert.Equal(board, BoardDocument.FromJson(board.Json));
        Assert.Equal("a1", board.Item("a1")?.Id);
        Assert.Null(board.Item("nobody"));
    }

    [Fact]
    public void AnEmptyDocumentAndAPagesDocumentReadAsABoardWithNothingOnIt()
    {
        // What the core makes a new whiteboard with.
        const string Bare = """{"type":"doc"}""";
        var empty = BoardDocument.FromJson(Bare);
        Assert.NotNull(empty);
        Assert.Empty(empty.Items);
        Assert.Equal(JsonValue.Parse(Bare), JsonValue.Parse(empty.Json));
        Assert.Equal(empty.Json, new BoardDocument().Json);

        // A paragraph at the top is nothing this version puts on a board.
        const string Page = """{"type":"doc","content":[{"type":"paragraph","content":[{"type":"text","text":"stray"}]}]}""";
        var board = BoardDocument.FromJson(Page);
        Assert.NotNull(board);
        Assert.Single(board.Items);
        // A node that is not the board's is kept as it is.
        Assert.IsType<BoardKind.Unknown>(board.Items[0].Kind);
        Assert.Equal(JsonValue.Parse(Page), JsonValue.Parse(board.Json));
    }

    [Theory]
    [InlineData("nonsense")]
    [InlineData("[]")]
    [InlineData("""{"type":"page"}""")]
    [InlineData("")]
    [InlineData("null")]
    [InlineData("""{"content":[]}""")]
    public void WhatIsNotADocumentIsNotABoard(string text) => Assert.Null(BoardDocument.FromJson(text));

    [Fact]
    public void NumbersAreWrittenInHalves()
    {
        var board = Things.Board(
            Things.Shape("s", new Rect(10.26, -3.74, 99.9, 50), BoardShape.Ellipse, BoardColor.Teal),
            new BoardItem("i", new BoardKind.Ink([new Point(0.1, 0.3), new Point(1.76, 2)], 3, BoardColor.Pink)));
        var written = JsonValue.Parse(board.Json);
        Assert.NotNull(written);
        var shape = written["content"]?.ArrayValue?[0]["attrs"];
        Assert.Equal(JsonValue.Of(10.5), shape?["x"]);
        Assert.Equal(JsonValue.Of(-3.5), shape?["y"]);
        Assert.Equal(JsonValue.Of(100), shape?["width"]);
        Assert.Equal(
            JsonValue.ArrayOf([JsonValue.Of(0), JsonValue.Of(0.5), JsonValue.Of(2), JsonValue.Of(2)]),
            written["content"]?.ArrayValue?[1]["attrs"]?["points"]);
        // A whole number has no fraction.
        Assert.True(board.Json.Contains("\"width\":100,") || board.Json.Contains("\"width\":100}"), board.Json);
    }

    [Fact]
    public void ABoardWrittenBySomethingElseIsOpenedWithoutHarm()
    {
        const string Odd = """
            {"type": "doc", "content": [
              {"type": "boardFrame", "attrs": {"id": "f1", "title": "from a later version"}, "content": [{"type": "paragraph"}]},
              {"type": "boardArrow", "attrs": {"id": "a1", "from": {"item": "nobody"}, "to": {"x": 5}}},
              {"type": "boardCard", "attrs": {"id": "c1", "x": 1e300, "y": null, "color": "mauve"}},
              {"type": "boardCard", "attrs": {"id": "c1", "x": 0, "y": 0, "width": 12}},
              {"type": "boardInk", "attrs": {"id": "i1", "points": [1, 2, 3, 4, 5], "color": "mauve", "width": -4}},
              {"type": "boardShape", "attrs": {"shape": "star", "width": 3, "height": 2}},
              {"type": "boardLink", "attrs": {"id": "l1"}},
              {"type": "boardCard"},
              "a string where a node should be"
            ]}
            """;
        var board = BoardDocument.FromJson(Odd, Things.Ids());
        Assert.NotNull(board);
        // Nothing is dropped, and what is not known is kept.
        Assert.Equal(9, board.Items.Length);
        Assert.IsType<BoardKind.Unknown>(board.Items[0].Kind);
        Assert.IsType<BoardKind.Unknown>(board.Items[8].Kind);
        // An end that names nothing is kept as written: where it is drawn is not the document's to say.
        Assert.Equal(new BoardKind.Arrow(BoardEnd.On("nobody"), BoardEnd.At(5, 0), BoardHeads.End, BoardColor.Gray), board.Items[1].Kind);
        Assert.Equal(new BoardKind.Card(new Rect(10_000_000, 0, 40, 0)), board.Items[2].Kind);
        // A second thing with an id already used gets one of its own.
        Assert.Equal("new1", board.Items[3].Id);
        Assert.Equal(new BoardKind.Card(new Rect(0, 0, 40, 0)), board.Items[3].Kind);
        Assert.Equal(new BoardKind.Ink([new Point(1, 2), new Point(3, 4)], 0.5, BoardColor.Gray), board.Items[4].Kind);
        Assert.Equal(new BoardKind.Shape(new Rect(0, 0, 40, 40), BoardShape.Rectangle, BoardColor.Gray), board.Items[5].Kind);
        // And a thing with no id.
        Assert.Equal("new2", board.Items[5].Id);
        Assert.Equal(new BoardKind.Link(default, 260, ""), board.Items[6].Kind);
        Assert.Equal(9, board.Items.Select(item => item.Id).Distinct().Count());

        // Written and read again, it is the same board, with the unknown as
        // it was. (What is not known and has no id is named afresh each
        // time it is read: there is nowhere in it to write a name.)
        var again = BoardDocument.FromJson(board.Json);
        Assert.NotNull(again);
        Assert.Equal(board.Items.Take(8), again.Items.Take(8));
        Assert.Equal(board.Items[8].Kind, again.Items[8].Kind);
        var written = JsonValue.Parse(board.Json)?["content"]?.ArrayValue;
        Assert.NotNull(written);
        Assert.Equal(
            JsonValue.Parse("""{"type":"boardFrame","attrs":{"id":"f1","title":"from a later version"},"content":[{"type":"paragraph"}]}"""),
            written[0]);
        Assert.Equal(JsonValue.Of("a string where a node should be"), written[8]);
    }

    [Fact]
    public void ACardsBlocksGoToAnEditorAndComeBack()
    {
        var board = BoardDocument.FromJson(Things.Example);
        var card = Assert.IsType<BoardKind.Card>(board!.Items[1].Kind);
        var forEditor = BoardDocument.CardDocument(card.Blocks);
        Assert.Equal("doc", JsonValue.Parse(forEditor)?["type"]?.StringValue);
        Assert.Equal(card.Blocks.ToArray(), BoardDocument.BlocksOfCardDocument(forEditor).ToArray());
        // An editor reads it as the blocks they are.
        var document = EditorDocument.FromJson(forEditor, BlockIds.Sequential());
        Assert.NotNull(document);
        Assert.Equal(["Friday", "Book the ferry"], document.Blocks.Select(block => block.Text.String));
        Assert.Empty(BoardDocument.BlocksOfCardDocument("""{"type":"doc"}"""));
        Assert.Empty(BoardDocument.BlocksOfCardDocument("nonsense"));
        Assert.Equal(JsonValue.ArrayOf([]), JsonValue.Parse(BoardDocument.CardDocument([]))?["content"]);
    }
}

/// <summary>What is done to a board: the Mac's BoardEditingTests.swift.</summary>
public sealed class BoardEditingTests
{
    private readonly BoardLayout layout = new();

    /// <summary>Two shapes, an arrow between them, and an arrow from the first to a point.</summary>
    private static BoardDocument Joined => Things.Board(
        Things.Shape("a", new Rect(0, 0, 100, 100)),
        Things.Shape("b", new Rect(300, 0, 100, 100)),
        Things.Arrow("ab", BoardEnd.On("a"), BoardEnd.On("b")),
        Things.Arrow("free", BoardEnd.On("a"), BoardEnd.At(50, 400)));

    [Fact]
    public void DeletingAThingLeavesItsArrowsWhereTheyWereAndUndoPutsThemBack()
    {
        var before = Joined;
        var history = new BoardHistory();
        history.Record(before);
        var board = before.Remove(["b"], layout);

        Assert.Equal(["a", "ab", "free"], board.Items.Select(item => item.Id));
        var arrow = Assert.IsType<BoardKind.Arrow>(board.Item("ab")!.Kind);
        // The end on what is left stays on it, and the other stays where it was, as a point.
        Assert.Equal(BoardEnd.On("a"), arrow.From);
        Assert.Equal(BoardEnd.At(300, 50), arrow.To);
        Assert.Equal(new Point(100, 50), board.EndsOfArrow("ab", layout)!.Value.From);

        var undone = history.Undo(board);
        // After Undo the arrow is on the thing again.
        Assert.Equal(before, undone);
        var redone = history.Redo(undone!);
        Assert.NotNull(redone);
        Assert.Null(redone.Item("b"));
    }

    [Fact]
    public void DeletingAnArrowWithItsThingDeletesBoth()
    {
        var board = Joined.Remove(["a", "ab"], layout);
        Assert.Equal(["b", "free"], board.Items.Select(item => item.Id));
        Assert.Equal(2, board.Remove(["nobody"], layout).Items.Length);
    }

    [Fact]
    public void MovingThingsMovesTheArrowsBetweenThemByFollowing()
    {
        var board = Joined.Move(["a"], new Vector(0, 200));
        Assert.Equal(new Rect(0, 200, 100, 100), board.FrameOf("a", layout));
        var free = Assert.IsType<BoardKind.Arrow>(board.Item("free")!.Kind);
        Assert.Equal(BoardEnd.On("a"), free.From);
        // An end that is a point stays, unless the arrow itself is moved.
        Assert.Equal(BoardEnd.At(50, 400), free.To);
        // The arrow follows what it is on.
        Assert.True(board.EndsOfArrow("ab", layout)!.Value.From.Y > 200);

        board = board.Move(["free", "b"], new Vector(10, 10));
        Assert.Equal(BoardEnd.At(60, 410), Assert.IsType<BoardKind.Arrow>(board.Item("free")!.Kind).To);
        Assert.Equal(new Point(310, 10), board.FrameOf("b", layout)!.Value.TopLeft);
    }

    [Fact]
    public void AStrokeAndALinkAndACardMoveToo()
    {
        var board = Things.Board(Things.Ink("i", [new Point(0, 0), new Point(10, 10)]), Things.Link("l", 5, 5), Things.Card("c", 1, 2))
            .Move(["i", "l", "c"], new Vector(100, -50));
        Assert.Equal(new BoardKind.Ink([new Point(100, -50), new Point(110, -40)], 3, BoardColor.Red), board.Items[0].Kind);
        Assert.Equal(new BoardKind.Link(new Point(105, -45), 260, "note"), board.Items[1].Kind);
        Assert.Equal(new Point(101, -48), board.FrameOf("c", layout)!.Value.TopLeft);
    }

    [Fact]
    public void ACardIsSizedByItsWidthAndItsLeastHeight()
    {
        var board = Things.Board(Things.Card("c", 0, 0), Things.Shape("s", new Rect(0, 0, 100, 100)), Things.Link("l", 0, 0));
        board = board.Resize("c", new Rect(10, 20, 500, 260));
        Assert.Equal(new BoardKind.Card(new Rect(10, 20, 500, 260)), board.Items[0].Kind);
        // Never smaller than forty.
        board = board.Resize("c", new Rect(10, 20, 5, 0));
        Assert.Equal(new BoardKind.Card(new Rect(10, 20, 40, 0)), board.Items[0].Kind);
        board = board.Resize("s", new Rect(1, 2, 3, 4));
        Assert.Equal(new BoardKind.Shape(new Rect(1, 2, 40, 40), BoardShape.Rectangle, BoardColor.Blue), board.Items[1].Kind);
        board = board.Resize("l", new Rect(7, 8, 300, 999));
        Assert.Equal(new BoardKind.Link(new Point(7, 8), 300, "note"), board.Items[2].Kind);
    }

    private static BoardDocument Five => new(new[] { "a", "b", "c", "d", "e" }.Select(id => Things.Card(id, 0, 0)));

    [Fact]
    public void BringingToFrontAndSendingToBackKeepTheOrderAmongThoseMoved()
    {
        var board = Five.BringToFront(["b", "d"]);
        Assert.Equal(["a", "c", "e", "b", "d"], board.Items.Select(item => item.Id));
        board = board.SendToBack(["e", "d"]);
        Assert.Equal(["e", "d", "a", "c", "b"], board.Items.Select(item => item.Id));
        board = board.BringToFront([]).SendToBack(["nobody"]);
        Assert.Equal(["e", "d", "a", "c", "b"], board.Items.Select(item => item.Id));
    }

    [Fact]
    public void GroupingGroupsMakesOneGroupAndASelectionTakesTheWholeGroup()
    {
        var board = Five.Group(["a", "b"], "g1").Group(["c", "d"], "g2");
        Assert.Equal(["a", "b"], board.WithGroups(["a"]).Order());
        Assert.Equal(["e"], board.WithGroups(["e"]));
        // One of each group, and a loose one: all five are one group.
        board = board.Group(["a", "c", "e"], "g3");
        Assert.Equal(["g3"], board.Items.Select(item => item.Group).Distinct());
        Assert.Equal(["a", "b", "c", "d", "e"], board.WithGroups(["d"]).Order());
        // One thing alone is no group.
        Assert.Null(Things.Board(Things.Card("x", 0, 0)).Group(["x"], "g").Items[0].Group);
    }

    [Fact]
    public void UngroupingLeavesNoGroupOfOne()
    {
        var board = new BoardDocument([.. new[] { "a", "b", "c" }.Select(id => Things.Card(id, 0, 0, group: "g")), Things.Card("d", 0, 0)]);
        // Ungrouping one of a group ungroups the group.
        Assert.All(board.Ungroup(["a"]).Items, item => Assert.Null(item.Group));

        var two = new BoardDocument(new[] { "a", "b" }.Select(id => Things.Card(id, 0, 0, group: "g"))).Remove(["a"], layout);
        // A group that is left with one thing is no group.
        Assert.Equal([null], two.Items.Select(item => item.Group));
    }

    [Fact]
    public void ACopyKeepsItsArrowsAndGroupsAmongItselfAndLetsGoOfTheRest()
    {
        var board = Joined.Group(["a", "b"], "g");
        // The first shape and both arrows, without the second shape.
        var copy = board.Copied(["a", "ab", "free"], layout);
        Assert.Equal(["a", "ab", "free"], copy.Items.Select(item => item.Id));
        // One of a group, copied alone, is in no group.
        Assert.Null(copy.Items[0].Group);
        var arrow = Assert.IsType<BoardKind.Arrow>(copy.Items[1].Kind);
        Assert.Equal(BoardEnd.On("a"), arrow.From);
        // An end on what was not copied is a point where it was.
        Assert.Equal(BoardEnd.At(300, 50), arrow.To);

        var (pasted, ids) = board.Paste(copy, new Vector(16, 16), Things.Ids());
        Assert.Equal(["new1", "new2", "new3"], ids.Order());
        // In front, in their order.
        Assert.Equal(["a", "b", "ab", "free", "new1", "new2", "new3"], pasted.Items.Select(item => item.Id));
        Assert.Equal(new Rect(16, 16, 100, 100), pasted.FrameOf("new1", layout));
        var made = Assert.IsType<BoardKind.Arrow>(pasted.Item("new2")!.Kind);
        // The copy's arrow is on the copy.
        Assert.Equal(BoardEnd.On("new1"), made.From);
        Assert.Equal(BoardEnd.At(316, 66), made.To);
        // What was copied from is as it was.
        Assert.Equal("g", pasted.Item("a")?.Group);
    }

    [Fact]
    public void AGroupCopiedWholeIsAGroupOfItsOwn()
    {
        var board = new BoardDocument(new[] { "a", "b" }.Select(id => Things.Card(id, 0, 0, group: "g")));
        var (pasted, ids) = board.Paste(board.Copied(["a", "b"], layout), default, Things.Ids());
        var groups = pasted.Items.Where(item => ids.Contains(item.Id)).Select(item => item.Group).Distinct().ToList();
        // The copies are grouped with each other, not with what they were copied from.
        Assert.Single(groups);
        Assert.NotNull(groups[0]);
        Assert.NotEqual("g", groups[0]);
    }

    [Fact]
    public void PastingTwiceMakesThingsWithIdsOfTheirOwn()
    {
        var board = Things.Board(Things.Card("a", 0, 0));
        var copy = board.Copied(["a"], layout);
        var (once, first) = board.Paste(copy, new Vector(16, 16));
        var (twice, second) = once.Paste(copy, new Vector(32, 32));
        Assert.Empty(first.Intersect(second));
        Assert.Equal(3, twice.Items.Select(item => item.Id).Distinct().Count());
    }

    [Fact]
    public void ColourReachesWhatHasOneAndNoColourOnlyCards()
    {
        var nowhere = new Rect(0, 0, 0, 0);
        var board = Things.Board(
            Things.Card("c", 0, 0, color: BoardColor.Yellow), Things.Shape("s", nowhere),
            Things.Arrow("a", BoardEnd.At(0, 0), BoardEnd.At(0, 0)), Things.Ink("i", []), Things.Link("l", 0, 0));
        board = board.SetColor(BoardColor.Pink, ["c", "s", "a", "i", "l"]);
        Assert.Equal(new BoardKind.Card(new Rect(0, 0, 320, 0), BoardColor.Pink), board.Items[0].Kind);
        Assert.Equal(new BoardKind.Shape(nowhere, BoardShape.Rectangle, BoardColor.Pink), board.Items[1].Kind);
        Assert.Equal(new BoardKind.Arrow(BoardEnd.At(0, 0), BoardEnd.At(0, 0), BoardHeads.End, BoardColor.Pink), board.Items[2].Kind);
        Assert.Equal(new BoardKind.Ink([], 3, BoardColor.Pink), board.Items[3].Kind);
        board = board.SetColor(null, ["c", "s"]);
        Assert.Equal(new BoardKind.Card(new Rect(0, 0, 320, 0)), board.Items[0].Kind);
        // A shape always has a colour.
        Assert.Equal(new BoardKind.Shape(nowhere, BoardShape.Rectangle, BoardColor.Pink), board.Items[1].Kind);
    }

    [Fact]
    public void AnArrowsEndIsPutOnAThingAndTakenOff()
    {
        var board = Joined.SetEnd(BoardEnd.At(9, 9), "ab", isFrom: true).SetEnd(BoardEnd.On("a"), "ab", isFrom: false);
        Assert.Equal(new BoardKind.Arrow(BoardEnd.At(9, 9), BoardEnd.On("a"), BoardHeads.End, BoardColor.Gray), board.Items[2].Kind);
        board = board.SetEnd(BoardEnd.On("a"), "a", isFrom: true);
        Assert.Equal(new BoardKind.Shape(new Rect(0, 0, 100, 100), BoardShape.Rectangle, BoardColor.Blue), board.Items[0].Kind);
    }

    [Fact]
    public void AHundredStepsAreKeptAndANewStepEndsWhatCouldBeRedone()
    {
        var history = new BoardHistory();
        Assert.False(history.CanUndo || history.CanRedo);
        Assert.Null(history.Undo(new BoardDocument()));
        for (var step = 0; step < 130; step++) history.Record(Things.Board(Things.Card("c", step, 0)));
        var board = Things.Board(Things.Card("c", 130, 0));
        var undone = 0;
        while (history.Undo(board) is { } before)
        {
            board = before;
            undone++;
        }
        Assert.Equal(BoardHistory.Limit, undone);
        // The oldest thirty are gone.
        Assert.Equal(30, board.FrameOf("c", new BoardLayout())?.Left);
        Assert.True(history.CanRedo);
        board = history.Redo(board)!;
        Assert.Equal(31, board.FrameOf("c", new BoardLayout())?.Left);
        // Something new is done: what was undone can no longer be redone.
        history.Record(board);
        Assert.False(history.CanRedo);
        history.Clear();
        Assert.False(history.CanUndo);
    }
}

/// <summary>Where things are on a board: the Mac's BoardGeometryTests.swift.</summary>
public sealed class BoardGeometryTests
{
    [Fact]
    public void ACardIsAsTallAsItsTextOrAsItWasPulled()
    {
        var board = Things.Board(Things.Card("c", 10, 20), Things.Card("tall", 0, 0, least: 300), Things.Link("l", 5, 5));
        // The text is 60 tall, with 12 above it and 12 below.
        var layout = new BoardLayout(new Dictionary<string, double> { ["c"] = 60, ["tall"] = 60 });
        Assert.Equal(new Rect(10, 20, 320, 84), board.FrameOf("c", layout));
        Assert.Equal(new Rect(0, 0, 320, 300), board.FrameOf("tall", layout));
        layout.CardHeights["tall"] = 400;
        // Never shorter than its text.
        Assert.Equal(424, board.FrameOf("tall", layout)?.Height);
        Assert.Equal(new Rect(5, 5, 260, 40), board.FrameOf("l", layout));
        // A card nobody has measured yet is a line tall.
        Assert.Equal(44, board.FrameOf("c", new BoardLayout())?.Height);
        Assert.Null(board.FrameOf("nobody", layout));
    }

    [Fact]
    public void AnArrowMeetsTheEdgeOfWhatItJoinsOnTheWayToItsMiddle()
    {
        // Its middle is (200, 150).
        var frame = new Rect(100, 100, 200, 100);
        // From the right, the left, above and below.
        Assert.True(Things.Close(BoardGeometry.Edge(frame, BoardShape.Rectangle, new Point(900, 150)), new Point(300, 150)));
        Assert.True(Things.Close(BoardGeometry.Edge(frame, BoardShape.Rectangle, new Point(-900, 150)), new Point(100, 150)));
        Assert.True(Things.Close(BoardGeometry.Edge(frame, BoardShape.Rectangle, new Point(200, -50)), new Point(200, 100)));
        Assert.True(Things.Close(BoardGeometry.Edge(frame, BoardShape.Rectangle, new Point(200, 950)), new Point(200, 200)));
        // Toward a corner, the corner.
        Assert.True(Things.Close(BoardGeometry.Edge(frame, BoardShape.Rectangle, new Point(400, 250)), new Point(300, 200)));
        // An ellipse and a diamond are met on their own outlines.
        Assert.True(Things.Close(BoardGeometry.Edge(frame, BoardShape.Ellipse, new Point(900, 150)), new Point(300, 150)));
        var onEllipse = BoardGeometry.Edge(frame, BoardShape.Ellipse, new Point(400, 250));
        Assert.True(Math.Abs(Math.Pow((onEllipse.X - 200) / 100, 2) + Math.Pow((onEllipse.Y - 150) / 50, 2) - 1) < 0.001);
        // Inside the corner of its frame.
        Assert.True(onEllipse.X < 300 && onEllipse.Y < 200);
        var onDiamond = BoardGeometry.Edge(frame, BoardShape.Diamond, new Point(400, 250));
        Assert.True(Math.Abs(Math.Abs(onDiamond.X - 200) / 100 + Math.Abs(onDiamond.Y - 150) / 50 - 1) < 0.001);
        // Toward its own middle there is no way to go: the middle.
        Assert.True(Things.Close(BoardGeometry.Edge(frame, BoardShape.Ellipse, new Point(200, 150)), new Point(200, 150)));
    }

    [Fact]
    public void AnArrowBetweenTwoThingsRunsFromEdgeToEdge()
    {
        var board = Things.Board(
            Things.Shape("a", new Rect(0, 0, 100, 100)),
            Things.Shape("b", new Rect(300, 0, 100, 100), BoardShape.Ellipse),
            Things.Arrow("ab", BoardEnd.On("a"), BoardEnd.On("b")),
            Things.Arrow("free", BoardEnd.On("a"), BoardEnd.At(50, 400)));
        var ends = board.EndsOfArrow("ab", new BoardLayout())!.Value;
        Assert.True(Things.Close(ends.From, new Point(100, 50)));
        Assert.True(Things.Close(ends.To, new Point(300, 50)));
        var free = board.EndsOfArrow("free", new BoardLayout())!.Value;
        Assert.True(Things.Close(free.From, new Point(50, 100)));
        Assert.True(Things.Close(free.To, new Point(50, 400)));
        // Its frame holds both ends, with room for its head.
        var frame = board.FrameOf("ab", new BoardLayout())!.Value;
        Assert.True(frame.Contains(ends.From) && frame.Contains(ends.To));
        // A shape is no arrow.
        Assert.Null(board.EndsOfArrow("a", new BoardLayout()));
    }

    [Fact]
    public void AnEndThatNamesNothingIsWhereTheArrowWouldHaveBegun()
    {
        var board = Things.Board(
            Things.Arrow("lost", BoardEnd.On("nobody"), BoardEnd.At(30, 40)),
            Things.Shape("s", new Rect(0, 0, 100, 100)),
            Things.Arrow("self", BoardEnd.On("s"), BoardEnd.On("s")));
        var lost = board.EndsOfArrow("lost", new BoardLayout())!.Value;
        Assert.Equal(default, lost.From);
        Assert.Equal(new Point(30, 40), lost.To);
        var own = board.EndsOfArrow("self", new BoardLayout())!.Value;
        // An arrow from a thing to itself has no length.
        Assert.True(Things.Close(own.From, own.To));
        Assert.NotNull(board.Bounds(new BoardLayout()));
    }

    [Fact]
    public void TheFrontmostThingUnderAPointIsFound()
    {
        var board = Things.Board(
            Things.Shape("back", new Rect(0, 0, 400, 400)),
            Things.Card("card", 100, 100, width: 200, least: 100),
            Things.Shape("oval", new Rect(500, 0, 200, 100), BoardShape.Ellipse),
            Things.Shape("gem", new Rect(500, 200, 200, 100), BoardShape.Diamond),
            Things.Ink("ink", [new Point(0, 600), new Point(100, 600), new Point(100, 700)]),
            Things.Arrow("arrow", BoardEnd.At(300, 600), BoardEnd.At(400, 700)),
            new BoardItem("odd", new BoardKind.Unknown(JsonValue.Of("?"))));
        var layout = new BoardLayout();
        string? At(double x, double y) => board.ItemAt(new Point(x, y), layout, 4);
        // The card is in front of the shape.
        Assert.Equal("card", At(150, 150));
        Assert.Equal("back", At(50, 50));
        Assert.Null(At(450, 450));
        // In the corner of an ellipse's frame, and of a diamond's, is outside the shape.
        Assert.Null(At(505, 5));
        Assert.Equal("oval", At(600, 50));
        Assert.Null(At(510, 210));
        Assert.Equal("gem", At(600, 250));
        // A stroke and an arrow are found within reach of their line, and not beyond it.
        Assert.Equal("ink", At(50, 603));
        Assert.Null(At(50, 612));
        Assert.Equal("arrow", At(350, 652));
        Assert.Null(At(350, 680));
    }

    [Fact]
    public void ABoxSelectsWhatItTouches()
    {
        var board = Things.Board(
            Things.Shape("a", new Rect(0, 0, 100, 100)),
            Things.Shape("b", new Rect(300, 0, 100, 100)),
            Things.Ink("i", [new Point(0, 300), new Point(50, 350)]));
        Assert.Equal(["a"], board.ItemsTouching(new Rect(90, 90, 20, 20), new BoardLayout()));
        Assert.Equal(["a", "b", "i"], board.ItemsTouching(new Rect(-10, -10, 500, 500), new BoardLayout()).Order());
        Assert.Empty(board.ItemsTouching(new Rect(150, 150, 20, 20), new BoardLayout()));
        Assert.Equal(Rect.Union(new Rect(0, 0, 400, 351.5), new Rect(-1.5, 298.5, 53, 53)), board.Bounds(new BoardLayout()));
        Assert.Null(new BoardDocument().Bounds(new BoardLayout()));
    }

    [Fact]
    public void HowFarAPointIsFromALine()
    {
        Point[] line = [new(0, 0), new(10, 0)];
        Assert.Equal(3, BoardGeometry.Distance(new Point(5, 3), line));
        // Past its end, to its end.
        Assert.Equal(5, BoardGeometry.Distance(new Point(14, 3), line));
        Assert.Equal(5, BoardGeometry.Distance(new Point(3, 4), [new Point(0, 0)]));
        Assert.Equal(double.PositiveInfinity, BoardGeometry.Distance(default, []));
    }
}

/// <summary>Lining things up, and a stroke of the pen: the Mac's BoardSnapTests.swift.</summary>
public sealed class BoardSnapTests
{
    /// <summary>Its edges are at 100 and 300, and at 100 and 200; its middles at 200 and 150.</summary>
    private static readonly Rect Other = new(100, 100, 200, 100);

    [Fact]
    public void AnEdgeCatchesOnAnEdgeWithinReachAndNotBeyond()
    {
        // Four short of lining up left edges.
        var near = BoardSnap.Move(new Rect(96, 400, 50, 50), [Other], 6);
        Assert.Equal(new Vector(4, 0), near.Offset);
        Assert.Equal([new BoardGuide(true, 100, 100, 450)], near.Guides);
        // Seven away is beyond reach.
        var far = BoardSnap.Move(new Rect(93, 400, 50, 50), [Other], 6);
        Assert.Equal(default, far.Offset);
        Assert.Empty(far.Guides);
        // A right edge on a left edge, and a top on a bottom, both at once.
        var corner = BoardSnap.Move(new Rect(48, 203, 50, 50), [Other], 6);
        Assert.Equal(new Vector(2, -3), corner.Offset);
        Assert.Equal(2, corner.Guides.Count);
    }

    [Fact]
    public void MiddlesCatchOnMiddles()
    {
        // Its middle, 203, goes to 200.
        var snapped = BoardSnap.Move(new Rect(178, 500, 50, 50), [Other], 6);
        Assert.Equal(new Vector(-3, 0), snapped.Offset);
        Assert.Equal(200, snapped.Guides[0].Position);
    }

    [Fact]
    public void TheNearestOfTwoCatchesWins()
    {
        // One from the first, two from the second.
        var snapped = BoardSnap.Move(new Rect(101, 400, 50, 50), [Other, new Rect(103, 600, 10, 10)], 6);
        Assert.Equal(-1, snapped.Offset.X);
    }

    [Fact]
    public void NothingToCatchOnMovesNothing()
    {
        Assert.Equal(default, BoardSnap.Move(new Rect(0, 0, 10, 10), [], 6).Offset);
        Assert.Equal(50, BoardSnap.Edge(50, vertical: true, [], 6).Value);
    }

    [Fact]
    public void OneEdgeBeingDraggedCatchesToo()
    {
        var snapped = BoardSnap.Edge(297, vertical: true, [Other], 6);
        Assert.Equal(300, snapped.Value);
        Assert.True(snapped.Guide?.IsVertical);
        var level = BoardSnap.Edge(152, vertical: false, [Other], 6);
        Assert.Equal(150, level.Value);
        Assert.False(level.Guide?.IsVertical);
        Assert.Null(BoardSnap.Edge(290, vertical: true, [Other], 6).Guide);
    }

    [Fact]
    public void AStrokeIsThinnedAndKeepsItsEnds()
    {
        var line = Enumerable.Range(0, 200).Select(x => new Point(x, 0)).ToList();
        Assert.Equal([new Point(0, 0), new Point(199, 0)], BoardInk.Thinned(line).ToArray());
        // A corner is kept.
        List<Point> bent = [.. Enumerable.Range(0, 51).Select(x => new Point(x, 0)), .. Enumerable.Range(1, 50).Select(y => new Point(50, y))];
        Assert.Equal([new Point(0, 0), new Point(50, 0), new Point(50, 50)], BoardInk.Thinned(bent).ToArray());
        // A wobble smaller than the tolerance goes, a larger one stays.
        Point[] wobble = [new(0, 0), new(5, 0.3), new(10, 0), new(15, 4), new(20, 0)];
        Assert.Equal([new Point(0, 0), new Point(10, 0), new Point(15, 4), new Point(20, 0)], BoardInk.Thinned(wobble).ToArray());
        // Too few to thin come back as they are.
        Assert.Equal([new Point(1, 1)], BoardInk.Thinned([new Point(1, 1)]).ToArray());
        Assert.Empty(BoardInk.Thinned([]));
        // A stroke that ends where it began keeps its shape.
        Point[] loop = [new(0, 0), new(10, 0), new(10, 10), new(0, 10), new(0, 0)];
        Assert.Equal(loop, BoardInk.Thinned(loop).ToArray());
    }

    [Fact]
    public void AStrokesPathGoesFromItsFirstPointToItsLast()
    {
        Point[] points = [new(0, 0), new(10, 10), new(20, 0)];
        var path = BoardInk.Path(points);
        Assert.Equal(0, path.Bounds.Left);
        Assert.Equal(20, path.Bounds.Right);
        Assert.True(BoardInk.Path([]).IsEmpty());
        // One point is a dot: something to draw.
        Assert.False(BoardInk.Path([new Point(5, 5)]).IsEmpty());
    }
}
