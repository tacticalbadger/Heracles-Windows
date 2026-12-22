using System.Windows;
using Heracles.MindMap;

namespace Heracles.Tests.MindMap;

// What every layout of any map must be, tried on maps made at random.
public sealed partial class MapLayoutTests
{
    [Fact]
    public void NoTwoTopicsOverlapAndSiblingsKeepTheirOrder()
    {
        for (var seed = 1; seed <= 200; seed++)
        {
            var random = new Random(seed);
            var map = RandomMap(random);
            var sizes = new Dictionary<string, Size>();
            foreach (var id in map.AllTopics.Order(StringComparer.Ordinal)) sizes[id] = new Size(random.Next(2, 721) / 2.0, random.Next(2, 801) / 2.0);
            var asked = new Dictionary<string, int>();
            var layout = MapLayout.Make(map, id =>
            {
                asked[id] = asked.GetValueOrDefault(id) + 1;
                return sizes.GetValueOrDefault(id);
            });
            Check(layout, map, sizes, asked, seed);
            CheckOutline(map, sizes, seed);

            // The same map with a timeline or a fishbone at the centre, so
            // that both are drawn at the root as often as in branches.
            var lined = map.With(each => each.Update([map.RootId], centre => centre with
            {
                Structure = seed % 2 == 0 ? MapStructure.Timeline : MapStructure.Fishbone,
            }));
            var linedAsked = new Dictionary<string, int>();
            var linedLayout = MapLayout.Make(lined, id =>
            {
                linedAsked[id] = linedAsked.GetValueOrDefault(id) + 1;
                return sizes.GetValueOrDefault(id);
            });
            Check(linedLayout, lined, sizes, linedAsked, seed);
        }
    }

    // Helpers

    /// <summary>
    /// Whether the segment from one point to another passes through the
    /// inside of a rectangle, clipped as Liang and Barsky do.
    /// </summary>
    private static bool Crosses(Point from, Point to, Rect rect)
    {
        var inside = rect.Grown(-0.001, -0.001);
        if (inside.IsEmpty || inside.Width <= 0 || inside.Height <= 0) return false;
        double dx = to.X - from.X, dy = to.Y - from.Y;
        double low = 0, high = 1;
        foreach (var (p, q) in ((double, double)[])[(-dx, from.X - inside.Left), (dx, inside.Right - from.X), (-dy, from.Y - inside.Top), (dy, inside.Bottom - from.Y)])
        {
            if (p == 0)
            {
                if (q < 0) return false;
            }
            else
            {
                var t = q / p;
                if (p < 0) low = Math.Max(low, t);
                else high = Math.Min(high, t);
                if (low > high) return false;
            }
        }
        return true;
    }

    /// <summary>A point within half a point of a rectangle's edge.</summary>
    private static bool OnEdge(Point point, Rect rect) => rect.Grown(0.5, 0.5).Holds(point) && !rect.Grown(-0.5, -0.5).Holds(point);

    private static bool StrictlyOverlap(Rect one, Rect other)
    {
        var shared = Rect.Intersect(one, other);
        return !shared.IsEmpty && shared.Width > 0.001 && shared.Height > 0.001;
    }

    /// <summary>
    /// The topic at the root of the tree a topic is in: the centre or a
    /// floating topic. Floating trees may lie over anything, so a dot is
    /// held clear only of what is in its own tree.
    /// </summary>
    private static string Tree(string id, MindMapDocument map) => map.AncestorsOf(id) is { Count: > 0 } above ? above[^1] : id;

