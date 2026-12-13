using System.Collections.Immutable;

namespace Heracles.Whiteboard;

/// <summary>What only the views know of a board: how tall each card's text is.</summary>
internal sealed class BoardLayout
{
    /// <summary>
    /// The height of each card's text, by the card's id. A card is that
    /// tall and its padding, or as tall as it was pulled if that is more.
    /// </summary>
    public Dictionary<string, double> CardHeights { get; } = [];

    /// <summary>Room between a card's edge and its text, all round.</summary>
    public const double CardPadding = 12;

    /// <summary>The text of a card nobody has measured yet: a line.</summary>
    public const double Unmeasured = 20;
    public const double LinkHeight = 40;

    /// <summary>Room round an arrow's line for its head.</summary>
    public const double ArrowMargin = 8;

    public BoardLayout()
    {
    }

    public BoardLayout(IEnumerable<KeyValuePair<string, double>> heights)
    {
        foreach (var (id, height) in heights) CardHeights[id] = height;
    }
}

// Where things are. All of it is arithmetic on the document and the cards'
// heights: no view is asked anything.
internal sealed partial class BoardDocument
{
    /// <summary>
    /// Where a thing is on the board. Null for what is not there, and for
    /// what this version does not know.
    /// </summary>
    public Rect? FrameOf(string id, BoardLayout layout) => Item(id) is { } item ? FrameOf(item, layout) : null;

    public Rect? FrameOf(BoardItem item, BoardLayout layout)
    {
        switch (item.Kind)
        {
            case BoardKind.Card card:
                var text = layout.CardHeights.GetValueOrDefault(item.Id, BoardLayout.Unmeasured);
                return new Rect(card.Frame.X, card.Frame.Y, card.Frame.Width, Math.Max(card.Frame.Height, text + BoardLayout.CardPadding * 2));
            case BoardKind.Link link:
                return new Rect(link.Origin.X, link.Origin.Y, link.Width, BoardLayout.LinkHeight);
            case BoardKind.Shape shape:
                return shape.Frame;
            case BoardKind.Arrow:
                if (EndsOf(item, layout) is not { } ends) return null;
                return Grown(Bounding([ends.From, ends.To]), BoardLayout.ArrowMargin);
            case BoardKind.Ink ink:
                return ink.Points.Length == 0 ? null : Grown(Bounding(ink.Points), ink.Width / 2);
            default:
                return null;
        }
    }

    private static Rect Grown(Rect rect, double by) => new(rect.X - by, rect.Y - by, rect.Width + by * 2, rect.Height + by * 2);

    private static Rect Bounding(IEnumerable<Point> points)
    {
        double left = double.PositiveInfinity, top = double.PositiveInfinity, right = double.NegativeInfinity, bottom = double.NegativeInfinity;
        foreach (var point in points)
        {
            left = Math.Min(left, point.X);
            right = Math.Max(right, point.X);
            top = Math.Min(top, point.Y);
            bottom = Math.Max(bottom, point.Y);
        }
        return double.IsInfinity(left) ? new Rect(0, 0, 0, 0) : new Rect(left, top, right - left, bottom - top);
    }

    /// <summary>
    /// The two ends of an arrow as it is drawn. An end on a thing is where
    /// the line meets that thing's edge, on the way to its middle.
    /// </summary>
    public (Point From, Point To)? EndsOfArrow(string id, BoardLayout layout) => Item(id) is { } item ? EndsOf(item, layout) : null;

    public (Point From, Point To)? EndsOf(BoardItem item, BoardLayout layout)
    {
        if (item.Kind is not BoardKind.Arrow arrow) return null;
        var fromAim = Aim(arrow.From, layout);
        var toAim = Aim(arrow.To, layout);
        return (Meeting(arrow.From, toAim, layout), Meeting(arrow.To, fromAim, layout));
    }

    /// <summary>
    /// What an end is on: its frame and outline. Null for a point, and for
    /// an end that names nothing that has a place.
    /// </summary>
    private (Rect Frame, BoardShape Outline)? Target(BoardEnd end, BoardLayout layout)
    {
        if (end.Item is not { } id || Item(id) is not { } item) return null;
        // An arrow joins things that have an inside, not other lines.
        if (item.Kind is BoardKind.Arrow) return null;
        if (FrameOf(item, layout) is not { } frame) return null;
        return (frame, item.Kind is BoardKind.Shape shape ? shape.Outline : BoardShape.Rectangle);
    }

