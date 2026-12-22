namespace Heracles.MindMap;

// The shapes that lay their children along a line, a timeline and a
// fishbone, the bone a fishbone's child stands at the end of, and the
// outline, which is not a shape but rows.
//
// A timeline and a fishbone work out where things go forward, away from
// their topic, with the line at height 0, and then turn the block end to
// end when they grow left, so that each is written once for both ways.
internal sealed partial class MapLayout
{
    /// <summary>
    /// Rectangles worked out forward, made a block: shifted so that its top
    /// left is (0, 0), and turned end to end for a shape that grows left.
    /// </summary>
    private readonly record struct Forward(Rect Bounds, Direction Direction)
    {
        public Size Size => Bounds.SizeOf();

        public Rect Block(Rect rect)
        {
            var x = Direction == Direction.Left ? Bounds.Right - rect.Right : rect.Left - Bounds.Left;
            return new Rect(x, rect.Top - Bounds.Top, rect.Width, rect.Height);
        }

        public Point Origin(Rect rect) => Block(rect).TopLeft;

        public Point Spot(Point point) =>
            new(Direction == Direction.Left ? Bounds.Right - point.X : point.X - Bounds.Left, point.Y - Bounds.Top);
    }

    private static Rect UnionOf(Rect first, IEnumerable<Rect> rest)
    {
        var all = first;
        foreach (var rect in rest) all.Union(rect);
        return all;
    }

    /// <summary>
    /// How far a bone runs forward for each point it rises: the bones slant
    /// away from the fishbone's topic at 60 degrees.
    /// </summary>
    private static double Slant(MapMetrics metrics) => 1 / Math.Tan(metrics.FishboneAngle * Math.PI / 180);

    /// <summary>
    /// Where the line meets a piece, in its block: the anchor it gives, or
    /// for a piece with none, the middle of its topic's edge toward the
    /// topic the line comes from.
    /// </summary>
    private static Point Meeting(Extent piece, Direction direction)
    {
        if (piece.Anchor is { } anchor) return anchor;
        var frame = piece.Frame ?? MapRects.Of(piece.Size);
        return new Point(direction == Direction.Left ? frame.Right : frame.Left, frame.MidY());
    }

    /// <summary>The same, forward from the block's edge toward that topic.</summary>
    private static Point ForwardMeeting(Extent piece, Direction direction)
    {
        var anchor = Meeting(piece, direction);
        return new Point(direction == Direction.Left ? piece.Size.Width - anchor.X : anchor.X, anchor.Y);
    }

    // Timeline

    /// <summary>
    /// The topic at the left, a line from the middle of its right edge, and
    /// its children along the line, 32 apart, each with its own frame
    /// centred on the line and its topics in a list below it (the first,
    /// third and so on) or above it (the second, fourth and so on). The
    /// children stand on the line, which runs to the last of them, and have
    /// no line of their own. Growing left is growing right turned end to
    /// end.
    /// </summary>
    internal sealed class TimelineShape(Direction direction) : Shape
    {
        public override MapGrowth Growth => GrowthOf(direction);

        public override MapGrowth Sequence => GrowthOf(direction);

        public override MapRun RunKind => MapRun.Timeline;

        public override Direction DirectionOf(int lane) => direction;

        /// <summary>A group's run lies along the line like the rest, and a summary's bracket is above it.</summary>
        public override Stacking StackingOf(int lane, ShapeContext context) => new(context.Metrics.TimelineColumnGap, MapGrowth.Up);

        /// <summary>
        /// A summary's topic is over its bracket, above the line, and so
        /// its own topics are a list that grows up.
        /// </summary>
        public override Parent ParentOf(int? index, int lane) => Parent.Slot(index is { } at ? at % 2 == 1 : true, direction);

        public override MapStructure HandedDown(MapStructure structure) => MapStructure.Tree;

        /// <summary>Each piece forward from <paramref name="start"/>, the line at height 0.</summary>
        private List<Rect> Along(IReadOnlyList<Extent> pieces, double start, ShapeContext context)
        {
            var x = start;
            var rects = new List<Rect>(pieces.Count);
            foreach (var piece in pieces)
            {
                var meeting = ForwardMeeting(piece, direction);
                rects.Add(new Rect(x, -meeting.Y, piece.Size.Width, piece.Size.Height));
                x += piece.Size.Width + context.Metrics.TimelineColumnGap;
            }
            return rects;
        }

