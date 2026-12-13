using System.Collections.Immutable;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Media;
using Heracles.Editor;
using Heracles.Model;
using Heracles.Sidebar;

namespace Heracles.Whiteboard;

/// <summary>
/// The colours things on a board are drawn in: one of each name for light
/// and one for dark, as the Mac has its own of each name.
/// </summary>
internal static class BoardPalette
{
    private static readonly Dictionary<BoardColor, (Color Light, Color Dark)> Colours = new()
    {
        [BoardColor.Gray] = (Color.FromRgb(0x8E, 0x8E, 0x93), Color.FromRgb(0x98, 0x98, 0x9D)),
        [BoardColor.Red] = (Color.FromRgb(0xFF, 0x3B, 0x30), Color.FromRgb(0xFF, 0x45, 0x3A)),
        [BoardColor.Orange] = (Color.FromRgb(0xFF, 0x95, 0x00), Color.FromRgb(0xFF, 0x9F, 0x0A)),
        [BoardColor.Yellow] = (Color.FromRgb(0xFF, 0xCC, 0x00), Color.FromRgb(0xFF, 0xD6, 0x0A)),
        [BoardColor.Green] = (Color.FromRgb(0x28, 0xCD, 0x41), Color.FromRgb(0x32, 0xD7, 0x4B)),
        [BoardColor.Teal] = (Color.FromRgb(0x30, 0xB0, 0xC7), Color.FromRgb(0x6A, 0xC4, 0xDC)),
        [BoardColor.Blue] = (Color.FromRgb(0x00, 0x7A, 0xFF), Color.FromRgb(0x0A, 0x84, 0xFF)),
        [BoardColor.Purple] = (Color.FromRgb(0xAF, 0x52, 0xDE), Color.FromRgb(0xBF, 0x5A, 0xF2)),
        [BoardColor.Pink] = (Color.FromRgb(0xFF, 0x2D, 0x55), Color.FromRgb(0xFF, 0x37, 0x5F)),
    };

    public static IReadOnlyList<BoardColor> All { get; } = [.. Enum.GetValues<BoardColor>()];

    public static string Title(BoardColor color) => color == BoardColor.Gray ? "Grey" : color.ToString();

    public static Color Of(BoardColor color, bool dark) => dark ? Colours[color].Dark : Colours[color].Light;

    public static Brush Brush(BoardColor color, bool dark, double opacity = 1)
    {
        var brush = new SolidColorBrush(Of(color, dark)) { Opacity = opacity };
        brush.Freeze();
        return brush;
    }

    /// <summary>
    /// Whether the window an element is in is dark: asked of the colour the
    /// theme gives a surface. With no theme, as in a test, it is light.
    /// </summary>
    public static bool IsDark(FrameworkElement element)
    {
        if (element.TryFindResource("SolidBackgroundFillColorBaseBrush") is not SolidColorBrush surface) return false;
        var colour = surface.Color;
        return (colour.R * 299 + colour.G * 587 + colour.B * 114) / 1000 < 128;
    }

    /// <summary>
    /// The colour of the canvas: a little off the white of a card, so that
    /// a card stands out on it, and near black in the dark.
    /// </summary>
    public static Color Paper(bool dark) => dark ? Color.FromRgb(0x1C, 0x1C, 0x1C) : Color.FromRgb(0xF4, 0xF4, 0xF4);

    /// <summary>What a card with no colour is filled with.</summary>
    public static Color Sheet(bool dark) => dark ? Color.FromRgb(0x2B, 0x2B, 0x2B) : Colors.White;

    public static Brush Frozen(Color colour, double opacity = 1)
    {
        var brush = new SolidColorBrush(colour) { Opacity = opacity };
        brush.Freeze();
        return brush;
    }