    /// <summary>
    /// What a topic's fold dot touches that it must not: a showing topic's
    /// frame, its own too; a boundary's edge, within half its padding
    /// either side; a summary's bracket; another dot.
    /// </summary>
    private static List<string> DotProblems(string id, MapLayout layout, MindMapDocument map)
    {
        if (!layout.Toggles.TryGetValue(id, out var middle)) return [$"{id} has no dot"];
        var radius = MapMetrics.Standard.FoldDotRadius;
        var dot = new Rect(middle.X - radius, middle.Y - radius, 2 * radius, 2 * radius);
        var root = Tree(id, map);
        var problems = new List<string>();
        foreach (var (other, frame) in layout.Frames)
        {
            if (Tree(other, map) == root && StrictlyOverlap(dot, frame)) problems.Add($"the dot of {id} is on {other}");
        }
        var band = MapMetrics.Standard.BoundaryPadding / 2;
        foreach (var boundary in map.Boundaries)
        {
            if (!layout.Boundaries.TryGetValue(boundary.Id, out var frame) || boundary.Topics.IsEmpty || Tree(boundary.Topics[0], map) != root) continue;
            var meets = StrictlyOverlap(dot, frame.Grown(band, band));
            if (meets && !frame.Grown(-band, -band).Contains(dot)) problems.Add($"the dot of {id} is on the edge of {boundary.Id}");
        }
        var width = MapMetrics.Standard.BracketWidth;
        foreach (var (summary, brace) in layout.Braces)
        {
            if (Tree(summary, map) != root) continue;
            double x = Math.Min(brace.From.X, brace.To.X), y = Math.Min(brace.From.Y, brace.To.Y);
            double wide = Math.Abs(brace.To.X - brace.From.X), tall = Math.Abs(brace.To.Y - brace.From.Y);
            switch (brace.Growth)
            {
                case MapGrowth.Right:
                    wide = width;
                    break;
                case MapGrowth.Left:
                    x -= width;
                    wide = width;
                    break;
                case MapGrowth.Down:
                    tall = width;
                    break;
                default:
                    y -= width;
                    tall = width;
                    break;
            }
            if (StrictlyOverlap(dot, new Rect(x, y, wide, tall))) problems.Add($"the dot of {id} is on the bracket of {summary}");
        }
        foreach (var (other, point) in layout.Toggles)
        {
            if (other == id || Tree(other, map) != root) continue;
            if (MapLayout.Hypot(point.X - middle.X, point.Y - middle.Y) < 2 * radius - 0.001) problems.Add($"the dot of {id} is on the dot of {other}");
        }
        return problems;
    }

    private static void ExpectDotClear(string id, MapLayout layout, MindMapDocument map)
    {
        var problems = DotProblems(id, layout, map);
        Assert.True(problems.Count == 0, string.Join("; ", problems));
    }

    /// <summary>No point of a line's segments lies inside any of these topics' frames.</summary>
    private static void ExpectClear(MapLine line, string[] ids, MapLayout layout)
    {
        foreach (var id in ids)
        {
            var frame = layout.Frames[id].Grown(-0.001, -0.001);
            var path = line.Path();
            for (var at = 0; at + 1 < path.Count; at++)
            {
                for (var step = 0; step <= 100; step++)
                {
                    var t = step / 100.0;
                    var point = new Point(path[at].X + (path[at + 1].X - path[at].X) * t, path[at].Y + (path[at + 1].Y - path[at].Y) * t);
                    Assert.False(frame.Holds(point), $"the line to {line.Topic} crosses {id}");
                }
            }
        }
    }

    private static bool Finite(Point point) => double.IsFinite(point.X) && double.IsFinite(point.Y);

    private static bool Finite(Rect rect) => double.IsFinite(rect.X) && double.IsFinite(rect.Y) && double.IsFinite(rect.Width) && double.IsFinite(rect.Height);

    private static bool Touching(Point one, Point other) => Math.Abs(one.X - other.X) < 0.5 && Math.Abs(one.Y - other.Y) < 0.5;

