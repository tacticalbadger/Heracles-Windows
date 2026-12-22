using System.Windows;
using Heracles.MindMap;

namespace Heracles.Tests.MindMap;

/// <summary>What is asked of a finished layout: the Mac's MapGeometryTests.swift.</summary>
public sealed class MapGeometryTests
{
    private static readonly Size TopicSize = new(80, 30);

    private static readonly Size Words = new(60, 14);

    private static MindMapDocument Read(string json) => MindMapDocument.FromJson(json)!;

    /// <summary>Every topic 80 by 30.</summary>
    private static MapLayout LayOut(MindMapDocument map) => MapLayout.Make(map, _ => TopicSize);

    private static MapLayout Outline(MindMapDocument map) => MapLayout.Make(map, _ => TopicSize, outlineWidth: 400);

    private static Rect R(double x, double y, double width, double height) => new(x, y, width, height);

    private static Point P(double x, double y) => new(x, y);

    private static MapPlace Child(string of, int? at = null, MapSide? side = null) => new MapPlace.Child(of, at, side);

    private static MapDrop Gap(MapPlace place, Point from, Point to) => new(place, new MapDropMark.Gap(from, to));

    /// <summary>
    /// A centre growing right with three main topics: "c" at (-40, -15),
    /// and "a", "b", "d" at x 96 and y -63, -15 and 33.
    /// </summary>
    private static MindMapDocument ThreeMain() => Read(Maps.Json(
        ["'id': 'c', 'structure': 'right'", "'id': 'a', 'parent': 'c'", "'id': 'b', 'parent': 'c'", "'id': 'd', 'parent': 'c'"]));

    // The pointer

    [Fact]
    public void ThePointerFindsATopicAToggleABoundarysEdgeAndARelationship()
    {
        var counter = Maps.Counter();
        var map = Read(Maps.Json(
            ["'id': 'c', 'structure': 'right'", "'id': 'a', 'parent': 'c'", "'id': 'a1', 'parent': 'a'", "'id': 'b', 'parent': 'c'", "'id': 'd', 'parent': 'c'"]));
        var boundary = map.AddBoundary(["b", "d"], counter)!;
        var relation = map.AddRelation("a1", "d", counter)!;
        var floating = map.AddFloating(P(-60, -20), counter);
        var layout = LayOut(map);
        Rect c = layout.Frames["c"], a = layout.Frames["a"];

        Assert.Equal("a", layout.TopicAt(a.Middle()));
        Assert.Null(layout.TopicAt(P(2000, 2000)));
        // A floating topic lies over the centre and wins where it does.
        var floated = layout.Frames[floating];
        Assert.True(floated.Meets(c));
        Assert.Equal(floating, layout.TopicAt(Rect.Intersect(floated, c).Middle()));

        var dot = layout.Toggles["a"];
        Assert.Equal("a", layout.ToggleAt(P(dot.X + 3, dot.Y - 2), 8));
        Assert.Null(layout.ToggleAt(P(dot.X + 30, dot.Y), 8));

        var frame = layout.Boundaries[boundary];
        Assert.Equal(boundary, layout.BoundaryAt(P(frame.Right + 2, frame.MidY()), 4));
        Assert.Equal(boundary, layout.BoundaryAt(P(frame.MidX(), frame.Top + 3), 4));
        Assert.Null(layout.BoundaryAt(P(frame.MidX(), frame.Top - 10), 4));
        // Well inside, the point is on a topic or on nothing, not the boundary.
        Assert.Null(layout.BoundaryAt(layout.Frames["b"].Middle(), 4));
        // A titled boundary takes a click in the strip at its top.
        var withTitle = map.With(each => each.SetTitle(boundary, MindMapDocument.Inline("Group")));
        var titled = LayOut(withTitle);
        var titledFrame = titled.Boundaries[boundary];
        Assert.Equal(boundary, titled.BoundaryAt(P(titledFrame.MidX(), titledFrame.Top + 14), 4));
        Assert.Null(layout.BoundaryAt(P(frame.MidX(), frame.Top + 14), 4));

        var curve = MapCurve.Relation(layout.Frames["a1"], layout.Frames["d"]);
        Assert.Equal(relation, map.RelationAt(curve.Middle, layout, 4));
        Assert.Null(map.RelationAt(P(curve.Middle.X + 40, curve.Middle.Y + 200), layout, 4));
        // Folded out of sight, an end does not show and nor does the relationship.
        var folded = map.With(each => each.SetFolded(["a"], true));
        Assert.Null(folded.RelationAt(curve.Middle, LayOut(folded), 400));

        Assert.Equal(["a", "b"], layout.TopicsIn(R(90, -70, 20, 60)).Order());
    }

