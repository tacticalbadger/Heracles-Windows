using System.Diagnostics;
using System.Windows;
using Heracles.MindMap;

namespace Heracles.Tests.MindMap;

/// <summary>Where a map's topics go: the Mac's MapLayoutTests.swift.</summary>
public sealed partial class MapLayoutTests
{
    private static MindMapDocument Read(string json) => MindMapDocument.FromJson(json)!;

    /// <summary>Every topic 80 by 30, unless a test says otherwise.</summary>
    private static MapLayout LayOut(MindMapDocument map, string? root = null) => MapLayout.Make(map, _ => new Size(80, 30), root);

    private static bool Near(double a, double b) => Math.Abs(a - b) < 0.001;

    private static Rect R(double x, double y, double width, double height) => new(x, y, width, height);

    private static Point P(double x, double y) => new(x, y);

    private static MapLine Line(MapLayout layout, string? topic) => layout.Lines.First(line => line.Topic == topic);

    /// <summary>
    /// A centre "c" of the given shape with three children, the first with
    /// three of its own.
    /// </summary>
    private static MindMapDocument ThreeAndThree(MapStructure structure) => Read(Maps.Json(
    [
        $"'id': 'c', 'structure': '{MapNames.Name(structure)}'",
        "'id': 'a', 'parent': 'c'", "'id': 'a1', 'parent': 'a'", "'id': 'a2', 'parent': 'a'",
        "'id': 'a3', 'parent': 'a'", "'id': 'b', 'parent': 'c'", "'id': 'd', 'parent': 'c'",
    ]));

    // Shapes

    [Fact]
    public void TheRootIsCentredOnTheOrigin()
    {
        foreach (var structure in Enum.GetValues<MapStructure>())
        {
            var layout = LayOut(ThreeAndThree(structure));
            var centre = layout.Frames["c"];
            Assert.True(Near(centre.MidX(), 0) && Near(centre.MidY(), 0), $"{structure}");
            Assert.True(layout.Frames.Count == 7, $"{structure}");
            Assert.True(layout.Order[0] == "c", $"{structure}");
        }
    }

    [Fact]
    public void ATreeToTheRightStacksChildrenInOrderAndStandsTheParentAtTheirMiddle()
    {
        var layout = LayOut(Read(Maps.Json(["'id': 'c', 'structure': 'right'", "'id': 'a', 'parent': 'c'", "'id': 'b', 'parent': 'c'", "'id': 'd', 'parent': 'c'"])));
        Assert.Equal(R(-40, -15, 80, 30), layout.Frames["c"]);
        // 80/2 + 56 from the middle of the centre, 30 tall and 18 between.
        Assert.Equal(R(96, -63, 80, 30), layout.Frames["a"]);
        Assert.Equal(R(96, -15, 80, 30), layout.Frames["b"]);
        Assert.Equal(R(96, 33, 80, 30), layout.Frames["d"]);
        Assert.Equal(["c", "a", "b", "d"], layout.Order);
        Assert.Equal(MapGrowth.Right, layout.Growth["c"]);
        Assert.Equal(MapGrowth.Right, layout.Growth["a"]);

        var under = LayOut(Read(Maps.Json(
            ["'id': 'c', 'structure': 'right'", "'id': 'a', 'parent': 'c'", "'id': 'a1', 'parent': 'a'", "'id': 'a2', 'parent': 'a'", "'id': 'a3', 'parent': 'a'"])));
        // The column under "a" is 3 x 30 + 2 x 10 tall, and "a" stands at
        // its middle; the children start 40 from its right edge.
        Assert.Equal(R(96, -15, 80, 30), under.Frames["a"]);
        Assert.Equal(R(216, -55, 80, 30), under.Frames["a1"]);
        Assert.Equal(R(216, -15, 80, 30), under.Frames["a2"]);
        Assert.Equal(R(216, 25, 80, 30), under.Frames["a3"]);
        Assert.Equal(["c", "a", "a1", "a2", "a3"], under.Order);
        var line = Line(under, "a1");
        Assert.Equal(MapLineKind.Curve, line.Kind);
        Assert.Equal(MapGrowth.Right, line.Growth);
        // The child stands at the column's edge, so the turn is the end.
        Assert.Equal(Maps.Of(P(176, 0), P(216, -40), P(216, -40)), line.Points);
        Assert.Equal(P(189, 0), under.Toggles["a"]);
        Assert.False(under.Toggles.ContainsKey("a1"));
    }

    [Fact]
    public void TheLeftIsTheRightMirrored()
    {
        var right = LayOut(ThreeAndThree(MapStructure.Right));
        var left = LayOut(ThreeAndThree(MapStructure.Left));
        Assert.Equal(right.Frames.Keys.ToHashSet(), left.Frames.Keys.ToHashSet());
        foreach (var (id, frame) in right.Frames)
        {
            var mirrored = left.Frames[id];
            Assert.True(Near(mirrored.MidX(), -frame.MidX()) && Near(mirrored.MidY(), frame.MidY()), id);
            Assert.Equal(frame.Size, mirrored.Size);
        }
        Assert.Equal(MapGrowth.Left, left.Growth["a"]);
        var line = Line(left, "a1");
        Assert.Equal(MapGrowth.Left, line.Growth);
        Assert.True(Near(line.Points[0].X, -176));
    }