    /// <summary>What every layout of any map must be.</summary>
    private static void Check(MapLayout layout, MindMapDocument map, Dictionary<string, Size> sizes, Dictionary<string, int> asked, int seed)
    {
        var showing = map.AllTopics.Where(map.IsVisible).ToList();
        Assert.True(layout.Frames.Keys.ToHashSet().SetEquals(showing), $"seed {seed}: what shows");
        Assert.True(layout.Order.Count == layout.Frames.Count && layout.Order.ToHashSet().SetEquals(layout.Frames.Keys), $"seed {seed}: the order");
        Assert.True(asked.Count == showing.Count && asked.Values.All(times => times == 1), $"seed {seed}: size asked once");

        foreach (var (id, frame) in layout.Frames) Assert.True(frame.Size == sizes[id], $"seed {seed}: {id} is not its size");
        foreach (var line in layout.Lines)
        {
            Assert.True(line.From is { } from && layout.Frames.ContainsKey(from), $"seed {seed}: a line leaves a topic that shows");
            if (line.Topic is { } topic) Assert.True(line.From == map.Topics[topic].Parent, $"seed {seed}: from its parent");
        }

        Assert.True(layout.Frames.Values.All(Finite), $"seed {seed}: a frame is not finite");
        Assert.True(layout.Boundaries.Values.All(Finite), $"seed {seed}: a boundary is not finite");
        Assert.True(layout.Lines.All(line => line.Points.All(Finite)), $"seed {seed}: a line is not finite");
        Assert.True(layout.Braces.Values.All(brace => Finite(brace.From) && Finite(brace.To)), $"seed {seed}: a brace");
        Assert.True(layout.Toggles.Values.All(Finite), $"seed {seed}: a toggle is not finite");
        Assert.False(layout.Toggles.ContainsKey(map.RootId), $"seed {seed}: the centre has a fold dot");
        foreach (var id in layout.Toggles.Keys)
        {
            var problems = DotProblems(id, layout, map);
            Assert.True(problems.Count == 0, $"seed {seed}: {string.Join("; ", problems)}");
        }

        // A line that reaches no topic, a timeline's line or a fishbone's
        // spine, leaves its topic's edge and ends on the edge of one of its
        // children or at the foot of one of their bones. It crosses no
        // frame but those standing on it.
        var heads = new List<string>();
        foreach (var line in layout.Lines.Where(line => line.Topic is null))
        {
            Point first = line.Points[0], last = line.Points[^1];
            // The topic it leaves is the one it names. (The Mac looks for the
            // first topic whose edge the line starts on, which a floating
            // tree lying over the map can get wrong: seed 147 here.)
            var head = line.From is { } named && OnEdge(first, layout.Frames[named]) && map.ChildrenOf(named).Count > 0 ? named : null;
            Assert.True(head is not null, $"seed {seed}: a line from nothing: {line}");
            heads.Add(head);
            Assert.True(line.Kind == MapLineKind.Straight, $"seed {seed}: the line of {head} is not straight");
            var children = map.ChildrenOf(head);
            var reaches = children.Any(child =>
                (layout.Frames.TryGetValue(child, out var frame) && OnEdge(last, frame))
                || layout.Lines.Any(other => other.Topic == child && other.Points.Length > 0 && Touching(other.Points[0], last)));
            Assert.True(reaches, $"seed {seed}: the line of {head} ends on nothing of its own");
            var root = Tree(head, map);
            foreach (var (other, frame) in layout.Frames)
            {
                if (Tree(other, map) != root) continue;
                var standing = children.Contains(other) && frame.Top < first.Y && frame.Bottom > first.Y;
                if (standing) continue;
                Assert.False(Crosses(first, last, frame), $"seed {seed}: the line of {head} crosses {other}");
            }
        }

        foreach (var line in layout.Lines)
        {
            if (line.Topic is not { } topic) continue;
            Assert.True(
                line.Points.Length > 0 && layout.Frames.ContainsKey(topic) && map.Topic(topic)?.Parent is { } named && layout.Frames.ContainsKey(named),
                $"seed {seed}: a line to nothing: {line}");
            Point first = line.Points[0], last = line.Points[^1];
            var to = layout.Frames[topic];
            var parent = map.Topic(topic)!.Parent!;
            var from = layout.Frames[parent];
            // A line leaves its parent's edge, or a bone leaves its
            // parent's spine, or a rib its parent's bone.
            var leaves = OnEdge(first, from) || layout.Lines.Any(other =>
            {
                if (other.Kind != MapLineKind.Straight || !(other.Topic == parent || (other.Topic is null && heads.Contains(parent)))) return false;
                Point one = other.Points[0], two = other.Points[^1];
                if (other.Topic is null && !OnEdge(one, from)) return false;
                return MapLayout.Distance(first, one, two) < 0.5;
            });
            Assert.True(leaves, $"seed {seed}: the line to {topic} leaves {parent} off its edge");
            Assert.True(OnEdge(last, to), $"seed {seed}: the line to {topic} arrives off its edge");
            // It runs the way it leaves, so a branch never grows back
            // across the line to it.
            var onward = line.Growth switch
            {
                MapGrowth.Right => last.X > first.X,
                MapGrowth.Left => last.X < first.X,
                MapGrowth.Down => last.Y > first.Y,
                _ => last.Y < first.Y,
            };
            Assert.True(onward, $"seed {seed}: the line to {topic} runs back toward {parent}");
            // No line passes through any topic's frame, those it joins
            // included: it may only touch them at its ends.
            var root = Tree(topic, map);
            var path = line.Path();
            foreach (var (other, frame) in layout.Frames)
            {
                if (Tree(other, map) != root) continue;
                var crosses = false;
                for (var at = 0; at + 1 < path.Count && !crosses; at++) crosses = Crosses(path[at], path[at + 1], frame);
                Assert.False(crosses, $"seed {seed}: the line to {topic} crosses {other}");
            }
        }

        var bounds = layout.Bounds ?? Rect.Empty;
        Assert.True(Finite(bounds), $"seed {seed}: the bounds");
        foreach (var (id, frame) in layout.Frames) Assert.True(bounds.Grown(0.001, 0.001).Contains(frame), $"seed {seed}: {id} is out of bounds");

        // The centre and everything under it: floating topics may lie anywhere.
        var attached = new[] { map.RootId }.Concat(map.DescendantsOf(map.RootId))
            .Where(layout.Frames.ContainsKey).Select(id => (Id: id, Frame: layout.Frames[id])).ToList();
        for (var at = 0; at < attached.Count; at++)
        {
            for (var next = at + 1; next < attached.Count; next++)
            {
                var overlap = Rect.Intersect(attached[at].Frame, attached[next].Frame);
                Assert.True(
                    overlap.IsEmpty || overlap.Width < 0.001 || overlap.Height < 0.001,
                    $"seed {seed}: {attached[at].Id} {attached[at].Frame} overlaps {attached[next].Id} {attached[next].Frame}");
            }
        }

        // Siblings in order along the way their parent stacks them.
        var sides = map.MainSides;
        foreach (var parent in layout.Frames.Keys)
        {
            var children = map.ChildrenOf(parent).Where(layout.Frames.ContainsKey).ToList();
            bool IsRight(string id) => sides.TryGetValue(id, out var side) && side == MapSide.Right;
            List<List<string>> lanes = parent == map.RootId && sides.Count > 0
                ? [children.Where(IsRight).ToList(), children.Where(id => !IsRight(id)).ToList()]
                : [children];
            // Not the way they grow: a list hung below a timeline's line
            // grows down and stacks a column.
            var row = layout.Sequence[parent] == MapGrowth.Right;
            var alongALine = heads.Contains(parent);
            var backward = layout.Growth[parent] == MapGrowth.Left;
            foreach (var lane in lanes)
            {
                for (var at = 0; at + 1 < lane.Count; at++)
                {
                    string before = lane[at], after = lane[at + 1];
                    Rect one = layout.Frames[before], next = layout.Frames[after];
                    bool inOrder;
                    if (alongALine)
                    {
                        // Along a timeline's line the frames, along a
                        // fishbone's spine the bones' feet.
                        var feet = new[] { before, after }
                            .Select(id => layout.Lines.FirstOrDefault(line => line.Topic == id)).Where(line => line is not null)
                            .Select(line => line!.Points[0]).ToList();
                        if (feet.Count == 2) inOrder = backward ? feet[0].X >= feet[1].X - 0.001 : feet[0].X <= feet[1].X + 0.001;
                        else inOrder = backward ? one.Left >= next.Right - 0.001 : one.Right <= next.Left + 0.001;
                    }
                    else
                    {
                        inOrder = row ? one.Right <= next.Left + 0.001 : one.Bottom <= next.Top + 0.001;
                    }
                    Assert.True(inOrder, $"seed {seed}: {before} and {after} under {parent} are out of order");
                }
            }
        }
    }

