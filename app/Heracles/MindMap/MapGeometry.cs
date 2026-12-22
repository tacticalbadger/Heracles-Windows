namespace Heracles.MindMap;

// What is asked of a finished layout: what is under a point, which topic an
// arrow key goes to, where something dragged would land, and the curve of a
// relationship. All of it is answered from the layout, so that the canvas
// never asks a view.

/// <summary>How the canvas shows where something dragged would land.</summary>
internal abstract record MapDropMark
{
    /// <summary>The topic it becomes the last child of, outlined.</summary>
    public sealed record Onto(string Topic) : MapDropMark;

    /// <summary>A line at the gap it goes into, from where its leading edge would be.</summary>
    public sealed record Gap(Point From, Point To) : MapDropMark;

    /// <summary>A ghost of it floating there.</summary>
    public sealed record Float(Rect Frame) : MapDropMark;
}

/// <summary>Where something dragged would land, and how the canvas shows it.</summary>
internal sealed record MapDrop(MapPlace Place, MapDropMark Mark);

/// <summary>
/// A relationship's curve: a cubic from the edge of one topic to the edge
/// of the other. The plain one leaves the edge of one topic nearest the
/// other and reaches the edge of the other nearest the first, bowed to one
/// side so that it never lies along a line between topics. With other
/// topics in the way it may take another way round: see
/// <see cref="Route"/>.
/// </summary>
internal readonly record struct MapCurve(Point Start, Point Control1, Point Control2, Point End)
{
    /// <summary>
    /// The plain curve: facing edges, bowed a quarter of its length to the
    /// left of the way it runs.
    /// </summary>
    public static MapCurve Relation(Rect from, Rect to)
    {
        var (start, end) = FacingEnds(from, to);
        return Bowed(start, end, 0.25);
    }

    /// <summary>
    /// The facing edges that lie further apart, across or down; level with
    /// the other topic's middle on each.
    /// </summary>
    private static (Point Start, Point End) FacingEnds(Rect from, Rect to)
    {
        var across = Math.Max(to.Left - from.Right, from.Left - to.Right);
        var down = Math.Max(to.Top - from.Bottom, from.Top - to.Bottom);
        if (across >= down)
        {
            var rightward = to.MidX() >= from.MidX();
            return (new Point(rightward ? from.Right : from.Left, from.MidY()), new Point(rightward ? to.Left : to.Right, to.MidY()));
        }
        var downward = to.MidY() >= from.MidY();
        return (new Point(from.MidX(), downward ? from.Bottom : from.Top), new Point(to.MidX(), downward ? to.Top : to.Bottom));
    }

    /// <summary>
    /// From one point to another, its controls at a third and two thirds of
    /// the way, moved a share of its length to the left of the way it runs
    /// (to the right when negative), and at least 24 to see.
    /// </summary>
    private static MapCurve Bowed(Point start, Point end, double share)
    {
        double dx = end.X - start.X, dy = end.Y - start.Y;
        var length = Math.Sqrt(dx * dx + dy * dy);
        var normal = length > 0 ? new Point(dy / length, -dx / length) : new Point(0, -1);
        var bow = Math.Max(24, length * Math.Abs(share)) * (share < 0 ? -1 : 1);
        return new MapCurve(
            start,
            new Point(start.X + dx / 3 + normal.X * bow, start.Y + dy / 3 + normal.Y * bow),
            new Point(start.X + 2 * dx / 3 + normal.X * bow, start.Y + 2 * dy / 3 + normal.Y * bow),
            end);
    }

    /// <summary>
    /// Every way a relationship may take, in the order they are tried: the
    /// plain curve; the same bowed to the right; each of those bowed half
    /// its length; then four that leave and reach the same edge of both
    /// topics (left, right, top and bottom), their controls beyond the
    /// further of the two edges by 40 or a third of the distance between
    /// the ends, whichever is more.
    /// </summary>
    public static List<MapCurve> RelationWays(Rect from, Rect to)
    {
        var (start, end) = FacingEnds(from, to);
        List<MapCurve> ways = [Bowed(start, end, 0.25), Bowed(start, end, -0.25), Bowed(start, end, 0.5), Bowed(start, end, -0.5)];
        static double Reach(Point one, Point other) =>
            Math.Max(40, Math.Sqrt((other.X - one.X) * (other.X - one.X) + (other.Y - one.Y) * (other.Y - one.Y)) / 3);

        Point leftOne = new(from.Left, from.MidY()), leftOther = new(to.Left, to.MidY());
        var x = Math.Min(from.Left, to.Left) - Reach(leftOne, leftOther);
        ways.Add(new MapCurve(leftOne, new Point(x, leftOne.Y), new Point(x, leftOther.Y), leftOther));

        Point rightOne = new(from.Right, from.MidY()), rightOther = new(to.Right, to.MidY());
        x = Math.Max(from.Right, to.Right) + Reach(rightOne, rightOther);
        ways.Add(new MapCurve(rightOne, new Point(x, rightOne.Y), new Point(x, rightOther.Y), rightOther));

        Point topOne = new(from.MidX(), from.Top), topOther = new(to.MidX(), to.Top);
        var y = Math.Min(from.Top, to.Top) - Reach(topOne, topOther);
        ways.Add(new MapCurve(topOne, new Point(topOne.X, y), new Point(topOther.X, y), topOther));

        Point bottomOne = new(from.MidX(), from.Bottom), bottomOther = new(to.MidX(), to.Bottom);
        y = Math.Max(from.Bottom, to.Bottom) + Reach(bottomOne, bottomOther);
        ways.Add(new MapCurve(bottomOne, new Point(bottomOne.X, y), new Point(bottomOther.X, y), bottomOther));
        return ways;
    }

    /// <summary>The points a curve is tried at: 48 along it, its ends left out.</summary>
    public const int Samples = 48;

    /// <summary>The box of its four points, which holds the whole curve.</summary>
    public Rect Hull
    {
        get
        {
            double left = Math.Min(Math.Min(Start.X, Control1.X), Math.Min(Control2.X, End.X));
            double right = Math.Max(Math.Max(Start.X, Control1.X), Math.Max(Control2.X, End.X));
            double top = Math.Min(Math.Min(Start.Y, Control1.Y), Math.Min(Control2.Y, End.Y));
            double bottom = Math.Max(Math.Max(Start.Y, Control1.Y), Math.Max(Control2.Y, End.Y));
            return new Rect(left, top, right - left, bottom - top);
        }
    }

    /// <summary>
    /// How many of some frames it crosses, counting no further than
    /// <paramref name="limit"/>. The curve is taken as the straight pieces
    /// between its ends and 48 points along it, and a frame is crossed when
    /// a piece passes through it: points alone, a long curve's 20 or more
    /// apart, can step over a topic one line high. Only frames that meet
    /// its hull are tried, and then only against the runs of pieces whose
    /// box they meet. The two ends' own frames are passed over.
    /// </summary>
    public int Crossings(IReadOnlyList<Rect> frames, int limit = int.MaxValue, (Rect From, Rect To)? passingOver = null)
    {
        // Grown by 1, so that a box with no width or height still meets.
        var hull = Hull.Grown(1, 1);
        var points = new Point[Samples + 2];
        points[0] = Start;
        for (var step = 1; step <= Samples; step++) points[step] = PointAt((double)step / (Samples + 1));
        points[^1] = End;
        // Runs of six pieces, each with the box round it.
        var runs = new List<(Rect Box, int First, int Last)>();
        for (var first = 0; first < points.Length - 1; first += 6)
        {
            var last = Math.Min(first + 6, points.Length - 1);
            var box = new Rect(points[first], new Size(0, 0));
            for (var at = first; at <= last; at++) box.Union(points[at]);
            runs.Add((box.Grown(1, 1), first, last));
        }
        var count = 0;
        foreach (var frame in frames)
        {
            if (!frame.Meets(hull)) continue;
            if (passingOver is { } ends && (frame == ends.From || frame == ends.To)) continue;
            var crossed = false;
            foreach (var run in runs)
            {
                if (!frame.Meets(run.Box)) continue;
                for (var at = run.First; at < run.Last && !crossed; at++) crossed = Segment(points[at], points[at + 1], frame);
                if (crossed) break;
            }
            if (!crossed) continue;
            count++;
            if (count >= limit) return count;
        }
        return count;
    }

    /// <summary>
    /// Whether the straight piece from one point to another has any part
    /// inside a frame, by clipping it to the frame (Liang and Barsky's way).
    /// </summary>
    public static bool Segment(Point one, Point two, Rect frame)
    {
        double dx = two.X - one.X, dy = two.Y - one.Y;
        double low = 0, high = 1;
        foreach (var (p, q) in ((double, double)[])[(-dx, one.X - frame.Left), (dx, frame.Right - one.X), (-dy, one.Y - frame.Top), (dy, frame.Bottom - one.Y)])
        {
            if (p == 0)
            {
                if (q < 0) return false;
            }
            else
            {
                var r = q / p;
                if (p < 0) low = Math.Max(low, r);
                else high = Math.Min(high, r);
                if (low > high) return false;
            }
        }
        // Inside, and not only along an edge or at a corner.
        var middle = new Point(one.X + dx * (low + high) / 2, one.Y + dy * (low + high) / 2);
        return (high > low && frame.Grown(-0.01, -0.01).Holds(middle)) || (frame.Holds(one) && frame.Holds(two));
    }

    /// <summary>
    /// The way between two topics that crosses the fewest of the others'
    /// frames: the first of <see cref="RelationWays"/> that crosses none,
    /// or else the first that crosses the fewest. With nothing in the way
    /// it is the plain curve.
    /// </summary>
    public static MapCurve Relation(Rect from, Rect to, IReadOnlyList<Rect> avoiding) => Route(from, to, avoiding).Curve;

    /// <summary>
    /// The way a relationship takes, and whether it is the plain curve.
    /// <paramref name="frames"/> may hold the two ends' own, which are
    /// passed over, so that one list of every topic serves every
    /// relationship.
    /// </summary>
    public static (MapCurve Curve, bool IsPlain) Route(Rect from, Rect to, IReadOnlyList<Rect> frames)
    {
        (MapCurve Curve, int Count, int Index)? best = null;
        var ways = RelationWays(from, to);
        for (var index = 0; index < ways.Count; index++)
        {
            var count = ways[index].Crossings(frames, best?.Count ?? int.MaxValue, (from, to));
            if (count == 0) return (ways[index], index == 0);
            if (count < (best?.Count ?? int.MaxValue)) best = (ways[index], count, index);
        }
        return best is { } found ? (found.Curve, found.Index == 0) : (Relation(from, to), true);
    }

    public Point PointAt(double t)
    {
        var u = 1 - t;
        double a = u * u * u, b = 3 * u * u * t, c = 3 * u * t * t, d = t * t * t;
        return new Point(a * Start.X + b * Control1.X + c * Control2.X + d * End.X, a * Start.Y + b * Control1.Y + c * Control2.Y + d * End.Y);
    }

    /// <summary>Halfway along it.</summary>
    public Point Middle => PointAt(0.5);

    /// <summary>The box of words of a size centred on the curve at a place along it.</summary>
    public Rect WordsBox(double t, Size size)
    {
        var centre = PointAt(t);
        return new Rect(centre.X - size.Width / 2, centre.Y - size.Height / 2, size.Width, size.Height);
    }

    /// <summary>
    /// The distance from a point to the curve, measured against it in 48
    /// straight pieces.
    /// </summary>
    public double DistanceTo(Point point)
    {
        const int steps = 48;
        var nearest = double.PositiveInfinity;
        var previous = Start;
        for (var step = 1; step <= steps; step++)
        {
            var next = PointAt((double)step / steps);
            nearest = Math.Min(nearest, MapLayout.Distance(point, previous, next));
            previous = next;
        }
        return nearest;
    }
}