    [Fact]
    public void AMapPutsRightOnTheRightAndLeftOnTheLeftAndKeepsEachSidesOrder()
    {
        var layout = LayOut(Read(Maps.Json(
        [
            "'id': 'c'", "'id': 'r1', 'parent': 'c', 'side': 'right'",
            "'id': 'l1', 'parent': 'c', 'side': 'left'", "'id': 'r2', 'parent': 'c', 'side': 'right'",
            "'id': 'l2', 'parent': 'c', 'side': 'left'", "'id': 'l11', 'parent': 'l1'",
        ])));
        Rect r1 = layout.Frames["r1"], r2 = layout.Frames["r2"], l1 = layout.Frames["l1"], l2 = layout.Frames["l2"], l11 = layout.Frames["l11"];
        Assert.True(r1.Left == 96 && r2.Left == 96 && r1.Bottom < r2.Top);
        Assert.True(l1.Right == -96 && l2.Right == -96 && l1.Bottom < l2.Top);
        // Below a main topic on the left, children grow on to the left.
        Assert.Equal(l1.Left - 40, l11.Right);
        Assert.True(layout.Growth["l1"] == MapGrowth.Left && layout.Growth["r1"] == MapGrowth.Right);
        Assert.Equal(["c", "r1", "r2", "l1", "l11", "l2"], layout.Order);
        var line = Line(layout, "l1");
        Assert.True(line.Growth == MapGrowth.Left && line.Points[0] == P(-40, 0));
    }

    [Fact]
    public void ATopicWithNoSideGoesToTheLighterSide()
    {
        var layout = LayOut(Read(Maps.Json(
            ["'id': 'c'", "'id': 'a', 'parent': 'c'", "'id': 'b', 'parent': 'c'", "'id': 'd', 'parent': 'c'", "'id': 'e', 'parent': 'c', 'side': 'left'", "'id': 'f', 'parent': 'c'"])));
        // a right, b left, d right, e left as it says, f right on a tie.
        foreach (var id in (string[])["a", "d", "f"]) Assert.True(layout.Frames[id].Left > 0, id);
        foreach (var id in (string[])["b", "e"]) Assert.True(layout.Frames[id].Right < 0, id);
        Assert.Equal(["c", "a", "d", "f", "b", "e"], layout.Order);
    }

    [Fact]
    public void AnOrgChartPutsChildrenInARowBelow()
    {
        var layout = LayOut(Read(Maps.Json(["'id': 'c', 'structure': 'org'", "'id': 'a', 'parent': 'c'", "'id': 'b', 'parent': 'c'", "'id': 'd', 'parent': 'c'"])));
        // A row 3 x 80 + 2 x 16 wide under the middle of the centre, 40 below.
        Assert.Equal(R(-136, 55, 80, 30), layout.Frames["a"]);
        Assert.Equal(R(-40, 55, 80, 30), layout.Frames["b"]);
        Assert.Equal(R(56, 55, 80, 30), layout.Frames["d"]);
        Assert.True(layout.Growth["c"] == MapGrowth.Down && layout.Growth["a"] == MapGrowth.Down);
        var line = Line(layout, "a");
        Assert.True(line.Kind == MapLineKind.Elbow && line.Growth == MapGrowth.Down);
        Assert.Equal(Maps.Of(P(0, 15), P(0, 35), P(-96, 35), P(-96, 55)), line.Points);
        // The centre never folds, and has no fold dot.
        Assert.False(layout.Toggles.ContainsKey("c"));
    }

    [Fact]
    public void AListIndentsEachLevel()
    {
        var layout = LayOut(Read(Maps.Json(["'id': 'c', 'structure': 'tree'", "'id': 'a', 'parent': 'c'", "'id': 'a1', 'parent': 'a'", "'id': 'b', 'parent': 'c'"])));
        Assert.Equal(R(-18, 21, 80, 30), layout.Frames["a"]);
        Assert.Equal(R(4, 57, 80, 30), layout.Frames["a1"]);
        Assert.Equal(R(-18, 93, 80, 30), layout.Frames["b"]);
        Assert.Equal(["c", "a", "a1", "b"], layout.Order);
        var line = Line(layout, "a");
        Assert.Equal(MapLineKind.Elbow, line.Kind);
        Assert.Equal(Maps.Of(P(-29, 15), P(-29, 36), P(-18, 36)), line.Points);

        // Under a topic that grows left, a list is mirrored.
        var left = LayOut(Read(Maps.Json(["'id': 'c', 'structure': 'left'", "'id': 'a', 'parent': 'c', 'structure': 'tree'", "'id': 'a1', 'parent': 'a'"])));
        Rect a = left.Frames["a"], a1 = left.Frames["a1"];
        Assert.True(a1.Right == a.Right - 22 && a1.Top == a.Bottom + 6);
        var mirroredLine = Line(left, "a1");
        Assert.Equal(P(a.Right - 11, a.Bottom), mirroredLine.Points[0]);
        Assert.Equal(P(a1.Right, a1.MidY()), mirroredLine.Points[^1]);
    }

    [Fact]
    public void ABranchCanHaveAnotherShape()
    {
        var layout = LayOut(Read(Maps.Json(
        [
            "'id': 'c'", "'id': 'a', 'parent': 'c', 'side': 'right', 'structure': 'org'",
            "'id': 'a1', 'parent': 'a'", "'id': 'a2', 'parent': 'a'", "'id': 'b', 'parent': 'c', 'side': 'left'",
        ])));
        Rect a = layout.Frames["a"], a1 = layout.Frames["a1"], a2 = layout.Frames["a2"];
        // The branch's block starts 56 from the centre, with "a" over the
        // middle of its row.
        Assert.Equal(96, a1.Left);
        Assert.True(a1.Top == a.Bottom + 40 && a2.Top == a.Bottom + 40);
        Assert.Equal(a1.Right + 16, a2.Left);
        Assert.True(Near(a.MidX(), (a1.Left + a2.Right) / 2));
        Assert.Equal(MapGrowth.Down, layout.Growth["a"]);
        Assert.Equal(MapLineKind.Elbow, Line(layout, "a1").Kind);
        Assert.Equal(MapLineKind.Curve, Line(layout, "a").Kind);
        Assert.True(layout.Frames["b"].Right < 0);
    }