    private static Point Middle(Rect frame) => new(frame.X + frame.Width / 2, frame.Y + frame.Height / 2);

    /// <summary>The point an arrow's other end is drawn toward.</summary>
    private Point Aim(BoardEnd end, BoardLayout layout)
    {
        if (end.Item is null) return end.Point;
        // An end that names nothing is where the arrow would have begun.
        return Target(end, layout) is { } target ? Middle(target.Frame) : default;
    }

    private Point Meeting(BoardEnd end, Point toward, BoardLayout layout) =>
        Target(end, layout) is { } target ? BoardGeometry.Edge(target.Frame, target.Outline, toward) : Aim(end, layout);

    /// <summary>What bounds everything on the board. Null for a board with nothing that has a place.</summary>
    public Rect? Bounds(BoardLayout layout)
    {
        Rect? all = null;
        foreach (var item in Items)
        {
            if (FrameOf(item, layout) is not { } frame) continue;
            all = all is { } so ? Rect.Union(so, frame) : frame;
        }
        return all;
    }

    /// <summary>
    /// The frontmost thing at a point. <paramref name="reach"/> is how near
    /// a line a point must be to count as on it.
    /// </summary>
    public string? ItemAt(Point point, BoardLayout layout, double reach)
    {
        for (var index = Items.Length - 1; index >= 0; index--)
        {
            if (Covers(Items[index], point, layout, reach)) return Items[index].Id;
        }
        return null;
    }

    private bool Covers(BoardItem item, Point point, BoardLayout layout, double reach)
    {
        switch (item.Kind)
        {
            case BoardKind.Card or BoardKind.Link:
                return FrameOf(item, layout) is { } frame && frame.Contains(point);
            case BoardKind.Shape shape:
                return BoardGeometry.Contains(point, shape.Frame, shape.Outline);
            case BoardKind.Arrow:
                return EndsOf(item, layout) is { } ends && BoardGeometry.Distance(point, [ends.From, ends.To]) <= reach;
            case BoardKind.Ink ink:
                return BoardGeometry.Distance(point, ink.Points) <= reach + ink.Width / 2;
            default:
                return false;
        }
    }

    /// <summary>The things a box touches, back to front.</summary>
    public IReadOnlyList<string> ItemsTouching(Rect rect, BoardLayout layout) =>
        [.. Items.Where(item => FrameOf(item, layout) is { } frame && frame.IntersectsWith(rect)).Select(item => item.Id)];

    /// <summary>These things, and every other member of each group any of them is in.</summary>
    public ImmutableHashSet<string> WithGroups(IEnumerable<string> ids)
    {
        var asked = ids.ToImmutableHashSet();
        var groups = Items.Where(item => asked.Contains(item.Id) && item.Group is not null).Select(item => item.Group!).ToHashSet();
        if (groups.Count == 0) return asked;
        return asked.Union(Items.Where(item => item.Group is { } group && groups.Contains(group)).Select(item => item.Id));
    }
}

internal static class BoardGeometry
{
    /// <summary>
    /// Where the line from a thing's middle toward a point leaves its
    /// outline. Toward its own middle there is no such line: the middle.
    /// </summary>
    public static Point Edge(Rect frame, BoardShape shape, Point toward)
    {
        var middle = new Point(frame.X + frame.Width / 2, frame.Y + frame.Height / 2);
        var dx = toward.X - middle.X;
        var dy = toward.Y - middle.Y;
        var halfWidth = frame.Width / 2;
        var halfHeight = frame.Height / 2;
        if (halfWidth <= 0 || halfHeight <= 0 || (dx == 0 && dy == 0)) return middle;
        var reach = shape switch
        {
            BoardShape.Ellipse => 1 / Math.Sqrt(Math.Pow(dx / halfWidth, 2) + Math.Pow(dy / halfHeight, 2)),
            BoardShape.Diamond => 1 / (Math.Abs(dx) / halfWidth + Math.Abs(dy) / halfHeight),
            _ => Math.Min(dx == 0 ? double.PositiveInfinity : halfWidth / Math.Abs(dx), dy == 0 ? double.PositiveInfinity : halfHeight / Math.Abs(dy)),
        };
        return new Point(middle.X + dx * reach, middle.Y + dy * reach);
    }