internal sealed partial class MapLayout
{
    /// <summary>
    /// The places along a relationship's curve its words are tried at,
    /// nearest the middle first.
    /// </summary>
    public static readonly double[] RelationWordsPlaces = [0.5, 0.4, 0.6, 0.3, 0.7, 0.2, 0.8];

    /// <summary>
    /// Where along a curve words of a size go: the first of the places
    /// tried at which their box, grown by 2, crosses no topic's frame and
    /// no fold dot, and the middle if none is clear. A fold dot is taken as
    /// wide as a folded topic's count of two figures. Everything is tried:
    /// with a few relationships on a map of thousands of topics that is
    /// still cheap. A layout with more relationships showing than it routes
    /// puts every one's words at the middle.
    /// </summary>
    public double WordsFraction(MapCurve curve, Size size)
    {
        // With more relationships than are routed, the middle, untried.
        if (RelationsArePlain) return 0.5;
        // Only what lies near the curve can be under its words.
        var near = curve.Hull.Grown(size.Width / 2 + 2, size.Height / 2 + 2);
        var radius = MapMetrics.Standard.FoldDotRadius;
        var half = MapMetrics.Standard.FoldCountHalfWidth;
        var obstacles = Frames.Values.Where(frame => frame.Meets(near))
            .Concat(Toggles.Values.Select(dot => new Rect(dot.X - half, dot.Y - radius, 2 * half, 2 * radius)).Where(dot => dot.Meets(near)))
            .ToList();
        foreach (var t in RelationWordsPlaces)
        {
            var box = curve.WordsBox(t, size).Grown(2, 2);
            if (!obstacles.Any(obstacle => obstacle.Meets(box))) return t;
        }
        return 0.5;
    }