    [Fact]
    public void AFoldedTopicShowsNothingUnderIt()
    {
        var layout = LayOut(Read(Maps.Json(
        [
            "'id': 'c', 'structure': 'right'", "'id': 'a', 'parent': 'c', 'folded': true",
            "'id': 'a1', 'parent': 'a'", "'id': 'a11', 'parent': 'a1'", "'id': 's', 'parent': 'a', 'summary': ['a1']",
            "'id': 'b', 'parent': 'c', 'folded': true",
        ])));
        Assert.Equal(["a", "b", "c"], layout.Frames.Keys.Order());
        Assert.Equal(["c", "a", "b"], layout.Order);
        Assert.DoesNotContain(layout.Lines, line => line.Topic is "a1" or "a11" or "s");
        Assert.Empty(layout.Braces);
        var a = layout.Frames["a"];
        Assert.Equal(P(a.Right + 13, a.MidY()), layout.Toggles["a"]);
        // Stored folded with nothing under it, "b" is a leaf.
        Assert.Equal(["a"], layout.Toggles.Keys);
    }

    [Fact]
    public void ATreeToASideNeverGrowsBackTowardItsParent()
    {
        var layout = LayOut(Read(Maps.Json(
        [
            "'id': 'c'", "'id': 'r', 'parent': 'c', 'side': 'right'",
            "'id': 'l', 'parent': 'c', 'side': 'left', 'structure': 'right'", "'id': 'l1', 'parent': 'l'",
            "'id': 'l11', 'parent': 'l1'", "'id': 'l2', 'parent': 'l'",
            "'id': 'r2', 'parent': 'c', 'side': 'right', 'structure': 'left'", "'id': 'r21', 'parent': 'r2'",
            "'id': 'r22', 'parent': 'r2'",
        ])));
        Rect l = layout.Frames["l"], r2 = layout.Frames["r2"];
        Assert.True(layout.Growth["l"] == MapGrowth.Left && layout.Growth["r2"] == MapGrowth.Right);
        foreach (var id in (string[])["l1", "l2"]) Assert.True(layout.Frames[id].Right <= l.Left - 40, id);
        foreach (var id in (string[])["r21", "r22"]) Assert.True(layout.Frames[id].Left >= r2.Right + 40, id);
        var toL = Line(layout, "l");
        Assert.Equal(P(l.Right, l.MidY()), toL.Points[^1]);
        ExpectClear(toL, ["l1", "l11", "l2"], layout);
        var toR2 = Line(layout, "r2");
        Assert.Equal(P(r2.Left, r2.MidY()), toR2.Points[^1]);
        ExpectClear(toR2, ["r21", "r22"], layout);

        // A tree to the right inside a list under a topic growing left.
        var listed = LayOut(Read(Maps.Json(
        [
            "'id': 'c', 'structure': 'left'", "'id': 'a', 'parent': 'c', 'structure': 'tree'",
            "'id': 'a1', 'parent': 'a', 'structure': 'right'", "'id': 'a11', 'parent': 'a1'", "'id': 'a2', 'parent': 'a'",
        ])));
        Rect a = listed.Frames["a"], a1 = listed.Frames["a1"], a11 = listed.Frames["a11"];
        Assert.Equal(a.Right - 22, a1.Right);
        Assert.True(listed.Growth["a1"] == MapGrowth.Left && a11.Right == a1.Left - 40);
        var toA1 = Line(listed, "a1");
        Assert.Equal(P(a1.Right, a1.MidY()), toA1.Points[^1]);
        ExpectClear(toA1, ["a11"], listed);
    }

    [Fact]
    public void UnderAnOrgChartATreeGoesTheWayItSays()
    {
        var layout = LayOut(Read(Maps.Json(
        [
            "'id': 'c', 'structure': 'org'", "'id': 'a', 'parent': 'c', 'structure': 'left'",
            "'id': 'a1', 'parent': 'a'", "'id': 'b', 'parent': 'c', 'structure': 'right'", "'id': 'b1', 'parent': 'b'",
        ])));
        Rect a = layout.Frames["a"], a1 = layout.Frames["a1"], b = layout.Frames["b"], b1 = layout.Frames["b1"];
        Assert.True(layout.Growth["a"] == MapGrowth.Left && a1.Right == a.Left - 40);
        Assert.True(layout.Growth["b"] == MapGrowth.Right && b1.Left == b.Right + 40);
        Assert.Equal(P(a.MidX(), a.Top), Line(layout, "a").Points[^1]);
        Assert.Equal(P(a.Left, a.MidY()), Line(layout, "a1").Points[0]);
    }

    [Fact]
    public void ALineNamesTheTopicItLeaves()
    {
        var tree = LayOut(ThreeAndThree(MapStructure.Map));
        foreach (var line in tree.Lines)
        {
            var topic = line.Topic!;
            Assert.True(line.From == (topic.StartsWith('a') && topic != "a" ? "a" : "c"), topic);
        }
        // A spine and a timeline's line name their head.
        foreach (var structure in (MapStructure[])[MapStructure.Fishbone, MapStructure.Timeline])
        {
            var lined = LayOut(ThreeAndThree(structure));
            var own = lined.Lines.Where(line => line.Topic is null).ToList();
            Assert.True(own.Count > 0, $"{structure}");
            Assert.True(own.Any(line => line.From == "c"), $"{structure}");
            Assert.All(own, line => Assert.True(line.From is "c" or "a", $"{structure}"));
        }
    }

