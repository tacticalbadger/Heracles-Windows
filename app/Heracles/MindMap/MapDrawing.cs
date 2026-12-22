using System.Windows.Media;
using Heracles.Editor;
using Heracles.Emojis;
using Heracles.Whiteboard;

namespace Heracles.MindMap;

/// <summary>
/// One drawing of a map, from its layout.
///
/// In this order: boundaries, lines, braces, topics, relationships; and
/// then, in a drawing of their own that lies over that one in a pane, the
/// fold dots and what shows the selection and what the mouse is doing.
///
/// The pane's drawing takes the controller's layout, boxes, selection and
/// view as they are. A drawing to write out is given a layout and boxes of
/// its own and none of the pane's state, so that the pane is not touched.
///
/// The Mac draws only what meets the rectangle that needs it. Here the
/// window keeps what was drawn and moves it about by itself, so a map is
/// drawn whole when it changes and not at all when it is only moved; what
/// changes with the pointer is the second drawing, which is small.
/// </summary>
internal sealed class MapDrawing
{
    private readonly MindMapController controller;
    private readonly bool isExporting;
    private readonly MindMapDocument document;
    private readonly MapLayout layout;
    private readonly MapLook look;
    private readonly double zoom;
    private readonly MapColours colours;

    /// <summary>Each topic's box, when the layout is not the controller's own.</summary>
    private readonly IReadOnlyDictionary<string, TopicBox>? boxes;

    /// <summary>
    /// What shows as selected, and the title the text box shows: nothing
    /// when the map is being written out.
    /// </summary>
    private readonly IReadOnlySet<string> selection;
    private readonly string? typing;

    public static readonly EditorFont WordsFont = new(EditorTheme.Prose, 11, FontWeights.Normal);
    public static readonly EditorFont BoundaryTitleFont = new(EditorTheme.Prose, 11, FontWeights.SemiBold);
    private static readonly EditorFont CountFont = new(EditorTheme.Prose, 9, FontWeights.SemiBold);
    private static readonly FontFamily Icons = new("Segoe Fluent Icons, Segoe MDL2 Assets");

    /// <summary>The signs a topic shows for its note and its link: glyphs of the system's icon font.</summary>
    public const string NoteGlyph = "\uE70B";
    public const string LinkGlyph = "\uE71B";

    /// <summary>The map as the pane shows it.</summary>
    public MapDrawing(MindMapController controller)
    {
        this.controller = controller;
        document = controller.Document;
        layout = controller.Layout;
        look = MapLook.Named(document.Look);
        zoom = controller.Zoom;
        colours = controller.Colours;
        selection = controller.Selection;
        typing = controller.Typing;
    }

    /// <summary>
    /// The map as a layout lays it out, to be written out: at its true
    /// size, with nothing selected and every title drawn from the document.
    /// </summary>
    public MapDrawing(MindMapController controller, MapLayout layout, IReadOnlyDictionary<string, TopicBox> boxes, MapColours colours)
    {
        this.controller = controller;
        this.layout = layout;
        this.boxes = boxes;
        this.colours = colours;
        isExporting = true;
        document = controller.Document;
        look = MapLook.Named(document.Look);
        zoom = 1;
        selection = new HashSet<string>();
    }

    private TopicBox? BoxOf(string id) => boxes is not null ? boxes.GetValueOrDefault(id) : controller.BoxOf(id);

    private static Brush B(Color colour, double opacity = 1) => MapColours.Brush(colour, opacity);

    private static Pen Line(Color colour, double width, double opacity = 1, bool round = true, DashStyle? dashes = null)
    {
        var pen = new Pen(B(colour, opacity), width);
        if (round)
        {
            pen.StartLineCap = pen.EndLineCap = PenLineCap.Round;
            pen.LineJoin = PenLineJoin.Round;
        }
        if (dashes is not null) pen.DashStyle = dashes;
        pen.Freeze();
        return pen;
    }