    /// <summary>
    /// The box a relationship's words of a size are drawn and clicked in,
    /// on its curve as this layout has it. Null when an end does not show.
    /// </summary>
    public Rect? WordsBoxOf(MapRelation relation, Size size)
    {
        if (Words.TryGetValue(relation.Id, out var kept)) return kept.Box;
        if (CurveOf(relation) is not { } curve) return null;
        return curve.WordsBox(WordsFraction(curve, size), size);
    }

    public static double Distance(Point point, Point one, Point two)
    {
        double dx = two.X - one.X, dy = two.Y - one.Y;
        var length = dx * dx + dy * dy;
        var t = length == 0 ? 0 : Math.Clamp(((point.X - one.X) * dx + (point.Y - one.Y) * dy) / length, 0, 1);
        return Hypot(point.X - (one.X + t * dx), point.Y - (one.Y + t * dy));
    }

    internal static double Hypot(double x, double y) => Math.Sqrt(x * x + y * y);

    /// <summary>
    /// The last topic in reading order whose frame holds the point:
    /// floating topics come later, so they win where they lie over the map.
    /// </summary>
    public string? TopicAt(Point point)
    {
        for (var at = Order.Count - 1; at >= 0; at--)
        {
            if (Frames.TryGetValue(Order[at], out var frame) && frame.Holds(point)) return Order[at];
        }
        return null;
    }