    [Fact]
    public void AnArrowKeyGoesToTheNearestTopicThatWay()
    {
        var layout = LayOut(Read(Maps.Json(
        [
            "'id': 'c'", "'id': 'r', 'parent': 'c', 'side': 'right'", "'id': 'r1', 'parent': 'r'",
            "'id': 'r2', 'parent': 'r'", "'id': 'r3', 'parent': 'r'", "'id': 's', 'parent': 'c', 'side': 'right'",
            "'id': 'l', 'parent': 'c', 'side': 'left'",
        ])));
        Assert.Equal("r", layout.Nearest("c", MapGrowth.Right));
        Assert.Equal("l", layout.Nearest("c", MapGrowth.Left));
        Assert.Equal("s", layout.Nearest("r", MapGrowth.Down));
        // Straight above beats nearer but further across.
        Assert.Equal("r", layout.Nearest("s", MapGrowth.Up));
        Assert.Equal("r2", layout.Nearest("r", MapGrowth.Right));
        Assert.Null(layout.Nearest("l", MapGrowth.Left));
        Assert.Null(layout.Nearest("ghost", MapGrowth.Left));
    }

    // Drops

    [Fact]
    public void ADropOntoATopicIsItsLastChild()
    {
        var map = ThreeMain();
        var layout = LayOut(map);
        var a = layout.Frames["a"];
        var drop = map.Drop(["d"], a.Middle(), layout, 20, TopicSize);
        Assert.Equal(new MapDrop(Child("a"), new MapDropMark.Onto("a")), drop);
        // Something new, a note or a picture, is dropped the same way.
        Assert.Equal(Child("a"), map.Drop([], a.Middle(), layout, 20, TopicSize)?.Place);
        // What it gives, a move takes.
        var moved = map.Copy();
        Assert.True(moved.Move(["d"], drop!.Place));
        Assert.Equal(["d"], moved.ChildrenOf("a"));
    }

    [Fact]
    public void ADropNearAGapIsThatPlace()
    {
        var map = ThreeMain();
        var layout = LayOut(map);
        // Before the first: 5 above "a", a line where the new topic's left
        // edge would be.
        Assert.Equal(Gap(Child("c", 0), P(96, -68), P(176, -68)), map.Drop([], P(130, -70), layout, 20, TopicSize));
        // Between "a" and "b".
        Assert.Equal(Gap(Child("c", 1), P(96, -24), P(176, -24)), map.Drop([], P(150, -24), layout, 20, TopicSize));
        // After the last.
        Assert.Equal(Gap(Child("c", 3), P(96, 68), P(176, 68)), map.Drop([], P(120, 75), layout, 20, TopicSize));

        // On a map with two sides a gap on the left is on the left, its
        // place counted among all the centre's children.
        var sides = Read(Maps.Json(
        [
            "'id': 'c'", "'id': 'r1', 'parent': 'c', 'side': 'right'", "'id': 'l1', 'parent': 'c', 'side': 'left'",
            "'id': 'l2', 'parent': 'c', 'side': 'left'", "'id': 'r2', 'parent': 'c', 'side': 'right'",
        ]));
        var twoSided = LayOut(sides);
        Rect l1 = twoSided.Frames["l1"], l2 = twoSided.Frames["l2"];
        var gapY = (l1.Bottom + l2.Top) / 2;
        Assert.Equal(
            Gap(Child("c", 2, MapSide.Left), P(l1.Right, gapY), P(l1.Right - 80, gapY)),
            sides.Drop([], P(-130, gapY), twoSided, 20, TopicSize));
        // After the last on the left: just after it in the whole list.
        Assert.Equal(Child("c", 3, MapSide.Left), sides.Drop([], P(-130, l2.Bottom + 5), twoSided, 20, TopicSize)?.Place);
        // A side with no topics takes one at the end.
        var oneSided = Read(Maps.Json(["'id': 'c'", "'id': 'r1', 'parent': 'c', 'side': 'right'"]));
        Assert.Equal(Child("c", null, MapSide.Left), oneSided.Drop([], P(-110, 0), LayOut(oneSided), 20, TopicSize)?.Place);
    }