    /// <summary>The map itself: everything but what shows the selection and the mouse.</summary>
    public void DrawMap(DrawingContext context)
    {
        if (!layout.IsOutline) DrawBoundaries(context);
        DrawRule(context);
        DrawLines(context);
        DrawBraces(context);
        foreach (var id in layout.Order)
        {
            if (layout.Frames.TryGetValue(id, out var frame) && document.Topics.TryGetValue(id, out var topic) && BoxOf(id) is { } box)
            {
                DrawTopic(context, topic, frame, box);
            }
        }
        if (!layout.IsOutline) DrawRelations(context);
        if (!isExporting) DrawFoldedCounts(context);
    }

    /// <summary>What lies over the map in a pane: the selection, and what the mouse is doing.</summary>
    public void DrawOverlay(DrawingContext context)
    {
        if (isExporting) return;
        DrawSelectedGroups(context);
        DrawRings(context);
        DrawSelection(context);
        DrawDrop(context);
        DrawSelectionBox(context);
        DrawRelationshipLine(context);
    }

    /// <summary>
    /// A topic's colour: its own or its branch's, grey with none, and the
    /// text's in Ink.
    /// </summary>
    private Color ColourOf(string id)
    {
        if (!look.UsesColor) return colours.Label;
        return colours.Of(document.ColorOf(id) ?? BoardColor.Gray);
    }

    private TopicLevel LevelOf(string id) => TopicMeasurer.LevelOf(id, document, layout.IsOutline);

    // Boundaries

    private void DrawBoundaries(DrawingContext context)
    {
        foreach (var boundary in document.Boundaries)
        {
            if (!layout.Boundaries.TryGetValue(boundary.Id, out var rect)) continue;
            var colour = look.UsesColor ? colours.Of(boundary.Color) : colours.Label;
            context.DrawRoundedRectangle(B(colour, 0.08), Line(colour, 1, 0.5), rect.Grown(-0.5, -0.5), 10, 10);
            var title = MindMapDocument.PlainText(boundary.Title);
            // A title being typed is the text box's to show.
            if (title.Length == 0 || typing == boundary.Id) continue;
            var padding = MapMetrics.Standard.BoundaryPadding;
            var words = TopicTitle.Plain(title, BoundaryTitleFont, B(colours.Secondary));
            words.OneLine(Math.Max(rect.Width - 2 * padding, 1));
            var height = MapLook.LineHeight(BoundaryTitleFont);
            words.Draw(context, new Point(rect.Left + padding, rect.Top + (MapMetrics.Standard.BoundaryTitleSpace + padding - height) / 2));
        }
    }

    // The outline's rule

    /// <summary>A hairline above the outline's floating topics, across the outline.</summary>
    private void DrawRule(DrawingContext context)
    {
        if (!layout.IsOutline || layout.Rule is not { } y || layout.OutlineWidth is not { } width) return;
        context.DrawRectangle(B(colours.Separator), null, new Rect(0, y - 0.5, Math.Max(width, 0), 1));
    }

    // Lines

    /// <summary>
    /// A line is drawn in the colour of the topic it reaches, and a line
    /// that reaches none in the colour of the topic it leaves. A line with
    /// square corners shares its first runs with its siblings' lines, so
    /// those are drawn in the colour of the topic it leaves and only its
    /// last run in the colour of the topic it reaches: an org chart's trunk
    /// and bus are one colour, and each drop its own.
    /// </summary>
    private void DrawLines(DrawingContext context)
    {
        foreach (var line in layout.Lines)
        {
            if (line.Points.Length < 2) continue;
            var leaving = line.From is { } from ? ColourOf(from) : look.UsesColor ? colours.Of(BoardColor.Gray) : colours.Label;
            var (trunk, reach) = PathsOf(line, look);
            if (trunk is not null) context.DrawGeometry(null, Line(leaving, look.LineWidth), trunk);
            context.DrawGeometry(null, Line(line.Topic is { } topic ? ColourOf(topic) : leaving, look.LineWidth), reach);
        }
    }

    private static Geometry Run(IReadOnlyList<Point> corners)
    {
        var path = new StreamGeometry();
        using (var draw = path.Open())
        {
            draw.BeginFigure(corners[0], isFilled: false, isClosed: false);
            for (var at = 1; at < corners.Count; at++) draw.LineTo(corners[at], isStroked: true, isSmoothJoin: true);
        }
        path.Freeze();
        return path;
    }