    [Fact]
    public void ALineToAnOrgTopicInAColumnGoesRoundItsRow()
    {
        var layout = LayOut(Read(Maps.Json(
        [
            "'id': 'c', 'structure': 'right'",
            "'id': 'o1', 'parent': 'c', 'structure': 'org'", "'id': 'o11', 'parent': 'o1'",
            "'id': 'o12', 'parent': 'o1'", "'id': 'o13', 'parent': 'o1'",
            "'id': 'm', 'parent': 'c'",
            "'id': 'o2', 'parent': 'c', 'structure': 'org'", "'id': 'o21', 'parent': 'o2'",
            "'id': 'o22', 'parent': 'o2'", "'id': 'o23', 'parent': 'o2'",
        ])));
        // Each org block is 272 wide and 100 tall, its topic over the
        // middle of its row; the column is 100 + 18 + 30 + 18 + 100 tall.
        Assert.Equal(R(192, -133, 80, 30), layout.Frames["o1"]);
        Assert.Equal(R(96, -15, 80, 30), layout.Frames["m"]);
        Assert.Equal(R(192, 33, 80, 30), layout.Frames["o2"]);
        // A curve that bends inside the 56 from the centre and turns at the
        // column's edge level with the topic, then runs level, above its row.
        var above = Line(layout, "o1");
        Assert.True(above.Kind == MapLineKind.Curve && above.Growth == MapGrowth.Right);
        Assert.Equal(Maps.Of(P(40, 0), P(96, -118), P(192, -118)), above.Points);
        var below = Line(layout, "o2");
        Assert.Equal(Maps.Of(P(40, 0), P(96, 48), P(192, 48)), below.Points);
        var level = Line(layout, "m");
        Assert.Equal(MapLineKind.Curve, level.Kind);
        Assert.Equal(Maps.Of(P(40, 0), P(96, 0), P(96, 0)), level.Points);
        ExpectClear(above, ["o11", "o12", "o13", "m", "o2", "o21", "o22", "o23"], layout);
        ExpectClear(below, ["o11", "o12", "o13", "m", "o1", "o21", "o22", "o23"], layout);

        // Under a list, the line goes down and across at the org topic's
        // middle height, above the row that sticks out toward the list.
        var listed = LayOut(Read(Maps.Json(
        [
            "'id': 'c', 'structure': 'tree'", "'id': 'a', 'parent': 'c', 'structure': 'org'",
            "'id': 'a1', 'parent': 'a'", "'id': 'a2', 'parent': 'a'", "'id': 'a3', 'parent': 'a'",
        ])));
        Assert.Equal(R(78, 21, 80, 30), listed.Frames["a"]);
        Assert.Equal(-18, listed.Frames["a1"].Left);
        var down = Line(listed, "a");
        Assert.Equal(Maps.Of(P(-29, 15), P(-29, 36), P(78, 36)), down.Points);
        ExpectClear(down, ["a1", "a2", "a3"], listed);
    }

    [Fact]
    public void ACurveBendsWhollyInsideTheGap()
    {
        var layout = LayOut(Read(Maps.Json(
        [
            "'id': 'c'", "'id': 'a', 'parent': 'c', 'side': 'right'", "'id': 'a1', 'parent': 'a'",
            "'id': 'a2', 'parent': 'a'", "'id': 'a3', 'parent': 'a'", "'id': 'b', 'parent': 'c', 'side': 'left'",
            "'id': 'b1', 'parent': 'b'", "'id': 'b2', 'parent': 'b'", "'id': 'd', 'parent': 'c', 'side': 'right'",
        ])));
        var curves = layout.Lines.Where(line => line.Kind == MapLineKind.Curve).ToList();
        Assert.Equal(8, curves.Count);
        foreach (var line in curves)
        {
            Point start = line.Points[0], turn = line.Points[1], end = line.Points[2];
            Assert.Equal(end.Y, turn.Y);
            var path = line.Path();
            Assert.True(path[0] == start && path[^1] == end);
            List<Point> bend = [.. path.TakeWhile(point => point != turn), turn];
            foreach (var point in bend)
            {
                Assert.True(point.X >= Math.Min(start.X, turn.X) - 0.001 && point.X <= Math.Max(start.X, turn.X) + 0.001, $"{line.Topic}: {point} is outside the gap");
                Assert.True(point.Y >= Math.Min(start.Y, turn.Y) - 0.001 && point.Y <= Math.Max(start.Y, turn.Y) + 0.001);
            }
        }
        // The gap is 56 from the centre, 40 from any other topic.
        var toA = Line(layout, "a");
        Assert.Equal(56, toA.Points[1].X - toA.Points[0].X);
        var toB1 = Line(layout, "b1");
        Assert.Equal(40, toB1.Points[0].X - toB1.Points[1].X);
    }

