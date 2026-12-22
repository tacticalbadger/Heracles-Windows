using System.Windows;
using Heracles.MindMap;
using Heracles.Whiteboard;

namespace Heracles.Tests.MindMap;

/// <summary>What is done to a map: the Mac's MindMapEditingTests.swift.</summary>
public sealed partial class MindMapEditingTests
{
    private static MapPlace Child(string of, int? at = null, MapSide? side = null) => new MapPlace.Child(of, at, side);

    private static MapPlace Floating(double x = 0, double y = 0) => new MapPlace.Floating(new Point(x, y));

    private static string Boundary(string id, params string[] topics) => Maps.Boundary(id, string.Join(", ", topics.Select(topic => $"'{topic}'")));

    private static IEnumerable<string> Ids(IEnumerable<MapBoundary> boundaries) => boundaries.Select(boundary => boundary.Id);

    private static IEnumerable<string> Ids(IEnumerable<MapRelation> relations) => relations.Select(relation => relation.Id);

    /// <summary>
    /// A centre "c" with children "a", "b", "c2" and "d" in a map of one
    /// side, so that runs are plain.
    /// </summary>
    private static readonly string FourInARow = Maps.Json(
        ["'id': 'c', 'structure': 'right'", "'id': 'a', 'parent': 'c'", "'id': 'b', 'parent': 'c'", "'id': 'c2', 'parent': 'c'", "'id': 'd', 'parent': 'c'"]);

    // New topics

    [Fact]
    public void ANewChildOfAFoldedTopicUnfoldsIt()
    {
        var counter = Maps.Counter();
        var map = Maps.Read(Maps.Json(["'id': 'c'", "'id': 'a', 'parent': 'c', 'folded': true", "'id': 'a1', 'parent': 'a'"]));
        Assert.Equal("n1", map.AddChild("a", counter));
        Assert.Equal(["a1", "n1"], map.ChildrenOf("a"));
        Assert.False(map.Topic("a")!.Folded);
        Assert.Equal("n2", map.AddChild("a", counter, at: 0));
        Assert.Equal(["n2", "a1", "n1"], map.ChildrenOf("a"));
        Assert.Null(map.AddChild("ghost", counter));
    }

    [Fact]
    public void ANewMainTopicGetsTheSideGivenElseTheSideWithFewerAndRightOnATie()
    {
        var counter = Maps.Counter();
        var map = new MindMapDocument(counter);
        var made = new List<string>();
        for (var turn = 0; turn < 3; turn++) made.Add(map.AddChild("n1", counter)!);
        var given = map.AddChild("n1", counter, side: MapSide.Right)!;
        var next = map.AddChild("n1", counter)!;
        Assert.Equal(Maps.Of<MapSide?>(MapSide.Right, MapSide.Left, MapSide.Right), made.Select(id => map.Topic(id)!.Side));
        Assert.Equal(MapSide.Right, map.Topic(given)!.Side);
        Assert.Equal(MapSide.Left, map.Topic(next)!.Side);
    }

    [Fact]
    public void ANewMainTopicLeavesTheOthersOnTheirSides()
    {
        // "a" and "b" have no side of their own: "a" is right and "b" left
        // by counting. A topic put before them does not turn them round.
        var map = Maps.Read(Maps.Json(["'id': 'c'", "'id': 'a', 'parent': 'c'", "'id': 'b', 'parent': 'c'"]));
        var id = map.AddChild("c", Maps.Counter(), at: 0, side: MapSide.Left)!;
        Assert.Equal(MapSide.Left, map.SideOf(id));
        Assert.Equal(MapSide.Right, map.SideOf("a"));
        Assert.Equal(MapSide.Left, map.SideOf("b"));
    }

    [Fact]
    public void ANewMainTopicGetsTheFirstColourTheFewestMainTopicsHave()
    {
        var counter = Maps.Counter();
        var fresh = new MindMapDocument(counter);
        var colours = new List<BoardColor?>();
        for (var turn = 0; turn < 10; turn++) colours.Add(fresh.Topic(fresh.AddChild("n1", counter)!)!.Color);
        Assert.Equal([.. MindMapDocument.BranchColors.Select(color => (BoardColor?)color), BoardColor.Blue], colours);

        var map = Maps.Read(Maps.Json(
            ["'id': 'c'", "'id': 'a', 'parent': 'c', 'color': 'blue'", "'id': 'b', 'parent': 'c', 'color': 'blue'", "'id': 'a1', 'parent': 'a', 'color': 'green'"]));
        // A colour below the main topics does not count.
        Assert.Equal(BoardColor.Green, map.Topic(map.AddChild("c", counter)!)!.Color);
    }

    [Fact]
    public void NoOtherNewTopicGetsAColourOrASide()
    {
        var counter = Maps.Counter();
        var map = Maps.Read(Maps.Json(["'id': 'c'", "'id': 'a', 'parent': 'c', 'side': 'left'", "'id': 'a1', 'parent': 'a'", "'id': 'f', 'x': 0, 'y': 0"]));
        string?[] made =
        [
            map.AddChild("a", counter, side: MapSide.Left),
            map.AddSibling("a1", counter),
            map.AddParent("a1", counter),
            map.AddSibling("f", counter),
            map.AddChild("f", counter),
            map.AddFloating(new Point(5, 5), counter),
            map.AddSummary(["a1"], counter),
        ];
        Assert.All(made, Assert.NotNull);
        foreach (var id in made)
        {
            Assert.Null(map.Topic(id!)!.Color);
            Assert.Null(map.Topic(id!)!.Side);
        }

        var oneSided = Maps.Read(Maps.Json(["'id': 'c', 'structure': 'org'"]));
        var main = oneSided.AddChild("c", counter, side: MapSide.Left)!;
        // A main topic gets a colour whatever the centre's shape; only a map has sides.
        Assert.Equal(BoardColor.Blue, oneSided.Topic(main)!.Color);
        Assert.Null(oneSided.Topic(main)!.Side);
        var sibling = oneSided.AddSibling(main, counter)!;
        var parent = oneSided.AddParent(main, counter)!;
        Assert.Equal(BoardColor.Green, oneSided.Topic(sibling)!.Color);
        // Counted once the old one is under it.
        Assert.Equal(BoardColor.Blue, oneSided.Topic(parent)!.Color);
        Assert.Null(oneSided.Topic(sibling)!.Side);
        Assert.Null(oneSided.Topic(parent)!.Side);
        var deeper = oneSided.AddChild(main, counter)!;
        Assert.Null(oneSided.Topic(deeper)!.Color);
        Assert.Null(oneSided.Topic(deeper)!.Side);
    }