    /// <summary>
    /// What every outline of any map must be: a row to each topic that
    /// shows, depth first, each indented by its depth, 6 below the one
    /// before, a summary's topic after its run, floating topics under the
    /// rule.
    /// </summary>
    private static void CheckOutline(MindMapDocument map, Dictionary<string, Size> sizes, int seed)
    {
        var asked = new Dictionary<string, int>();
        var layout = MapLayout.Make(
            map,
            id =>
            {
                asked[id] = asked.GetValueOrDefault(id) + 1;
                return sizes.GetValueOrDefault(id);
            },
            outlineWidth: 640);
        var showing = map.AllTopics.Where(map.IsVisible).ToList();
        Assert.True(layout.Frames.Keys.ToHashSet().SetEquals(showing), $"seed {seed}: what shows in the outline");
        Assert.True(asked.Count == showing.Count && asked.Values.All(times => times == 1), $"seed {seed}: outline sizes");
        Assert.True(layout.Order.Count == showing.Count, $"seed {seed}: the outline's order");
        Assert.True(layout.Lines.Count == 0 && layout.Boundaries.Count == 0 && layout.Braces.Count == 0, $"seed {seed}: outline marks");
        double y = 0;
        var depths = new Dictionary<string, int>();
        for (var at = 0; at < layout.Order.Count; at++)
        {
            var id = layout.Order[at];
            var frame = layout.Frames[id];
            var depth = map.DepthOf(id);
            depths[id] = depth;
            Assert.True(frame.TopLeft == new Point(depth * 22, y) && frame.Size == sizes[id], $"seed {seed}: the row of {id} is at {frame}");
            Assert.True(layout.Growth[id] == MapGrowth.Down, $"seed {seed}: outline growth");
            if (at > 0)
            {
                var previous = layout.Order[at - 1];
                var before = depths.GetValueOrDefault(previous);
                Assert.True(depth <= before + 1, $"seed {seed}: {id} is too deep after {previous}");
                if (depth == before + 1) Assert.True(map.Topic(id)!.Parent == previous, $"seed {seed}: {id} not under {previous}");
            }
            var hasToggle = map.ChildOrder.ContainsKey(id) && id != map.RootId;
            Point? dot = layout.Toggles.TryGetValue(id, out var found) ? found : null;
            Assert.True(dot == (hasToggle ? new Point(frame.Left - 13, frame.MidY()) : null), $"seed {seed}: the outline's dot of {id}");
            y = frame.Bottom + 6;
        }
        var index = layout.Order.Select((id, at) => (id, at)).ToDictionary(each => each.id, each => each.at);
        foreach (var id in layout.Order)
        {
            if (map.Topic(id)?.Summary is not { } names) continue;
            foreach (var name in names)
            {
                foreach (var member in new[] { name }.Concat(map.DescendantsOf(name)))
                {
                    if (index.TryGetValue(member, out var place)) Assert.True(place < index[id], $"seed {seed}: {id} is before {member}");
                }
            }
        }
        var floating = map.Floating.Where(layout.Frames.ContainsKey).Select(id => layout.Frames[id]).ToList();
        if (floating.Count > 0)
        {
            var last = new[] { map.RootId }.Concat(map.DescendantsOf(map.RootId)).Where(layout.Frames.ContainsKey).Max(id => layout.Frames[id].Bottom);
            Assert.True(layout.Rule == (last + floating[0].Top) / 2, $"seed {seed}: the rule");
        }
        else
        {
            Assert.True(layout.Rule is null, $"seed {seed}: a rule with nothing floating");
        }
    }