    public static Pen Line(Brush brush, double width, bool round = false)
    {
        var pen = new Pen(brush, width);
        if (round)
        {
            pen.StartLineCap = PenLineCap.Round;
            pen.EndLineCap = PenLineCap.Round;
            pen.LineJoin = PenLineJoin.Round;
        }
        pen.Freeze();
        return pen;
    }
}

/// <summary>
/// The view of one thing on a board. Every thing has one, and they are the
/// canvas's children in the order of the document, so that what is in
/// front in the document is drawn in front. None of them takes a click:
/// the surface answers for all of them, except for the card being typed in.
/// </summary>
internal abstract class BoardItemView : FrameworkElement
{
    public string ItemId { get; }

    /// <summary>Where the thing is on the board. The canvas puts the view there.</summary>
    public Rect Frame
    {
        get;
        set
        {
            if (field == value) return;
            var old = field;
            field = value;
            FrameChanged(old);
        }
    }

    protected BoardItemView(string itemId)
    {
        ItemId = itemId;
        IsHitTestVisible = false;
        Focusable = false;
    }

    protected virtual void FrameChanged(Rect old)
    {
        if (old.Size != Frame.Size) InvalidateMeasure();
    }

    protected bool IsDark => BoardPalette.IsDark(this);

    /// <summary>The board the thing is on, for whoever asks the view to act: a screen reader, a check.</summary>
    internal WhiteboardController? Board { get; set; }

    /// <summary>What a screen reader, and the checks, are told this is.</summary>
    public virtual string Says => "";

    protected override AutomationPeer OnCreateAutomationPeer() => new BoardItemPeer(this);

    protected override Size MeasureOverride(Size availableSize) => new(0, 0);
}

/// <summary>What a screen reader, and the checks, are told of one thing on a board.</summary>
internal sealed class BoardItemPeer(BoardItemView view) : FrameworkElementAutomationPeer(view), System.Windows.Automation.Provider.IInvokeProvider
{
    public override object? GetPattern(PatternInterface patternInterface) =>
        patternInterface == PatternInterface.Invoke ? this : base.GetPattern(patternInterface);

    /// <summary>What a double-click on the thing does.</summary>
    public void Invoke() => view.Board?.Activate(view.ItemId);

    /// <summary>Whether it is selected, and for a card whether it is being typed in.</summary>
    protected override string GetItemStatusCore()
    {
        if (view.Board is not { } board) return "";
        if (board.EditingCard == view.ItemId) return "typing";
        return board.Selection.Contains(view.ItemId) ? "selected" : "";
    }

    protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Group;

    protected override string GetClassNameCore() => view.GetType().Name;

    protected override string GetAutomationIdCore() => "BoardThing:" + view.ItemId;

    protected override string GetNameCore() => view.Says;

    protected override bool IsControlElementCore() => view is not BoardUnknownView;

    protected override bool IsContentElementCore() => view is not BoardUnknownView;
}

internal sealed class BoardShapeView(string itemId) : BoardItemView(itemId)
{
    public BoardShape Outline
    {
        get;
        set
        {
            if (field == value) return;
            field = value;
            InvalidateVisual();
        }
    }

    public BoardColor Color
    {
        get;
        set
        {
            if (field == value) return;
            field = value;
            InvalidateVisual();
        }
    }

    = BoardColor.Gray;

    public override string Says => Outline.ToString();

    protected override void FrameChanged(Rect old)
    {
        if (old.Size != Frame.Size) InvalidateVisual();
    }

    public static Geometry OutlineOf(BoardShape shape, Rect rect)
    {
        switch (shape)
        {
            case BoardShape.Ellipse:
                return new EllipseGeometry(rect);
            case BoardShape.Diamond:
            {
                var path = new StreamGeometry();
                using (var context = path.Open())
                {
                    context.BeginFigure(new Point(rect.X + rect.Width / 2, rect.Top), isFilled: true, isClosed: true);
                    context.LineTo(new Point(rect.Right, rect.Y + rect.Height / 2), true, false);
                    context.LineTo(new Point(rect.X + rect.Width / 2, rect.Bottom), true, false);
                    context.LineTo(new Point(rect.Left, rect.Y + rect.Height / 2), true, false);
                }
                return path;
            }
            default:
                return new RectangleGeometry(rect, 6, 6);
        }
    }