    [Fact]
    public void AddingASiblingOfTheCentreAddsAChild()
    {
        var counter = Maps.Counter();
        var map = new MindMapDocument(counter);
        Assert.Equal("n2", map.AddSibling("n1", counter));
        Assert.Equal(["n2"], map.ChildrenOf("n1"));
    }

    [Fact]
    public void ASiblingOfAMainTopicIsOnItsSide()
    {
        var counter = Maps.Counter();
        var map = Maps.Read(Maps.Json(
            ["'id': 'c'", "'id': 'a', 'parent': 'c', 'side': 'left'", "'id': 'b', 'parent': 'c', 'side': 'right'", "'id': 'a1', 'parent': 'a'"]));
        var below = map.AddSibling("a", counter)!;
        var above = map.AddSibling("a", counter, above: true)!;
        Assert.Equal([above, "a", below, "b"], map.ChildrenOf("c"));
        Assert.Equal(MapSide.Left, map.Topic(below)!.Side);
        Assert.Equal(MapSide.Left, map.Topic(above)!.Side);
        var inner = map.AddSibling("a1", counter, above: true)!;
        Assert.Equal([inner, "a1"], map.ChildrenOf("a"));
    }

    [Fact]
    public void ASiblingOfAFloatingTopicFloats48BelowIt()
    {
        var map = Maps.Read(Maps.Json(["'id': 'c'", "'id': 'f', 'x': 10, 'y': 20", "'id': 'g', 'x': 0, 'y': 0"]));
        var id = map.AddSibling("f", Maps.Counter())!;
        Assert.Equal(["f", id, "g"], map.Floating);
        Assert.Equal(new Point(10, 68), map.Topic(id)!.Position);
        Assert.Null(map.Topic(id)!.Parent);
    }

    [Fact]
    public void ASummarysTopicGetsNoSibling()
    {
        var map = Maps.Read(Maps.Json(["'id': 'c'", "'id': 'a', 'parent': 'c'", "'id': 's', 'parent': 'c', 'summary': ['a']"]));
        var before = map.Copy();
        Assert.Null(map.AddSibling("s", Maps.Counter()));
        Assert.Equal(before, map);
    }

    [Fact]
    public void ANewParentTakesTheOldTopicsPlaceSideAndPosition()
    {
        var counter = Maps.Counter();
        var map = Maps.Read(Maps.Json(
            ["'id': 'c'", "'id': 'a', 'parent': 'c', 'side': 'left'", "'id': 'b', 'parent': 'c', 'side': 'right'", "'id': 'f', 'x': 5, 'y': 6", "'id': 'g', 'x': 0, 'y': 0"],
            [Boundary("frame", "a")]));
        var parent = map.AddParent("a", counter)!;
        Assert.Equal([parent, "b"], map.ChildrenOf("c"));
        Assert.Equal(["a"], map.ChildrenOf(parent));
        Assert.Equal(MapSide.Left, map.Topic(parent)!.Side);
        Assert.Null(map.Topic("a")!.Side);
        // A boundary round the old topic is round the new one.
        Assert.Equal(Maps.Of(parent), map.Boundaries[0].Topics);

        var floater = map.AddParent("f", counter)!;
        Assert.Equal([floater, "g"], map.Floating);
        Assert.Equal(new Point(5, 6), map.Topic(floater)!.Position);
        Assert.Equal(floater, map.Topic("f")!.Parent);
        Assert.Null(map.Topic("f")!.Position);
    }

    [Fact]
    public void TheCentreAndASummarysTopicGetNoParent()
    {
        var counter = Maps.Counter();
        var map = Maps.Read(Maps.Json(["'id': 'c'", "'id': 'a', 'parent': 'c'", "'id': 's', 'parent': 'c', 'summary': ['a']"]));
        var before = map.Copy();
        Assert.Null(map.AddParent("c", counter));
        Assert.Null(map.AddParent("s", counter));
        Assert.Equal(before, map);
    }

    // Removing

    [Fact]
    public void RemovingATopicTakesEverythingUnderItAndTheBoundariesAndRelationshipsNamed()
    {
        var map = Maps.Read(Maps.Json(
            ["'id': 'c'", "'id': 'a', 'parent': 'c'", "'id': 'a1', 'parent': 'a'", "'id': 'sa', 'parent': 'a', 'summary': ['a1']", "'id': 'b', 'parent': 'c'", "'id': 'd', 'parent': 'c'"],
            [Boundary("g1", "b"), Boundary("g2", "d"), Maps.Relation("r1", "b", "d"), Maps.Relation("r2", "d", "b")]));
        map.Remove(["a", "g1", "r1", "c", "ghost"]);
        Assert.Equal(["c", "b", "d"], map.AllTopics);
        Assert.Null(map.Topic("a1"));
        Assert.Null(map.Topic("sa"));
        Assert.False(map.ChildOrder.ContainsKey("a"));
        Assert.Equal(["g2"], Ids(map.Boundaries));
        Assert.Equal(["r2"], Ids(map.Relations));
    }

    [Fact]
    public void RemovingKeepingChildrenPutsThemWhereTheirParentWas()
    {
        var map = Maps.Read(Maps.Json(
            ["'id': 'c'", "'id': 'a', 'parent': 'c', 'side': 'left'", "'id': 'a1', 'parent': 'a'", "'id': 'a2', 'parent': 'a'", "'id': 'b', 'parent': 'c', 'side': 'right'", "'id': 'b1', 'parent': 'b'"]));
        map.RemoveKeepingChildren(["a"]);
        Assert.Equal(["a1", "a2", "b"], map.ChildrenOf("c"));
        Assert.Equal("c", map.Topic("a1")!.Parent);
        // They stay on the side their parent was.
        Assert.Equal(MapSide.Left, map.SideOf("a1"));
        Assert.Equal(MapSide.Left, map.SideOf("a2"));
        Assert.Null(map.Topic("a"));
    }

    [Fact]
    public void AFloatingTopicsChildrenFloatEach48BelowTheLast()
    {
        var map = Maps.Read(Maps.Json(
            ["'id': 'c'", "'id': 'f', 'x': 10, 'y': 20", "'id': 'f1', 'parent': 'f'", "'id': 'f2', 'parent': 'f'", "'id': 'g', 'x': 0, 'y': 0"]));
        map.RemoveKeepingChildren(["f"]);
        Assert.Equal(["f1", "f2", "g"], map.Floating);
        Assert.Equal(new Point(10, 20), map.Topic("f1")!.Position);
        Assert.Equal(new Point(10, 68), map.Topic("f2")!.Position);
        Assert.Null(map.Topic("f1")!.Parent);
    }