    /// <summary>
    /// The fold dot nearest the point within <paramref name="reach"/> of
    /// its middle, the later on a tie.
    /// </summary>
    public string? ToggleAt(Point point, double reach)
    {
        (string Id, double Distance)? found = null;
        foreach (var id in Order)
        {
            if (!Toggles.TryGetValue(id, out var middle)) continue;
            var distance = Hypot(point.X - middle.X, point.Y - middle.Y);
            if (distance <= reach && distance <= (found?.Distance ?? double.PositiveInfinity)) found = (id, distance);
        }
        return found?.Id;
    }

    /// <summary>
    /// The boundary whose edge is nearest the point, within
    /// <paramref name="reach"/> of it on either side, or whose title's
    /// strip at its top holds it. Of two as near, the smaller, which is
    /// inside the other. None in the outline, which draws no boundaries.
    /// </summary>
    public string? BoundaryAt(Point point, double reach)
    {
        if (IsOutline) return null;
        (string Id, double Distance, double Area)? found = null;
        foreach (var (id, frame) in Boundaries.OrderBy(each => each.Key, StringComparer.Ordinal))
        {
            double distance;
            if (frame.Holds(point))
            {
                distance = Math.Min(Math.Min(point.X - frame.Left, frame.Right - point.X), Math.Min(point.Y - frame.Top, frame.Bottom - point.Y));
                if (TitledBoundaries.Contains(id) && point.Y < frame.Top + MapMetrics.Standard.BoundaryTitleSpace) distance = 0;
            }
            else
            {
                var dx = Math.Max(Math.Max(frame.Left - point.X, 0), point.X - frame.Right);
                var dy = Math.Max(Math.Max(frame.Top - point.Y, 0), point.Y - frame.Bottom);
                distance = Hypot(dx, dy);
            }
            if (distance > reach) continue;
            var area = frame.Width * frame.Height;
            if (found is { } best && (best.Distance < distance || (best.Distance == distance && best.Area <= area))) continue;
            found = (id, distance, area);
        }
        return found?.Id;
    }

    /// <summary>The topics whose frames meet the box, as the whiteboard selects.</summary>
    public HashSet<string> TopicsIn(Rect box) =>
        Frames.Where(each => each.Value.Meets(box)).Select(each => each.Key).ToHashSet(StringComparer.Ordinal);

    /// <summary>
    /// What an arrow key goes to: of the topics whose middle lies further
    /// that way than this one's by more than 1, the one with the least
    /// distance along the way plus twice the distance across it, the first
    /// in reading order on a tie.
    /// </summary>
    public string? Nearest(string id, MapGrowth way)
    {
        if (!Frames.TryGetValue(id, out var origin)) return null;
        (string Id, double Score)? found = null;
        foreach (var other in Order)
        {
            if (other == id || !Frames.TryGetValue(other, out var frame)) continue;
            double dx = frame.MidX() - origin.MidX(), dy = frame.MidY() - origin.MidY();
            var (along, across) = way switch
            {
                MapGrowth.Right => (dx, Math.Abs(dy)),
                MapGrowth.Left => (-dx, Math.Abs(dy)),
                MapGrowth.Down => (dy, Math.Abs(dx)),
                _ => (-dy, Math.Abs(dx)),
            };
            if (along <= 1) continue;
            var score = along + 2 * across;
            if (score < (found?.Score ?? double.PositiveInfinity)) found = (other, score);
        }
        return found?.Id;
    }
}