    /// <summary>
    /// A map made at random by the edits a person makes: every shape,
    /// sides, floating topics, boundaries with and without titles,
    /// summaries with topics under them, and folds.
    /// </summary>
    private static MindMapDocument RandomMap(Random random)
    {
        var counter = Maps.Counter();
        var map = new MindMapDocument(counter);
        var all = Enum.GetValues<MapStructure>();
        MapStructure?[] shapes = [null, null, .. all.Select(shape => (MapStructure?)shape)];
        bool Coin() => random.Next(2) == 0;
        var first = all[random.Next(all.Length)];
        map.Update([map.RootId], centre => centre with { Structure = first });
        for (var count = random.Next(1, 51); count > 0; count--)
        {
            var topics = map.AllTopics;
            if (random.Next(12) == 0)
            {
                map.AddFloating(new Point(random.Next(-500, 501), random.Next(-500, 501)), counter);
                continue;
            }
            var parent = topics[random.Next(topics.Count)];
            MapSide? side = random.Next(3) switch { 0 => MapSide.Left, 1 => MapSide.Right, _ => null };
            map.AddChild(parent, counter, side: side);
        }
        foreach (var id in map.AllTopics)
        {
            if (random.Next(4) != 0) continue;
            var shape = shapes[random.Next(shapes.Length)];
            map.Update([id], topic => topic with { Structure = shape });
        }
        for (var count = random.Next(0, 7); count > 0; count--)
        {
            var topics = map.AllTopics;
            var pick = topics[random.Next(topics.Count)];
            var run = map.RunOf(pick);
            var start = Math.Max(run.IndexOf(pick), 0);
            var end = Math.Min(run.Count - 1, start + random.Next(0, 3));
            var ids = run.GetRange(start, end - start + 1);
            if (Coin())
            {
                if (map.AddBoundary(ids, counter) is { } id && Coin()) map.SetTitle(id, MindMapDocument.Inline("Title"));
            }
            else if (map.AddSummary(ids, counter) is { } id && Coin())
            {
                map.AddChild(id, counter);
            }
        }
        map.SetFolded(map.AllTopics.Where(_ => random.Next(8) == 0).ToList(), true);
        return map;
    }
}