    [Fact]
    public void TheCentreIsLeft()
    {
        var map = Maps.Read(Maps.Json(["'id': 'c'", "'id': 'a', 'parent': 'c'"]));
        var before = map.Copy();
        map.RemoveKeepingChildren(["c"]);
        Assert.Equal(before, map);
        map.Remove(["c"]);
        Assert.Equal(before, map);
    }

    // Moving

    [Fact]
    public void AMoveTakesTheRootsAndLeavesOutTheCentre()
    {
        var map = Maps.Read(Maps.Json(["'id': 'c'", "'id': 'a', 'parent': 'c'", "'id': 'a1', 'parent': 'a'", "'id': 'b', 'parent': 'c'"]));
        Assert.True(map.Move(["c", "a", "a1"], Child("b")));
        Assert.Equal(["b"], map.ChildrenOf("c"));
        Assert.Equal(["a"], map.ChildrenOf("b"));
        Assert.Equal(["a1"], map.ChildrenOf("a"));
        Assert.False(map.Move(["c"], Floating()));
    }

    [Fact]
    public void ATopicThatComesToHangFromTheCentreGetsABranchColour()
    {
        var map = Maps.Read(Maps.Json(
        [
            "'id': 'c', 'structure': 'right'", "'id': 'a', 'parent': 'c', 'color': 'blue'",
            "'id': 'b', 'parent': 'c', 'color': 'green'", "'id': 'a1', 'parent': 'a'",
            "'id': 'a2', 'parent': 'a', 'color': 'red'", "'id': 'x', 'parent': 'b', 'color': 'teal'",
            "'id': 'x1', 'parent': 'x'", "'id': 'x2', 'parent': 'x'", "'id': 'sx', 'parent': 'x', 'summary': ['x1', 'x2']",
        ]));
        // A deeper topic with no colour of its own gets the next one.
        Assert.True(map.Move(["a1"], Child("c")));
        Assert.Equal(BoardColor.Orange, map.Topic("a1")!.Color);
        // One with a colour of its own keeps it.
        Assert.True(map.Move(["a2"], Child("c")));
        Assert.Equal(BoardColor.Red, map.Topic("a2")!.Color);
        // A main topic moved among the main topics keeps its own.
        Assert.True(map.Move(["b"], Child("c", 0)));
        Assert.Equal("b", map.ChildrenOf("c")[0]);
        Assert.Equal(BoardColor.Green, map.Topic("b")!.Color);
        // A main topic moved under another topic keeps its own.
        Assert.True(map.Move(["b"], Child("a")));
        Assert.Equal(BoardColor.Green, map.Topic("b")!.Color);
        // A summary's topic that comes with what it sums up gets none;
        // those it sums up get one each, counted one after the other.
        Assert.True(map.Move(["x1", "x2"], Child("c")));
        Assert.Equal("c", map.Topic("sx")!.Parent);
        Assert.Equal(Maps.Of("x1", "x2"), map.Summary("sx")!.Value);
        Assert.Null(map.Topic("sx")!.Color);
        // Green, which no main topic has now, first.
        Assert.Equal(BoardColor.Green, map.Topic("x1")!.Color);
        Assert.Equal(BoardColor.Purple, map.Topic("x2")!.Color);
    }

    [Fact]
    public void AMainTopicMovedAmongMainTopicsKeepsWhatItHad()
    {
        var map = Maps.Read(Maps.Json(
        [
            "'id': 'c'", "'id': 'a', 'parent': 'c', 'side': 'right'", "'id': 'b', 'parent': 'c', 'side': 'right'",
            "'id': 'l', 'parent': 'c', 'side': 'left'", "'id': 'a1', 'parent': 'a'", "'id': 'a11', 'parent': 'a1'",
            "'id': 'f', 'x': 0, 'y': 0",
        ]));
        // Reordered among the main topics: it was there, and gets no colour.
        Assert.True(map.Move(["b"], Child("c", 0, MapSide.Right)));
        Assert.Equal("b", map.ChildrenOf("c")[0]);
        Assert.Null(map.Topic("b")!.Color);
        // To the other side of the map: the same.
        Assert.True(map.Move(["a"], Child("c", null, MapSide.Left)));
        Assert.Equal(MapSide.Left, map.Topic("a")!.Side);
        Assert.Null(map.Topic("a")!.Color);
        // A floating topic dragged to the centre comes to it.
        Assert.True(map.Move(["f"], Child("c")));
        Assert.Equal(BoardColor.Blue, map.Topic("f")!.Color);
        // So does a topic outdented onto it.
        map.Outdent("a1");
        Assert.Equal("c", map.Topic("a1")!.Parent);
        Assert.Equal(BoardColor.Green, map.Topic("a1")!.Color);
    }

    [Fact]
    public void AMoveUnderAParentThatIsNotThereChangesNothing()
    {
        var map = Maps.Read(FourInARow);
        var before = map.Copy();
        Assert.False(map.Move(["a"], Child("ghost")));
        Assert.Equal(before, map);
    }

    [Fact]
    public void ABranchCannotBeMovedIntoItself()
    {
        var map = Maps.Read(Maps.Json(
            ["'id': 'c'", "'id': 'a', 'parent': 'c'", "'id': 'a1', 'parent': 'a'", "'id': 'a11', 'parent': 'a1'", "'id': 'b', 'parent': 'c'"]));
        var before = map.Copy();
        Assert.False(map.Move(["a"], Child("a11")));
        Assert.False(map.Move(["a", "b"], Child("a", 0)));
        Assert.Equal(before, map);
    }

    [Fact]
    public void ASummarysTopicMovedBecomesAnOrdinaryOne()
    {
        var map = Maps.Read(Maps.Json(
            ["'id': 'c'", "'id': 'a', 'parent': 'c'", "'id': 'b', 'parent': 'c'", "'id': 's', 'parent': 'c', 'summary': ['a']", "'id': 's1', 'parent': 's'"]));
        Assert.True(map.Move(["s"], Child("b")));
        Assert.Null(map.Summary("s"));
        Assert.Equal(["s"], map.ChildrenOf("b"));
        Assert.Equal(["s1"], map.ChildrenOf("s"));
    }

    [Fact]
    public void SeveralTopicsMovedKeepTheirOrder()
    {
        var map = Maps.Read(FourInARow);
        Assert.True(map.Move(["d", "a"], Child("b")));
        Assert.Equal(["a", "d"], map.ChildrenOf("b"));
        Assert.Equal(["b", "c2"], map.ChildrenOf("c"));
    }