        public override Arrangement Arrange(Size own, IReadOnlyList<IReadOnlyList<Extent>> lanes, ShapeContext context)
        {
            IReadOnlyList<Extent> pieces = lanes.Count > 0 ? lanes[0] : [];
            if (pieces.Count == 0) return Alone(own);
            var head = new Rect(0, -own.Height / 2, own.Width, own.Height);
            var rects = Along(pieces, own.Width + context.Metrics.TimelineColumnGap, context);
            var made = new Forward(UnionOf(head, rects), direction);
            List<Point> places = [.. rects.Select(made.Origin)];
            return new Arrangement(made.Size, made.Block(head), [places]);
        }

        public override Run RunOf(IReadOnlyList<Extent> pieces, int lane, ShapeContext context)
        {
            var rects = Along(pieces, 0, context);
            if (rects.Count == 0) return new Run(new Size(0, 0), [], null);
            var made = new Forward(UnionOf(rects[0], rects), direction);
            var meeting = ForwardMeeting(pieces[^1], direction);
            return new Run(made.Size, [.. rects.Select(made.Origin)], made.Spot(new Point(rects[^1].Left + meeting.X, 0)));
        }

        public override IReadOnlyList<MapLine> LinesOf(
            Rect frame, IReadOnlyList<IReadOnlyList<Extent>> lanes, IReadOnlyList<IReadOnlyList<Point>> places, ShapeContext context)
        {
            if (lanes.Count == 0 || lanes[0].Count == 0 || places.Count == 0 || places[0].Count == 0) return [];
            var anchor = Meeting(lanes[0][^1], direction);
            var place = places[0][^1];
            var start = new Point(direction == Direction.Left ? frame.Left : frame.Right, frame.MidY());
            var end = new Point(place.X + anchor.X, place.Y + anchor.Y);
            return [new MapLine(null, MapLineKind.Straight, [start, end], GrowthOf(direction))];
        }

        public override MapLine? Line(Rect parent, Rect child, string id, int lane, ShapeContext context) => null;
    }

    // Fishbone

    /// <summary>
    /// The topic at the left, a spine from the middle of its right edge,
    /// and its children on bones, the first above the spine and the next
    /// below in turn, each bone leaving the spine at 60 degrees away from
    /// the topic with its child at its far end. Bones on one side keep 28
    /// clear of each other, and no bone starts before the one before it.
    /// The spine runs to the foot of the last bone. Growing left is growing
    /// right turned end to end.
    /// </summary>
    internal sealed class FishboneShape(Direction direction) : Shape
    {
        public override MapGrowth Growth => GrowthOf(direction);

        public override MapGrowth Sequence => GrowthOf(direction);

        public override MapRun RunKind => MapRun.Bones;

        public override Direction DirectionOf(int lane) => direction;

        /// <summary>A summary's bracket is above its run.</summary>
        public override Stacking StackingOf(int lane, ShapeContext context) => new(context.Metrics.FishboneBoneGap, MapGrowth.Up);

        /// <summary>A summary's topic is over its bracket, a tree of its own.</summary>
        public override Parent ParentOf(int? index, int lane) =>
            index is { } at ? Parent.Bone(at % 2 == 0, direction) : Parent.Side(direction);

        public override MapStructure HandedDown(MapStructure structure) => MapStructure.Right;

        public override Arrangement Arrange(Size own, IReadOnlyList<IReadOnlyList<Extent>> lanes, ShapeContext context)
        {
            IReadOnlyList<Extent> pieces = lanes.Count > 0 ? lanes[0] : [];
            if (pieces.Count == 0) return Alone(own);
            var head = new Rect(0, -own.Height / 2, own.Width, own.Height);
            var placed = Bones.Place(pieces, own.Width + context.Metrics.FishboneBoneGap, direction, context.Metrics);
            var made = new Forward(UnionOf(head, placed.Rects), direction);
            List<Point> places = [.. placed.Rects.Select(made.Origin)];
            return new Arrangement(made.Size, made.Block(head), [places]);
        }

        public override Run RunOf(IReadOnlyList<Extent> pieces, int lane, ShapeContext context)
        {
            var placed = Bones.Place(pieces, 0, direction, context.Metrics);
            if (placed.Rects.Count == 0) return new Run(new Size(0, 0), [], null);
            var made = new Forward(UnionOf(placed.Rects[0], placed.Rects), direction);
            return new Run(made.Size, [.. placed.Rects.Select(made.Origin)], made.Spot(new Point(placed.Feet[^1], 0)));
        }