    [Fact]
    public void ATimelinePutsChildrenAlongALineAndTheirListsAboveAndBelowInTurn()
    {
        var layout = LayOut(Read(Maps.Json(
        [
            "'id': 'c', 'structure': 'timeline'", "'id': 'a', 'parent': 'c'", "'id': 'a1', 'parent': 'a'",
            "'id': 'a2', 'parent': 'a'", "'id': 'b', 'parent': 'c'", "'id': 'b1', 'parent': 'b'", "'id': 'd', 'parent': 'c'",
        ])));
        // The centre at the left, its children 32 apart along the line at
        // its middle height, each centred on it.
        Assert.Equal(R(-40, -15, 80, 30), layout.Frames["c"]);
        Assert.Equal(R(72, -15, 80, 30), layout.Frames["a"]);
        Assert.Equal(R(206, -15, 80, 30), layout.Frames["b"]);
        Assert.Equal(R(340, -15, 80, 30), layout.Frames["d"]);
        // The first child's list hangs below it, 14 beyond its fold dot's
        // room; the second's rises above it.
        Assert.Equal(R(94, 49, 80, 30), layout.Frames["a1"]);
        Assert.Equal(R(94, 85, 80, 30), layout.Frames["a2"]);
        Assert.Equal(R(228, -79, 80, 30), layout.Frames["b1"]);
        Assert.Equal(["c", "a", "a1", "a2", "b", "b1", "d"], layout.Order);
        Assert.True(layout.Growth["c"] == MapGrowth.Right && layout.Growth["a"] == MapGrowth.Down && layout.Growth["b"] == MapGrowth.Up);
        Assert.Equal(P(112, 28), layout.Toggles["a"]);
        Assert.Equal(P(246, -28), layout.Toggles["b"]);

        // One line, reaching no topic of its own, from the centre to the
        // last child; the children stand on it with no line of their own.
        var line = Line(layout, null);
        Assert.Equal(MapLineKind.Straight, line.Kind);
        Assert.Equal(Maps.Of(P(40, 0), P(340, 0)), line.Points);
        Assert.DoesNotContain(layout.Lines, each => each.Topic is "a" or "b" or "d");
        var toA1 = Line(layout, "a1");
        Assert.True(toA1.Kind == MapLineKind.Elbow && toA1.Growth == MapGrowth.Down);
        Assert.Equal(Maps.Of(P(83, 15), P(83, 64), P(94, 64)), toA1.Points);
        // Above the line the elbow goes up from the child's top edge.
        var toB1 = Line(layout, "b1");
        Assert.True(toB1.Kind == MapLineKind.Elbow && toB1.Growth == MapGrowth.Up);
        Assert.Equal(Maps.Of(P(217, -15), P(217, -64), P(228, -64)), toB1.Points);

        // A list above the line has its last row nearest the line.
        var rising = LayOut(Read(Maps.Json(
            ["'id': 'c', 'structure': 'timeline'", "'id': 'a', 'parent': 'c'", "'id': 'b', 'parent': 'c'", "'id': 'b1', 'parent': 'b'", "'id': 'b2', 'parent': 'b'"])));
        Rect b = rising.Frames["b"], b1 = rising.Frames["b1"], b2 = rising.Frames["b2"];
        Assert.True(b1.Bottom + 6 == b2.Top && b2.Bottom < b.Top);

        // On the left of a map it is mirrored, its head toward the centre.
        var mirrored = LayOut(Read(Maps.Json(
            ["'id': 'c'", "'id': 't', 'parent': 'c', 'side': 'left', 'structure': 'timeline'", "'id': 't1', 'parent': 't'", "'id': 't2', 'parent': 't'"])));
        Rect t = mirrored.Frames["t"], t1 = mirrored.Frames["t1"], t2 = mirrored.Frames["t2"];
        Assert.True(t1.Right == t.Left - 32 && t2.Right == t1.Left - 32 && t1.MidY() == t.MidY() && t2.MidY() == t.MidY());
        Assert.Equal(Maps.Of(P(t.Left, t.MidY()), P(t2.Right, t2.MidY())), Line(mirrored, null).Points);
    }

    [Fact]
    public void AFishbonePutsBonesAboveAndBelowInTurnAndNoBoneStartsBeforeTheLast()
    {
        var layout = LayOut(Read(Maps.Json(
        [
            "'id': 'c', 'structure': 'fishbone'", "'id': 'a', 'parent': 'c'", "'id': 'a1', 'parent': 'a'",
            "'id': 'b', 'parent': 'c'", "'id': 'd', 'parent': 'c'", "'id': 'd1', 'parent': 'd'",
            "'id': 'd2', 'parent': 'd'", "'id': 'e', 'parent': 'c'",
        ])));
        Assert.Equal(R(-40, -15, 80, 30), layout.Frames["c"]);
        var slant = 1 / Math.Tan(Math.PI / 3);
        var feet = new List<double>();
        string[] bones = ["a", "b", "d", "e"];
        for (var index = 0; index < bones.Length; index++)
        {
            var id = bones[index];
            var frame = layout.Frames[id];
            var bone = Line(layout, id);
            var above = index % 2 == 0;
            Assert.True(bone.Kind == MapLineKind.Straight && bone.Growth == (above ? MapGrowth.Up : MapGrowth.Down), id);
            // It leaves the spine and reaches the middle of the topic's
            // edge toward the spine, slanting away from the head at 60 degrees.
            Point foot = bone.Points[0], tip = bone.Points[1];
            Assert.True(foot.Y == 0, id);
            Assert.True(tip == P(frame.MidX(), above ? frame.Bottom : frame.Top), id);
            Assert.True(Near((tip.X - foot.X) / Math.Abs(tip.Y - foot.Y), slant), id);
            Assert.True(above ? frame.Bottom <= -28 : frame.Top >= 28, id);
            feet.Add(foot.X);
            Assert.Equal(above ? MapGrowth.Up : MapGrowth.Down, layout.Growth[id]);
        }
        // The first bone clears the centre by 28, and none starts before
        // the one before it.
        Assert.True(feet[0] >= 40 + 28);
        Assert.True(feet.Zip(feet.Skip(1)).All(pair => pair.First <= pair.Second), string.Join(", ", feet));
        var spine = Line(layout, null);
        Assert.Equal(MapLineKind.Straight, spine.Kind);
        Assert.Equal(Maps.Of(P(40, 0), P(feet[3], 0)), spine.Points);
        Assert.Equal(MapGrowth.Right, layout.Growth["c"]);

        // A bone's topics are rows along it, between the spine and its
        // topic, each joined by a rib of 16, read from the top.
        Rect a = layout.Frames["a"], a1 = layout.Frames["a1"];
        Assert.True(a1.Top > a.Bottom && a1.Bottom <= -16);
        var rib = Line(layout, "a1");
        Assert.True(rib.Kind == MapLineKind.Straight && rib.Growth == MapGrowth.Right);
        Assert.Equal(P(a1.Left, a1.MidY()), rib.Points[1]);
        Assert.True(Near(rib.Points[1].X - rib.Points[0].X, 16) && rib.Points[0].Y == a1.MidY());
        var boneA = Line(layout, "a");
        // The rib starts on the bone.
        var along = (boneA.Points[1].Y - rib.Points[0].Y) / (boneA.Points[1].Y - boneA.Points[0].Y);
        Assert.True(Near(rib.Points[0].X, boneA.Points[1].X + (boneA.Points[0].X - boneA.Points[1].X) * along));
        Rect d = layout.Frames["d"], d1 = layout.Frames["d1"], d2 = layout.Frames["d2"];
        Assert.True(d1.Bottom + 10 == d2.Top && d2.Bottom <= -16 && d1.Top >= d.Bottom + 10);
        // Bones on one side keep 28 clear: "d" starts to the right of all of "a".
        Assert.True(d1.Left >= a1.Right + 28 || d1.Top >= a1.Bottom + 28);
        Assert.Equal(P(a.MidX(), a.Top - 13), layout.Toggles["a"]);

        // On the left of a map it is mirrored, its head toward the centre.
        var mirrored = LayOut(Read(Maps.Json(
        [
            "'id': 'c'", "'id': 'f', 'parent': 'c', 'side': 'left', 'structure': 'fishbone'",
            "'id': 'f1', 'parent': 'f'", "'id': 'f11', 'parent': 'f1'", "'id': 'f2', 'parent': 'f'",
        ])));
        Rect f = mirrored.Frames["f"], f1 = mirrored.Frames["f1"], f11 = mirrored.Frames["f11"];
        Assert.True(f1.Right < f.Left && f1.Bottom <= f.MidY() - 28);
        Assert.True(f11.Right < f1.MidX());
        var mirroredSpine = Line(mirrored, null);
        Assert.True(mirroredSpine.Points[0] == P(f.Left, f.MidY()) && mirroredSpine.Points[1].X < f.Left - 28);
        var mirroredRib = Line(mirrored, "f11");
        Assert.True(mirroredRib.Growth == MapGrowth.Left && mirroredRib.Points[1] == P(f11.Right, f11.MidY()));
    }