    [Fact]
    public void APlaceCountsTheChildrenLeftOnceWhatIsMovedIsTakenOut()
    {
        var map = Maps.Read(FourInARow);
        Assert.True(map.Move(["a"], Child("c", 1)));
        Assert.Equal(["b", "a", "c2", "d"], map.ChildrenOf("c"));
        Assert.True(map.Move(["b"], Child("c", 3)));
        Assert.Equal(["a", "c2", "d", "b"], map.ChildrenOf("c"));
    }

    [Fact]
    public void AFloatingPlacePutsTheFirstThereAndEachNext48Below()
    {
        var map = Maps.Read(Maps.Json(["'id': 'c'", "'id': 'a', 'parent': 'c', 'side': 'left'", "'id': 'b', 'parent': 'c'"]));
        Assert.True(map.Move(["a", "b"], Floating(100, 0.3)));
        Assert.Equal(["a", "b"], map.Floating);
        Assert.Equal(new Point(100, 0.5), map.Topic("a")!.Position);
        Assert.Equal(new Point(100, 48.5), map.Topic("b")!.Position);
        // A floating topic has no side.
        Assert.Null(map.Topic("a")!.Side);

        Assert.True(map.Move(["a"], Child("c", null, MapSide.Left)));
        Assert.Null(map.Topic("a")!.Position);
        Assert.Equal(MapSide.Left, map.Topic("a")!.Side);
    }

    [Fact]
    public void ShiftSwapsATopicWithTheNextOrPreviousSibling()
    {
        var map = Maps.Read(FourInARow);
        map.Shift("b", 1);
        Assert.Equal(["a", "c2", "b", "d"], map.ChildrenOf("c"));
        map.Shift("b", -1);
        map.Shift("b", -1);
        Assert.Equal(["b", "a", "c2", "d"], map.ChildrenOf("c"));
        var before = map.Copy();
        map.Shift("b", -1);
        map.Shift("c", 1);
        Assert.Equal(before, map);
    }

    [Fact]
    public void AMainTopicOfAMapShiftsAmongThoseOnItsSide()
    {
        // "a" and "d" are right and "b" left, by counting.
        var map = Maps.Read(Maps.Json(["'id': 'c'", "'id': 'a', 'parent': 'c'", "'id': 'b', 'parent': 'c'", "'id': 'd', 'parent': 'c'"]));
        map.Shift("a", 1);
        Assert.Equal(["d", "a"], map.RunOf("a"));
        Assert.Equal(MapSide.Left, map.SideOf("b"));
        Assert.Equal(MapSide.Right, map.SideOf("a"));
    }

    [Fact]
    public void IndentMakesATopicTheLastChildOfTheSiblingBeforeItUnfolded()
    {
        var map = Maps.Read(Maps.Json(
            ["'id': 'c', 'structure': 'right'", "'id': 'a', 'parent': 'c', 'folded': true", "'id': 'a1', 'parent': 'a'", "'id': 'b', 'parent': 'c'"]));
        map.Indent("b");
        Assert.Equal(["a1", "b"], map.ChildrenOf("a"));
        Assert.False(map.Topic("a")!.Folded);
        var before = map.Copy();
        map.Indent("a");
        map.Indent("a1");
        // The first of its siblings is not indented.
        Assert.Equal(before, map);
    }

    [Fact]
    public void OutdentPutsATopicAfterItsParent()
    {
        var map = Maps.Read(Maps.Json(
            ["'id': 'c'", "'id': 'a', 'parent': 'c', 'side': 'left'", "'id': 'a1', 'parent': 'a'", "'id': 'a2', 'parent': 'a'", "'id': 'b', 'parent': 'c', 'side': 'right'"]));
        map.Outdent("a1");
        Assert.Equal(["a", "a1", "b"], map.ChildrenOf("c"));
        Assert.Equal(MapSide.Left, map.SideOf("a1"));
    }

    [Fact]
    public void AMainTopicIsNotOutdented()
    {
        var map = Maps.Read(Maps.Json(["'id': 'c'", "'id': 'a', 'parent': 'c'", "'id': 'f', 'x': 0, 'y': 0", "'id': 'f1', 'parent': 'f'"]));
        var before = map.Copy();
        map.Outdent("a");
        map.Outdent("c");
        map.Outdent("f1");
        Assert.Equal(before, map);
    }

    // Between topics

    [Fact]
    public void ARelationshipIsNotMadeToItselfToWhatIsMissingOrTwiceOneWay()
    {
        var counter = Maps.Counter();
        var map = Maps.Read(Maps.Json(["'id': 'c'", "'id': 'a', 'parent': 'c'", "'id': 'b', 'parent': 'c'"]));
        Assert.Null(map.AddRelation("a", "a", counter));
        Assert.Null(map.AddRelation("a", "ghost", counter));
        Assert.NotNull(map.AddRelation("a", "b", counter));
        Assert.Null(map.AddRelation("a", "b", counter));
        Assert.NotNull(map.AddRelation("b", "a", counter));
        Assert.Equal(["a>b", "b>a"], map.Relations.Select(relation => $"{relation.From}>{relation.To}"));
    }

    [Fact]
    public void ABoundaryOrASummaryIsMadeOnlyOfTopicsThatCanBeGrouped()
    {
        var counter = Maps.Counter();
        var map = Maps.Read(Maps.Json(
            ["'id': 'c'", "'id': 'a', 'parent': 'c'", "'id': 'b', 'parent': 'c'", "'id': 'a1', 'parent': 'a'", "'id': 's', 'parent': 'c', 'summary': ['a']", "'id': 'f', 'x': 0, 'y': 0"]));
        Assert.True(map.CanGroup(["a1"]));
        // What is under a topic of the group is in it already.
        Assert.True(map.CanGroup(["a", "a1"]));
        Assert.False(map.CanGroup(["a1", "b"]));
        Assert.False(map.CanGroup(["c"]));
        Assert.False(map.CanGroup(["f"]));
        Assert.False(map.CanGroup(["s"]));
        Assert.False(map.CanGroup(["ghost"]));
        Assert.False(map.CanGroup([]));
        var before = map.Copy();
        Assert.Null(map.AddBoundary(["a1", "b"], counter));
        Assert.Null(map.AddSummary(["c"], counter));
        Assert.Equal(before, map);
    }