internal sealed partial class MindMapDocument
{
    /// <summary>
    /// The relationship nearest the point within <paramref name="reach"/>
    /// of its curve, of those both of whose ends show; the later in the
    /// document on a tie. A point on a relationship's words, whose size
    /// <paramref name="words"/> gives, is on it. None in the outline, which
    /// draws no relationships.
    /// </summary>
    public string? RelationAt(Point point, MapLayout layout, double reach, Func<MapRelation, Size?>? words = null)
    {
        if (layout.IsOutline) return null;
        (string Id, double Distance)? found = null;
        foreach (var relation in Relations)
        {
            if (layout.CurveOf(relation) is not { } curve) continue;
            var distance = curve.DistanceTo(point);
            if (distance > 0)
            {
                Rect? box = layout.Words.TryGetValue(relation.Id, out var kept)
                    ? kept.Box
                    : words?.Invoke(relation) is { } size ? layout.WordsBoxOf(relation, size) : null;
                if (box is { } held && held.Holds(point)) distance = 0;
            }
            if (distance <= reach && distance <= (found?.Distance ?? double.PositiveInfinity)) found = (relation.Id, distance);
        }
        return found?.Id;
    }

    /// <summary>
    /// Where what is dragged would land. Null when it cannot be dropped
    /// there, and over a topic that is dragged or under what is dragged.
    ///
    /// Over a topic that is not dragged or under what is dragged, it
    /// becomes that topic's last child. Else it goes into the nearest gap
    /// within <paramref name="reach"/>: before each child of a topic whose
    /// children show, and after the last, counted without what is dragged,
    /// each side of a map's centre with its side. A gap where dragged
    /// topics sit lies over them, so that a branch put down where it was
    /// stays there. Else, when <paramref name="floats"/>, it floats with a
    /// frame of <paramref name="size"/> centred on the point. In the
    /// outline, with <paramref name="floats"/> false, it goes by rows
    /// instead. With no ids it answers for something new: a note or a
    /// picture being dropped. Nothing given is a place a move would refuse.
    /// </summary>
    public MapDrop? Drop(IEnumerable<string> named, Point point, MapLayout layout, double reach, Size size, bool floats = true)
    {
        var ids = SetOf(named);
        var roots = RootsOf(Without(ids, RootId));
        if (ids.Count > 0 && roots.Count == 0) return null;
        // As a move measures it: a summary all of whose topics go travels
        // with them.
        List<string> going = [.. roots, .. SummariesWhollyIn(SetOf(roots)).Where(id => !roots.Contains(id))];
        var dragged = new HashSet<string>(going, StringComparer.Ordinal);
        foreach (var id in going) dragged.UnionWith(DescendantsOf(id));
        IReadOnlyList<int> heights = going.Count == 0 ? [0] : [.. going.Select(HeightOf)];
        var outside = SetOf(going.ToList());
        bool Takes(string parent) => !dragged.Contains(parent) && Fits(heights, new MapPlace.Child(parent), outside);

        // Over itself, a branch lands nowhere: not in a gap that happens to
        // be near, and not floating.
        if (dragged.Count > 0 && dragged.Any(id => layout.Frames.TryGetValue(id, out var frame) && frame.Holds(point))) return null;
        if (!floats && layout.IsOutline) return OutlineDrop(point, layout, layout.OutlineWidth ?? 0, dragged, Takes);
        for (var at = layout.Order.Count - 1; at >= 0; at--)
        {
            var target = layout.Order[at];
            if (layout.Frames.TryGetValue(target, out var frame) && frame.Holds(point) && Takes(target))
            {
                return new MapDrop(new MapPlace.Child(target), new MapDropMark.Onto(target));
            }
        }
        if (NearestGap(point, layout, reach, size, roots, dragged, Takes) is { } gap) return gap;
        if (!floats) return null;
        var ghost = new Rect(point.X - size.Width / 2, point.Y - size.Height / 2, size.Width, size.Height);
        return new MapDrop(new MapPlace.Floating(ghost.TopLeft), new MapDropMark.Float(ghost));
    }