    [Fact]
    public void ADropFarFromEverythingFloats()
    {
        var map = ThreeMain();
        var layout = LayOut(map);
        var far = P(1000, 1000);
        Assert.Equal(
            new MapDrop(new MapPlace.Floating(P(960, 985)), new MapDropMark.Float(R(960, 985, 80, 30))),
            map.Drop(["b"], far, layout, 20, TopicSize));
        Assert.Null(map.Drop(["b"], far, layout, 20, TopicSize, floats: false));
    }

    [Fact]
    public void ABranchOverItselfOrAnythingUnderItHasNoDrop()
    {
        var map = Read(Maps.Json(
        [
            "'id': 'c', 'structure': 'right'", "'id': 'a', 'parent': 'c'", "'id': 'a1', 'parent': 'a'",
            "'id': 'a11', 'parent': 'a1'", "'id': 'a111', 'parent': 'a11'", "'id': 'b', 'parent': 'c'",
        ]));
        var layout = LayOut(map);
        foreach (var id in (string[])["a", "a1", "a11", "a111"])
        {
            Assert.True(map.Drop(["a"], layout.Frames[id].Middle(), layout, 200, TopicSize) is null, id);
        }
        // Something new has nothing dragged, and goes onto it.
        Assert.Equal(new MapDropMark.Onto("a111"), map.Drop([], layout.Frames["a111"].Middle(), layout, 20, TopicSize)?.Mark);
    }

    [Fact]
    public void ABranchIsNotDroppedInsideItself()
    {
        var map = Read(Maps.Json(
            ["'id': 'c', 'structure': 'right'", "'id': 'a', 'parent': 'c'", "'id': 'a1', 'parent': 'a'", "'id': 'a2', 'parent': 'a'", "'id': 'b', 'parent': 'c'"]));
        var layout = LayOut(map);
        Rect a1 = layout.Frames["a1"], a2 = layout.Frames["a2"], a = layout.Frames["a"];
        // Over its own child, between its children, and over itself: never
        // under itself, and nothing at all when it may not float.
        foreach (var point in (Point[])[a1.Middle(), P(a1.MidX(), (a1.Bottom + a2.Top) / 2), a.Middle()])
        {
            foreach (var floats in (bool[])[false, true])
            {
                if (map.Drop(["a"], point, layout, 6, TopicSize, floats)?.Place is MapPlace.Child { Of: var parent })
                {
                    Assert.True(parent is not ("a" or "a1" or "a2"), $"{point}");
                }
            }
        }
        Assert.Null(map.Drop(["a"], a1.Middle(), layout, 6, TopicSize, floats: false));
        // Over itself it lands nowhere; just beside, in the gap it already sits in.
        Assert.Null(map.Drop(["a"], a.Middle(), layout, 20, TopicSize));
        Assert.Equal(Child("c", 0), map.Drop(["a"], P(a.Left - 3, a.MidY()), layout, 20, TopicSize)?.Place);
    }

    [Fact]
    public void TheCentreIsNotDropped()
    {
        var map = ThreeMain();
        var layout = LayOut(map);
        var b = layout.Frames["b"];
        Assert.Null(map.Drop(["c"], b.Middle(), layout, 20, TopicSize));
        Assert.Null(map.Drop(["c"], P(900, 900), layout, 20, TopicSize));
        Assert.Null(map.Drop(["ghost"], b.Middle(), layout, 20, TopicSize));
    }

    [Fact]
    public void AGapCountsWithoutWhatIsDragged()
    {
        var map = ThreeMain();
        var layout = LayOut(map);
        var drop = map.Drop(["b"], P(120, layout.Frames["d"].Bottom + 6), layout, 20, TopicSize);
        Assert.Equal(Child("c", 2), drop?.Place);
        var moved = map.Copy();
        Assert.True(moved.Move(["b"], drop!.Place));
        Assert.Equal(["a", "d", "b"], moved.ChildrenOf("c"));
        // Dropped in the gap it sits in, beside itself, it stays.
        var b = layout.Frames["b"];
        Assert.Equal(Child("c", 1), map.Drop(["b"], P(b.Left - 3, b.MidY()), layout, 20, TopicSize)?.Place);
    }