    [Fact]
    public void ABoundaryIsNotMadeAcrossTheTwoSidesOfAMap()
    {
        var map = Maps.Read(Maps.Json(["'id': 'c'", "'id': 'a', 'parent': 'c', 'side': 'right'", "'id': 'b', 'parent': 'c', 'side': 'left'"]));
        Assert.False(map.CanGroup(["a", "b"]));
        Assert.Null(map.AddBoundary(["a", "b"], Maps.Counter()));
        Assert.Empty(map.Boundaries);
    }

    [Fact]
    public void AGroupCoversTheLeastRunHoldingEveryRoot()
    {
        var map = Maps.Read(Maps.Json(
            ["'id': 'c', 'structure': 'right'", "'id': 'a', 'parent': 'c'", "'id': 'b', 'parent': 'c'", "'id': 'd', 'parent': 'c'", "'id': 'e', 'parent': 'c'", "'id': 'e1', 'parent': 'e'"]));
        var summary = map.AddSummary(["e1", "e", "b"], Maps.Counter())!;
        Assert.Equal(Maps.Of("b", "d", "e"), map.Summary(summary)!.Value);
        Assert.Equal("c", map.Topic(summary)!.Parent);
        Assert.Equal([summary], map.SummariesOf("c"));
    }

    [Fact]
    public void ABoundaryOfTwoWithOneBetweenTakesItIn()
    {
        var map = Maps.Read(FourInARow);
        var id = map.AddBoundary(["a", "c2"], Maps.Counter())!;
        Assert.Equal([new MapBoundary(id, ["a", "b", "c2"])], map.Boundaries);
    }

    [Fact]
    public void ARunThatWouldCutAcrossAnotherIsWidenedToHoldIt()
    {
        var counter = Maps.Counter();
        var map = Maps.Read(Maps.Json(
            ["'id': 'c', 'structure': 'right'", "'id': 'a', 'parent': 'c'", "'id': 'b', 'parent': 'c'", "'id': 'd', 'parent': 'c'", "'id': 'e', 'parent': 'c'", "'id': 's', 'parent': 'c', 'summary': ['d', 'e']"],
            [Boundary("g", "b", "d")]));
        var wide = map.AddBoundary(["a", "b"], counter)!;
        // Widened to hold g, and then the summary g cut across.
        Assert.Equal(new MapBoundary(wide, ["a", "b", "d", "e"]), map.Boundaries[^1]);
        var inside = map.AddBoundary(["b"], counter)!;
        // One inside another is not widened.
        Assert.Equal(new MapBoundary(inside, ["b"]), map.Boundaries[^1]);
    }

    [Fact]
    public void AGroupAlreadyThereForTheSameRunIsNotMadeAgain()
    {
        var counter = Maps.Counter();
        var map = Maps.Read(FourInARow);
        Assert.NotNull(map.AddBoundary(["a", "b"], counter));
        Assert.Null(map.AddBoundary(["b", "a"], counter));
        // A summary is not a boundary.
        Assert.NotNull(map.AddSummary(["a", "b"], counter));
        Assert.Null(map.AddSummary(["a", "b"], counter));
        Assert.Single(map.Boundaries);
        Assert.Single(map.SummariesOf("c"));
    }

    // Runs

    private static readonly string[] Row =
        ["'id': 'c', 'structure': 'right'", "'id': 'a', 'parent': 'c'", "'id': 'b', 'parent': 'c'", "'id': 'c2', 'parent': 'c'", "'id': 'd', 'parent': 'c'"];

    [Fact]
    public void ATopicShiftedAboutInsideABoundaryStaysInIt()
    {
        var map = Maps.Read(Maps.Json(Row, [Boundary("g", "b", "c2")]));
        map.Shift("b", 1);
        Assert.Equal(["a", "c2", "b", "d"], map.ChildrenOf("c"));
        Assert.Equal(Maps.Of("c2", "b"), map.Boundaries[0].Topics);
    }

    [Fact]
    public void OneShiftedOutPastItsEdgeIsOut()
    {
        var map = Maps.Read(Maps.Json(Row, [Boundary("g", "b", "c2")]));
        map.Shift("c2", 1);
        Assert.Equal(["a", "b", "d", "c2"], map.ChildrenOf("c"));
        // And "d" is not in.
        Assert.Equal(Maps.Of("b"), map.Boundaries[0].Topics);
    }

    [Fact]
    public void MovingATopicOutOfABoundaryLeavesTheBoundaryRoundTheRest()
    {
        var map = Maps.Read(Maps.Json(Row, [Boundary("g", "a", "b", "c2")]));
        Assert.True(map.Move(["b"], Child("d")));
        Assert.Equal(Maps.Of("a", "c2"), map.Boundaries[0].Topics);
    }

    [Fact]
    public void MovingTheOnlyTopicOfASummaryRemovesTheSummaryAndKeepsItsTopicAsAChild()
    {
        var map = Maps.Read(Maps.Json(
            ["'id': 'c', 'structure': 'right'", "'id': 'a', 'parent': 'c'", "'id': 'b', 'parent': 'c'", "'id': 's', 'parent': 'c', 'summary': ['a']", "'id': 's1', 'parent': 's'"]));
        // Moved under a parent the summary would go with it; floating, it
        // has no siblings to sum up.
        Assert.True(map.Move(["a"], Floating()));
        Assert.Null(map.Summary("s"));
        // Where it lay, after what it summed up.
        Assert.Equal(["s", "b"], map.ChildrenOf("c"));
        Assert.Equal(["s1"], map.ChildrenOf("s"));
    }

    [Fact]
    public void ATopicDroppedBetweenTwoOfABoundaryIsInsideIt()
    {
        var map = Maps.Read(Maps.Json([.. Row, "'id': 'f', 'x': 0, 'y': 0"], [Boundary("g", "b", "c2")]));
        Assert.True(map.Move(["f"], Child("c", 2)));
        Assert.Equal(Maps.Of("b", "f", "c2"), map.Boundaries[0].Topics);
    }

    [Fact]
    public void DeletingABranchTakesItsRelationshipsAndShrinksItsBoundary()
    {
        var map = Maps.Read(Maps.Json(
            ["'id': 'c', 'structure': 'right'", "'id': 'a', 'parent': 'c'", "'id': 'b', 'parent': 'c'", "'id': 'b1', 'parent': 'b'", "'id': 'd', 'parent': 'c'"],
            [Boundary("g", "a", "b", "d"), Maps.Relation("r1", "b1", "a"), Maps.Relation("r2", "a", "d")]));
        map.Remove(["b"]);
        Assert.Equal(Maps.Of("a", "d"), map.Boundaries[0].Topics);
        Assert.Equal(["r2"], Ids(map.Relations));
    }

