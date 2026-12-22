using System.Collections.Immutable;

namespace Heracles.MindMap;

/// <summary>
/// The way something grows from a topic: its children, a line, a bracket's
/// point.
/// </summary>
internal enum MapGrowth
{
    Right,
    Left,
    Down,
    Up,
}

/// <summary>
/// How a topic's children are laid one after another, for whoever must find
/// the gaps between them: down a column beside it, down a list under it,
/// along an org chart's row, along a timeline's line, or by their bones'
/// feet along a fishbone's spine.
/// </summary>
internal enum MapRun
{
    Column,
    List,
    Row,
    Timeline,
    Bones,
}

/// <summary>
/// Every measure the layout uses, as the design gives them. The engine
/// reads no number from anywhere else. Type sizes and a topic's padding are
/// the topic's own measure, made where a topic is measured.
/// </summary>
internal sealed record MapMetrics
{
    // Tree to a side, and a map's two sides.
    public double SiblingGap { get; init; } = 10;
    public double MainTopicGap { get; init; } = 18;
    public double ChildGap { get; init; } = 40;
    public double CentreGap { get; init; } = 56;

    // Org chart.
    public double OrgSiblingGap { get; init; } = 16;
    public double OrgLevelGap { get; init; } = 40;

    // List.
    public double ListIndent { get; init; } = 22;
    public double ListRowGap { get; init; } = 6;

    // Timeline.
    public double TimelineColumnGap { get; init; } = 32;

    /// <summary>
    /// From a timeline's child's fold dot to its list: 14 beyond the fold
    /// dot, which lies between the child and its list.
    /// </summary>
    public double TimelineListGap { get; init; } = 14;

    // Fishbone.
    public double FishboneAngle { get; init; } = 60;
    public double FishboneBoneGap { get; init; } = 28;
    public double FishboneRib { get; init; } = 16;

    // Boundary.
    public double BoundaryPadding { get; init; } = 10;
    public double BoundaryTitleSpace { get; init; } = 18;

    // Summary.
    public double BracketWidth { get; init; } = 14;
    public double BracketGap { get; init; } = 10;

    // The fold dot, and how far beyond the edge its children grow from its
    // middle lies. A block makes room for the dot where it would otherwise
    // stick out of the block or meet something in it.
    public double FoldDotRadius { get; init; } = 7;

    /// <summary>
    /// Half the widest a folded topic's count is drawn: "99+" in small
    /// semibold type with 3 either side, which a relationship's words keep
    /// off.
    /// </summary>
    public double FoldCountHalfWidth { get; init; } = 12;

    public double ToggleDistance { get; init; } = 13;
    public double PlusRadius { get; init; } = 8;

    public static MapMetrics Standard { get; } = new();
}

internal enum MapLineKind
{
    Curve,
    Elbow,
    Straight,
}

/// <summary>A line from a topic to a child, or a line a shape draws of its own.</summary>
/// <param name="Topic">The topic it reaches. Null for a timeline's line and a fishbone's spine.</param>
/// <param name="Points">
/// In the layout's coordinates. A curve has three: the start, the middle of
/// the parent's facing edge; the turn, at the far side of the gap between
/// the parent and its children's column, level with the child; and the end,
/// the middle of the child's leading edge. It is a cubic from the start to
/// the turn, its two controls at the gap's middle level with each, so that
/// it leaves and arrives flat and bends wholly inside the gap, and then a
/// level run from the turn to the end, which is nothing when the child
/// stands at the column's edge. An elbow's points are its corners in order
/// from the parent; a straight line's, its two ends.
/// </param>
/// <param name="Growth">Which way it leaves its parent.</param>
internal sealed record MapLine(string? Topic, MapLineKind Kind, ImmutableArray<Point> Points, MapGrowth Growth)
{
    /// <summary>
    /// The topic it leaves: the parent of the topic it reaches, or the
    /// topic whose shape draws it. Set by the engine as it places the line,
    /// so a shape need not know it; null only for a line with no parent.
    /// </summary>
    public string? From { get; init; }

    public bool Equals(MapLine? other) =>
        other is not null && Topic == other.Topic && From == other.From && Kind == other.Kind && Growth == other.Growth
        && Points.SequenceEqual(other.Points);

    public override int GetHashCode() => HashCode.Combine(Topic, From, Kind, Growth, Points.Length);

    /// <summary>
    /// The line as a run of points: a curve's cubic sampled in
    /// <paramref name="steps"/> and then its level run, an elbow's and a
    /// straight line's corners as they are. The drawer strokes a real cubic
    /// from the same points; this is for hit-testing and tests.
    /// </summary>
    public IReadOnlyList<Point> Path(int steps = 24)
    {
        if (Kind != MapLineKind.Curve || Points.Length < 2) return Points;
        var start = Points[0];
        var turn = Points[1];
        var middle = (start.X + turn.X) / 2;
        Point one = new(middle, start.Y), two = new(middle, turn.Y);
        var count = Math.Max(1, steps);
        var path = new List<Point>(count + 2);
        for (var step = 0; step <= count; step++)
        {
            double t = (double)step / count, u = 1 - t;
            double a = u * u * u, b = 3 * u * u * t, c = 3 * u * t * t, d = t * t * t;
            path.Add(new Point(a * start.X + b * one.X + c * two.X + d * turn.X, a * start.Y + b * one.Y + c * two.Y + d * turn.Y));
        }
        if (Points.Length > 2 && Points[2] != turn) path.Add(Points[2]);
        return path;
    }
}

/// <summary>
/// A summary's bracket. <paramref name="From"/> and <paramref name="To"/>
/// are its two ends along the run, on its back, the side toward the run:
/// for a column the top and the bottom of the run's block, for a row its
/// left and its right. Its point lies a bracket's width further the way of
/// <paramref name="Growth"/>, which is the way its topic lies.
/// </summary>
internal readonly record struct MapBrace(Point From, Point To, MapGrowth Growth);

/// <summary>
/// Where a relationship's words are: how far along its curve, and the box
/// round them.
/// </summary>
internal readonly record struct MapWords(double Place, Rect Box);

/// <summary>What is asked of rectangles here, as the Mac's own answer it.</summary>
internal static class MapRects
{
    public static double MidX(this Rect rect) => rect.X + rect.Width / 2;

    public static double MidY(this Rect rect) => rect.Y + rect.Height / 2;