    /// <summary>
    /// The gap nearest the point within reach, as <see cref="Drop"/>
    /// describes it. <paramref name="moving"/> are the roots of what is
    /// dragged.
    /// </summary>
    private MapDrop? NearestGap(
        Point point, MapLayout layout, double reach, Size size, List<string> moving, HashSet<string> dragged, Func<string, bool> takes)
    {
        // Each showing topic's frame together with everything under it that
        // shows, worked out once from the bottom up: the order puts every
        // topic after its parent.
        var extents = new Dictionary<string, Rect>(StringComparer.Ordinal);
        for (var at = layout.Order.Count - 1; at >= 0; at--)
        {
            var id = layout.Order[at];
            if (!layout.Frames.TryGetValue(id, out var frame)) continue;
            var extent = extents.TryGetValue(id, out var known) ? Rect.Union(known, frame) : frame;
            extents[id] = extent;
            if (Topics.GetValueOrDefault(id)?.Parent is { } parent)
            {
                extents[parent] = extents.TryGetValue(parent, out var above) ? Rect.Union(above, extent) : extent;
            }
        }
        var lineTo = new Dictionary<string, MapLine>(StringComparer.Ordinal);
        foreach (var line in layout.Lines)
        {
            if (line.Topic is { } topic) lineTo[topic] = line;
        }
        var sides = IsTwoSided ? MainSides : new Dictionary<string, MapSide>(StringComparer.Ordinal);
        (MapDrop Drop, double Distance)? best = null;

        foreach (var parent in layout.Order)
        {
            // The cheap questions first: whether its children show, and
            // only then whether it may take what is dragged.
            if (!layout.Frames.TryGetValue(parent, out var parentFrame) || Topics.GetValueOrDefault(parent)?.Folded == true) continue;
            var all = ChildrenOf(parent);
            var kids = all.Where(layout.Frames.ContainsKey).ToList();
            var twoSided = parent == layout.Order[0] && StructureOf(parent) == MapStructure.Map;
            if ((kids.Count == 0 && !twoSided) || !takes(parent)) continue;
            var whole = all.Where(id => !dragged.Contains(id)).ToList();
            var sequence = layout.Sequence.TryGetValue(parent, out var follows) ? follows : MapGrowth.Down;
            var run = layout.Runs.TryGetValue(parent, out var laid) ? laid : MapRun.Column;

            List<(MapSide? Side, List<string> Kids, double Outward)> lanes;
            if (twoSided)
            {
                bool IsRight(string id)
                {
                    if (parent == RootId && sides.TryGetValue(id, out var side)) return side == MapSide.Right;
                    return (layout.Frames.TryGetValue(id, out var frame) ? frame.MidX() : 0) >= parentFrame.MidX();
                }
                var label = parent == RootId;
                lanes =
                [
                    (label ? MapSide.Right : null, kids.Where(IsRight).ToList(), 1),
                    (label ? MapSide.Left : null, kids.Where(id => !IsRight(id)).ToList(), -1),
                ];
            }
            else
            {
                lanes = [(null, kids, sequence == MapGrowth.Left ? -1 : 1)];
            }

            foreach (var lane in lanes)
            {
                var members = lane.Kids.Where(id => !dragged.Contains(id)).ToList();
                // Where along the run each child lies: its extent, or for a
                // bone its foot, as a span along the way the run goes.
                (double Low, double High) Span(string id)
                {
                    var extent = extents.TryGetValue(id, out var known) ? known : new Rect(0, 0, 0, 0);
                    switch (run)
                    {
                        case MapRun.Column or MapRun.List:
                            return (extent.Top, extent.Bottom);
                        case MapRun.Row or MapRun.Timeline:
                            return (extent.Left, extent.Right);
                        default:
                            var foot = lineTo.TryGetValue(id, out var line) && line.Points.Length > 0 ? line.Points[0].X : extent.MidX();
                            return (foot, foot);
                    }
                }
                var backward = run is MapRun.Timeline or MapRun.Bones && sequence == MapGrowth.Left;
                var margin = run == MapRun.Bones ? MapMetrics.Standard.FishboneBoneGap / 2 : 5;
                // The dragged children lying in each gap, by the gap.
                var between = new List<string>[members.Count + 1];
                for (var index = 0; index < between.Length; index++) between[index] = [];
                var gapAt = 0;
                foreach (var kid in lane.Kids)
                {
                    if (dragged.Contains(kid)) between[gapAt].Add(kid);
                    else gapAt++;
                }

                for (var index = 0; index <= members.Count; index++)
                {
                    if (members.Count == 0 && between[0].Count == 0 && !twoSided) continue;
                    double position;
                    if (between[index].Count > 0)
                    {
                        var spans = between[index].Select(Span).ToList();
                        position = (spans.Min(span => span.Low) + spans.Max(span => span.High)) / 2;
                    }
                    else if (members.Count == 0)
                    {
                        position = double.NaN;
                    }
                    else if (index == 0)
                    {
                        var first = Span(members[0]);
                        position = backward ? first.High + margin : first.Low - margin;
                    }
                    else if (index == members.Count)
                    {
                        var last = Span(members[index - 1]);
                        position = backward ? last.Low - margin : last.High + margin;
                    }
                    else
                    {
                        (double Low, double High) one = Span(members[index - 1]), other = Span(members[index]);
                        position = backward ? (one.Low + other.High) / 2 : (one.High + other.Low) / 2;
                    }
                    var neighbour = members.Count == 0
                        ? between[index].FirstOrDefault()
                        : members[Math.Min(index, members.Count - 1)];
                    var mark = GapMark(run, position, neighbour, parentFrame, lane.Outward, size, layout, lineTo);
                    var distance = MapLayout.Distance(point, mark.From, mark.To);
                    if (distance > reach || distance >= (best?.Distance ?? double.PositiveInfinity)) continue;
                    int? place;
                    if (HomeIndex(moving, between[index], all, dragged) is { } home) place = home;
                    else if (members.Count == 0) place = null;
                    else if (index < members.Count) place = Found(whole.IndexOf(members[index]));
                    else place = Found(whole.IndexOf(members[index - 1])) is { } before ? before + 1 : null;
                    best = (new MapDrop(new MapPlace.Child(parent, place, lane.Side), new MapDropMark.Gap(mark.From, mark.To)), distance);
                }
            }
        }
        return best?.Drop;
    }