    /// <summary>Whether a point is inside a shape, and not only inside its frame.</summary>
    public static bool Contains(Point point, Rect frame, BoardShape shape)
    {
        if (!frame.Contains(point) || frame.Width <= 0 || frame.Height <= 0) return false;
        var x = (point.X - (frame.X + frame.Width / 2)) / (frame.Width / 2);
        var y = (point.Y - (frame.Y + frame.Height / 2)) / (frame.Height / 2);
        return shape switch
        {
            BoardShape.Ellipse => x * x + y * y <= 1,
            BoardShape.Diamond => Math.Abs(x) + Math.Abs(y) <= 1,
            _ => true,
        };
    }

    /// <summary>How far a point is from the nearest part of a line through some points.</summary>
    public static double Distance(Point point, IReadOnlyList<Point> line)
    {
        if (line.Count == 0) return double.PositiveInfinity;
        if (line.Count == 1) return Hypot(point.X - line[0].X, point.Y - line[0].Y);
        var nearest = double.PositiveInfinity;
        for (var index = 0; index + 1 < line.Count; index++) nearest = Math.Min(nearest, Distance(point, line[index], line[index + 1]));
        return nearest;
    }

    public static double Distance(Point point, Point a, Point b)
    {
        var dx = b.X - a.X;
        var dy = b.Y - a.Y;
        var length = dx * dx + dy * dy;
        if (length <= 0) return Hypot(point.X - a.X, point.Y - a.Y);
        var along = Math.Clamp(((point.X - a.X) * dx + (point.Y - a.Y) * dy) / length, 0, 1);
        return Hypot(point.X - (a.X + along * dx), point.Y - (a.Y + along * dy));
    }

    private static double Hypot(double x, double y) => Math.Sqrt(x * x + y * y);
}

/// <summary>A line drawn while something is moved, to show what it caught on.</summary>
/// <param name="IsVertical">True for a line that runs up and down, at an x.</param>
/// <param name="From">Its two ends, along the other axis.</param>
internal readonly record struct BoardGuide(bool IsVertical, double Position, double From, double To);

/// <summary>
/// Snapping, as arithmetic. The edges and the middle of what is moved catch
/// on the edges and middles of other things, when they come within reach.
/// </summary>
internal static class BoardSnap
{
    private static double[] Stops(Rect rect, bool vertical) => vertical
        ? [rect.Left, rect.Left + rect.Width / 2, rect.Right]
        : [rect.Top, rect.Top + rect.Height / 2, rect.Bottom];

    /// <summary>
    /// How far to shift a rectangle that is being moved so that it lines up
    /// with the nearest thing in reach, each way, and the lines to show.
    /// </summary>
    public static (Vector Offset, IReadOnlyList<BoardGuide> Guides) Move(Rect moving, IReadOnlyList<Rect> others, double reach)
    {
        (double Shift, double Position, Rect Other)? Nearest(bool vertical)
        {
            (double Shift, double Position, Rect Other)? best = null;
            foreach (var other in others)
            {
                foreach (var target in Stops(other, vertical))
                {
                    foreach (var own in Stops(moving, vertical))
                    {
                        var shift = target - own;
                        if (Math.Abs(shift) <= reach && Math.Abs(shift) < Math.Abs(best?.Shift ?? double.PositiveInfinity)) best = (shift, target, other);
                    }
                }
            }
            return best;
        }

        var across = Nearest(vertical: true);
        var down = Nearest(vertical: false);
        var offset = new Vector(across?.Shift ?? 0, down?.Shift ?? 0);
        var landed = Rect.Offset(moving, offset);
        var guides = new List<BoardGuide>();
        if (across is { } x)
        {
            guides.Add(new BoardGuide(true, x.Position, Math.Min(landed.Top, x.Other.Top), Math.Max(landed.Bottom, x.Other.Bottom)));
        }
        if (down is { } y)
        {
            guides.Add(new BoardGuide(false, y.Position, Math.Min(landed.Left, y.Other.Left), Math.Max(landed.Right, y.Other.Right)));
        }
        return (offset, guides);
    }

    /// <summary>
    /// Where one edge that is being dragged lands. <paramref name="vertical"/>
    /// is true for an edge that runs up and down, whose place is an x.
    /// </summary>
    public static (double Value, BoardGuide? Guide) Edge(double value, bool vertical, IReadOnlyList<Rect> others, double reach)
    {
        (double Value, BoardGuide Guide)? best = null;
        foreach (var other in others)
        {
            foreach (var target in Stops(other, vertical))
            {
                if (Math.Abs(target - value) > reach) continue;
                if (Math.Abs(target - value) < Math.Abs((best?.Value ?? double.PositiveInfinity) - value))
                {
                    best = (target, new BoardGuide(vertical, target, vertical ? other.Top : other.Left, vertical ? other.Bottom : other.Right));
                }
            }
        }
        return (best?.Value ?? value, best?.Guide);
    }
}