    public static Point Middle(this Rect rect) => new(rect.MidX(), rect.MidY());

    /// <summary>Whether a point is in a rectangle: on its top or left edge is in, on its bottom or right is not.</summary>
    public static bool Holds(this Rect rect, Point point) =>
        !rect.IsEmpty && point.X >= rect.Left && point.X < rect.Right && point.Y >= rect.Top && point.Y < rect.Bottom;

    /// <summary>Whether two rectangles meet, an edge shared being enough.</summary>
    public static bool Meets(this Rect rect, Rect other) => !rect.IsEmpty && !other.IsEmpty && rect.IntersectsWith(other);

    /// <summary>The rectangle with each side moved out by this much, or in when it is less than none. Nothing, when nothing is left.</summary>
    public static Rect Grown(this Rect rect, double dx, double dy)
    {
        if (rect.IsEmpty) return rect;
        double width = rect.Width + 2 * dx, height = rect.Height + 2 * dy;
        return width < 0 || height < 0 ? Rect.Empty : new Rect(rect.X - dx, rect.Y - dy, width, height);
    }

    public static Rect Moved(this Rect rect, double dx, double dy) =>
        rect.IsEmpty ? rect : new Rect(rect.X + dx, rect.Y + dy, rect.Width, rect.Height);

    public static Rect Of(Point origin, Size size) => new(origin.X, origin.Y, size.Width, size.Height);

    public static Rect Of(Size size) => new(0, 0, size.Width, size.Height);

    public static Size SizeOf(this Rect rect) => rect.IsEmpty ? new Size(0, 0) : new Size(rect.Width, rect.Height);
}

/// <summary>
/// Where every topic that shows goes, and what is drawn between them.
///
/// How it works. Each topic that shows is made a *block*: a size, the
/// topic's own frame inside it, and its children's blocks placed inside it.
/// A first pass walks down from the root with a stack of its own, asks each
/// topic's size once, and works out the shape in effect at each topic (its
/// own, or the one it inherits, carried down rather than asked for) and the
/// way it grows; it sorts each topic's children into lanes (the two sides
/// of a map's centre, or one) and finds the boundaries and summaries among
/// them. A second pass goes back up, children before parents, and builds
/// each topic's block from its children's blocks: in each lane the runs a
/// boundary or a summary holds are first made one block each, innermost
/// first (<c>MapLayout.Stack.cs</c>), and then the topic's shape arranges
/// its own frame and the lanes' blocks. A third pass gives the blocks their
/// places from the root down, again with a stack, and as it reaches each
/// topic it has its frame, the line from its parent, its toggle, and the
/// frames and brackets of the groups it passes through. Because a block
/// holds everything under its topic and blocks never overlap, no two topics
/// do, in any shape or mixture of shapes. The one exception is a fishbone,
/// whose slanting bones' blocks do overlap: it keeps the bones clear of one
/// another by their parts instead (<c>MapLayout.Lines.cs</c>). A topic's
/// fold dot is kept inside its own block, clear of its children: where a
/// shape leaves it outside or on a child, the shape is asked again with the
/// topic and its dot as one box. A tree to a side never grows back toward
/// its parent, so that the line to it never crosses its own children. Every
/// pass is linear in the topics that show, and none recurses.
/// </summary>
internal sealed partial class MapLayout
{
    /// <summary>Every topic that shows.</summary>
    public Dictionary<string, Rect> Frames { get; } = new(StringComparer.Ordinal);

    /// <summary>Those topics, in reading order.</summary>
    public List<string> Order { get; } = [];

    /// <summary>Which way each one's children grow, or would.</summary>
    public Dictionary<string, MapGrowth> Growth { get; } = new(StringComparer.Ordinal);

    public List<MapLine> Lines { get; } = [];

    public Dictionary<string, Rect> Boundaries { get; } = new(StringComparer.Ordinal);

    /// <summary>By the summary's topic.</summary>
    public Dictionary<string, MapBrace> Braces { get; } = new(StringComparer.Ordinal);

    /// <summary>The middle of the fold dot of each showing topic that has children.</summary>
    public Dictionary<string, Point> Toggles { get; } = new(StringComparer.Ordinal);

    /// <summary>
    /// The way each showing topic's children follow one another: down a
    /// column, right along an org chart's row, right or left along a
    /// timeline's line or a fishbone's spine.
    /// </summary>
    public Dictionary<string, MapGrowth> Sequence { get; } = new(StringComparer.Ordinal);

    /// <summary>How each showing topic's children are laid one after another.</summary>
    public Dictionary<string, MapRun> Runs { get; } = new(StringComparer.Ordinal);

    /// <summary>The boundaries with a title, whose frames have a strip at the top for it.</summary>
    public HashSet<string> TitledBoundaries { get; } = new(StringComparer.Ordinal);

    /// <summary>The outline's rule above floating topics.</summary>
    public double? Rule { get; set; }

    /// <summary>The layout is the outline, which draws no relationships or boundaries.</summary>
    public bool IsOutline { get; set; }

    /// <summary>The width of the pane, for a layout that is the outline.</summary>
    public double? OutlineWidth { get; set; }

    /// <summary>Null with nothing showing.</summary>
    public Rect? Bounds { get; set; }

    /// <summary>
    /// The way each relationship both of whose ends show is drawn, hit and
    /// given its words: the one that crosses the fewest other topics. None
    /// in the outline.
    /// </summary>
    public Dictionary<string, MapCurve> Curves { get; } = new(StringComparer.Ordinal);

    /// <summary>
    /// Where each relationship with words has them: the place along its
    /// curve and the box they are drawn and clicked in. Worked out with the
    /// curves, for a layout made with the words' sizes.
    /// </summary>
    public Dictionary<string, MapWords> Words { get; } = new(StringComparer.Ordinal);

    /// <summary>
    /// More relationships show than are each given a way of their own:
    /// every one takes the plain curve, with its words at its middle.
    /// </summary>
    public bool RelationsArePlain { get; set; }

    /// <summary>
    /// The most relationships showing that are each given the way that
    /// crosses the fewest topics. Finding it tries every relationship
    /// against every topic for each of eight ways, at every layout: with a
    /// few on a map that is nothing, and with the twenty thousand a file
    /// may bring it would be seconds for every letter typed.
    /// </summary>
    public const int MostRelationsRouted = 200;