    private static int? Found(int index) => index < 0 ? null : index;

    /// <summary>
    /// The place, counted without what is dragged, of a gap that what is
    /// dragged already sits in: every root of it lies there, one after
    /// another among all its parent's children. Put back there, it is left
    /// exactly where it is. On a map with two sides the next topic on its
    /// side may lie further on in the whole list, past topics on the other
    /// side, and so the gap's usual place would move it among them. Null
    /// for any other gap.
    /// </summary>
    private static int? HomeIndex(List<string> moving, List<string> sitting, List<string> all, HashSet<string> dragged)
    {
        if (moving.Count == 0 || sitting.Count == 0 || !moving.All(sitting.Contains)) return null;
        var places = moving.Select(id => all.IndexOf(id)).Where(at => at >= 0).Order().ToList();
        if (places.Count == 0) return null;
        var first = places[0];
        if (places.Count != moving.Count || places[^1] != first + moving.Count - 1) return null;
        return all.Take(first).Count(id => !dragged.Contains(id));
    }

    /// <summary>
    /// The line drawn at a gap: across the way the run goes, from where the
    /// leading edge of what is dropped would be.
    /// <paramref name="position"/> is where the gap lies along the run, not
    /// a number for a lane with nothing in it, which is beside its parent.
    /// </summary>
    private static (Point From, Point To) GapMark(
        MapRun run, double position, string? neighbour, Rect parent, double outward, Size size, MapLayout layout,
        Dictionary<string, MapLine> lineTo)
    {
        Rect? frame = neighbour is not null && layout.Frames.TryGetValue(neighbour, out var known) ? known : null;
        Point? end = neighbour is not null && lineTo.TryGetValue(neighbour, out var line) && line.Points.Length > 0 ? line.Points[^1] : null;
        switch (run)
        {
            case MapRun.Column or MapRun.List:
                if (frame is not { } beside || double.IsNaN(position))
                {
                    // An empty side of a map: where a main topic's edge would be.
                    var gap = MapMetrics.Standard.CentreGap;
                    var edge = outward > 0 ? parent.Right + gap : parent.Left - gap;
                    return (new Point(edge, parent.MidY()), new Point(edge + outward * size.Width, parent.MidY()));
                }
                var lead = end?.X ?? (outward > 0 ? beside.Left : beside.Right);
                var sign = Math.Abs(lead - beside.Left) <= Math.Abs(lead - beside.Right) ? 1 : -1;
                return (new Point(lead, position), new Point(lead + sign * size.Width, position));
            case MapRun.Row:
                var top = end?.Y ?? frame?.Top ?? parent.Bottom;
                var across = double.IsNaN(position) ? parent.MidX() : position;
                return (new Point(across, top), new Point(across, top + size.Height));
            default:
                // Along a timeline's line or a fishbone's spine, centred on it.
                var x = double.IsNaN(position) ? (outward > 0 ? parent.Right : parent.Left) : position;
                return (new Point(x, parent.MidY() - size.Height / 2), new Point(x, parent.MidY() + size.Height / 2));
        }
    }