    /// <summary>
    /// A curve is a cubic from its start to its turn, its controls at the
    /// middle between them level with each, and then a straight run to its
    /// end; in a look with square lines, the same three points joined by
    /// square corners through the same middle. An elbow's points are its
    /// corners, a straight line's its ends.
    ///
    /// The trunk is what a line with square corners shares with its
    /// siblings' lines, null for one without; the reach is the rest.
    /// </summary>
    internal static (Geometry? Trunk, Geometry Reach) PathsOf(MapLine line, MapLook look)
    {
        var points = line.Points;
        switch (line.Kind)
        {
            case MapLineKind.Straight:
                return (null, Run(points));
            case MapLineKind.Elbow:
                return points.Length > 2 ? (Run([.. points.Take(points.Length - 1)]), Run([points[^2], points[^1]])) : (null, Run(points));
        }
        Point start = points[0], turn = points[1];
        Point? end = points.Length > 2 && points[2] != turn ? points[2] : null;
        var vertical = line.Growth is MapGrowth.Down or MapGrowth.Up;
        var middle = vertical ? (start.Y + turn.Y) / 2 : (start.X + turn.X) / 2;
        var one = vertical ? new Point(start.X, middle) : new Point(middle, start.Y);
        var two = vertical ? new Point(turn.X, middle) : new Point(middle, turn.Y);
        if (look.Lines == MapLineKind.Elbow)
        {
            return (Run([start, one, two]), Run(end is { } last ? [two, turn, last] : [two, turn]));
        }
        var reach = new StreamGeometry();
        using (var draw = reach.Open())
        {
            draw.BeginFigure(start, isFilled: false, isClosed: false);
            draw.BezierTo(one, two, turn, isStroked: true, isSmoothJoin: true);
            if (end is { } last) draw.LineTo(last, isStroked: true, isSmoothJoin: true);
        }
        reach.Freeze();
        return (null, reach);
    }

    // Braces

    private void DrawBraces(DrawingContext context)
    {
        var width = MapMetrics.Standard.BracketWidth;
        foreach (var (id, brace) in layout.Braces)
        {
            var way = brace.Growth switch
            {
                MapGrowth.Right => new Vector(1, 0),
                MapGrowth.Left => new Vector(-1, 0),
                MapGrowth.Down => new Vector(0, 1),
                _ => new Vector(0, -1),
            };
            var middle = new Point((brace.From.X + brace.To.X) / 2, (brace.From.Y + brace.To.Y) / 2);
            // Its back along the run, a half of its width out, and a point
            // at its middle the whole width out.
            var path = new StreamGeometry();
            using (var draw = path.Open())
            {
                draw.BeginFigure(brace.From, isFilled: false, isClosed: false);
                draw.LineTo(brace.From + way * (width / 2), true, true);
                draw.LineTo(middle + way * (width / 2), true, true);
                draw.LineTo(middle + way * width, true, true);
                draw.BeginFigure(middle + way * (width / 2), isFilled: false, isClosed: false);
                draw.LineTo(brace.To + way * (width / 2), true, true);
                draw.LineTo(brace.To, true, true);
            }
            path.Freeze();
            context.DrawGeometry(null, Line(ColourOf(id), 1.5), path);
        }
    }

    // Topics

    /// <summary>What a topic's fill is, and the colour its title reads in on it: null for the text's own.</summary>
    internal static (Color? Fill, Color? Ink) FillOf(TopicStyle style, TopicLevel level, MapLook look, Color colour, MapColours colours)
    {
        // What is behind a topic hides what passes behind it, a timeline's
        // line for one, without boxing in a topic that has no box: text on
        // a line paints nothing, a box the paper, and a wash is made
        // opaque, the paper with the colour laid over it.
        switch (style.Fill)
        {
            case TopicFill.None:
                return (style.Edge == TopicEdge.Box ? colours.Paper : null, null);
            case TopicFill.Wash:
                return (MapColours.Blend(colours.Paper, colour, 0.16), null);
            case TopicFill.Pale:
                return (MapColours.Blend(colours.Paper, colour, 0.10), null);
            default:
                var fill = level == TopicLevel.Centre && look.UsesColor ? MapColours.Accent : colour;
                return (fill, MapColours.TextOn(fill));
        }
    }