    [Fact]
    public void UndoingItPutsThemBack()
    {
        var map = Maps.Read(Maps.Json(
            ["'id': 'c', 'structure': 'right'", "'id': 'a', 'parent': 'c'", "'id': 'b', 'parent': 'c'", "'id': 'b1', 'parent': 'b'", "'id': 's', 'parent': 'c', 'summary': ['b']", "'id': 'd', 'parent': 'c'"],
            [Boundary("g", "b"), Maps.Relation("r1", "b1", "a"), Maps.Relation("r2", "a", "d")]));
        var before = map.Copy();
        var saved = map.Json;
        map.Remove(["b"]);
        Assert.Empty(map.Boundaries);
        Assert.Equal(["r2"], Ids(map.Relations));
        Assert.Null(map.Summary("s"));
        // Undo puts back the map that was kept, and that map is the one
        // that was saved, every boundary, summary and relationship in it.
        map = before;
        Assert.Equal(MindMapDocument.FromJson(saved), map);
        Assert.Equal([new MapBoundary("g", ["b"])], map.Boundaries);
        Assert.Equal(["r1", "r2"], Ids(map.Relations));
        Assert.Equal(Maps.Of("b"), map.Summary("s")!.Value);
        Assert.Equal(["b1"], map.ChildrenOf("b"));
    }

    [Fact]
    public void DeletingEveryTopicASummarySumsUpLeavesItsTopicAndItsChildren()
    {
        var map = Maps.Read(Maps.Json(
            ["'id': 'c', 'structure': 'right'", "'id': 'a', 'parent': 'c'", "'id': 'b', 'parent': 'c'", "'id': 'd', 'parent': 'c'", "'id': 's', 'parent': 'c', 'summary': ['a', 'b']", "'id': 's1', 'parent': 's'"]));
        map.Remove(["a", "b"]);
        Assert.Null(map.Summary("s"));
        Assert.Equal(["s", "d"], map.ChildrenOf("c"));
        Assert.Equal(["s1"], map.ChildrenOf("s"));
    }

    [Fact]
    public void ChangingAMapToOneSideTakesInWhatComesToLieBetween()
    {
        var map = Maps.Read(Maps.Json(
            ["'id': 'c'", "'id': 'a', 'parent': 'c', 'side': 'right'", "'id': 'x', 'parent': 'c', 'side': 'left'", "'id': 'b', 'parent': 'c', 'side': 'right'"],
            [Boundary("g", "a", "b")]));
        Assert.Equal(Maps.Of("a", "b"), map.Boundaries[0].Topics);
        map.Update(["c"], topic => topic with { Structure = MapStructure.Right });
        Assert.Equal(Maps.Of("a", "x", "b"), map.Boundaries[0].Topics);
    }

    [Fact]
    public void MakingWholeLeavesAWholeMapEqualToItself()
    {
        var map = Maps.Read(Maps.Example);
        var again = map.Copy();
        again.MakeWhole();
        Assert.Equal(map, again);
    }

    // Folding, titles and fields

    [Fact]
    public void OnlyATopicWithSomethingUnderItFoldsAndNeverTheCentre()
    {
        var map = Maps.Read(Maps.Json(
        [
            "'id': 'c'", "'id': 'a', 'parent': 'c'", "'id': 'a1', 'parent': 'a'", "'id': 'f', 'x': 0, 'y': 0", "'id': 'f1', 'parent': 'f'",
            "'id': 'd', 'parent': 'c'", "'id': 'd1', 'parent': 'd'", "'id': 'sd', 'parent': 'd', 'summary': ['d1']",
        ]));
        map.SetFolded(["c", "a", "a1", "f", "d", "ghost"], true);
        Assert.False(map.Topic("c")!.Folded);
        Assert.True(map.Topic("a")!.Folded);
        Assert.False(map.Topic("a1")!.Folded);
        // A floating topic may fold.
        Assert.True(map.Topic("f")!.Folded);
        Assert.True(map.Topic("d")!.Folded);
        map.SetFolded(["a"], false);
        Assert.False(map.Topic("a")!.Folded);
    }

    [Fact]
    public void FoldAllFoldsEveryMainTopicThatHasChildrenAndUnfoldAllUnfoldsEveryTopic()
    {
        var map = Maps.Read(Maps.Json(
            ["'id': 'c'", "'id': 'a', 'parent': 'c'", "'id': 'a1', 'parent': 'a'", "'id': 'a11', 'parent': 'a1'", "'id': 'b', 'parent': 'c'", "'id': 'f', 'x': 0, 'y': 0", "'id': 'f1', 'parent': 'f'"]));
        map.FoldAll();
        Assert.Equal(["a"], map.AllTopics.Where(id => map.Topic(id)!.Folded));
        map.SetFolded(["a1", "f"], true);
        map.UnfoldAll();
        Assert.All(map.AllTopics, id => Assert.False(map.Topic(id)!.Folded));
    }

    [Fact]
    public void ATitleIsSetOnATopicABoundaryOrARelationship()
    {
        var map = Maps.Read(Maps.Json(["'id': 'c'", "'id': 'a', 'parent': 'c'"], [Boundary("g", "a"), Maps.Relation("r", "a", "c")]));
        var words = MindMapDocument.Inline("Words");
        map.SetTitle("a", words);
        map.SetTitle("g", words);
        map.SetTitle("r", words);
        map.SetTitle("ghost", words);
        Assert.Equal(words.AsEnumerable(), map.Topic("a")!.Title);
        Assert.Equal(words.AsEnumerable(), map.Boundaries[0].Title);
        Assert.Equal(words.AsEnumerable(), map.Relations[0].Title);
    }

    [Fact]
    public void UpdateNeverChangesIdParentOrSummaryAndSkipsWhatIsNoTopic()
    {
        var map = Maps.Read(Maps.Json(["'id': 'c'", "'id': 'a', 'parent': 'c'", "'id': 's', 'parent': 'c', 'summary': ['a']"], [Boundary("g", "a")]));
        map.Update(["a", "s", "g", "ghost"], topic => topic with
        {
            Id = "z", Parent = null, Summary = ["s"], Color = BoardColor.Red, Check = MapCheck.Todo, Markers = ["⭐"],
        });
        Assert.Equal("c", map.Topic("a")!.Parent);
        Assert.Null(map.Summary("a"));
        Assert.Equal(BoardColor.Red, map.Topic("a")!.Color);
        Assert.Equal(MapCheck.Todo, map.Topic("a")!.Check);
        Assert.Equal(Maps.Of("a"), map.Summary("s")!.Value);
        Assert.Equal(Maps.Of("⭐"), map.Topic("s")!.Markers);
        Assert.Null(map.Topic("z"));
        Assert.Equal(3, map.Topics.Count);
        Assert.Equal(map, MindMapDocument.FromJson(map.Json));
    }