/// <summary>
/// The steps of a board that can be undone: the board as it was before
/// each. A board never changes, so one kept is only a name for it.
/// </summary>
internal sealed class BoardHistory
{
    public const int Limit = 100;

    private readonly List<BoardDocument> past = [];
    private readonly List<BoardDocument> future = [];

    public bool CanUndo => past.Count > 0;

    public bool CanRedo => future.Count > 0;

    /// <summary>
    /// Keep the board as it is, before something is done to it. What had
    /// been undone can no longer be redone.
    /// </summary>
    public void Record(BoardDocument before)
    {
        past.Add(before);
        if (past.Count > Limit) past.RemoveRange(0, past.Count - Limit);
        future.Clear();
    }

    /// <summary>Throw away the last step kept: nothing came of it.</summary>
    public void ForgetLast()
    {
        if (past.Count > 0) past.RemoveAt(past.Count - 1);
    }

    /// <summary>The board as it was before the last step. Null with none to undo.</summary>
    public BoardDocument? Undo(BoardDocument current)
    {
        if (past.Count == 0) return null;
        var before = past[^1];
        past.RemoveAt(past.Count - 1);
        future.Add(current);
        return before;
    }

    public BoardDocument? Redo(BoardDocument current)
    {
        if (future.Count == 0) return null;
        var after = future[^1];
        future.RemoveAt(future.Count - 1);
        past.Add(current);
        return after;
    }

    /// <summary>
    /// Something was done that is no step of its own. What had been undone
    /// can no longer be redone.
    /// </summary>
    public void ForgetRedo() => future.Clear();

    public void Clear()
    {
        past.Clear();
        future.Clear();
    }
}

/// <summary>
/// A stroke of the pen: thinning the points a drag gives, and the line
/// drawn through what is left.
/// </summary>
internal static class BoardInk
{
    /// <summary>
    /// Fewer points that draw the same line, to within a tolerance: the
    /// method of Ramer, Douglas and Peucker. The two ends are always kept.
    /// </summary>
    public static ImmutableArray<Point> Thinned(IReadOnlyList<Point> points, double tolerance = 0.75)
    {
        if (points.Count <= 2) return [.. points];
        var keep = new bool[points.Count];
        keep[0] = true;
        keep[^1] = true;
        // A list of spans still to look at, not a function calling itself:
        // a stroke can be thousands of points long.
        var spans = new Stack<(int First, int Last)>();
        spans.Push((0, points.Count - 1));
        while (spans.Count > 0)
        {
            var (first, last) = spans.Pop();
            if (last <= first + 1) continue;
            var farthest = first;
            var distance = -1.0;
            for (var index = first + 1; index < last; index++)
            {
                var away = BoardGeometry.Distance(points[index], points[first], points[last]);
                if (away > distance)
                {
                    distance = away;
                    farthest = index;
                }
            }
            if (distance > tolerance)
            {
                keep[farthest] = true;
                spans.Push((first, farthest));
                spans.Push((farthest, last));
            }
        }
        return [.. points.Where((_, index) => keep[index])];
    }

    /// <summary>
    /// A smooth line from the first point to the last: each point but the
    /// ends pulls the line toward it, and the line passes through the
    /// middle of each stretch between two points.
    /// </summary>
    public static System.Windows.Media.Geometry Path(IReadOnlyList<Point> points)
    {
        var geometry = new System.Windows.Media.StreamGeometry();
        if (points.Count == 0) return geometry;
        using (var draw = geometry.Open())
        {
            var first = points[0];
            if (points.Count == 1)
            {
                // One point is a dot.
                draw.BeginFigure(new Point(first.X - 0.5, first.Y), isFilled: false, isClosed: false);
                draw.LineTo(new Point(first.X + 0.5, first.Y), isStroked: true, isSmoothJoin: true);
            }
            else
            {
                draw.BeginFigure(first, isFilled: false, isClosed: false);
                for (var index = 1; index < points.Count - 1; index++)
                {
                    var next = points[index + 1];
                    var middle = new Point((points[index].X + next.X) / 2, (points[index].Y + next.Y) / 2);
                    draw.QuadraticBezierTo(points[index], middle, isStroked: true, isSmoothJoin: true);
                }
                draw.LineTo(points[^1], isStroked: true, isSmoothJoin: true);
            }
        }
        geometry.Freeze();
        return geometry;
    }
}