    private void DrawTopic(DrawingContext context, MapTopic topic, Rect frame, TopicBox box)
    {
        var id = topic.Id;
        var level = LevelOf(id);
        var style = look.StyleFor(level);
        var colour = ColourOf(id);
        var (fill, ink) = FillOf(style, level, look, colour, colours);
        if (fill is { } paint) context.DrawRoundedRectangle(B(paint), null, frame, style.Corner, style.Corner);
        switch (style.Edge)
        {
            case TopicEdge.Box:
                var corner = Math.Max(style.Corner - 0.75, 0);
                context.DrawRoundedRectangle(null, Line(colour, 1.5), frame.Grown(-0.75, -0.75), corner, corner);
                break;
            case TopicEdge.Underline:
                var y = frame.Bottom - look.LineWidth / 2;
                context.DrawLine(Line(colour, look.LineWidth), new Point(frame.Left, y), new Point(frame.Right, y));
                break;
        }

        Rect Placed(Rect rect) => rect.Moved(frame.Left, frame.Top);
        var quiet = ink is { } onFill ? B(onFill, 0.85) : B(colours.Secondary);

        if (box.Picture is { } picture) DrawPicture(context, topic, Placed(picture));
        if (box.Checkbox is { } checkbox) DrawCheckbox(context, topic.Check == MapCheck.Done, Placed(checkbox), ink);
        for (var at = 0; at < Math.Min(topic.Markers.Length, box.Markers.Length); at++) DrawMarker(context, topic.Markers[at], Placed(box.Markers[at]));

        var text = Placed(box.Text);
        // Find's mark, behind the words, and stronger on the one gone to.
        if (!isExporting && controller.FindWash(id) is { } wash)
        {
            context.DrawRoundedRectangle(B(colours.Of(BoardColor.Yellow), wash), null, text.Grown(3, 1), 3, 3);
        }
        if (box.SummaryTag is { } tag)
        {
            var word = TopicTitle.Plain(TopicMeasurer.SummaryWord, style.Font, B(colours.Secondary));
            var place = Placed(tag);
            word.Draw(context, new Point(place.Left, place.Top + (place.Height - MapLook.LineHeight(style.Font)) / 2));
        }
        if (typing == id)
        {
            // The text box over it shows the title being typed.
        }
        else if (!isExporting && MindMapController.DrawsAsBar(style.Font.Size, zoom))
        {
            var height = text.Height / 3;
            context.DrawRectangle(B(colours.Tertiary), null, new Rect(text.Left, text.MidY() - height / 2, text.Width, height));
        }
        else
        {
            var white = ink == Colors.White;
            var title = controller.Measurer.Title(
                topic, level, document.Look, id == document.RootId, ink is null ? TitleInk.Plain : white ? TitleInk.White : TitleInk.Black,
                controller.WidestOf(id, layout));
            title.Draw(context, text.TopLeft);
        }
        if (box.NoteSign is { } noteSign) DrawSign(context, NoteGlyph, Placed(noteSign), quiet);
        if (box.LinkSign is { } linkSign) DrawSign(context, LinkGlyph, Placed(linkSign), quiet);
        for (var at = 0; at < Math.Min(topic.Labels.Length, box.Labels.Length); at++) DrawLabel(context, topic.Labels[at], Placed(box.Labels[at]), ink);
    }

    private void DrawPicture(DrawingContext context, MapTopic topic, Rect rect)
    {
        if (controller.PictureOf(topic) is { } image) context.DrawImage(image, rect);
        // A grey stand-in until it comes.
        else context.DrawRoundedRectangle(B(colours.Of(BoardColor.Gray), 0.25), null, rect, 4, 4);
    }