    [Fact]
    public void ADropInTheOutlineIsOntoARowOrInTheGapAtThePointer()
    {
        var map = Read(Maps.Json(["'id': 'c'", "'id': 'a', 'parent': 'c'", "'id': 'a1', 'parent': 'a'", "'id': 'b', 'parent': 'c'"]));
        var layout = Outline(map);
        // Rows: c at y 0, a at 36 (x 22), a1 at 72 (x 44), b at 108 (x 22).
        Assert.Equal(new MapDrop(Child("a"), new MapDropMark.Onto("a")), map.Drop(["b"], P(300, 50), layout, 20, TopicSize, floats: false));
        // Between a1 and b, far to the right of a1's edge: a1's first child.
        Assert.Equal(Gap(Child("a1", 0), P(66, 105), P(400, 105)), map.Drop([], P(100, 105), layout, 20, TopicSize, floats: false));
        // Near a1's edge: its next sibling.
        Assert.Equal(Child("a", 1), map.Drop([], P(50, 105), layout, 20, TopicSize, floats: false)?.Place);
        // Left of a1's edge, a1 being the last child: after its parent, on
        // its side of the map.
        Assert.Equal(Gap(Child("c", 1, MapSide.Right), P(22, 105), P(400, 105)), map.Drop([], P(30, 105), layout, 20, TopicSize, floats: false));
        // A branch is not put inside itself.
        if (map.Drop(["a"], P(300, 80), layout, 20, TopicSize, floats: false)?.Place is MapPlace.Child { Of: var parent })
        {
            Assert.True(parent is not ("a1" or "a"));
        }
    }

    [Fact]
    public void InTheOutlineTheGapUnderAnExpandedRowIsItsFirstChild()
    {
        var map = Read(Maps.Json(
            ["'id': 'c', 'structure': 'right'", "'id': 'a', 'parent': 'c'", "'id': 'a1', 'parent': 'a'", "'id': 'a2', 'parent': 'a'", "'id': 'b', 'parent': 'c'"]));
        var layout = Outline(map);
        var y = (layout.Frames["a"].Bottom + layout.Frames["a1"].Top) / 2;
        // Near "a"'s edge, and left of it: still directly under "a", which
        // is where the mark is, and so its first child.
        foreach (var x in (double[])[5, 25, 40, 100])
        {
            Assert.Equal(Gap(Child("a", 0), P(44, y), P(400, y)), map.Drop([], P(x, y), layout, 20, TopicSize, floats: false));
        }
        // Above the centre's row is no place.
        Assert.Null(map.Drop([], P(10, -3), layout, 20, TopicSize, floats: false));
    }

    [Fact]
    public void AClimbStopsWhereRowsStillFollow()
    {
        var map = Read(Maps.Json(
        [
            "'id': 'c', 'structure': 'right'", "'id': 'a', 'parent': 'c'", "'id': 'a1', 'parent': 'a'",
            "'id': 'a11', 'parent': 'a1'", "'id': 'a2', 'parent': 'a'", "'id': 'b', 'parent': 'c'",
        ]));
        var s = map.AddSummary(["a1", "a2"], Maps.Counter())!;
        var layout = Outline(map);
        Assert.Equal(["c", "a", "a1", "a11", "a2", s, "b"], layout.Order);
        double GapAfter(string id, string next) => (layout.Frames[id].Bottom + layout.Frames[next].Top) / 2;
        // After "a11", far left: up to "a1", whose sibling "a2" still
        // follows, so no further.
        Assert.Equal(Child("a", 1), map.Drop([], P(5, GapAfter("a11", "a2")), layout, 20, TopicSize, floats: false)?.Place);
        // After "a2", the summary's row follows: a sibling of "a2" or of
        // any ancestor would land below that row, so the gap is its first
        // child.
        Assert.Equal(Child("a2", 0), map.Drop([], P(5, GapAfter("a2", s)), layout, 20, TopicSize, floats: false)?.Place);
        // After the summary's row, the climb goes to "a".
        Assert.Equal(Child("c", 1), map.Drop([], P(5, GapAfter(s, "b")), layout, 20, TopicSize, floats: false)?.Place);
    }