        public override IReadOnlyList<MapLine> LinesOf(
            Rect frame, IReadOnlyList<IReadOnlyList<Extent>> lanes, IReadOnlyList<IReadOnlyList<Point>> places, ShapeContext context)
        {
            if (lanes.Count == 0 || lanes[0].Count == 0 || places.Count == 0 || places[0].Count == 0) return [];
            if (lanes[0][^1].Anchor is not { } anchor) return [];
            var place = places[0][^1];
            var start = new Point(direction == Direction.Left ? frame.Left : frame.Right, frame.MidY());
            var end = new Point(place.X + anchor.X, place.Y + anchor.Y);
            return [new MapLine(null, MapLineKind.Straight, [start, end], GrowthOf(direction))];
        }

        /// <summary>
        /// The bone: from the spine at the topic's middle height to the
        /// middle of the child's edge toward it.
        /// </summary>
        public override MapLine? Line(Rect parent, Rect child, string id, int lane, ShapeContext context)
        {
            var above = child.Bottom <= parent.MidY();
            var tip = new Point(child.MidX(), above ? child.Bottom : child.Top);
            var back = Slant(context.Metrics) * Math.Abs(tip.Y - parent.MidY());
            var foot = new Point(direction == Direction.Left ? tip.X + back : tip.X - back, parent.MidY());
            return new MapLine(id, MapLineKind.Straight, [foot, tip], above ? MapGrowth.Up : MapGrowth.Down);
        }
    }

    /// <summary>
    /// A fishbone's child at the end of its bone, the middle of its edge
    /// toward the spine on the bone's tip, and its own topics as rows along
    /// the bone between the spine and it, read from the top: each a block
    /// laid out in the shape it has, a tree to the right unless it says
    /// otherwise, whose topic is a rib of 16 forward of the bone. Where a
    /// tall block would then come within 4 of the bone at its corner, it
    /// stands further off. Rows are 10 apart and 10 from the topic, and the
    /// row nearest the spine 16 from it. A bone with no rows rises 28. The
    /// fold dot is beyond the topic's end away from the spine.
    /// </summary>
    internal sealed class BoneShape(Direction direction, bool above) : Shape
    {
        public override MapGrowth Growth => above ? MapGrowth.Up : MapGrowth.Down;

        public override MapGrowth Sequence => MapGrowth.Down;

        public override MapRun RunKind => MapRun.Column;

        public override Direction DirectionOf(int lane) => direction;

        public override Stacking StackingOf(int lane, ShapeContext context) => new(context.Metrics.SiblingGap, GrowthOf(direction));

        public override Parent ParentOf(int? index, int lane) => Parent.Side(direction);

        public override Arrangement Arrange(Size own, IReadOnlyList<IReadOnlyList<Extent>> lanes, ShapeContext context)
        {
            // Forward from the foot, at (0, 0), down being down.
            var metrics = context.Metrics;
            IReadOnlyList<Extent> rows = lanes.Count > 0 ? lanes[0] : [];
            var slant = Slant(metrics);
            double gap = metrics.SiblingGap, rib = metrics.FishboneRib;
            var stacked = rows.Sum(row => row.Size.Height) + gap * rows.Count;
            var rise = rows.Count == 0 ? metrics.FishboneBoneGap : stacked + rib;
            var tip = new Point(slant * rise, above ? -rise : rise);
            var topic = new Rect(tip.X - own.Width / 2, above ? tip.Y - own.Height : tip.Y, own.Width, own.Height);
            var rects = new List<Rect>();
            var top = above ? tip.Y + gap : rib;
            foreach (var row in rows)
            {
                var bottom = top + row.Size.Height;
                var corner = slant * Math.Max(Math.Abs(top), Math.Abs(bottom));
                var left = row.Frame is { } frame
                    ? Math.Max(slant * Math.Abs(top + frame.MidY()) + rib, corner + rib / 4)
                    : corner + rib;
                rects.Add(new Rect(left, top, row.Size.Width, row.Size.Height));
                top = bottom + gap;
            }
            var foot = new Point(0, 0);
            List<Slab> slabs = [new Slab(above ? tip : foot, above ? foot : tip), new Slab(topic), .. rects.Select(rect => new Slab(rect))];
            // The block holds the foot as well as the topic and the rows.
            var held = UnionOf(topic, rects);
            held.Union(foot);
            var made = new Forward(held, direction);
            List<Point> places = [.. rects.Select(made.Origin)];
            return new Arrangement(made.Size, made.Block(topic), [places]) { Anchor = made.Spot(foot), Bone = new Bone(above, slabs) };
        }