    /// <summary>
    /// A relationship's curve as this layout has it, or the plain curve for
    /// one it did not work out. Null when an end does not show.
    /// </summary>
    public MapCurve? CurveOf(MapRelation relation)
    {
        if (Curves.TryGetValue(relation.Id, out var kept)) return kept;
        if (!Frames.TryGetValue(relation.From, out var from) || !Frames.TryGetValue(relation.To, out var to)) return null;
        return MapCurve.Relation(from, to);
    }

    /// <summary>
    /// <paramref name="root"/> is the topic shown as the whole map: the
    /// centre when null. Floating topics show only then. With
    /// <paramref name="outlineWidth"/> given, the map is laid out as the
    /// outline, the width of its pane, whatever shapes it has
    /// (<c>MapLayout.Lines.cs</c>). <paramref name="size"/> is asked once
    /// for each topic that shows.
    /// </summary>
    public static MapLayout Make(
        MindMapDocument document, Func<string, Size> size, string? root = null, double? outlineWidth = null,
        MapMetrics? metrics = null, Func<MapRelation, Size?>? words = null)
    {
        metrics ??= MapMetrics.Standard;
        if (outlineWidth is { } width) return Outline(document, root, width, metrics, size);
        var shown = root ?? document.RootId;
        var layout = new MapLayout();
        if (!document.Topics.ContainsKey(shown)) return layout;
        var engine = new Engine(document, metrics);
        var roots = new List<int> { engine.AddRoot(shown, document.StructureOf(shown), size) };
        if (root is null)
        {
            foreach (var id in document.Floating)
            {
                if (!document.Topics.ContainsKey(id)) continue;
                if (engine.AddFloating(id, size) is { } floating) roots.Add(floating);
            }
        }
        engine.Grow(size);
        engine.Build();

        for (var at = 0; at < roots.Count; at++)
        {
            var frame = engine.OwnFrame(roots[at]);
            Point origin;
            if (at == 0)
            {
                origin = new Point(-frame.MidX(), -frame.MidY());
            }
            else
            {
                var position = document.Topics.GetValueOrDefault(engine.IdOf(roots[at]))?.Position ?? default;
                origin = new Point(position.X - frame.Left, position.Y - frame.Top);
            }
            engine.Place(roots[at], origin, layout);
        }
        layout.Bounds = engine.BoundsOf(layout);
        layout.RouteRelations(document, words ?? (_ => null));
        return layout;
    }

    /// <summary>
    /// Work out the way each relationship takes and where its words go, and
    /// give the canvas room for a way that goes round the map. One list of
    /// every topic's frame serves them all. With more showing than
    /// <see cref="MostRelationsRouted"/>, each takes the plain curve and
    /// its words go at its middle, so that a file made to be slow is not.
    /// </summary>
    private void RouteRelations(MindMapDocument document, Func<MapRelation, Size?> words)
    {
        if (document.Relations.Count == 0) return;
        var showing = document.Relations.Where(relation => Frames.ContainsKey(relation.From) && Frames.ContainsKey(relation.To)).ToList();
        RelationsArePlain = showing.Count > MostRelationsRouted;
        Rect[] all = RelationsArePlain ? [] : [.. Frames.Values];
        foreach (var relation in showing)
        {
            Rect from = Frames[relation.From], to = Frames[relation.To];
            var (curve, isPlain) = RelationsArePlain ? (MapCurve.Relation(from, to), true) : MapCurve.Route(from, to, all);
            Curves[relation.Id] = curve;
            if (!isPlain && Bounds is { } bounds) Bounds = Rect.Union(bounds, curve.Hull);
            if (words(relation) is { } size)
            {
                var place = WordsFraction(curve, size);
                Words[relation.Id] = new MapWords(place, curve.WordsBox(place, size));
            }
        }
    }

    // Shapes

    /// <summary>What a shape is told besides sizes.</summary>
    /// <param name="IsCentre">The topic is the map's centre, whose main topics stand further apart and further off.</param>
    internal readonly record struct ShapeContext(MapMetrics Metrics, bool IsCentre);

    /// <summary>
    /// How a run of blocks is stacked: in a column, aligned on the edge
    /// toward the parent, when <paramref name="Away"/> is right or left; in
    /// a row, aligned on its top or its bottom, when it is down or up.
    /// </summary>
    /// <param name="Away">The way away from the parent: where a summary's bracket goes.</param>
    internal readonly partial record struct Stacking(double Gap, MapGrowth Away);

    /// <summary>
    /// The way a shape's children carry on growing to a side. Only right or
    /// left: a shape is never handed down or up.
    /// </summary>
    internal enum Direction
    {
        Right,
        Left,
    }

    internal static MapGrowth GrowthOf(Direction direction) => direction == Direction.Right ? MapGrowth.Right : MapGrowth.Left;

    internal enum ParentKind
    {
        /// <summary>The topic is the root shown: the only one that can have two sides.</summary>
        ShownRoot,
        Floating,

        /// <summary>A parent whose children grow to a side: a tree to a side, a side of a map, a list.</summary>
        Side,

        /// <summary>A parent whose children grow down or up, carrying its direction on for shapes that grow to a side.</summary>
        Row,

        /// <summary>A timeline, whose child stands on its line with its own topics above it or below it.</summary>
        Slot,

        /// <summary>A fishbone, whose child is at the end of a bone above or below its spine.</summary>
        Bone,

        /// <summary>A list that grows up, a timeline's above its line, whose rows' lists grow up too.</summary>
        Rising,
    }

    /// <summary>What a topic hangs from, which settles what its own shape means.</summary>
    /// <param name="Direction">The way shapes that grow to a side go under it: right at a root.</param>
    internal readonly record struct Parent(ParentKind Kind, Direction Direction = Direction.Right, bool Above = false)
    {
        public static Parent ShownRoot => new(ParentKind.ShownRoot);

        public static Parent Floating => new(ParentKind.Floating);

        public static Parent Side(Direction direction) => new(ParentKind.Side, direction);

        public static Parent Row(Direction direction) => new(ParentKind.Row, direction);

        public static Parent Slot(bool above, Direction direction) => new(ParentKind.Slot, direction, above);

        public static Parent Bone(bool above, Direction direction) => new(ParentKind.Bone, direction, above);

        public static Parent Rising(Direction direction) => new(ParentKind.Rising, direction);
    }