    [Fact]
    public void ABoundaryOrASummaryOfATimelinesChildrenHoldsTheirBlocks()
    {
        var counter = Maps.Counter();
        var map = Read(Maps.Json(
        [
            "'id': 'c', 'structure': 'timeline'", "'id': 'a', 'parent': 'c'", "'id': 'a1', 'parent': 'a'",
            "'id': 'b', 'parent': 'c'", "'id': 'b1', 'parent': 'b'", "'id': 'd', 'parent': 'c'",
        ]));
        var boundary = map.AddBoundary(["a"], counter)!;
        var summary = map.AddSummary(["a", "b"], counter)!;
        var layout = LayOut(map);
        Rect a = layout.Frames["a"], b = layout.Frames["b"], d = layout.Frames["d"], a1 = layout.Frames["a1"], b1 = layout.Frames["b1"];
        // Still on the line, in order.
        Assert.True(a.MidY() == 0 && b.MidY() == 0 && d.MidY() == 0 && a.Right < b.Left && b.Right < d.Left);
        // The frame is the union of the child's block padded by 10.
        var frame = layout.Boundaries[boundary];
        Assert.Equal(Rect.Union(a, a1).Grown(10, 10), frame);
        // The bracket lies above the union of what it sums up, the frame
        // too, with its topic over it.
        var brace = layout.Braces[summary];
        var topic = layout.Frames[summary];
        Assert.True(brace.Growth == MapGrowth.Up && brace.From.Y == brace.To.Y);
        Assert.Equal(Math.Min(frame.Top, b1.Top), brace.From.Y);
        Assert.True(brace.From.X == frame.Left && brace.To.X == b1.Right);
        Assert.Equal(brace.From.Y - 24, topic.Bottom);
        Assert.True(Near(topic.MidX(), (brace.From.X + brace.To.X) / 2));
        Assert.DoesNotContain(layout.Lines, line => line.Topic == summary);
    }

    // The outline

    [Fact]
    public void TheOutlineIsRowsIndentedByDepth()
    {
        var map = Read(Maps.Json(
            ["'id': 'c'", "'id': 'a', 'parent': 'c', 'side': 'left'", "'id': 'a1', 'parent': 'a'", "'id': 'b', 'parent': 'c'", "'id': 'b1', 'parent': 'b'"]));
        var asked = new Dictionary<string, int>();
        var layout = MapLayout.Make(
            map,
            id =>
            {
                asked[id] = asked.GetValueOrDefault(id) + 1;
                return id == "c" ? new Size(100, 40) : new Size(80, 30);
            },
            outlineWidth: 500);
        Assert.Equal(R(0, 0, 100, 40), layout.Frames["c"]);
        Assert.Equal(R(22, 46, 80, 30), layout.Frames["a"]);
        Assert.Equal(R(44, 82, 80, 30), layout.Frames["a1"]);
        Assert.Equal(R(22, 118, 80, 30), layout.Frames["b"]);
        Assert.Equal(R(44, 154, 80, 30), layout.Frames["b1"]);
        Assert.Equal(["c", "a", "a1", "b", "b1"], layout.Order);
        Assert.True(asked.Count == 5 && asked.Values.All(times => times == 1));
        Assert.True(layout.Lines.Count == 0 && layout.Boundaries.Count == 0 && layout.Braces.Count == 0 && layout.Rule is null);
        Assert.Equal(new Dictionary<string, Point> { ["a"] = P(9, 61), ["b"] = P(9, 133) }, layout.Toggles);
        Assert.True(layout.Growth.Count == 5 && layout.Growth.Values.All(growth => growth == MapGrowth.Down));

        // Folded, a topic hides what is under it; a branch shown alone is
        // the list's first row.
        var folded = map.With(each => each.SetFolded(["a"], true));
        var shorter = MapLayout.Make(folded, _ => new Size(80, 30), outlineWidth: 500);
        Assert.Equal(["c", "a", "b", "b1"], shorter.Order);
        Assert.Equal(R(22, 72, 80, 30), shorter.Frames["b"]);
        var branch = MapLayout.Make(map, _ => new Size(80, 30), root: "b", outlineWidth: 500);
        Assert.Equal(["b", "b1"], branch.Order);
        Assert.Equal(R(0, 0, 80, 30), branch.Frames["b"]);
        Assert.Equal(R(22, 36, 80, 30), branch.Frames["b1"]);
    }