    protected override void OnRender(DrawingContext context)
    {
        if (Frame.Width < 2 || Frame.Height < 2) return;
        var dark = IsDark;
        // Its inside in a wash of its colour, its outline in the colour.
        var outline = OutlineOf(Outline, new Rect(1, 1, Frame.Width - 2, Frame.Height - 2));
        outline.Freeze();
        context.DrawGeometry(BoardPalette.Brush(Color, dark, 0.12), BoardPalette.Line(BoardPalette.Brush(Color, dark), 2), outline);
    }
}

internal sealed class BoardArrowView(string itemId) : BoardItemView(itemId)
{
    public const double HeadLength = 12;
    public const double HeadHalfWidth = 5;

    public Point From
    {
        get;
        set
        {
            if (field == value) return;
            field = value;
            InvalidateVisual();
        }
    }

    public Point To
    {
        get;
        set
        {
            if (field == value) return;
            field = value;
            InvalidateVisual();
        }
    }

    public BoardHeads Heads
    {
        get;
        set
        {
            if (field == value) return;
            field = value;
            InvalidateVisual();
        }
    }

    public BoardColor Color
    {
        get;
        set
        {
            if (field == value) return;
            field = value;
            InvalidateVisual();
        }
    }

    = BoardColor.Gray;

    public override string Says => "Arrow";

    protected override void FrameChanged(Rect old) => InvalidateVisual();

    protected override void OnRender(DrawingContext context)
    {
        if ((To - From).Length <= 0.5) return;
        var brush = BoardPalette.Brush(Color, IsDark);
        // Drawn in the board's measure, whatever the view's own place.
        context.PushTransform(new TranslateTransform(-Frame.X, -Frame.Y));
        context.DrawLine(BoardPalette.Line(brush, 2, round: true), From, To);
        if (Heads != BoardHeads.None) context.DrawGeometry(brush, null, Head(To, From));
        if (Heads == BoardHeads.Both) context.DrawGeometry(brush, null, Head(From, To));
        context.Pop();
    }

    /// <summary>The head of an arrow at <paramref name="tip"/>, pointing away from <paramref name="tail"/>.</summary>
    public static Geometry Head(Point tip, Point tail)
    {
        var length = Math.Max((tip - tail).Length, 0.001);
        var along = (tip - tail) / length;
        var foot = tip - along * HeadLength;
        var across = new Vector(-along.Y * HeadHalfWidth, along.X * HeadHalfWidth);
        var path = new StreamGeometry();
        using (var drawn = path.Open())
        {
            drawn.BeginFigure(tip, isFilled: true, isClosed: true);
            drawn.LineTo(foot + across, true, false);
            drawn.LineTo(foot - across, true, false);
        }
        path.Freeze();
        return path;
    }
}

internal sealed class BoardInkView(string itemId) : BoardItemView(itemId)
{
    public ImmutableArray<Point> Points
    {
        get;
        set
        {
            // The same list is the same stroke: nothing to draw again.
            if (field.Equals(value)) return;
            field = value;
            InvalidateVisual();
        }
    }

    = [];

    public double Stroke
    {
        get;
        set
        {
            if (field == value) return;
            field = value;
            InvalidateVisual();
        }
    }

    = BoardDocument.StrokeWidth;

    public BoardColor Color
    {
        get;
        set
        {
            if (field == value) return;
            field = value;
            InvalidateVisual();
        }
    }

    = BoardColor.Gray;

    public override string Says => "Drawing";

    protected override void FrameChanged(Rect old) => InvalidateVisual();