    /// <summary>
    /// A block as a shape arranges it: its size, the topic's own frame in
    /// it, and the top left of each child block, lane by lane. A bone also
    /// says where its foot is and what of it must keep clear of the next
    /// bone.
    /// </summary>
    internal sealed record Arrangement(Size Size, Rect Frame, IReadOnlyList<IReadOnlyList<Point>> Places)
    {
        public Point? Anchor { get; init; }

        public Bone? Bone { get; init; }
    }

    /// <summary>
    /// A block as the shape of the topic it is under sees it: its size, and
    /// for a shape that lays its children along a line, where the line
    /// meets it and what of it must keep clear.
    /// </summary>
    /// <param name="Frame">The topic's own frame in the block, for a topic's block.</param>
    /// <param name="Anchor">
    /// Where the line meets the block: a bone's foot on its spine, or for a
    /// group's block on a timeline or a fishbone, where the line meets the
    /// last topic in it.
    /// </param>
    /// <param name="Bone">A fishbone's child's bone.</param>
    internal sealed record Extent(Size Size, Rect? Frame = null, Point? Anchor = null, Bone? Bone = null);

    /// <summary>
    /// A run of blocks made one: its size, each block's top left, and where
    /// the line it lies along meets it, for a timeline or a fishbone.
    /// </summary>
    internal sealed record Run(Size Size, IReadOnlyList<Point> Places, Point? Anchor);

    /// <summary>
    /// What a bone's block holds, as a fishbone keeps bones clear of one
    /// another: which side of the spine it lies on, and its parts measured
    /// from its foot, forward being away from the fishbone's topic and down
    /// being down.
    /// </summary>
    internal sealed record Bone(bool Above, IReadOnlyList<Slab> Slabs);

    /// <summary>
    /// A part of a bone between two heights, its left and right edges each
    /// straight from its value at the top to its value at the bottom: a
    /// rectangle, or the bone's own line, which slants.
    /// </summary>
    internal readonly record struct Slab(double Top, double Bottom, double TopLeft, double BottomLeft, double TopRight, double BottomRight)
    {
        public Slab(Rect rect)
            : this(rect.Top, rect.Bottom, rect.Left, rect.Left, rect.Right, rect.Right)
        {
        }

        /// <summary>A straight line, from one point to another lower down.</summary>
        public Slab(Point upper, Point lower)
            : this(upper.Y, lower.Y, upper.X, lower.X, upper.X, lower.X)
        {
        }

        public Slab MovedBy(double foot) => this with
        {
            TopLeft = TopLeft + foot, BottomLeft = BottomLeft + foot, TopRight = TopRight + foot, BottomRight = BottomRight + foot,
        };
    }

    /// <summary>
    /// One way of laying a topic's children out. A shape is a function from
    /// the topic's own size and its children's blocks to a block, with what
    /// the engine needs around it: how its lanes stack, so that groups in
    /// them are stacked the same way, what its children hang from, and the
    /// line to each child. A new shape is a new type returned by
    /// <see cref="ShapeFor"/>; nothing else changes.
    ///
    /// <see cref="Arrange"/> is called for every topic that shows, a leaf
    /// and a folded topic too, which have no lanes or empty ones, and must
    /// give a block that holds at least the topic's own size. It is
    /// sometimes called a second time with a larger size, the topic's frame
    /// grown to hold its fold dot, and must then treat that as the topic.
    /// </summary>
    internal abstract class Shape
    {
        /// <summary>Which way the topic's children grow, and so where its fold dot is.</summary>
        public abstract MapGrowth Growth { get; }

        /// <summary>The way its children follow one another: down a column, or right or left along a row.</summary>
        public abstract MapGrowth Sequence { get; }

        /// <summary>How its children are laid one after another.</summary>
        public abstract MapRun RunKind { get; }

        /// <summary>
        /// How many lanes the children are sorted into: two for a map's
        /// centre, the right side then the left, and one for the rest.
        /// </summary>
        public virtual int Lanes => 1;

        /// <summary>The way the children in a lane carry on growing, right or left.</summary>
        public abstract Direction DirectionOf(int lane);

        /// <summary>How a lane, or a group in it, is stacked, and which way a summary's bracket points.</summary>
        public abstract Stacking StackingOf(int lane, ShapeContext context);

        /// <summary>
        /// What a child hangs from: <paramref name="index"/> is its place
        /// among the lane's topics, null for a summary's topic. Under a
        /// shape that grows down or up, a row; under one that grows to a
        /// side, that side.
        /// </summary>
        public virtual Parent ParentOf(int? index, int lane)
        {
            var direction = DirectionOf(lane);
            return Growth is MapGrowth.Down or MapGrowth.Up ? Parent.Row(direction) : Parent.Side(direction);
        }

        /// <summary>
        /// What the topic's children inherit when they name no shape of
        /// their own, given the shape in effect at the topic.
        /// </summary>
        public virtual MapStructure HandedDown(MapStructure structure) => structure;

        /// <summary>The topic's own frame and its children's blocks, lane by lane, arranged into one block.</summary>
        public abstract Arrangement Arrange(Size own, IReadOnlyList<IReadOnlyList<Extent>> lanes, ShapeContext context);

        /// <summary>A run of a lane's blocks made one, for a boundary or a summary: stacked as the lane stacks.</summary>
        public virtual Run RunOf(IReadOnlyList<Extent> pieces, int lane, ShapeContext context)
        {
            var stacked = StackingOf(lane, context).Stack([.. pieces.Select(piece => piece.Size)]);
            return new Run(stacked.Size, stacked.Places, null);
        }

        /// <summary>
        /// Lines that reach no topic, a timeline's line or a fishbone's
        /// spine, in the block's coordinates, once the topic's frame in the
        /// block is settled.
        /// </summary>
        public virtual IReadOnlyList<MapLine> LinesOf(
            Rect frame, IReadOnlyList<IReadOnlyList<Extent>> lanes, IReadOnlyList<IReadOnlyList<Point>> places, ShapeContext context) => [];

        /// <summary>
        /// The line from the topic to a child in a lane, or null for a
        /// child that is joined to it by standing on its line.
        /// </summary>
        public abstract MapLine? Line(Rect parent, Rect child, string id, int lane, ShapeContext context);
    }

