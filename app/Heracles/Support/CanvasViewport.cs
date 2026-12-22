namespace Heracles.Support;

/// <summary>
/// Where a reader is on a canvas: the top left of what is in view, and how
/// far it is zoomed.
/// </summary>
internal readonly record struct CanvasPlace(Point Origin, double Zoom);

/// <summary>
/// What is in view of a canvas that pans, zooms, and has no edge. A
/// whiteboard and a mind map are each seen through one.
///
/// The Mac's is a scroll view that magnifies, grown a screen at a time to
/// seem endless. Here there is no scroll view: what is in view is a place
/// on the canvas and a zoom, and whatever is on the canvas is drawn through
/// that. It is endless because nothing says where it ends. All of this is
/// arithmetic.
///
/// It knows nothing of what the canvas shows. It asks its owner how big
/// the pane is and where everything on the canvas is, and tells it when
/// what is in view moves.
/// </summary>
internal sealed class CanvasViewport
{
    public const double LeastZoom = 0.1;
    public const double MostZoom = 4;
    public const double ZoomStep = 1.25;

    /// <summary>Room left round what is on the canvas when it is fitted to the pane.</summary>
    public const double FitMargin = 40;

    /// <summary>How far it is zoomed: 1 is true size.</summary>
    public double Zoom { get; private set; } = 1;

    /// <summary>The place on the canvas at the top left of what is in view.</summary>
    public Point Origin { get; private set; }

    /// <summary>The size of the pane, as the screen measures it. No size before it has one.</summary>
    public Func<Size> PaneSize { get; set; } = () => default;

    /// <summary>Everything on the canvas, in its own measure. Null with nothing on it.</summary>
    public Func<Rect?> ContentBounds { get; set; } = () => null;

    /// <summary>What is in view changed: a move, a zoom, a new place.</summary>
    public Action Moved { get; set; } = () => { };

    /// <summary>
    /// False for a canvas that is only ever at its true size: the zoom
    /// calls do nothing, and fitting only moves it.
    /// </summary>
    public bool AllowsZoom
    {
        get;
        set
        {
            if (field == value) return;
            field = value;
            if (!value && Zoom != 1)
            {
                Zoom = 1;
                Origin = Held(Origin);
                Moved();
            }
        }
    }

    = true;

    /// <summary>
    /// A canvas that is a list, laid out from (0, 0): its first row this
    /// far in from the pane's top left, and moved only up and down, as far
    /// as there is anything. Null for the endless canvas.
    /// </summary>
    public Size? ListInset
    {
        get;
        set
        {
            if (field == value) return;
            field = value;
            // A list begins at its first row.
            var held = value is { } inset ? Held(new Point(-inset.Width, -inset.Height)) : Origin;
            if (held == Origin) return;
            Origin = held;
            Moved();
        }
    }

    /// <summary>
    /// Where the canvas is still to be put in view, once its pane has a
    /// size: a canvas is given what is on it before that.
    /// </summary>
    private enum Placing
    {
        Done,

        /// <summary>Just loaded: with nothing on it, its origin in the middle; otherwise fitted to the pane.</summary>
        Fresh,

        /// <summary>Back where the reader was.</summary>
        Back,
    }

    private Placing placing = Placing.Done;
    private CanvasPlace placeBack;

    private bool HasPane
    {
        get
        {
            var size = PaneSize();
            return size.Width > 1 && size.Height > 1;
        }
    }

    /// <summary>The size of what the pane shows, as the screen measures it.</summary>
    public Size Screen => HasPane ? PaneSize() : new Size(800, 600);

    /// <summary>What can be seen of the canvas, in the canvas's own measure.</summary>
    public Rect Visible => new(Origin, new Size(Screen.Width / Zoom, Screen.Height / Zoom));

    /// <summary>A point of the pane as a point of the canvas.</summary>
    public Point OnCanvas(Point inPane) => new(inPane.X / Zoom + Origin.X, inPane.Y / Zoom + Origin.Y);

    /// <summary>A point of the canvas as a point of the pane.</summary>
    public Point InPane(Point onCanvas) => new((onCanvas.X - Origin.X) * Zoom, (onCanvas.Y - Origin.Y) * Zoom);

    /// <summary>
    /// An origin as a list allows it: at its left edge, and no further up
    /// or down than the rows it has. Any origin, for the endless canvas.
    /// </summary>
    private Point Held(Point origin)
    {
        if (ListInset is not { } inset) return origin;
        var top = -inset.Height;
        var bottom = Math.Max((ContentBounds()?.Bottom ?? 0) + inset.Height, top + Screen.Height);
        return new Point(-inset.Width, Math.Clamp(origin.Y, top, Math.Max(bottom - Screen.Height, top)));
    }

    private void MoveTo(Point origin)
    {
        origin = Held(origin);
        if (origin == Origin) return;
        Origin = origin;
        Moved();
    }

    /// <summary>Move what is in view by this much of the canvas.</summary>
    public void Pan(Vector by) => MoveTo(Origin + by);