    /// <summary>
    /// The ink is the text's colour on a solid fill, which the edge
    /// follows. In a look with no colour (Ink) a ticked box is the text's
    /// colour, with the tick in the paper's.
    /// </summary>
    private void DrawCheckbox(DrawingContext context, bool done, Rect rect, Color? ink)
    {
        var square = rect.Grown(-0.75, -0.75);
        if (!done)
        {
            context.DrawRoundedRectangle(null, ink is { } onFill ? Line(onFill, 1.2, 0.85) : Line(colours.Secondary, 1.2), square, 3.5, 3.5);
            return;
        }
        var fill = look.UsesColor ? MapColours.Accent : colours.Label;
        context.DrawRoundedRectangle(B(fill), ink is { } edge ? Line(edge, 1.2) : null, square, 3.5, 3.5);
        var tick = Run(
        [
            new Point(rect.Left + rect.Width * 0.26, rect.Top + rect.Height * 0.52),
            new Point(rect.Left + rect.Width * 0.43, rect.Top + rect.Height * 0.70),
            new Point(rect.Left + rect.Width * 0.75, rect.Top + rect.Height * 0.32),
        ]);
        context.DrawGeometry(null, Line(look.UsesColor ? Colors.White : colours.Paper, 1.8), tick);
    }

    private void DrawMarker(DrawingContext context, string marker, Rect rect)
    {
        if (EmojiGlyphs.Picture(marker) is { } picture)
        {
            // As large as fits its square, keeping its own shape.
            var side = rect.Height * 0.9;
            var width = picture.Height > 0 ? side * picture.Width / picture.Height : side;
            context.DrawImage(picture, new Rect(rect.MidX() - width / 2, rect.MidY() - side / 2, width, side));
            return;
        }
        // Something that is no emoji this PC draws: its letters.
        var font = new EditorFont(EditorTheme.Prose, rect.Height * 0.7, FontWeights.Normal);
        var words = TopicTitle.Plain(marker, font, B(colours.Label));
        words.Draw(context, new Point(rect.MidX() - words.NaturalWidth / 2, rect.MidY() - MapLook.LineHeight(font) / 2));
    }

    /// <summary>A glyph of the system's icon font, in a colour, as large as fits the rectangle.</summary>
    private static void DrawSign(DrawingContext context, string glyph, Rect rect, Brush colour)
    {
        var sign = new FormattedText(
            glyph, System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
            new Typeface(Icons, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal), rect.Height, colour, TopicTitle.PixelsPerDip);
        context.DrawText(sign, new Point(rect.MidX() - sign.Width / 2, rect.MidY() - sign.Height / 2));
    }

    private void DrawLabel(DrawingContext context, string label, Rect rect, Color? ink)
    {
        context.DrawRoundedRectangle(B(colours.Quaternary), null, rect, rect.Height / 2, rect.Height / 2);
        var padding = TopicMeasurer.LabelPadding;
        var words = TopicTitle.Plain(label, TopicMeasurer.LabelFont, B(ink ?? colours.Label));
        words.OneLine(Math.Max(rect.Width - 2 * padding.Width, 1));
        words.Draw(context, new Point(rect.Left + padding.Width, rect.Top + padding.Height));
    }

    // Relationships

    private static Geometry CurvePath(MapCurve curve)
    {
        var path = new StreamGeometry();
        using (var draw = path.Open())
        {
            draw.BeginFigure(curve.Start, isFilled: false, isClosed: false);
            draw.BezierTo(curve.Control1, curve.Control2, curve.End, isStroked: true, isSmoothJoin: true);
        }
        path.Freeze();
        return path;
    }

    private static readonly DashStyle Dashes = MakeDashes(6 / 1.5, 4 / 1.5);

    private static DashStyle MakeDashes(double on, double off)
    {
        var style = new DashStyle([on, off], 0);
        style.Freeze();
        return style;
    }

    private void DrawRelation(DrawingContext context, MapCurve curve, Color colour)
    {
        // A dash is counted in widths of the line.
        var pen = Line(colour, 1.5, round: false, dashes: Dashes);
        context.DrawGeometry(null, pen, CurvePath(curve));
        context.DrawGeometry(B(colour), null, BoardArrowView.Head(curve.End, curve.Control2 == curve.End ? curve.Start : curve.Control2));
    }