    // Copies

    /// <summary>
    /// A centre "c", a main topic "a" with "a1" and "a2" under it, a
    /// summary and a boundary of those, and "b"; a relationship inside
    /// "a", one from "a1" out to "b", and a boundary round "a" and "b".
    /// </summary>
    private static readonly string Copied = Maps.Json(
        [
            "'id': 'c', 'structure': 'right'", "'id': 'a', 'parent': 'c', 'color': 'teal', 'side': 'left'",
            "'id': 'a1', 'parent': 'a', 'check': 'todo'", "'id': 'a2', 'parent': 'a'",
            "'id': 'sa', 'parent': 'a', 'summary': ['a1', 'a2']", "'id': 'b', 'parent': 'c'",
        ],
        [Boundary("g1", "a1", "a2"), Boundary("g2", "a", "b"), Maps.Relation("r1", "a1", "a2"), Maps.Relation("r2", "a1", "b")]);

    [Fact]
    public void ACopyTakesWhatLiesWhollyInsideIt()
    {
        var map = Maps.Read(Copied);
        var copy = map.Fragment(["a", "a2"]);
        Assert.Equal("fragment", copy.RootId);
        Assert.Empty(copy.Topic("fragment")!.Title);
        Assert.Equal(["a"], copy.ChildrenOf("fragment"));
        Assert.Equal(["fragment", "a", "a1", "a2", "sa"], copy.AllTopics);
        Assert.Equal(["g1"], Ids(copy.Boundaries));
        Assert.Equal(["r1"], Ids(copy.Relations));
        Assert.Equal(Maps.Of("a1", "a2"), copy.Summary("sa")!.Value);
        var a = copy.Topic("a")!;
        Assert.Equal("fragment", a.Parent);
        // A copy keeps its own fields, but not its side.
        Assert.Equal(BoardColor.Teal, a.Color);
        Assert.Null(a.Side);
        Assert.Equal(MapCheck.Todo, copy.Topic("a1")!.Check);
    }

    [Fact]
    public void ACopyOfOneEndOfARelationshipTakesNoRelationship()
    {
        var map = Maps.Read(Copied);
        var copy = map.Fragment(["a1"]);
        Assert.Equal(["a1"], copy.ChildrenOf("fragment"));
        Assert.Empty(copy.Relations);
        Assert.Empty(copy.Boundaries);
        // A copied summary's topic is an ordinary one.
        Assert.Null(map.Fragment(["sa"]).Summary("sa"));
    }

    [Fact]
    public void AGraftGivesEveryTopicANewIdKeepsWhatTheRootsCarryAndReturnsThem()
    {
        var counter = Maps.Counter();
        var map = Maps.Read(Copied);
        var copy = map.Fragment(["a"]);
        Assert.Equal(["n1"], map.Graft(copy, Child("b"), counter));
        Assert.Equal(["n1"], map.ChildrenOf("b"));
        Assert.Equal(["n2", "n3"], map.ChildrenOf("n1"));
        Assert.Equal(["n4"], map.SummariesOf("n1"));
        Assert.Equal(Maps.Of("n2", "n3"), map.Summary("n4")!.Value);
        Assert.Equal(BoardColor.Teal, map.Topic("n1")!.Color);
        Assert.Equal(MapCheck.Todo, map.Topic("n2")!.Check);
        Assert.Equal(["g1", "g2", "n5"], Ids(map.Boundaries));
        Assert.Equal(Maps.Of("n2", "n3"), map.Boundaries[^1].Topics);
        Assert.Equal(new MapRelation("n6", "n2", "n3"), map.Relations[^1]);
        // The original is as it was.
        Assert.Equal(["a1", "a2"], map.ChildrenOf("a"));

        Assert.Equal(["n7"], map.Graft(copy, Floating(7, 8), counter));
        Assert.Equal(new Point(7, 8), map.Topic("n7")!.Position);
        Assert.Equal(["n7"], map.Floating);

        var before = map.Copy();
        Assert.Empty(map.Graft(copy, Child("ghost"), counter));
        Assert.Equal(before, map);
    }

    [Fact]
    public void AGraftedRootThatBecomesAMainTopicOfAMapGetsASide()
    {
        var counter = Maps.Counter();
        var map = Maps.Read(Maps.Json(["'id': 'c'", "'id': 'a', 'parent': 'c', 'side': 'right'", "'id': 'x', 'parent': 'a', 'color': 'red'", "'id': 'y', 'parent': 'a'"]));
        var copy = map.Fragment(["x", "y"]);
        Assert.Equal(["n1", "n2"], map.Graft(copy, Child("c"), counter));
        // Both take the side with fewer, counted without them.
        Assert.Equal(MapSide.Left, map.Topic("n1")!.Side);
        Assert.Equal(MapSide.Left, map.Topic("n2")!.Side);
        // A grafted topic keeps its colour; one with none gets a branch colour, as a main topic.
        Assert.Equal(BoardColor.Red, map.Topic("n1")!.Color);
        Assert.Equal(BoardColor.Blue, map.Topic("n2")!.Color);
        var given = map.Graft(copy, Child("c", 0, MapSide.Left), counter);
        Assert.Equal(Maps.Of<MapSide?>(MapSide.Left, MapSide.Left), given.Select(id => map.Topic(id)!.Side));
        Assert.Equal(["n3", "n4"], map.ChildrenOf("c").Take(2));
    }

    [Fact]
    public void SeveralTopicsPutOnTheCentreInOneGoLandOnOneSide()
    {
        var map = Maps.Read(Maps.Json(
        [
            "'id': 'c'", "'id': 'm', 'parent': 'c', 'side': 'right'", "'id': 'm2', 'parent': 'c', 'side': 'left'",
            "'id': 'm3', 'parent': 'c', 'side': 'right'", "'id': 'x', 'parent': 'm'", "'id': 'y', 'parent': 'm'",
            "'id': 'z', 'parent': 'm3'",
        ]));
        // Right 2, left 1: both go left.
        Assert.True(map.Move(["x", "y"], Child("c")));
        Assert.Equal(MapSide.Left, map.SideOf("x"));
        Assert.Equal(MapSide.Left, map.SideOf("y"));
        // A main topic moved alone keeps its side.
        Assert.True(map.Move(["m2"], Child("c", 0)));
        Assert.Equal(MapSide.Left, map.SideOf("m2"));
        // Moved with another, it takes the batch's side: right 2 and left 2
        // without them, so right.
        Assert.True(map.Move(["m2", "z"], Child("c")));
        Assert.Equal(MapSide.Right, map.SideOf("m2"));
        Assert.Equal(MapSide.Right, map.SideOf("z"));
        // Right 4, left 2: a graft of two goes left.
        var ids = map.Graft(map.Fragment(["x", "y"]), Child("c"), Maps.Counter());
        Assert.Equal(2, ids.Count);
        Assert.Equal(Maps.Of<MapSide?>(MapSide.Left, MapSide.Left), ids.Select(map.SideOf));
    }