    [Fact]
    public void TheOutlineListsASummaryAfterItsRunAndFloatingTopicsUnderARule()
    {
        var counter = Maps.Counter();
        var map = Read(Maps.Json(["'id': 'c', 'structure': 'right'", "'id': 'a', 'parent': 'c'", "'id': 'b', 'parent': 'c'", "'id': 'b1', 'parent': 'b'", "'id': 'd', 'parent': 'c'"]));
        var summary = map.AddSummary(["a", "b"], counter)!;
        var underSummary = map.AddChild(summary, counter)!;
        map.AddBoundary(["a"], counter);
        var floating = map.AddFloating(P(900, 900), counter);
        var underFloating = map.AddChild(floating, counter)!;
        var layout = MapLayout.Make(map, _ => new Size(80, 30), outlineWidth: 500);
        Assert.Equal(["c", "a", "b", "b1", summary, underSummary, "d", floating, underFloating], layout.Order);
        Assert.Equal(R(22, 144, 80, 30), layout.Frames[summary]);
        Assert.Equal(R(44, 180, 80, 30), layout.Frames[underSummary]);
        Assert.Equal(R(22, 216, 80, 30), layout.Frames["d"]);
        Assert.Equal(R(0, 252, 80, 30), layout.Frames[floating]);
        Assert.Equal(R(22, 288, 80, 30), layout.Frames[underFloating]);
        Assert.Equal(249, layout.Rule);
        Assert.True(layout.Boundaries.Count == 0 && layout.Braces.Count == 0 && layout.Lines.Count == 0);
        Assert.Equal(P(-13, 267), layout.Toggles[floating]);
    }

    // Fold dots

    [Fact]
    public void AFoldedOrgChartInAColumnKeepsItsDotOffTheNextSibling()
    {
        var map = Read(Maps.Json(["'id': 'c', 'structure': 'right'", "'id': 'a', 'parent': 'c', 'structure': 'org', 'folded': true", "'id': 'a1', 'parent': 'a'", "'id': 'b', 'parent': 'c'"]));
        var layout = LayOut(map);
        Rect a = layout.Frames["a"], b = layout.Frames["b"];
        Assert.Equal(P(a.MidX(), a.Bottom + 13), layout.Toggles["a"]);
        Assert.True(b.Top >= a.Bottom + 20 + 18);
        ExpectDotClear("a", layout, map);
    }

    [Fact]
    public void ADotInAnOrgRowKeepsOffTheNextSibling()
    {
        var folded = Read(Maps.Json(["'id': 'c', 'structure': 'org'", "'id': 'a', 'parent': 'c', 'structure': 'right', 'folded': true", "'id': 'a1', 'parent': 'a'", "'id': 'b', 'parent': 'c'"]));
        var layout = LayOut(folded);
        Assert.True(layout.Frames["b"].Left >= layout.Frames["a"].Right + 20 + 16);
        ExpectDotClear("a", layout, folded);

        // A list whose children are narrower than it.
        var list = Read(Maps.Json(["'id': 'c', 'structure': 'org'", "'id': 'a', 'parent': 'c', 'structure': 'tree'", "'id': 'a1', 'parent': 'a'", "'id': 'b', 'parent': 'c'"]));
        var listed = MapLayout.Make(list, id => new Size(id == "a1" ? 20 : 80, 30));
        Assert.True(listed.Frames["b"].Left >= listed.Frames["a"].Right + 20 + 16);
        ExpectDotClear("a", listed, list);
    }

    private static readonly string[] FoldedBesideB =
        ["'id': 'c', 'structure': 'right'", "'id': 'a', 'parent': 'c', 'folded': true", "'id': 'a1', 'parent': 'a'", "'id': 'b', 'parent': 'c'"];

    [Fact]
    public void AFoldedTopicKeepsItsDotOffASummarysBracket()
    {
        var map = Read(Maps.Json(FoldedBesideB));
        var summary = map.AddSummary(["a", "b"], Maps.Counter())!;
        var layout = LayOut(map);
        Assert.True(layout.Braces[summary].From.X >= layout.Frames["a"].Right + 20);
        ExpectDotClear("a", layout, map);
    }

    [Fact]
    public void AFoldedTopicKeepsItsDotOffABoundarysEdge()
    {
        var map = Read(Maps.Json(FoldedBesideB));
        var id = map.AddBoundary(["a"], Maps.Counter())!;
        var layout = LayOut(map);
        Assert.Equal(layout.Frames["a"].Right + 20 + 10, layout.Boundaries[id].Right);
        ExpectDotClear("a", layout, map);
    }

    // Groups

    private static readonly string[] ThreeInAColumn =
        ["'id': 'c', 'structure': 'right'", "'id': 'a', 'parent': 'c'", "'id': 'b', 'parent': 'c'", "'id': 'd', 'parent': 'c'"];

    [Fact]
    public void ABoundaryFramesItsRunAndMakesRoomForItself()
    {
        var map = Read(Maps.Json(ThreeInAColumn));
        var id = map.AddBoundary(["a", "b"], Maps.Counter())!;
        var layout = LayOut(map);
        Rect a = layout.Frames["a"], b = layout.Frames["b"], d = layout.Frames["d"];
        var frame = layout.Boundaries[id];
        Assert.Equal(Rect.Union(a, b).Grown(10, 10), frame);
        Assert.True(a.Left == 106 && d.Left == 96);
        Assert.Equal(frame.Bottom + 18, d.Top);
        Assert.Equal(a.Bottom + 18, b.Top);
        // Inside the boundary "a" stands 10 further off than "d": its line
        // turns at the column's edge, 10 short of its end, and runs level.
        var toA = Line(layout, "a");
        Assert.Equal(MapLineKind.Curve, toA.Kind);
        Assert.Equal(Maps.Of(P(40, 0), P(96, a.MidY()), P(106, a.MidY())), toA.Points);
        var toD = Line(layout, "d");
        Assert.Equal(toD.Points[2], toD.Points[1]);
        ExpectClear(toA, ["b", "d"], layout);

        map.SetTitle(id, MindMapDocument.Inline("Group"));
        var titled = LayOut(map);
        Rect ta = titled.Frames["a"], tb = titled.Frames["b"];
        var titledFrame = titled.Boundaries[id];
        Assert.True(titledFrame.Top == ta.Top - 28 && titledFrame.Bottom == tb.Bottom + 10);
        Assert.True(titledFrame.Left == ta.Left - 10 && titledFrame.Right == ta.Right + 10);
    }

