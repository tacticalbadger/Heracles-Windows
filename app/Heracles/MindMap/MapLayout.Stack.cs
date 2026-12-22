namespace Heracles.MindMap;

// How a run of blocks is stacked, how a summary is put beside its run, and
// the shapes that stack: a tree to a side, the two sides of a map's centre,
// an org chart and a list. Each shape is a function from a topic's own size
// and its children's blocks to a block; the engine in MapLayout.cs makes
// the groups first and places what a shape arranges.
internal sealed partial class MapLayout
{
    internal readonly partial record struct Stacking
    {
        /// <summary>
        /// A run of blocks, one after another a gap apart: in a column
        /// aligned on the edge toward the parent, or in a row aligned on
        /// the edge toward it. Its size, and each block's top left.
        /// </summary>
        public (Size Size, List<Point> Places) Stack(IReadOnlyList<Size> sizes)
        {
            var places = new List<Point>(sizes.Count);
            double along = 0, across = 0;
            if (Away is MapGrowth.Right or MapGrowth.Left)
            {
                foreach (var size in sizes)
                {
                    if (places.Count > 0) along += Gap;
                    places.Add(new Point(0, along));
                    along += size.Height;
                    across = Math.Max(across, size.Width);
                }
                if (Away == MapGrowth.Left)
                {
                    for (var index = 0; index < places.Count; index++) places[index] = new Point(across - sizes[index].Width, places[index].Y);
                }
                return (new Size(across, along), places);
            }
            foreach (var size in sizes)
            {
                if (places.Count > 0) along += Gap;
                places.Add(new Point(along, 0));
                along += size.Width;
                across = Math.Max(across, size.Height);
            }
            if (Away == MapGrowth.Up)
            {
                for (var index = 0; index < places.Count; index++) places[index] = new Point(places[index].X, across - sizes[index].Height);
            }
            return (new Size(along, across), places);
        }

        /// <summary>
        /// A summary's block: its run, a bracket on the side away from the
        /// parent, space, and its topic's block at the middle of the run.
        /// The run keeps the block's edge toward the parent, so that it
        /// lines up with the siblings around it. Where the run and the
        /// topic's block go, and the bracket, all from the group's top left.
        /// </summary>
        public (Size Size, Point Run, Point Topic, MapBrace Brace) Summarize(Size run, Size topic, MapMetrics metrics)
        {
            var beyond = metrics.BracketWidth + metrics.BracketGap;
            if (Away is MapGrowth.Right or MapGrowth.Left)
            {
                var height = Math.Max(run.Height, topic.Height);
                var runY = (height - run.Height) / 2;
                var topicY = (height - topic.Height) / 2;
                var size = new Size(run.Width + beyond + topic.Width, height);
                if (Away == MapGrowth.Right)
                {
                    var back = run.Width;
                    return (size, new Point(0, runY), new Point(back + beyond, topicY),
                        new MapBrace(new Point(back, runY), new Point(back, runY + run.Height), MapGrowth.Right));
                }
                var edge = topic.Width + beyond;
                return (size, new Point(edge, runY), new Point(0, topicY),
                    new MapBrace(new Point(edge, runY), new Point(edge, runY + run.Height), MapGrowth.Left));
            }
            var width = Math.Max(run.Width, topic.Width);
            var runX = (width - run.Width) / 2;
            var topicX = (width - topic.Width) / 2;
            var whole = new Size(width, run.Height + beyond + topic.Height);
            if (Away == MapGrowth.Down)
            {
                var back = run.Height;
                return (whole, new Point(runX, 0), new Point(topicX, back + beyond),
                    new MapBrace(new Point(runX, back), new Point(runX + run.Width, back), MapGrowth.Down));
            }
            var foot = topic.Height + beyond;
            return (whole, new Point(runX, foot), new Point(topicX, 0),
                new MapBrace(new Point(runX, foot), new Point(runX + run.Width, foot), MapGrowth.Up));
        }
    }

    private static IReadOnlyList<Size> Sizes(IReadOnlyList<IReadOnlyList<Extent>> lanes, int lane) =>
        lanes.Count > lane ? [.. lanes[lane].Select(piece => piece.Size)] : [];

    /// <summary>A block that is the topic alone.</summary>
    private static Arrangement Alone(Size own) => new(own, MapRects.Of(own), [[]]);

    /// <summary>
    /// The line that leaves the side of a parent growing right or left and
    /// reaches the near side of the child, always a curve. It bends inside
    /// the gap, from the middle of the parent's facing edge to the turn, at
    /// the far side of the gap level with the child, and then runs level to
    /// the child's leading edge. The gap lies outside every block, and the
    /// level run lies at the child's middle height, which only the child's
    /// own block and a boundary's padding share: so a line to a child
    /// inside a boundary, or to an org chart whose row sticks out toward
    /// the parent, crosses nothing.
    /// </summary>
    private static MapLine SideLine(Rect parent, Rect child, string id, MapGrowth growth, ShapeContext context)
    {
        var left = growth == MapGrowth.Left;
        var gap = context.IsCentre ? context.Metrics.CentreGap : context.Metrics.ChildGap;
        var start = new Point(left ? parent.Left : parent.Right, parent.MidY());
        var end = new Point(left ? child.Right : child.Left, child.MidY());
        var turn = new Point(left ? start.X - gap : start.X + gap, end.Y);
        return new MapLine(id, MapLineKind.Curve, [start, turn, end], growth);
    }