    /// <summary>Put a point of the canvas in the middle of the pane.</summary>
    public void Center(Point on)
    {
        var visible = Visible;
        Origin = Held(new Point(on.X - visible.Width / 2, on.Y - visible.Height / 2));
        // Said even when nothing moved: the zoom may have.
        Moved();
    }

    /// <summary>
    /// Move only as far as it takes to bring a rectangle of the canvas into
    /// view, and not at all when it is in view already. One bigger than the
    /// view has its top left brought in.
    /// </summary>
    public void Show(Rect rect)
    {
        var visible = Visible;
        static double Along(double low, double high, double start, double length)
        {
            if (high - low > length || low < start) return low;
            if (high > start + length) return high - length;
            return start;
        }
        MoveTo(new Point(Along(rect.Left, rect.Right, visible.Left, visible.Width), Along(rect.Top, rect.Bottom, visible.Top, visible.Height)));
    }

    /// <summary>
    /// Move so that a point of the canvas is at a place in the pane,
    /// measured from the pane's top left as the screen measures: what keeps
    /// the thing under the pointer under it when the canvas changes.
    /// </summary>
    public void Keep(Point point, Point inPane) => MoveTo(new Point(point.X - inPane.X / Zoom, point.Y - inPane.Y / Zoom));

    /// <summary>Where the reader is.</summary>
    public CanvasPlace Place => new(Origin, Zoom);

    public void Restore(CanvasPlace place)
    {
        placing = Placing.Back;
        placeBack = place;
        PlaceIfPossible();
    }

    /// <summary>
    /// Put a canvas just loaded in view: with nothing on it, its origin in
    /// the middle at its true size; otherwise fitted to the pane and no
    /// closer than its true size. As soon as the pane can show it.
    /// </summary>
    public void PlaceFresh()
    {
        placing = Placing.Fresh;
        PlaceIfPossible();
    }

    /// <summary>
    /// Put the canvas in view, if that is still to be done and can be: a
    /// canvas just loaded, or back where the reader was. Not before the
    /// pane has a size, which comes after the canvas has what is on it.
    /// Once.
    /// </summary>
    public void PlaceIfPossible()
    {
        if (!HasPane) return;
        var wanted = placing;
        placing = Placing.Done;
        switch (wanted)
        {
            case Placing.Fresh:
                if (ContentBounds() is null)
                {
                    Zoom = 1;
                    Center(default);
                }
                else
                {
                    ZoomToFit();
                }
                break;
            case Placing.Back:
                Zoom = AllowsZoom ? Math.Clamp(placeBack.Zoom, LeastZoom, MostZoom) : 1;
                Origin = Held(placeBack.Origin);
                Moved();
                break;
        }
    }

    /// <summary>True while a canvas just loaded, or one to be put back, still waits for its pane.</summary>
    public bool IsWaitingToBePlaced => placing != Placing.Done;

    // Zoom

    public void ZoomIn() => ZoomTo(Zoom * ZoomStep, null);

    public void ZoomOut() => ZoomTo(Zoom / ZoomStep, null);

    public void ActualSize() => ZoomTo(1, null);

    /// <summary>
    /// Zoom, keeping a point of the canvas where it is on the screen: the
    /// middle of what is in view, when none is given.
    /// </summary>
    public void ZoomTo(double scale, Point? around)
    {
        if (!AllowsZoom) return;
        scale = Math.Clamp(scale, LeastZoom, MostZoom);
        var visible = Visible;
        var anchor = around ?? new Point(visible.X + visible.Width / 2, visible.Y + visible.Height / 2);
        // The anchor is as far from the corner of the screen as it was.
        var share = Zoom / scale;
        Origin = new Point(anchor.X - (anchor.X - Origin.X) * share, anchor.Y - (anchor.Y - Origin.Y) * share);
        Zoom = scale;
        Moved();
    }

    /// <summary>The wheel with Ctrl held: closer or further, about the place under the pointer.</summary>
    public void ScrollZoom(double amount, Point at) => ZoomTo(Zoom * (1 + amount), at);

    /// <summary>
    /// Show everything on the canvas, with a margin, and no closer than its
    /// true size. With zoom turned off, only move to its top left.
    /// </summary>
    public void ZoomToFit()
    {
        if (ContentBounds() is not { } bounds)
        {
            Zoom = 1;
            Center(default);
            return;
        }
        var all = new Rect(bounds.X - FitMargin, bounds.Y - FitMargin, bounds.Width + FitMargin * 2, bounds.Height + FitMargin * 2);
        if (!AllowsZoom)
        {
            Origin = Held(all.TopLeft);
            Moved();
            return;
        }
        var screen = Screen;
        Zoom = Math.Clamp(Math.Min(Math.Min(screen.Width / all.Width, screen.Height / all.Height), 1), LeastZoom, MostZoom);
        Center(new Point(all.X + all.Width / 2, all.Y + all.Height / 2));
    }
}