    /// <summary>
    /// The shape a topic lays its children out in, from the shape in effect
    /// at it and what it hangs from. Under a parent whose children grow to
    /// a side, a tree to a side grows the way its parent does whatever side
    /// it names, so that it never grows back across the line to it, and a
    /// timeline or a fishbone is mirrored, its topic toward its parent.
    /// Under an org chart, and at a root, right and left mean what they say
    /// and a timeline's or a fishbone's topic is at the left. Only the root
    /// shown can have two sides.
    ///
    /// A timeline's child stands on its line, and anything growing to a
    /// side from it would lie along the line too, so it is a list growing
    /// away from the line unless it is an org chart, which grows down out
    /// of the way. A fishbone's child is always at the end of its bone,
    /// with its own topics along it, laid out in the shape it has.
    /// </summary>
    internal static Shape ShapeFor(MapStructure structure, Parent parent)
    {
        switch (parent.Kind)
        {
            case ParentKind.Bone:
                return new BoneShape(parent.Direction, parent.Above);
            case ParentKind.Slot:
                if (structure == MapStructure.Org) return new OrgChartShape(parent.Direction);
                return new ListShape(parent.Direction, parent.Above ? MapGrowth.Up : MapGrowth.Down, onLine: true);
        }
        var sideways = parent.Kind is ParentKind.Side or ParentKind.Rising;
        switch (structure)
        {
            case MapStructure.Map when parent.Kind == ParentKind.ShownRoot:
                return new TwoSidedShape();
            case MapStructure.Map when sideways || parent.Kind == ParentKind.Row:
                return new SideTreeShape(parent.Direction);
            case MapStructure.Right or MapStructure.Left when sideways:
                return new SideTreeShape(parent.Direction);
            case MapStructure.Map or MapStructure.Right:
                return new SideTreeShape(Direction.Right);
            case MapStructure.Left:
                return new SideTreeShape(Direction.Left);
            case MapStructure.Timeline:
                return new TimelineShape(sideways ? parent.Direction : Direction.Right);
            case MapStructure.Fishbone:
                return new FishboneShape(sideways ? parent.Direction : Direction.Right);
            case MapStructure.Org:
                return new OrgChartShape(parent.Direction);
            default:
                return parent.Kind == ParentKind.Rising
                    ? new ListShape(parent.Direction, MapGrowth.Up)
                    : new ListShape(parent.Direction);
        }
    }

    // The engine

    /// <summary>
    /// A run of a lane that a boundary or a summary holds, by where its
    /// first and last topics lie in the lane.
    /// </summary>
    /// <param name="SummaryNode">The node of the summary's topic, for a summary.</param>
    /// <param name="Met">
    /// The order it was met in, which settles which of two that cut across
    /// each other is widened.
    /// </param>
    internal readonly record struct Group(int Low, int High, string? BoundaryId, bool Titled, int SummaryNode, int Met)
    {
        public bool IsSummary => BoundaryId is null;
    }

    /// <summary>A topic's children in one lane: their nodes in order, and the groups among them, outer before inner.</summary>
    private sealed class Lane
    {
        public List<int> Members = [];
        public List<Group> Groups = [];
    }

    /// <summary>A block inside another, at its top left.</summary>
    /// <param name="Joined">
    /// Whether a line joins it to the topic it is under: not for a
    /// summary's topic, which has its bracket.
    /// </param>
    private readonly record struct Part(int Block, Point Offset, int Lane, bool Joined);

    /// <summary>A block: a topic's, or a group's.</summary>
    private sealed class Block
    {
        public Size Size;

        /// <summary>The topic's node, for a topic's block.</summary>
        public int? Node;

        /// <summary>The topic's own frame, for a topic's block.</summary>
        public Rect Frame;
        public List<Part> Parts = [];

        /// <summary>What a boundary's block draws: its frame is the whole block.</summary>
        public (string Id, bool Titled)? Boundary;

        /// <summary>What a summary's block draws.</summary>
        public (string Topic, MapBrace Brace)? Brace;

        /// <summary>Where a line it lies along meets it, and a bone's parts: see <see cref="Extent"/>.</summary>
        public Point? Anchor;
        public Bone? Bone;

        /// <summary>Lines its shape draws that reach no topic.</summary>
        public IReadOnlyList<MapLine> Lines = [];
    }

    private sealed class Node(string id, Size size, Shape shape, MapStructure structure, bool isCentre)
    {
        public readonly string Id = id;
        public readonly Size Size = size;
        public readonly Shape Shape = shape;

        /// <summary>The shape in effect here, which its children inherit.</summary>
        public readonly MapStructure Structure = structure;
        public readonly bool IsCentre = isCentre;
        public bool HasUnder;

        /// <summary>A fold dot: something under it, and not the centre, which never folds.</summary>
        public bool HasToggle => HasUnder && !IsCentre;
        public List<Lane> Lanes = [];
        public int Block;
    }

    /// <summary>A block in a lane, and whether a line joins it to the topic.</summary>
    private readonly record struct Piece(int Block, bool Joined);

    private sealed class Engine
    {
        private readonly MindMapDocument document;
        private readonly MapMetrics metrics;
        private readonly List<Node> nodes = [];
        private readonly List<Block> blocks = [];

        /// <summary>Topics given a node, so that a map that is not whole cannot show one twice or loop.</summary>
        private readonly HashSet<string> shown = new(StringComparer.Ordinal);

        /// <summary>Each node's frame, once it is placed.</summary>
        private Rect[] placed = [];

        /// <summary>Each boundary, by index, under the parent of its first topic.</summary>
        private readonly Dictionary<string, List<int>> boundariesByParent = new(StringComparer.Ordinal);

        /// <summary>
        /// Boundary ids laid out already, so that two boundaries with one
        /// id, in a map that is not whole, do not both claim one frame.
        /// </summary>
        private readonly HashSet<string> laidBoundaries = new(StringComparer.Ordinal);

        public Engine(MindMapDocument document, MapMetrics metrics)
        {
            this.document = document;
            this.metrics = metrics;
            for (var index = 0; index < document.Boundaries.Count; index++)
            {
                var first = document.Boundaries[index].Topics
                    .Select(document.Topics.GetValueOrDefault)
                    .FirstOrDefault(topic => topic is { Parent: not null, Summary: null });
                if (first?.Parent is not { } parent) continue;
                if (!boundariesByParent.TryGetValue(parent, out var list)) boundariesByParent[parent] = list = [];
                list.Add(index);
            }
        }

        private ShapeContext Context(int node) => new(metrics, nodes[node].IsCentre);