    protected override void OnRender(DrawingContext context)
    {
        if (Points.IsDefaultOrEmpty) return;
        var path = BoardInk.Path(Points);
        if (path.CanFreeze) path.Freeze();
        context.PushTransform(new TranslateTransform(-Frame.X, -Frame.Y));
        context.DrawGeometry(null, BoardPalette.Line(BoardPalette.Brush(Color, IsDark), Stroke, round: true), path);
        context.Pop();
    }
}

/// <summary>A note of the library on a board: its icon and its name, in one line.</summary>
internal sealed class BoardLinkView : BoardItemView
{
    private readonly Border body;
    private readonly DockPanel row = new() { Margin = new Thickness(12, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock name = new()
    {
        FontSize = 13,
        FontWeight = FontWeights.Medium,
        TextTrimming = TextTrimming.CharacterEllipsis,
        VerticalAlignment = VerticalAlignment.Center,
    };
    private bool shown;

    /// <summary>The note it names. Null for one that is gone.</summary>
    public Note? Note
    {
        get;
        set
        {
            if (shown && Equals(field, value)) return;
            field = value;
            shown = true;
            Show();
        }
    }

    public bool IsMissing => Note is null;

    public string Title => Note?.DisplayTitle() ?? "Missing note";

    public override string Says => Title;

    public BoardLinkView(string itemId) : base(itemId)
    {
        body = new Border { CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1), BorderBrush = Ui.Hairline, Child = row };
        body.SetResourceReference(Border.BackgroundProperty, "SolidBackgroundFillColorBaseBrush");
        body.SetResourceReference(System.Windows.Documents.TextElement.ForegroundProperty, "TextFillColorPrimaryBrush");
        AddVisualChild(body);
        AddLogicalChild(body);
        Show();
    }

    private void Show()
    {
        row.Children.Clear();
        FrameworkElement icon = Note is { } note
            ? NoteIcon.For(note, 15)
            // The note it named is gone.
            : Ui.Glyph(((char)0xE9CE).ToString(), 14);
        icon.Margin = new Thickness(0, 0, 8, 0);
        icon.VerticalAlignment = VerticalAlignment.Center;
        if (Note is null) icon.Opacity = 0.5;
        DockPanel.SetDock(icon, Dock.Left);
        row.Children.Add(icon);
        name.Text = Title;
        name.Opacity = Note is null ? 0.5 : 1;
        row.Children.Add(name);
    }

    protected override int VisualChildrenCount => 1;

    protected override Visual GetVisualChild(int index) => body;

    protected override Size MeasureOverride(Size availableSize)
    {
        body.Measure(Frame.Size);
        return new Size(0, 0);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        body.Arrange(new Rect(Frame.Size));
        return finalSize;
    }
}

/// <summary>
/// Stands for something in the document that this version does not know.
/// It keeps the thing's place in the order and shows nothing.
/// </summary>
internal sealed class BoardUnknownView(string itemId) : BoardItemView(itemId);

/// <summary>
/// Lies over everything on the canvas and shows what is selected, and what
/// a drag is doing. It draws in the board's measure and takes no click.
/// </summary>
internal sealed class BoardOverlayView : FrameworkElement
{
    private readonly WhiteboardController controller;

    public BoardOverlayView(WhiteboardController controller)
    {
        this.controller = controller;
        IsHitTestVisible = false;
        Focusable = false;
    }

    protected override Size MeasureOverride(Size availableSize) => new(0, 0);

    /// <summary>
    /// The side of a handle, and the width of a line, as they should look
    /// on the screen: the same at every zoom.
    /// </summary>
    private double OnScreen(double units) => units / Math.Max(controller.Zoom, 0.01);

    private static Rect Grown(Rect rect, double by) => new(rect.X - by, rect.Y - by, rect.Width + by * 2, rect.Height + by * 2);