        /// <summary>
        /// The rib: level from the bone to the middle of the row's topic's
        /// leading edge.
        /// </summary>
        public override MapLine? Line(Rect parent, Rect child, string id, int lane, ShapeContext context)
        {
            var tip = new Point(parent.MidX(), above ? parent.Bottom : parent.Top);
            var back = Slant(context.Metrics) * Math.Abs(child.MidY() - tip.Y);
            var start = new Point(direction == Direction.Left ? tip.X + back : tip.X - back, child.MidY());
            var end = new Point(direction == Direction.Left ? child.Right : child.Left, child.MidY());
            return new MapLine(id, MapLineKind.Straight, [start, end], GrowthOf(direction));
        }
    }

    /// <summary>Where a fishbone's bones go, forward, the spine at height 0.</summary>
    private static class Bones
    {
        /// <summary>
        /// Each piece's rectangle and where its foot is on the spine. A
        /// bone goes as near the one before it as keeps it 28 clear, at
        /// every height within 28 of each other, of everything already on
        /// its side, and never before the one before it. Anything else, a
        /// group's block that holds bones on both sides, is a wall: it
        /// stands 28 clear of all that came before, and all that comes
        /// after stands 28 clear of it.
        /// </summary>
        public static (List<Rect> Rects, List<double> Feet) Place(IReadOnlyList<Extent> pieces, double start, Direction direction, MapMetrics metrics)
        {
            var gap = metrics.FishboneBoneGap;
            var wall = start;
            var farthest = double.NegativeInfinity;
            var lastFoot = double.NegativeInfinity;
            List<Slab>[] sides = [[], []];
            var rects = new List<Rect>();
            var feet = new List<double>();
            foreach (var piece in pieces)
            {
                var meeting = ForwardMeeting(piece, direction);
                var local = new Rect(-meeting.X, -meeting.Y, piece.Size.Width, piece.Size.Height);
                if (piece.Bone is { } bone)
                {
                    var side = bone.Above ? 0 : 1;
                    var nearest = bone.Slabs.Count == 0 ? 0 : bone.Slabs.Min(slab => Math.Min(slab.TopLeft, slab.BottomLeft));
                    var foot = Math.Max(lastFoot, wall - nearest);
                    foreach (var placed in sides[side])
                    {
                        foreach (var slab in bone.Slabs) foot = Math.Max(foot, Shift(placed, slab, gap));
                    }
                    foreach (var slab in bone.Slabs)
                    {
                        var moved = slab.MovedBy(foot);
                        sides[side].Add(moved);
                        farthest = Math.Max(farthest, Math.Max(moved.TopRight, moved.BottomRight));
                    }
                    lastFoot = foot;
                    rects.Add(local.Moved(foot, 0));
                    feet.Add(foot);
                }
                else
                {
                    var x = Math.Max(wall, farthest + gap);
                    rects.Add(new Rect(x, local.Top, local.Width, local.Height));
                    feet.Add(x + meeting.X);
                    wall = x + local.Width + gap;
                    farthest = Math.Max(farthest, x + local.Width);
                    lastFoot = Math.Max(lastFoot, x + meeting.X);
                }
            }
            return (rects, feet);
        }

        /// <summary>
        /// The least foot that puts <paramref name="slab"/>, measured from
        /// its foot, a gap forward of <paramref name="placed"/> at every
        /// height where both are, or where they come within a gap of each
        /// other.
        /// </summary>
        private static double Shift(Slab placed, Slab slab, double gap)
        {
            double low = Math.Max(placed.Top - gap, slab.Top), high = Math.Min(placed.Bottom + gap, slab.Bottom);
            if (low > high) return double.NegativeInfinity;
            static double At(double y, Slab slab, bool left)
            {
                var span = slab.Bottom - slab.Top;
                var t = span > 0 ? Math.Clamp((y - slab.Top) / span, 0, 1) : 0;
                return left ? slab.TopLeft + (slab.BottomLeft - slab.TopLeft) * t : slab.TopRight + (slab.BottomRight - slab.TopRight) * t;
            }
            var shift = double.NegativeInfinity;
            foreach (var y in (double[])[low, high, placed.Top, placed.Bottom])
            {
                if (y >= low && y <= high) shift = Math.Max(shift, At(y, placed, left: false) - At(y, slab, left: true) + gap);
            }
            return shift;
        }
    }