    private void DrawRelations(DrawingContext context)
    {
        foreach (var relation in document.Relations)
        {
            // The way the layout chose, which the hit test and the words use too.
            if (layout.CurveOf(relation) is not { } curve) continue;
            DrawRelation(context, curve, colours.Secondary);
            if (typing == relation.Id && controller.TitleRect(relation.Id) is { } rect)
            {
                // The words being typed are the text box's, on paper that
                // hides the line under them.
                context.DrawRoundedRectangle(B(colours.Paper), null, rect.Grown(4, 1), 4, 4);
                continue;
            }
            // Where they cover no topic, if there is such a place: worked
            // out with the layout.
            var title = MindMapDocument.PlainText(relation.Title);
            if (title.Length == 0 || !layout.Words.TryGetValue(relation.Id, out var placed)) continue;
            var patch = placed.Box.Grown(4, 1);
            context.DrawRoundedRectangle(B(colours.Paper), null, patch, 4, 4);
            TopicTitle.Plain(title, WordsFont, B(colours.Secondary)).Draw(context, new Point(patch.Left + 4, patch.Top + 1));
        }
    }

    // The screen's own

    /// <summary>A folded topic's dot holds the count of what it hides.</summary>
    private void DrawFoldedCounts(DrawingContext context)
    {
        var radius = MapMetrics.Standard.FoldDotRadius;
        foreach (var (id, point) in layout.Toggles)
        {
            if (document.Topics.GetValueOrDefault(id) is not { Folded: true }) continue;
            var colour = ColourOf(id);
            var count = document.DescendantsOf(id).Count;
            var words = TopicTitle.Plain(count > 99 ? "99+" : count.ToString(System.Globalization.CultureInfo.InvariantCulture), CountFont, B(MapColours.TextOn(colour)));
            var wide = words.NaturalWidth;
            var width = Math.Max(2 * radius, wide + 6);
            context.DrawRoundedRectangle(B(colour), null, new Rect(point.X - width / 2, point.Y - radius, width, 2 * radius), radius, radius);
            words.Draw(context, new Point(point.X - wide / 2, point.Y - MapLook.LineHeight(CountFont) / 2));
        }
    }

    /// <summary>
    /// An unfolded topic's dot is a small ring, shown only while the
    /// pointer is over its topic or the topic is selected.
    /// </summary>
    private void DrawRings(DrawingContext context)
    {
        foreach (var (id, point) in layout.Toggles)
        {
            if (document.Topics.GetValueOrDefault(id) is not { Folded: false }) continue;
            if (controller.Hovered != id && !selection.Contains(id)) continue;
            context.DrawEllipse(B(colours.Paper), Line(ColourOf(id), 1.5), point, 4, 4);
        }
    }

    /// <summary>A boundary or a relationship that is selected, in the accent colour over its own.</summary>
    private void DrawSelectedGroups(DrawingContext context)
    {
        if (layout.IsOutline) return;
        var accent = MapColours.Accent;
        foreach (var boundary in document.Boundaries)
        {
            if (selection.Contains(boundary.Id) && layout.Boundaries.TryGetValue(boundary.Id, out var rect))
            {
                context.DrawRoundedRectangle(null, Line(accent, 2), rect.Grown(-0.5, -0.5), 10, 10);
            }
        }
        foreach (var relation in document.Relations)
        {
            if (selection.Contains(relation.Id) && layout.CurveOf(relation) is { } curve) DrawRelation(context, curve, accent);
        }
    }

    /// <summary>
    /// An accent outline round each selected topic, and for the one topic
    /// selected alone, when the map can be changed, the plus that adds a
    /// child, beyond its fold dot on the side its children grow.
    /// </summary>
    private void DrawSelection(DrawingContext context)
    {
        var accent = MapColours.Accent;
        foreach (var id in selection)
        {
            if (!layout.Frames.TryGetValue(id, out var frame)) continue;
            var corner = look.StyleFor(LevelOf(id)).Corner + 3;
            context.DrawRoundedRectangle(null, Line(accent, 2), frame.Grown(3, 3), corner, corner);
        }
        if (controller.PlusPoint is not { } middle) return;
        var radius = MapMetrics.Standard.PlusRadius;
        context.DrawEllipse(B(accent), null, middle, radius, radius);
        var cross = Line(Colors.White, 1.5);
        context.DrawLine(cross, new Point(middle.X - 4, middle.Y), new Point(middle.X + 4, middle.Y));
        context.DrawLine(cross, new Point(middle.X, middle.Y - 4), new Point(middle.X, middle.Y + 4));
    }