    protected override void OnRender(DrawingContext context)
    {
        var accent = SystemColors.AccentColor;
        var accentBrush = BoardPalette.Frozen(accent);
        var outline = BoardPalette.Line(accentBrush, OnScreen(1.5));
        foreach (var id in controller.Selection.Order())
        {
            if (controller.Document.Item(id) is not { } item || controller.Document.FrameOf(item, controller.Layout) is not { } frame) continue;
            if (item.Kind.IsArrow && controller.Document.EndsOf(item, controller.Layout) is { } ends)
            {
                // An arrow is shown selected by its two ends.
                DrawHandle(context, ends.From, round: true, accentBrush);
                DrawHandle(context, ends.To, round: true, accentBrush);
                continue;
            }
            context.DrawRectangle(null, outline, Grown(frame, OnScreen(2)));
        }
        foreach (var handle in controller.HandlePoints()) DrawHandle(context, handle, round: false, accentBrush);

        if (controller.JoinTarget is { } target && controller.Document.FrameOf(target, controller.Layout) is { } joined)
        {
            context.DrawRoundedRectangle(null, BoardPalette.Line(accentBrush, OnScreen(2.5)), Grown(joined, OnScreen(4)), OnScreen(6), OnScreen(6));
        }
        if (controller.Box is { } box)
        {
            context.DrawRectangle(BoardPalette.Frozen(accent, 0.12), BoardPalette.Line(BoardPalette.Frozen(accent, 0.7), OnScreen(1)), box);
        }
        if (controller.Guides.Count > 0)
        {
            var pen = BoardPalette.Line(BoardPalette.Brush(BoardColor.Pink, dark: false), OnScreen(1));
            foreach (var guide in controller.Guides)
            {
                if (guide.IsVertical) context.DrawLine(pen, new Point(guide.Position, guide.From), new Point(guide.Position, guide.To));
                else context.DrawLine(pen, new Point(guide.From, guide.Position), new Point(guide.To, guide.Position));
            }
        }
    }

    private void DrawHandle(DrawingContext context, Point at, bool round, Brush accent)
    {
        var side = OnScreen(8);
        var pen = BoardPalette.Line(accent, OnScreen(1.5));
        if (round) context.DrawEllipse(Brushes.White, pen, at, side / 2, side / 2);
        else context.DrawRectangle(Brushes.White, pen, new Rect(at.X - side / 2, at.Y - side / 2, side, side));
    }
}

/// <summary>
/// What everything on a board is in. Its own measure is the board's, so a
/// thing's view sits where the document says, and the surface shows it
/// through a zoom and a place.
/// </summary>
internal sealed class BoardCanvas : Panel
{
    private readonly BoardOverlayView overlay;

    public BoardCanvas(BoardOverlayView overlay)
    {
        this.overlay = overlay;
        Focusable = false;
        Children.Add(overlay);
    }

    /// <summary>The things on the board, back to front. The overlay stays in front of them all.</summary>
    public IReadOnlyList<BoardItemView> Things { get; private set; } = [];

    public void SetThings(IReadOnlyList<BoardItemView> ordered)
    {
        if (Things.SequenceEqual(ordered)) return;
        var kept = ordered.ToHashSet();
        foreach (var gone in Things.Where(view => !kept.Contains(view)).ToList()) Children.Remove(gone);
        // The same views in the same order are left where they are: taking
        // a view out and putting it back would take the keyboard from a
        // card being typed in.
        var index = 0;
        foreach (var view in ordered)
        {
            if (index < Children.Count && ReferenceEquals(Children[index], view))
            {
                index++;
                continue;
            }
            if (Children.Contains(view)) Children.Remove(view);
            Children.Insert(index, view);
            index++;
        }
        Things = [.. ordered];
        InvalidateMeasure();
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        foreach (var view in Things) view.Measure(view.Frame.Size);
        overlay.Measure(new Size(0, 0));
        return new Size(0, 0);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        foreach (var view in Things) view.Arrange(view.Frame);
        overlay.Arrange(new Rect(0, 0, 0, 0));
        return finalSize;
    }
}