    [Fact]
    public void EveryGapInTheOutlineLandsWhereItsMarkIs()
    {
        var map = Read(Maps.Json(
        [
            "'id': 'c', 'structure': 'right'", "'id': 'a', 'parent': 'c'", "'id': 'a1', 'parent': 'a'",
            "'id': 'a11', 'parent': 'a1'", "'id': 'a2', 'parent': 'a'", "'id': 'b', 'parent': 'c'",
            "'id': 'b1', 'parent': 'b'", "'id': 'd', 'parent': 'c'",
        ]));
        Assert.NotNull(map.AddSummary(["a1", "a2"], Maps.Counter()));
        var layout = Outline(map);
        var rows = layout.Order.Where(id => id != "d").ToList();
        var landed = 0;
        for (var at = 0; at < rows.Count; at++)
        {
            var row = rows[at];
            var frame = layout.Frames[row];
            var y = at + 1 < rows.Count ? (frame.Bottom + layout.Frames[rows[at + 1]].Top) / 2 : frame.Bottom + 3;
            foreach (var x in (double[])[2, 15, 30, 40, 50, 60, 70, 90, 140])
            {
                if (map.Drop(["d"], P(x, y), layout, 20, TopicSize, floats: false) is not { } drop) continue;
                var gap = Assert.IsType<MapDropMark.Gap>(drop.Mark);
                Assert.Equal(y, gap.From.Y);
                var moved = map.Copy();
                Assert.True(moved.Move(["d"], drop.Place), $"after {row} at {x}");
                var after = Outline(moved);
                var index = after.Order.IndexOf(row);
                Assert.True(index >= 0 && index + 1 < after.Order.Count && after.Order[index + 1] == "d", $"after {row} at {x}: {drop.Place} puts d at {string.Join(",", after.Order)}");
                // It lands with the leading edge the mark gives it.
                Assert.True(after.Frames["d"].Left == gap.From.X, $"after {row} at {x}");
                landed++;
            }
        }
        Assert.True(landed > 40);
    }

    [Fact]
    public void TheOutlineHasNoRelationshipsOrBoundariesToHit()
    {
        var counter = Maps.Counter();
        var map = ThreeMain();
        Assert.NotNull(map.AddBoundary(["a", "b"], counter));
        Assert.NotNull(map.AddRelation("a", "d", counter));
        var outline = Outline(map);
        Assert.True(outline.IsOutline && !LayOut(map).IsOutline);
        Rect a = outline.Frames["a"], d = outline.Frames["d"];
        Assert.Null(map.RelationAt(MapCurve.Relation(a, d).Middle, outline, 400));
        Assert.Null(outline.BoundaryAt(a.TopLeft, 400));
    }

    [Fact]
    public void ATopicPutBackInItsOwnGapLeavesTheMapAsItWas()
    {
        var map = Read(Maps.Json(
        [
            "'id': 'c'", "'id': 'r1', 'parent': 'c', 'side': 'right'", "'id': 'l1', 'parent': 'c', 'side': 'left'",
            "'id': 'l11', 'parent': 'l1'", "'id': 'r2', 'parent': 'c', 'side': 'right'",
            "'id': 'l2', 'parent': 'c', 'side': 'left'", "'id': 'r21', 'parent': 'r2'", "'id': 'r22', 'parent': 'r2'",
        ]));
        var layout = LayOut(map);
        foreach (var id in layout.Order.Where(id => id != map.RootId))
        {
            var frame = layout.Frames[id];
            // Beside itself: over itself it lands nowhere.
            Assert.True(map.Drop([id], frame.Middle(), layout, 20, TopicSize) is null, id);
            var drop = map.Drop([id], P(frame.Left - 3, frame.MidY()), layout, 20, TopicSize);
            Assert.True(drop is not null, id);
            var moved = map.Copy();
            moved.Move([id], drop!.Place);
            Assert.True(moved.Equals(map), $"{id}: {drop.Place} gives {string.Join(",", moved.ChildrenOf("c"))}");
        }
    }

    // Relationships