        public Rect OwnFrame(int node) => blocks[nodes[node].Block].Frame;

        public string IdOf(int node) => nodes[node].Id;

        // Down: nodes

        public int AddRoot(string id, MapStructure structure, Func<string, Size> size)
        {
            shown.Add(id);
            return AddNode(id, structure, Parent.ShownRoot, size);
        }

        /// <summary>A floating topic's node, or null for one shown already.</summary>
        public int? AddFloating(string id, Func<string, Size> size)
        {
            if (!shown.Add(id)) return null;
            var structure = document.Topics.GetValueOrDefault(id)?.Structure ?? MapStructure.Right;
            return AddNode(id, structure, Parent.Floating, size);
        }

        private int AddNode(string id, MapStructure structure, Parent parent, Func<string, Size> size)
        {
            // A size that is no size is taken as none, so that nothing it
            // touches stops being a number.
            static double Held(double value) => double.IsFinite(value) ? Math.Max(0, value) : 0;
            var asked = size(id);
            var shape = ShapeFor(structure, parent);
            var held = asked.IsEmpty ? new Size(0, 0) : new Size(Held(asked.Width), Held(asked.Height));
            nodes.Add(new Node(id, held, shape, structure, id == document.RootId));
            return nodes.Count - 1;
        }

        /// <summary>
        /// Give every topic that shows a node, from the roots down, and
        /// sort each one's children into lanes and groups.
        /// </summary>
        public void Grow(Func<string, Size> size)
        {
            Dictionary<string, MapSide>? mainSides = null;
            var stack = new Stack<int>(Enumerable.Range(0, nodes.Count));
            while (stack.Count > 0)
            {
                var at = stack.Pop();
                var id = nodes[at].Id;
                if (!document.Topics.TryGetValue(id, out var topic)) continue;
                var under = (document.ChildOrder.TryGetValue(id, out var order) ? order : [])
                    .Where(document.Topics.ContainsKey).ToList();
                nodes[at].HasUnder = under.Count > 0;
                if (topic.Folded || under.Count == 0) continue;

                var ordinary = new List<string>();
                var summaries = new List<string>();
                foreach (var child in under)
                {
                    if (!shown.Add(child)) continue;
                    if (document.Topics[child].Summary is null) ordinary.Add(child);
                    else summaries.Add(child);
                }

                var shape = nodes[at].Shape;
                var lanes = new List<string>[shape.Lanes];
                for (var lane = 0; lane < lanes.Length; lane++) lanes[lane] = [];
                var sides = new Dictionary<string, MapSide>(StringComparer.Ordinal);
                if (shape.Lanes == 2)
                {
                    // The centre's sides are worked out once, by the rule
                    // the map keeps; another root shown with two sides is
                    // given sides by the same rule.
                    if (id == document.RootId) sides = mainSides ??= document.MainSides;
                    int right = 0, left = 0;
                    foreach (var child in ordinary)
                    {
                        var side = sides.TryGetValue(child, out var known)
                            ? known
                            : document.Topics[child].Side ?? (right <= left ? MapSide.Right : MapSide.Left);
                        if (side == MapSide.Right) right++;
                        else left++;
                        lanes[side == MapSide.Right ? 0 : 1].Add(child);
                    }
                }
                else
                {
                    lanes[0] = ordinary;
                }
                var place = new Dictionary<string, (int Lane, int At)>(StringComparer.Ordinal);
                for (var lane = 0; lane < lanes.Length; lane++)
                {
                    for (var index = 0; index < lanes[lane].Count; index++) place[lanes[lane][index]] = (lane, index);
                }

                // Each group's span in the lane of its first topic there. A
                // name that is not a child here, or is in another lane, is
                // let go, and a group with none left is passed over.
                (int Lane, int Low, int High)? Span(IEnumerable<string> names)
                {
                    int? lane = null;
                    int low = int.MaxValue, high = int.MinValue;
                    foreach (var name in names)
                    {
                        if (!place.TryGetValue(name, out var found)) continue;
                        lane ??= found.Lane;
                        if (found.Lane != lane) continue;
                        low = Math.Min(low, found.At);
                        high = Math.Max(high, found.At);
                    }
                    return lane is { } inLane ? (inLane, low, high) : null;
                }
                // What a group is before its summary's topic has a node.
                var groups = new List<(int Low, int High, string? Boundary, bool Titled, string? Summary)>[shape.Lanes];
                for (var lane = 0; lane < groups.Length; lane++) groups[lane] = [];
                foreach (var index in boundariesByParent.GetValueOrDefault(id) ?? [])
                {
                    var boundary = document.Boundaries[index];
                    if (Span(boundary.Topics) is not { } found || !laidBoundaries.Add(boundary.Id)) continue;
                    groups[found.Lane].Add((found.Low, found.High, boundary.Id, !boundary.Title.IsEmpty, null));
                }
                foreach (var summary in summaries)
                {
                    if (Span(document.Topics[summary].Summary ?? []) is { } found)
                    {
                        groups[found.Lane].Add((found.Low, found.High, null, false, summary));
                    }
                    else
                    {
                        // A summary of nothing that shows here stands as an
                        // ordinary topic at the end, as the map makes one
                        // with none left.
                        var left = sides.TryGetValue(summary, out var side) && side == MapSide.Left && shape.Lanes == 2;
                        lanes[left ? 1 : 0].Add(summary);
                    }
                }

                var inherited = shape.HandedDown(nodes[at].Structure);
                var made = new List<Lane>();
                for (var lane = 0; lane < lanes.Length; lane++)
                {
                    int Child(string child, int? index)
                    {
                        var own = document.Topics[child].Structure ?? inherited;
                        var node = AddNode(child, own, shape.ParentOf(index, lane), size);
                        stack.Push(node);
                        return node;
                    }
                    var result = new Lane();
                    for (var index = 0; index < lanes[lane].Count; index++) result.Members.Add(Child(lanes[lane][index], index));
                    var kept = new List<Group>();
                    for (var met = 0; met < groups[lane].Count; met++)
                    {
                        var raw = groups[lane][met];
                        kept.Add(raw.Summary is { } summary
                            ? new Group(raw.Low, raw.High, null, false, Child(summary, null), met)
                            : new Group(raw.Low, raw.High, raw.Boundary, raw.Titled, -1, met));
                    }
                    result.Groups = Nested(kept);
                    made.Add(result);
                }
                nodes[at].Lanes = made;
            }
        }