    /// <summary>
    /// Children in a column beside the topic, which stands at the middle of
    /// the column's height: 40 off and 10 apart, or for the centre's main
    /// topics 56 off and 18 apart. Growing left is growing right mirrored.
    /// </summary>
    internal sealed class SideTreeShape(Direction direction) : Shape
    {
        public override MapGrowth Growth => GrowthOf(direction);

        public override MapGrowth Sequence => MapGrowth.Down;

        public override MapRun RunKind => MapRun.Column;

        public override Direction DirectionOf(int lane) => direction;

        public override Stacking StackingOf(int lane, ShapeContext context) =>
            new(context.IsCentre ? context.Metrics.MainTopicGap : context.Metrics.SiblingGap, Growth);

        public override Arrangement Arrange(Size own, IReadOnlyList<IReadOnlyList<Extent>> lanes, ShapeContext context)
        {
            var column = StackingOf(0, context).Stack(Sizes(lanes, 0));
            if (column.Places.Count == 0) return Alone(own);
            var gap = context.IsCentre ? context.Metrics.CentreGap : context.Metrics.ChildGap;
            var height = Math.Max(own.Height, column.Size.Height);
            var width = own.Width + gap + column.Size.Width;
            var topicY = (height - own.Height) / 2;
            var columnY = (height - column.Size.Height) / 2;
            var topicX = Growth == MapGrowth.Left ? width - own.Width : 0;
            var columnX = Growth == MapGrowth.Left ? 0 : own.Width + gap;
            List<Point> places = [.. column.Places.Select(place => new Point(place.X + columnX, place.Y + columnY))];
            return new Arrangement(new Size(width, height), MapRects.Of(new Point(topicX, topicY), own), [places]);
        }

        public override MapLine? Line(Rect parent, Rect child, string id, int lane, ShapeContext context) =>
            SideLine(parent, child, id, Growth, context);
    }

    /// <summary>
    /// The root shown as a map: its children with the right side in a
    /// column to its right and the others in a column to its left, each
    /// side as a tree to that side, and the topic at the middle of the
    /// taller column.
    /// </summary>
    internal sealed class TwoSidedShape : Shape
    {
        public override MapGrowth Growth => MapGrowth.Right;

        public override MapGrowth Sequence => MapGrowth.Down;

        public override MapRun RunKind => MapRun.Column;

        public override int Lanes => 2;

        public override Direction DirectionOf(int lane) => lane == 0 ? Direction.Right : Direction.Left;

        public override Stacking StackingOf(int lane, ShapeContext context) => new SideTreeShape(DirectionOf(lane)).StackingOf(0, context);

        public override Arrangement Arrange(Size own, IReadOnlyList<IReadOnlyList<Extent>> lanes, ShapeContext context)
        {
            var right = StackingOf(0, context).Stack(Sizes(lanes, 0));
            var left = StackingOf(1, context).Stack(Sizes(lanes, 1));
            var gap = context.IsCentre ? context.Metrics.CentreGap : context.Metrics.ChildGap;
            var rightGap = right.Places.Count == 0 ? 0 : gap;
            var leftGap = left.Places.Count == 0 ? 0 : gap;
            var height = Math.Max(own.Height, Math.Max(right.Size.Height, left.Size.Height));
            var topicX = left.Size.Width + leftGap;
            var rightX = topicX + own.Width + rightGap;
            var rightY = (height - right.Size.Height) / 2;
            var leftY = (height - left.Size.Height) / 2;
            List<Point> rights = [.. right.Places.Select(place => new Point(place.X + rightX, place.Y + rightY))];
            List<Point> lefts = [.. left.Places.Select(place => new Point(place.X, place.Y + leftY))];
            return new Arrangement(
                new Size(rightX + right.Size.Width, height), MapRects.Of(new Point(topicX, (height - own.Height) / 2), own), [rights, lefts]);
        }

        public override MapLine? Line(Rect parent, Rect child, string id, int lane, ShapeContext context) =>
            SideLine(parent, child, id, GrowthOf(DirectionOf(lane)), context);
    }

    /// <summary>
    /// Children in a row 40 below the topic, 16 apart, the topic over the
    /// middle of the row. Lines go down from the topic, across halfway
    /// between the two levels, and down to each child.
    /// </summary>
    /// <param name="direction">
    /// The way the children carry on, right or left, for a shape of their
    /// own that grows to a side.
    /// </param>
    internal sealed class OrgChartShape(Direction direction) : Shape
    {
        public override MapGrowth Growth => MapGrowth.Down;

        public override MapGrowth Sequence => MapGrowth.Right;

        public override MapRun RunKind => MapRun.Row;