    [Fact]
    public void ARelationshipsCurveLeavesTheNearerEdges()
    {
        var from = R(0, 0, 80, 30);
        var across = MapCurve.Relation(from, R(200, 100, 80, 30));
        Assert.True(across.Start == P(80, 15) && across.End == P(200, 115));
        var back = MapCurve.Relation(R(200, 100, 80, 30), from);
        Assert.True(back.Start == P(200, 115) && back.End == P(80, 15));
        var below = MapCurve.Relation(from, R(10, 200, 80, 30));
        Assert.True(below.Start == P(40, 30) && below.End == P(50, 200));
        var above = MapCurve.Relation(from, R(10, -200, 80, 30));
        Assert.True(above.Start == P(40, 0) && above.End == P(50, -170));

        // Bowed to one side: its controls lie off the straight line, both
        // on the same side of it.
        foreach (var curve in (MapCurve[])[across, below])
        {
            double dx = curve.End.X - curve.Start.X, dy = curve.End.Y - curve.Start.Y;
            double Side(Point point) => (point.X - curve.Start.X) * dy - (point.Y - curve.Start.Y) * dx;
            Assert.True(Math.Abs(Side(curve.Control1)) > 1 && Math.Sign(Side(curve.Control1)) == Math.Sign(Side(curve.Control2)));
            Assert.True(Math.Abs(Side(curve.Middle)) > 1);
            Assert.True(curve.DistanceTo(curve.Middle) < 0.5);
            Assert.True(curve.DistanceTo(curve.Start) < 0.001 && curve.DistanceTo(curve.End) < 0.001);
            Assert.True(curve.DistanceTo(P(curve.Middle.X, curve.Middle.Y + 1000)) > 500);
        }
    }

    // A relationship's way

    [Fact]
    public void ARelationshipGoesRoundATopicBetweenItsEnds()
    {
        Rect from = R(0, 0, 80, 30), to = R(400, 0, 80, 30);
        // Over the plain curve's middle, which is bowed up to (240, -45).
        var between = R(200, -70, 80, 40);
        var plain = MapCurve.Relation(from, to);
        Assert.Equal(1, plain.Crossings([between]));
        var way = MapCurve.Relation(from, to, [between]);
        Assert.True(way != plain && way.Crossings([between]) == 0);
        // The next way tried: the same, bowed to the right.
        Assert.Equal(MapCurve.RelationWays(from, to)[1], way);
        Assert.True(way.Start == plain.Start && way.End == plain.End);
    }

    [Fact]
    public void WithNothingInTheWayItIsTheCurveItAlwaysWas()
    {
        Rect from = R(0, 0, 80, 30), to = R(200, 100, 80, 30);
        var plain = MapCurve.Relation(from, to);
        Assert.Equal(plain, MapCurve.Relation(from, to, []));
        Assert.Equal(plain, MapCurve.Relation(from, to, [R(600, 600, 80, 30)]));
        Assert.Equal(plain, MapCurve.RelationWays(from, to)[0]);
        // And a layout with nothing in the way keeps that one.
        var map = Read(Maps.Json(["'id': 'c', 'structure': 'right'", "'id': 'a', 'parent': 'c'"]));
        var relation = map.AddRelation("c", "a", Maps.Counter())!;
        var layout = LayOut(map);
        Assert.Equal(MapCurve.Relation(layout.Frames["c"], layout.Frames["a"]), layout.Curves[relation]);
    }

    [Fact]
    public void InAColumnItLeavesFromTheSameEdgeOfBoth()
    {
        // Five topics one above another; a relationship from the first to
        // the last, with the three between in the way of every way that
        // faces.
        var column = Enumerable.Range(0, 5).Select(at => R(0, at * 50, 80, 30)).ToList();
        Rect from = column[0], to = column[4];
        var between = column.GetRange(1, 3);
        var way = MapCurve.Relation(from, to, between);
        Assert.Equal(0, way.Crossings(between));
        Assert.True(way.Start.X == way.End.X && (way.Start.X == from.Left || way.Start.X == from.Right), $"{way}");
        Assert.True(way.Start.Y == from.MidY() && way.End.Y == to.MidY());
        // Its controls are beyond the edge by at least 40.
        Assert.True(Math.Abs(way.Control1.X - way.Start.X) >= 40 && Math.Abs(way.Control2.X - way.End.X) >= 40);
    }

    [Fact]
    public void WhenEveryWayCrossesSomethingItTakesTheFewest()
    {
        Rect from = R(0, 0, 80, 30), to = R(400, 0, 80, 30);
        var ways = MapCurve.RelationWays(from, to);
        // One topic over everything round them: every way crosses it.
        var all = R(-1000, -1000, 3000, 3000);
        Assert.All(ways, way => Assert.Equal(1, way.Crossings([all])));
        // A tie goes to the first.
        Assert.Equal(ways[0], MapCurve.Relation(from, to, [all]));
        // A second only the plain curve crosses: the next way crosses fewer.
        var onPlain = R(230, -55, 20, 20);
        Assert.True(ways[0].Crossings([all, onPlain]) == 2 && ways[1].Crossings([all, onPlain]) == 1);
        Assert.Equal(ways[1], MapCurve.Relation(from, to, [all, onPlain]));
    }