    /// <summary>
    /// A drop in the outline. Over a row, its last child. Between rows, in
    /// the gap after the row above the pointer, and always at the place
    /// that puts it in that gap, where its mark is:
    /// under a row whose own rows follow it, that row's first child;
    /// under a row with nothing showing under it, its first child when the
    /// pointer is more than an indent right of its leading edge and it can
    /// take children, and otherwise its next sibling; with the pointer left
    /// of its leading edge, the next sibling of an ancestor, climbing only
    /// while the row is the last of that ancestor's branch and no summary's
    /// row of the ancestor's parent comes next, and stopping at the first
    /// whose leading edge is at or left of the pointer. Where a summary's
    /// row comes next, a next sibling would land after it, and so the gap
    /// is the row's first child.
    /// Above the first row is no place. The mark is a line across the pane
    /// at the gap, from the leading edge the topic would have.
    /// </summary>
    private MapDrop? OutlineDrop(Point point, MapLayout layout, double width, HashSet<string> dragged, Func<string, bool> takes)
    {
        var rows = layout.Order.Where(id => layout.Frames.ContainsKey(id) && !dragged.Contains(id)).ToList();
        var over = rows.LastOrDefault(id => layout.Frames[id].Top <= point.Y && point.Y < layout.Frames[id].Bottom);
        if (over is not null) return takes(over) ? new MapDrop(new MapPlace.Child(over), new MapDropMark.Onto(over)) : null;
        var above = rows.FindLastIndex(id => layout.Frames[id].Bottom <= point.Y);
        if (above < 0) return null;
        var row = rows[above];
        var frame = layout.Frames[row];
        var nextRow = above + 1 < rows.Count ? rows[above + 1] : null;
        var y = nextRow is not null ? (frame.Bottom + layout.Frames[nextRow].Top) / 2 : frame.Bottom + MapMetrics.Standard.ListRowGap / 2;
        var indent = MapMetrics.Standard.ListIndent;
        MapDropMark Gap(double lead) => new MapDropMark.Gap(new Point(lead, y), new Point(width, y));

        MapDrop? FirstChild() => takes(row) ? new MapDrop(new MapPlace.Child(row, 0), Gap(frame.Left + indent)) : null;
        // Its own rows follow it: the gap is before the first of them.
        if (nextRow is not null && AncestorsOf(nextRow).Contains(row)) return FirstChild();
        if (point.X > frame.Left + indent && takes(row)) return FirstChild();

        // Whether a topic put after this one among its siblings lands
        // directly under the row: the next row is not in its branch, nor a
        // summary's row of its parent, which would come before it.
        bool EndsWith(string id)
        {
            if (Topics.GetValueOrDefault(id)?.Parent is not { } parent || !layout.Frames.ContainsKey(parent)) return false;
            if (nextRow is null) return true;
            if (nextRow == id || AncestorsOf(nextRow).Contains(id)) return false;
            return !(Topics.GetValueOrDefault(nextRow) is { Summary: not null } next && next.Parent == parent);
        }
        if (!EndsWith(row)) return FirstChild();
        var current = row;
        while (point.X < (layout.Frames.TryGetValue(current, out var at) ? at.Left : 0)
            && Topics.GetValueOrDefault(current)?.Parent is { } parent && EndsWith(parent))
        {
            current = parent;
        }
        if (Topics.GetValueOrDefault(current)?.Parent is not { } into || !layout.Frames.TryGetValue(current, out var currentFrame) || !takes(into))
        {
            return null;
        }
        var whole = ChildrenOf(into).Where(id => !dragged.Contains(id)).ToList();
        int? index;
        if (Topics[current].Summary is { } names)
        {
            var places = names.Select(name => whole.IndexOf(name)).Where(place => place >= 0).ToList();
            index = places.Count > 0 ? places.Max() + 1 : null;
        }
        else
        {
            index = Found(whole.IndexOf(current)) is { } found ? found + 1 : null;
        }
        MapSide? side = into == RootId && IsTwoSided && MainSides.TryGetValue(current, out var its) ? its : null;
        return new MapDrop(new MapPlace.Child(into, index, side), Gap(currentFrame.Left));
    }
}