        // Up: blocks

        /// <summary>
        /// Build every node's block, children before parents. A child's
        /// node always comes after its parent's, so going backwards is
        /// enough.
        /// </summary>
        public void Build()
        {
            for (var at = nodes.Count - 1; at >= 0; at--)
            {
                var node = nodes[at];
                var context = Context(at);
                var lanes = new List<List<Piece>>();
                for (var index = 0; index < node.Lanes.Count; index++) lanes.Add(StackGroups(node.Lanes[index], node.Shape, context, index));
                IReadOnlyList<IReadOnlyList<Extent>> extents = [.. lanes.Select(lane => (IReadOnlyList<Extent>)[.. lane.Select(piece => ExtentOf(piece.Block))])];
                var arrangement = node.Shape.Arrange(node.Size, extents, context);
                var frame = arrangement.Frame;
                if (node.HasToggle)
                {
                    // The dot must lie inside the block and clear of every
                    // child block. Where it does not, the shape is asked
                    // again with the topic and its dot as one box, and the
                    // topic is put back in its place in that box. Where it
                    // does, as for an unfolded tree to a side, nothing
                    // moves.
                    // A child block may be a boundary's, whose edge the dot
                    // keeps half the padding clear of, as of a topic.
                    var block = MapRects.Of(arrangement.Size);
                    var dot = Disc(frame, node.Shape.Growth);
                    var room = dot.Grown(metrics.BoundaryPadding / 2, metrics.BoundaryPadding / 2);
                    var meets = false;
                    for (var lane = 0; lane < extents.Count && !meets; lane++)
                    {
                        for (var index = 0; index < extents[lane].Count && !meets; index++)
                        {
                            meets = Overlap(MapRects.Of(arrangement.Places[lane][index], extents[lane][index].Size), room);
                        }
                    }
                    if (!block.Contains(dot) || meets)
                    {
                        var own = MapRects.Of(node.Size);
                        var box = Rect.Union(own, Disc(own, node.Shape.Growth));
                        arrangement = node.Shape.Arrange(box.SizeOf(), extents, context);
                        frame = new Rect(arrangement.Frame.Left - box.Left, arrangement.Frame.Top - box.Top, node.Size.Width, node.Size.Height);
                    }
                }
                var parts = new List<Part>();
                for (var index = 0; index < lanes.Count; index++)
                {
                    for (var piece = 0; piece < lanes[index].Count; piece++)
                    {
                        parts.Add(new Part(lanes[index][piece].Block, arrangement.Places[index][piece], index, lanes[index][piece].Joined));
                    }
                }
                var lines = node.Shape.LinesOf(frame, extents, arrangement.Places, context);
                blocks.Add(new Block
                {
                    Size = arrangement.Size, Node = at, Frame = frame, Parts = parts, Anchor = arrangement.Anchor,
                    Bone = arrangement.Bone, Lines = lines,
                });
                node.Block = blocks.Count - 1;
            }
        }

        /// <summary>A block as the shape above it sees it.</summary>
        private Extent ExtentOf(int index)
        {
            var block = blocks[index];
            return new Extent(block.Size, block.Node is null ? null : block.Frame, block.Anchor, block.Bone);
        }

        /// <summary>
        /// A lane's pieces, each group's run made one block. The lane is
        /// read once with a stack of the groups open at each topic: a group
        /// opens at its first topic and, at its last, is closed into a
        /// block that takes its place in the group around it.
        /// </summary>
        private List<Piece> StackGroups(Lane lane, Shape shape, ShapeContext context, int index)
        {
            var open = new List<(int? Group, List<Piece> Pieces)> { (null, []) };
            var next = 0;
            for (var at = 0; at < lane.Members.Count; at++)
            {
                while (next < lane.Groups.Count && lane.Groups[next].Low == at)
                {
                    open.Add((next, []));
                    next++;
                }
                open[^1].Pieces.Add(new Piece(nodes[lane.Members[at]].Block, true));
                while (open[^1].Group is { } group && lane.Groups[group].High <= at)
                {
                    var top = open[^1];
                    open.RemoveAt(open.Count - 1);
                    var block = GroupBlock(lane.Groups[group], top.Pieces, shape, context, index);
                    open[^1].Pieces.Add(new Piece(block, true));
                }
            }
            return open[0].Pieces;
        }

        /// <summary>
        /// A group's block, added to the blocks. Its run is made as the
        /// shape makes a run of its lane; a boundary pads it, and a summary
        /// puts its bracket and its topic's block beyond it. Where the line
        /// meets the run, it meets the group.
        /// </summary>
        private int GroupBlock(Group group, List<Piece> pieces, Shape shape, ShapeContext context, int lane)
        {
            var run = shape.RunOf([.. pieces.Select(piece => ExtentOf(piece.Block))], lane, context);
            static Point? MovedBy(Point? point, Point offset) => point is { } at ? new Point(at.X + offset.X, at.Y + offset.Y) : null;
            List<Part> Parts(Point by) =>
                [.. pieces.Select((piece, at) => new Part(piece.Block, new Point(run.Places[at].X + by.X, run.Places[at].Y + by.Y), lane, piece.Joined))];
            Block block;
            if (!group.IsSummary)
            {
                var room = metrics.BoundaryPadding;
                var top = room + (group.Titled ? metrics.BoundaryTitleSpace : 0);
                block = new Block
                {
                    Size = new Size(run.Size.Width + 2 * room, run.Size.Height + top + room),
                    Parts = Parts(new Point(room, top)),
                    Boundary = (group.BoundaryId!, group.Titled),
                    Anchor = MovedBy(run.Anchor, new Point(room, top)),
                };
            }
            else
            {
                var topic = nodes[group.SummaryNode].Block;
                var summary = shape.StackingOf(lane, context).Summarize(run.Size, blocks[topic].Size, metrics);
                var parts = Parts(summary.Run);
                parts.Add(new Part(topic, summary.Topic, lane, false));
                block = new Block
                {
                    Size = summary.Size,
                    Parts = parts,
                    Brace = (nodes[group.SummaryNode].Id, summary.Brace),
                    Anchor = MovedBy(run.Anchor, summary.Run),
                };
            }
            blocks.Add(block);
            return blocks.Count - 1;
        }

        // Down again: places