    [Fact]
    public void ATopicOneLineHighIsCrossedThoughNoSampledPointFallsInIt()
    {
        // Seen in the Mac's pictures: a long curve stepped over a topic
        // between two of its sampled points.
        var plain = MapCurve.Relation(R(0, 0, 80, 30), R(2000, 0, 80, 30));
        var samples = Enumerable.Range(1, MapCurve.Samples).Select(step => plain.PointAt((double)step / (MapCurve.Samples + 1))).ToList();
        // A thin topic across the curve's middle, between two samples.
        Point one = samples[23], two = samples[24];
        var x = (one.X + two.X) / 2;
        var thin = R(x - 2, Math.Min(one.Y, two.Y) - 10, 4, Math.Abs(one.Y - two.Y) + 20);
        Assert.DoesNotContain(samples, point => thin.Holds(point));
        Assert.Equal(1, plain.Crossings([thin]));
        // A topic the curve only touches at its edge is not crossed.
        Assert.False(MapCurve.Segment(P(0, 0), P(10, 0), R(0, 0, 10, 10)));
        Assert.True(MapCurve.Segment(P(-5, 5), P(15, 5), R(0, 0, 10, 10)));
    }

    [Fact]
    public void WithMoreThanTwoHundredRelationshipsShowingEachTakesThePlainCurve()
    {
        // Twenty-one main topics down a column, and a relationship from the
        // first to the third, with the second in the way of its plain curve.
        List<string> topics = ["'id': 'c', 'structure': 'right'", .. Enumerable.Range(0, 21).Select(at => $"'id': 't{at}', 'parent': 'c'"), "'id': 'under', 'parent': 't20'"];
        var map = Read(Maps.Json(topics));
        var counter = Maps.Counter();
        var pairs = new List<(string From, string To)> { ("t0", "t2") };
        for (var from = 0; from < 21; from++)
        {
            for (var to = 0; to < 21; to++)
            {
                if (from != to && !(from == 0 && to == 2)) pairs.Add(($"t{from}", $"t{to}"));
            }
        }
        foreach (var (from, to) in pairs.Take(200)) map.AddRelation(from, to, counter);
        Assert.Equal(200, map.Relations.Count);
        MapLayout LayOutWithWords() => MapLayout.Make(map, _ => TopicSize, words: _ => Words);
        static MapCurve Plain(MapRelation relation, MapLayout layout) => MapCurve.Relation(layout.Frames[relation.From], layout.Frames[relation.To]);
        var first = map.Relations[0];

        // Two hundred: each is still given the way that crosses the fewest.
        var routed = LayOutWithWords();
        Assert.Equal(200, routed.Curves.Count);
        var way = routed.Curves[first.Id];
        // Round the topic between its ends.
        Assert.True(way != Plain(first, routed) && way.Crossings([routed.Frames["t1"]]) == 0);

        // One more: every one takes the plain curve, with its words at the middle.
        map.AddRelation(pairs[200].From, pairs[200].To, counter);
        var many = LayOutWithWords();
        Assert.True(many.Curves.Count == 201 && many.Words.Count == 201);
        foreach (var relation in map.Relations)
        {
            var curve = Plain(relation, many);
            Assert.True(many.Curves[relation.Id] == curve, $"{relation.From} to {relation.To}");
            Assert.Equal(new MapWords(0.5, curve.WordsBox(0.5, Words)), many.Words[relation.Id]);
        }
        // What is asked of the layout afterwards is answered the same way:
        // the words of one that has none yet would go at the middle.
        Assert.Equal(0.5, many.WordsFraction(Plain(first, many), Words));
        // The canvas is given no more room than the plain curves need.
        Assert.Equal(MapLayout.Make(map, _ => TopicSize).Bounds, many.Bounds);

        // Only those showing are counted: with an end of one folded out of
        // sight there are two hundred again, and each is routed.
        map.Relations[200] = map.Relations[200] with { To = "under" };
        map.SetFolded(["t20"], true);
        var folded = LayOutWithWords();
        Assert.True(!folded.Frames.ContainsKey("under") && folded.Curves.Count == 200);
        Assert.Equal(way, folded.Curves[first.Id]);
    }

    // A relationship's words