    [Fact]
    public void ASummarysTopicStandsBeyondItsBracketAtTheMiddleOfItsRun()
    {
        var map = Read(Maps.Json(ThreeInAColumn));
        var s = map.AddSummary(["a", "b"], Maps.Counter())!;
        var layout = LayOut(map);
        Rect a = layout.Frames["a"], b = layout.Frames["b"], d = layout.Frames["d"], topic = layout.Frames[s];
        var brace = layout.Braces[s];
        Assert.Equal(MapGrowth.Right, brace.Growth);
        Assert.True(brace.From == P(176, a.Top) && brace.To == P(176, b.Bottom));
        Assert.Equal(176 + 14 + 10, topic.Left);
        Assert.True(Near(topic.MidY(), (a.Top + b.Bottom) / 2));
        Assert.Equal(b.Bottom + 18, d.Top);
        Assert.DoesNotContain(layout.Lines, line => line.Topic == s);
        Assert.Equal(["c", "a", "b", s, "d"], layout.Order);

        // In an org chart the bracket is below the run.
        map.Update([map.RootId], centre => centre with { Structure = MapStructure.Org });
        var org = LayOut(map);
        Rect oa = org.Frames["a"], ob = org.Frames["b"], os = org.Frames[s];
        var orgBrace = org.Braces[s];
        Assert.Equal(MapGrowth.Down, orgBrace.Growth);
        Assert.True(orgBrace.From == P(oa.Left, oa.Bottom) && orgBrace.To == P(ob.Right, ob.Bottom));
        Assert.Equal(oa.Bottom + 24, os.Top);
        Assert.True(Near(os.MidX(), (oa.Left + ob.Right) / 2));
    }

    [Fact]
    public void ABoundaryInsideABoundaryNests()
    {
        var counter = Maps.Counter();
        var map = Read(Maps.Json(ThreeInAColumn));
        var outer = map.AddBoundary(["a", "b", "d"], counter)!;
        var inner = map.AddBoundary(["a", "b"], counter)!;
        var layout = LayOut(map);
        Rect outerFrame = layout.Boundaries[outer], innerFrame = layout.Boundaries[inner], a = layout.Frames["a"], d = layout.Frames["d"];
        Assert.Equal(Rect.Union(a, layout.Frames["b"]).Grown(10, 10), innerFrame);
        Assert.True(outerFrame.Left == innerFrame.Left - 10 && outerFrame.Top == innerFrame.Top - 10);
        Assert.Equal(d.Bottom + 10, outerFrame.Bottom);
        Assert.True(a.Left == 96 + 20 && d.Left == 96 + 10);
    }

    // What shows

    [Fact]
    public void ShowingABranchOnlyLeavesOutTheRestAndFloatingTopics()
    {
        var map = Read(Maps.Json(
            ["'id': 'c'", "'id': 'a', 'parent': 'c', 'side': 'right'", "'id': 'a1', 'parent': 'a'", "'id': 'a2', 'parent': 'a'", "'id': 'b', 'parent': 'c', 'side': 'left'"]));
        var floating = map.AddFloating(P(400, 400), Maps.Counter());
        Assert.True(LayOut(map).Frames.ContainsKey(floating));
        var branch = LayOut(map, "a");
        Assert.Equal(["a", "a1", "a2"], branch.Frames.Keys.Order());
        Assert.Equal(["a", "a1", "a2"], branch.Order);
        var a = branch.Frames["a"];
        Assert.True(Near(a.MidX(), 0) && Near(a.MidY(), 0));
        // Shown alone, it is laid out from its own middle, 40 to its children.
        Assert.Equal(a.Right + 40, branch.Frames["a1"].Left);
        Assert.True(branch.Bounds!.Value.Contains(a));
        Assert.Null(LayOut(map, "ghost").Bounds);
    }

    [Fact]
    public void AFloatingTopicIsWhereItSays()
    {
        var counter = Maps.Counter();
        var map = Read(Maps.Json(["'id': 'c'", "'id': 'a', 'parent': 'c'"]));
        var floating = map.AddFloating(P(300, -200), counter);
        var child = map.AddChild(floating, counter)!;
        var layout = LayOut(map);
        Assert.Equal(R(300, -200, 80, 30), layout.Frames[floating]);
        Assert.Equal(R(420, -200, 80, 30), layout.Frames[child]);
        Assert.Equal(["c", "a", floating, child], layout.Order);
        Assert.Equal(MapGrowth.Right, layout.Growth[floating]);
        Assert.True(layout.Bounds!.Value.Contains(R(300, -200, 200, 30)));
    }

    [Fact]
    public void AMapOfTwoThousandTopicsAHundredDeepIsLaidOut()
    {
        // A chain 99 below the centre, and the rest hung along it.
        var topics = new List<string> { "'id': 'c'" };
        for (var depth = 1; depth < 100; depth++) topics.Add($"'id': 't{depth}', 'parent': '{(depth == 1 ? "c" : $"t{depth - 1}")}'");
        for (var at = 100; at < 2000; at++) topics.Add($"'id': 't{at}', 'parent': 't{at % 99 + 1}'");
        var map = Read(Maps.Json(topics));
        Assert.Equal(2000, map.Topics.Count);
        var asked = 0;
        var watch = Stopwatch.StartNew();
        var layout = MapLayout.Make(map, _ =>
        {
            asked++;
            return new Size(80, 30);
        });
        watch.Stop();
        Assert.True(layout.Frames.Count == 2000 && layout.Order.Count == 2000);
        Assert.Equal(2000, asked);
        Assert.True(layout.Frames.ContainsKey("t99"));
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(5), $"took {watch.Elapsed}");
    }
}