        /// <summary>
        /// Give a root's block and everything in it their places, in
        /// reading order: a topic, then the blocks inside its block in the
        /// order its shape put them.
        /// </summary>
        public void Place(int root, Point origin, MapLayout layout)
        {
            if (placed.Length < nodes.Count)
            {
                placed = new Rect[nodes.Count];
                Array.Fill(placed, Rect.Empty);
            }
            var stack = new Stack<(int Block, Point Origin, int? Owner, int Lane, bool Joined)>();
            stack.Push((nodes[root].Block, origin, null, 0, false));
            while (stack.Count > 0)
            {
                var (index, at, owner, lane, joined) = stack.Pop();
                var block = blocks[index];
                var inside = owner;
                if (block.Node is { } nodeAt)
                {
                    var node = nodes[nodeAt];
                    var frame = block.Frame.Moved(at.X, at.Y);
                    placed[nodeAt] = frame;
                    layout.Frames[node.Id] = frame;
                    layout.Order.Add(node.Id);
                    layout.Growth[node.Id] = node.Shape.Growth;
                    layout.Sequence[node.Id] = node.Shape.Sequence;
                    layout.Runs[node.Id] = node.Shape.RunKind;
                    if (node.HasToggle) layout.Toggles[node.Id] = Toggle(frame, node.Shape.Growth);
                    if (owner is { } above && joined
                        && nodes[above].Shape.Line(placed[above], frame, node.Id, lane, Context(above)) is { } line)
                    {
                        layout.Lines.Add(line with { From = nodes[above].Id });
                    }
                    foreach (var own in block.Lines)
                    {
                        layout.Lines.Add(own with { From = node.Id, Points = [.. own.Points.Select(point => new Point(point.X + at.X, point.Y + at.Y))] });
                    }
                    inside = nodeAt;
                }
                else if (block.Boundary is { } boundary)
                {
                    layout.Boundaries[boundary.Id] = MapRects.Of(at, block.Size);
                    if (boundary.Titled) layout.TitledBoundaries.Add(boundary.Id);
                }
                else if (block.Brace is { } brace)
                {
                    layout.Braces[brace.Topic] = new MapBrace(
                        new Point(brace.Brace.From.X + at.X, brace.Brace.From.Y + at.Y),
                        new Point(brace.Brace.To.X + at.X, brace.Brace.To.Y + at.Y), brace.Brace.Growth);
                }
                for (var each = block.Parts.Count - 1; each >= 0; each--)
                {
                    var part = block.Parts[each];
                    stack.Push((part.Block, new Point(at.X + part.Offset.X, at.Y + part.Offset.Y), inside, part.Lane, part.Joined));
                }
            }
        }

        /// <summary>The fold dot of a topic with this frame.</summary>
        private Rect Disc(Rect frame, MapGrowth growth)
        {
            var middle = Toggle(frame, growth);
            var radius = metrics.FoldDotRadius;
            return new Rect(middle.X - radius, middle.Y - radius, 2 * radius, 2 * radius);
        }

        /// <summary>Two rectangles that share more than an edge.</summary>
        private static bool Overlap(Rect one, Rect other)
        {
            var shared = Rect.Intersect(one, other);
            return !shared.IsEmpty && shared.Width > 0 && shared.Height > 0;
        }

        /// <summary>Beyond the middle of the edge the children grow from.</summary>
        private Point Toggle(Rect frame, MapGrowth growth)
        {
            var distance = metrics.ToggleDistance;
            return growth switch
            {
                MapGrowth.Right => new Point(frame.Right + distance, frame.MidY()),
                MapGrowth.Left => new Point(frame.Left - distance, frame.MidY()),
                MapGrowth.Down => new Point(frame.MidX(), frame.Bottom + distance),
                _ => new Point(frame.MidX(), frame.Top - distance),
            };
        }

        /// <summary>Everything laid out: frames, boundaries, brackets and fold dots.</summary>
        public Rect? BoundsOf(MapLayout layout)
        {
            var bounds = Rect.Empty;
            foreach (var frame in layout.Frames.Values) bounds.Union(frame);
            foreach (var frame in layout.Boundaries.Values) bounds.Union(frame);
            foreach (var brace in layout.Braces.Values)
            {
                double x = Math.Min(brace.From.X, brace.To.X), y = Math.Min(brace.From.Y, brace.To.Y);
                double width = Math.Abs(brace.To.X - brace.From.X), height = Math.Abs(brace.To.Y - brace.From.Y);
                var reach = metrics.BracketWidth;
                switch (brace.Growth)
                {
                    case MapGrowth.Right:
                        width += reach;
                        break;
                    case MapGrowth.Left:
                        x -= reach;
                        width += reach;
                        break;
                    case MapGrowth.Down:
                        height += reach;
                        break;
                    default:
                        y -= reach;
                        height += reach;
                        break;
                }
                bounds.Union(new Rect(x, y, width, height));
            }
            var radius = metrics.FoldDotRadius;
            foreach (var point in layout.Toggles.Values) bounds.Union(new Rect(point.X - radius, point.Y - radius, 2 * radius, 2 * radius));
            return bounds.IsEmpty ? null : bounds;
        }
    }

    /// <summary>
    /// Groups that do not cut across each other, outer before inner. Of two
    /// that cut across, the one met later is widened to hold the other, for
    /// the layout only. Of two over the same run, a summary holds a
    /// boundary, so that its bracket stands outside the frame, and
    /// otherwise the one met first holds the other.
    /// </summary>
    internal static List<Group> Nested(IReadOnlyList<Group> given)
    {
        var groups = given.ToList();
        for (var later = 0; later < groups.Count; later++)
        {
            var widened = true;
            while (widened)
            {
                widened = false;
                for (var earlier = 0; earlier < later; earlier++)
                {
                    Group one = groups[earlier], other = groups[later];
                    var meet = one.Low <= other.High && one.High >= other.Low;
                    var inside = one.Low >= other.Low && one.High <= other.High;
                    var around = one.Low <= other.Low && one.High >= other.High;
                    if (!meet || inside || around) continue;
                    groups[later] = other with { Low = Math.Min(one.Low, other.Low), High = Math.Max(one.High, other.High) };
                    widened = true;
                }
            }
        }
        return
        [
            .. groups.OrderBy(group => group.Low).ThenByDescending(group => group.High)
                .ThenBy(group => group.IsSummary ? 0 : 1).ThenBy(group => group.Met),
        ];
    }
}