    [Fact]
    public void ASummaryAndABoundaryOfTwoMovedToTheCentreStillHoldBoth()
    {
        var map = Maps.Read(Maps.Json(
            ["'id': 'c'", "'id': 'p', 'parent': 'c', 'side': 'right'", "'id': 'a', 'parent': 'p'", "'id': 'b', 'parent': 'p'", "'id': 's', 'parent': 'p', 'summary': ['a', 'b']"],
            [Boundary("g", "a", "b")]));
        Assert.True(map.Move(["a", "b"], Child("c")));
        Assert.Equal(map.SideOf("a"), map.SideOf("b"));
        Assert.Equal("c", map.Topic("s")!.Parent);
        Assert.Equal(Maps.Of("a", "b"), map.Summary("s")!.Value);
        Assert.Equal([new MapBoundary("g", ["a", "b"])], map.Boundaries);
    }

    [Fact]
    public void NothingFoldsTheCentreOrATopicWithNothingUnderIt()
    {
        var map = Maps.Read(Maps.Json(
            ["'id': 'c'", "'id': 'a', 'parent': 'c'", "'id': 'a1', 'parent': 'a'", "'id': 'b', 'parent': 'c'", "'id': 'b1', 'parent': 'b'", "'id': 'd', 'parent': 'c'"]));
        map.Update(["c", "a", "d"], topic => topic with { Folded = true });
        Assert.False(map.Topic("c")!.Folded);
        Assert.True(map.Topic("a")!.Folded);
        Assert.False(map.Topic("d")!.Folded);

        // A folded topic left with nothing under it is unfolded.
        map.Remove(["a1"]);
        Assert.False(map.Topic("a")!.Folded);
        map.SetFolded(["b"], true);
        Assert.True(map.Move(["b1"], Child("d")));
        Assert.False(map.Topic("b")!.Folded);

        // However the last thing goes: taken away keeping its children,
        // outdented, or a floating topic's only child taken away.
        var more = Maps.Read(Maps.Json(
        [
            "'id': 'c', 'structure': 'right'", "'id': 'p', 'parent': 'c', 'folded': true", "'id': 'l', 'parent': 'p'",
            "'id': 'q', 'parent': 'c', 'folded': true", "'id': 'q1', 'parent': 'q'",
            "'id': 'f', 'x': 0, 'y': 0, 'folded': true", "'id': 'f1', 'parent': 'f'",
        ]));
        more.RemoveKeepingChildren(["l"]);
        Assert.False(more.Topic("p")!.Folded);
        more.Outdent("q1");
        Assert.False(more.Topic("q")!.Folded);
        more.RemoveKeepingChildren(["f1"]);
        Assert.False(more.Topic("f")!.Folded);
    }

    /// <summary>The four in a row, with more topics after them.</summary>
    private static string RowWith(params string[] more) => Maps.Json([.. Row, .. more]);

    [Fact]
    public void MovingARunWithItsSummarysTopicSelectedKeepsTheSummary()
    {
        var map = Maps.Read(RowWith("'id': 's', 'parent': 'c', 'summary': ['a', 'b']", "'id': 's1', 'parent': 's'"));
        Assert.True(map.Move(["a", "b", "s"], Child("d")));
        Assert.Equal(["a", "b"], map.ChildrenOf("d"));
        Assert.Equal(["s"], map.SummariesOf("d"));
        Assert.Equal(Maps.Of("a", "b"), map.Summary("s")!.Value);
        Assert.Equal(["s1"], map.ChildrenOf("s"));
    }

    [Fact]
    public void ASummarysTopicMovedWithOnlySomeOfItsTopicsBecomesAnOrdinaryOne()
    {
        var map = Maps.Read(RowWith("'id': 's', 'parent': 'c', 'summary': ['a', 'b']"));
        Assert.True(map.Move(["a", "s"], Child("d")));
        Assert.Null(map.Summary("s"));
        Assert.Equal(["a", "s"], map.ChildrenOf("d"));
    }

    [Fact]
    public void ACopyOfAllThatASummarySumsUpTakesTheSummaryAndItsTopic()
    {
        var map = Maps.Read(Maps.Json(
        [
            "'id': 'c', 'structure': 'right'", "'id': 'a', 'parent': 'c'", "'id': 'a1', 'parent': 'a'",
            "'id': 'a2', 'parent': 'a'", "'id': 'a3', 'parent': 'a'", "'id': 'sa', 'parent': 'a', 'summary': ['a1', 'a2']",
            "'id': 'sa1', 'parent': 'sa'", "'id': 'b', 'parent': 'c'",
        ]));
        var copy = map.Fragment(["a1", "a2"]);
        Assert.Equal(["a1", "a2"], copy.ChildrenOf("fragment"));
        Assert.Equal(["sa"], copy.SummariesOf("fragment"));
        Assert.Equal(Maps.Of("a1", "a2"), copy.Summary("sa")!.Value);
        Assert.Equal(["sa1"], copy.ChildrenOf("sa"));
        // Its topic selected with its run.
        var selected = map.Fragment(["a1", "a2", "sa"]);
        Assert.Equal(["a1", "a2"], selected.ChildrenOf("fragment"));
        Assert.Equal(["sa"], selected.SummariesOf("fragment"));
        Assert.Equal(Maps.Of("a1", "a2"), selected.Summary("sa")!.Value);
        // Not when only some of its topics are copied.
        Assert.Empty(map.Fragment(["a2", "a3"]).SummariesOf("fragment"));

        Assert.Equal(["n1", "n2"], map.Graft(copy, Child("b"), Maps.Counter()));
        Assert.Equal(["n3"], map.SummariesOf("b"));
        Assert.Equal(Maps.Of("n1", "n2"), map.Summary("n3")!.Value);
        Assert.Equal(["n4"], map.ChildrenOf("n3"));
    }
}