        public override Direction DirectionOf(int lane) => direction;

        public override Stacking StackingOf(int lane, ShapeContext context) => new(context.Metrics.OrgSiblingGap, MapGrowth.Down);

        public override Arrangement Arrange(Size own, IReadOnlyList<IReadOnlyList<Extent>> lanes, ShapeContext context)
        {
            var row = StackingOf(0, context).Stack(Sizes(lanes, 0));
            if (row.Places.Count == 0) return Alone(own);
            var width = Math.Max(own.Width, row.Size.Width);
            var rowX = (width - row.Size.Width) / 2;
            var rowY = own.Height + context.Metrics.OrgLevelGap;
            List<Point> places = [.. row.Places.Select(place => new Point(place.X + rowX, place.Y + rowY))];
            return new Arrangement(new Size(width, rowY + row.Size.Height), MapRects.Of(new Point((width - own.Width) / 2, 0), own), [places]);
        }

        public override MapLine? Line(Rect parent, Rect child, string id, int lane, ShapeContext context)
        {
            var across = parent.Bottom + context.Metrics.OrgLevelGap / 2;
            return new MapLine(
                id, MapLineKind.Elbow,
                [
                    new Point(parent.MidX(), parent.Bottom), new Point(parent.MidX(), across),
                    new Point(child.MidX(), across), new Point(child.MidX(), child.Top),
                ],
                MapGrowth.Down);
        }
    }

    /// <summary>
    /// Children in a column under the topic, indented 22 from its leading
    /// edge and 6 apart. Lines go down from half the indent inside the
    /// leading edge and across to each child. Under a topic growing left
    /// the leading edge is the right one.
    ///
    /// A list that grows up, a timeline's above its line, is the same
    /// turned over top to bottom and not end to end: its rows are stacked
    /// above the topic in their order, the last nearest it, its lines go up
    /// from the topic's top edge, and its rows' lists grow up too. On a
    /// timeline's line the topic's fold dot is above or below it, the way
    /// the list grows, since it cannot sit on the line, and the list stands
    /// 14 beyond the fold dot, not 6 from the topic: 34 from the topic.
    /// </summary>
    /// <param name="vertical">
    /// Up for a list that grows up, down for one hung below a timeline's
    /// line, whose fold dot is below its topic, and null for every other
    /// list, whose dot is beside its topic.
    /// </param>
    /// <param name="onLine">On a timeline's line.</param>
    internal sealed class ListShape(Direction direction, MapGrowth? vertical = null, bool onLine = false) : Shape
    {
        private bool Rises => vertical == MapGrowth.Up;

        public override MapGrowth Growth => vertical ?? GrowthOf(direction);

        public override MapGrowth Sequence => MapGrowth.Down;

        public override MapRun RunKind => MapRun.List;

        public override Direction DirectionOf(int lane) => direction;

        public override Parent ParentOf(int? index, int lane) => Rises ? Parent.Rising(direction) : Parent.Side(direction);

        public override Stacking StackingOf(int lane, ShapeContext context) => new(context.Metrics.ListRowGap, GrowthOf(direction));

        public override Arrangement Arrange(Size own, IReadOnlyList<IReadOnlyList<Extent>> lanes, ShapeContext context)
        {
            var column = StackingOf(0, context).Stack(Sizes(lanes, 0));
            if (column.Places.Count == 0) return Alone(own);
            var indent = context.Metrics.ListIndent;
            // On a timeline's line, the topic's size holds the fold dot's
            // room when the topic has one, so the list stands 14 beyond the
            // fold dot.
            var gap = onLine ? context.Metrics.TimelineListGap : context.Metrics.ListRowGap;
            var width = Math.Max(own.Width, indent + column.Size.Width);
            var topicY = Rises ? column.Size.Height + gap : 0;
            var columnY = Rises ? 0 : own.Height + gap;
            var topicX = direction == Direction.Left ? width - own.Width : 0;
            var columnX = direction == Direction.Left ? width - indent - column.Size.Width : indent;
            List<Point> places = [.. column.Places.Select(place => new Point(place.X + columnX, place.Y + columnY))];
            return new Arrangement(new Size(width, own.Height + gap + column.Size.Height), MapRects.Of(new Point(topicX, topicY), own), [places]);
        }

        public override MapLine? Line(Rect parent, Rect child, string id, int lane, ShapeContext context)
        {
            // Half the indent in, or the middle of a topic narrower than
            // the indent, so that the line always leaves the topic itself.
            var inset = Math.Min(context.Metrics.ListIndent / 2, parent.Width / 2);
            var x = direction == Direction.Left ? parent.Right - inset : parent.Left + inset;
            var end = direction == Direction.Left ? child.Right : child.Left;
            var edge = Rises ? parent.Top : parent.Bottom;
            return new MapLine(
                id, MapLineKind.Elbow, [new Point(x, edge), new Point(x, child.MidY()), new Point(end, child.MidY())],
                Rises ? MapGrowth.Up : MapGrowth.Down);
        }
    }
}