    /// <summary>
    /// A relationship from "from" at (0, 0) to "to" at (400, 0), each 80 by
    /// 30, in a layout of those two and some others. Its curve runs from
    /// (80, 15) to (400, 15), bowed up so that its middle is at (240, -45).
    /// </summary>
    private static (MapLayout Layout, MapCurve Curve) WordsLayout(params (string Id, Rect Frame)[] others)
    {
        var layout = new MapLayout();
        layout.Frames["from"] = R(0, 0, 80, 30);
        layout.Frames["to"] = R(400, 0, 80, 30);
        foreach (var (id, frame) in others) layout.Frames.TryAdd(id, frame);
        layout.Order.AddRange(layout.Frames.Keys.Order(StringComparer.Ordinal));
        return (layout, MapCurve.Relation(layout.Frames["from"], layout.Frames["to"]));
    }

    [Fact]
    public void ARelationshipsWordsMoveOffATopicBetweenItsEnds()
    {
        // A topic over the middle of the curve, and over the places either
        // side of it out to 0.3 and 0.7.
        var (layout, curve) = WordsLayout(("between", R(200, -60, 80, 30)));
        var middle = curve.Middle;
        Assert.True(Math.Abs(middle.X - 240) < 0.5 && Math.Abs(middle.Y + 45) < 0.5);
        var fraction = layout.WordsFraction(curve, Words);
        Assert.Equal(0.2, fraction);
        // Every place tried before it crosses a topic, grown by 2, and it
        // crosses none.
        bool Crosses(double t)
        {
            var grown = curve.WordsBox(t, Words).Grown(2, 2);
            return layout.Frames.Values.Any(frame => frame.Meets(grown));
        }
        foreach (var t in MapLayout.RelationWordsPlaces.TakeWhile(place => place != fraction)) Assert.True(Crosses(t), $"{t}");
        Assert.False(Crosses(fraction));
        // The box is centred on the curve there.
        var box = curve.WordsBox(fraction, Words);
        var point = curve.PointAt(fraction);
        Assert.True(Math.Abs(box.MidX() - point.X) < 0.001 && Math.Abs(box.MidY() - point.Y) < 0.001 && box.Size == Words);
        Assert.Equal(box, layout.WordsBoxOf(new MapRelation("r", "from", "to"), Words));
    }

    [Fact]
    public void WithNoClearPlaceTheyStayAtTheMiddle()
    {
        // A topic over the whole of the curve between its ends.
        var (layout, curve) = WordsLayout(("over", R(80, -200, 320, 200)));
        Assert.Equal(0.5, layout.WordsFraction(curve, Words));
        Assert.Equal(curve.WordsBox(0.5, Words), layout.WordsBoxOf(new MapRelation("r", "from", "to"), Words));
    }

    [Fact]
    public void WithNothingInTheWayTheyAreAtTheMiddle()
    {
        var (layout, curve) = WordsLayout();
        Assert.Equal(0.5, layout.WordsFraction(curve, Words));
        // A topic away from the curve is not in the way.
        var (far, farCurve) = WordsLayout(("far", R(200, 300, 80, 30)));
        Assert.Equal(0.5, far.WordsFraction(farCurve, Words));
    }

    [Fact]
    public void TheyMoveOffAFoldDotToo()
    {
        // Seen in the Mac's pictures: the words sat on a folded topic's count.
        var (layout, curve) = WordsLayout();
        layout.Toggles["from"] = curve.Middle;
        var fraction = layout.WordsFraction(curve, Words);
        Assert.NotEqual(0.5, fraction);
        var box = curve.WordsBox(fraction, Words).Grown(2, 2);
        double half = MapMetrics.Standard.FoldCountHalfWidth, radius = MapMetrics.Standard.FoldDotRadius;
        Assert.False(box.Meets(R(curve.Middle.X - half, curve.Middle.Y - radius, 2 * half, 2 * radius)));
    }

    [Fact]
    public void AClickOnARelationshipsWordsFindsIt()
    {
        var map = ThreeMain();
        var relation = map.AddRelation("a", "d", Maps.Counter())!;
        var layout = LayOut(map);
        var wide = new Size(300, 14);
        var box = layout.WordsBoxOf(map.Relations.First(each => each.Id == relation), wide)!.Value;
        // A corner of wide words lies far from the curve, and is still the
        // relationship's when the words are measured.
        var corner = P(box.Right - 1, box.Top + 1);
        Assert.Null(map.RelationAt(corner, layout, 4));
        Assert.Equal(relation, map.RelationAt(corner, layout, 4, each => each.Id == relation ? wide : null));
    }
}