    // What the mouse is doing

    /// <summary>
    /// A measure on the screen, as so much of the map: what the mouse shows
    /// reads the same however near the map is.
    /// </summary>
    private double OnScreen(double points) => points / Math.Max(zoom, 0.01);

    /// <summary>
    /// Where a branch being dragged will land: an outline round the topic
    /// it would go under, a line at the gap it would go into, or a ghost of
    /// it floating.
    /// </summary>
    private void DrawDrop(DrawingContext context)
    {
        var accent = MapColours.Accent;
        switch (controller.Drop?.Mark)
        {
            case MapDropMark.Onto(var id):
                if (!layout.Frames.TryGetValue(id, out var frame)) return;
                var corner = look.StyleFor(LevelOf(id)).Corner + 5;
                context.DrawRoundedRectangle(B(accent, 0.12), Line(accent, OnScreen(2.5)), frame.Grown(5, 5), corner, corner);
                break;
            case MapDropMark.Gap(var one, var two):
                context.DrawLine(Line(accent, OnScreen(3)), one, two);
                // A dot where the branch would meet its line.
                context.DrawEllipse(B(accent), null, one, OnScreen(4), OnScreen(4));
                break;
            case MapDropMark.Float(var rect):
                context.DrawRoundedRectangle(B(accent, 0.10), Line(accent, OnScreen(1.5), round: false, dashes: MakeDashes(5 / 1.5, 3 / 1.5)), rect, 6, 6);
                break;
        }
    }

    /// <summary>The box of a drag on empty canvas, as the whiteboard draws it.</summary>
    private void DrawSelectionBox(DrawingContext context)
    {
        if (controller.SelectionBox is not { } box) return;
        var accent = MapColours.Accent;
        context.DrawRectangle(B(accent, 0.12), Line(accent, OnScreen(1), 0.7, round: false), box);
    }

    /// <summary>
    /// A relationship being drawn: a dashed line from the edge of the topic
    /// it began at to the pointer, and an outline round the topic under the
    /// pointer that it would join.
    /// </summary>
    private void DrawRelationshipLine(DrawingContext context)
    {
        if (controller.RelationshipEnd is not { } end || controller.RelationshipStart is not { } startId
            || !layout.Frames.TryGetValue(startId, out var start))
        {
            return;
        }
        var accent = MapColours.Accent;
        var reach = end;
        if (layout.TopicAt(end) is { } target && target != startId && layout.Frames.TryGetValue(target, out var frame))
        {
            var corner = look.StyleFor(LevelOf(target)).Corner + 4;
            context.DrawRoundedRectangle(null, Line(accent, OnScreen(2)), frame.Grown(4, 4), corner, corner);
            // Over the topic it would join, it meets that topic's edge, as
            // the relationship made will.
            reach = EdgePoint(frame, start.Middle());
        }
        if (start.Holds(end)) return;
        context.DrawLine(Line(accent, OnScreen(1.5), round: false, dashes: Dashes), EdgePoint(start, reach), reach);
    }

    /// <summary>
    /// Where a line from the middle of a frame to a point outside it
    /// crosses the frame's edge.
    /// </summary>
    internal static Point EdgePoint(Rect frame, Point toward)
    {
        double dx = toward.X - frame.MidX(), dy = toward.Y - frame.MidY();
        if (dx == 0 && dy == 0) return toward;
        var scaleX = dx == 0 ? double.PositiveInfinity : frame.Width / 2 / Math.Abs(dx);
        var scaleY = dy == 0 ? double.PositiveInfinity : frame.Height / 2 / Math.Abs(dy);
        var scale = Math.Min(Math.Min(scaleX, scaleY), 1);
        return new Point(frame.MidX() + dx * scale, frame.MidY() + dy * scale);
    }
}