    // The outline

    /// <summary>
    /// The outline: a row for each topic that shows, in the order centre,
    /// then depth first, a summary's topic after the last topic of its run,
    /// each at its depth times the list's indent, as wide as
    /// <paramref name="size"/> says, rows 6 apart from (0, 0). Floating
    /// topics follow, under a rule halfway between the last attached row
    /// and the first floating one. No lines, boundaries or brackets; a fold
    /// dot 13 to the left of each row with something under it, the centre's
    /// excepted as in the map.
    /// </summary>
    internal static MapLayout Outline(MindMapDocument document, string? root, double width, MapMetrics metrics, Func<string, Size> size)
    {
        var layout = new MapLayout { IsOutline = true, OutlineWidth = width };
        var shown = root ?? document.RootId;
        if (!document.Topics.ContainsKey(shown)) return layout;
        static double Held(double value) => double.IsFinite(value) ? Math.Max(0, value) : 0;
        var roots = new List<string> { shown };
        if (root is null) roots.AddRange(document.Floating);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        double y = 0;
        var bounds = Rect.Empty;
        var radius = metrics.FoldDotRadius;
        foreach (var top in roots)
        {
            if (!document.Topics.ContainsKey(top) || !seen.Add(top)) continue;
            if (top != shown && layout.Rule is null && layout.Order.Count > 0 && layout.Frames.TryGetValue(layout.Order[^1], out var last))
            {
                layout.Rule = (last.Bottom + y) / 2;
            }
            var stack = new Stack<(string Id, int Depth)>();
            stack.Push((top, 0));
            while (stack.Count > 0)
            {
                var (id, depth) = stack.Pop();
                var asked = size(id);
                var frame = asked.IsEmpty
                    ? new Rect(depth * metrics.ListIndent, y, 0, 0)
                    : new Rect(depth * metrics.ListIndent, y, Held(asked.Width), Held(asked.Height));
                y = frame.Bottom + metrics.ListRowGap;
                layout.Frames[id] = frame;
                layout.Order.Add(id);
                layout.Growth[id] = MapGrowth.Down;
                layout.Sequence[id] = MapGrowth.Down;
                layout.Runs[id] = MapRun.List;
                bounds.Union(frame);
                List<string> under = [.. (document.ChildOrder.TryGetValue(id, out var order) ? order : []).Where(document.Topics.ContainsKey)];
                if (under.Count > 0 && id != document.RootId)
                {
                    var dot = new Point(frame.Left - metrics.ToggleDistance, frame.MidY());
                    layout.Toggles[id] = dot;
                    bounds.Union(new Rect(dot.X - radius, dot.Y - radius, 2 * radius, 2 * radius));
                }
                if (document.Topics[id].Folded) continue;
                var rows = OutlineRows(under, document).Where(seen.Add).ToList();
                for (var at = rows.Count - 1; at >= 0; at--) stack.Push((rows[at], depth + 1));
            }
        }
        layout.Bounds = bounds.IsEmpty ? null : bounds;
        return layout;
    }

    /// <summary>
    /// A topic's children as rows: each summary's topic after the last of
    /// the topics it sums up, and one that sums up none of them at the end.
    /// </summary>
    internal static List<string> OutlineRows(IReadOnlyList<string> under, MindMapDocument document)
    {
        var ordinary = under.Where(id => document.Topics.GetValueOrDefault(id)?.Summary is null).ToList();
        var summaries = under.Where(id => document.Topics.GetValueOrDefault(id)?.Summary is not null).ToList();
        if (summaries.Count == 0) return ordinary;
        var place = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var index = 0; index < ordinary.Count; index++) place.TryAdd(ordinary[index], index);
        var after = new Dictionary<int, List<string>>();
        var loose = new List<string>();
        foreach (var summary in summaries)
        {
            var places = (document.Topics[summary].Summary ?? []).Where(place.ContainsKey).Select(name => place[name]).ToList();
            if (places.Count > 0)
            {
                var last = places.Max();
                if (!after.TryGetValue(last, out var list)) after[last] = list = [];
                list.Add(summary);
            }
            else
            {
                loose.Add(summary);
            }
        }
        var rows = new List<string>();
        for (var index = 0; index < ordinary.Count; index++)
        {
            rows.Add(ordinary[index]);
            if (after.TryGetValue(index, out var list)) rows.AddRange(list);
        }
        rows.AddRange(loose);
        return rows;
    }
}
