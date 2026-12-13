using System.Collections.Immutable;
using Heracles.Editor;

namespace Heracles.Whiteboard;

/// <summary>What the pointer does on a board.</summary>
internal readonly record struct BoardTool
{
    public enum Kinds
    {
        Select,
        Card,
        Sticky,
        Shape,
        Arrow,
        Pen,
    }

    public Kinds Kind { get; }

    /// <summary>Which shape the shape tool makes. Nothing else has one.</summary>
    public BoardShape Outline { get; }

    private BoardTool(Kinds kind, BoardShape outline = BoardShape.Rectangle)
    {
        Kind = kind;
        Outline = outline;
    }

    public static BoardTool Select => new(Kinds.Select);

    public static BoardTool Card => new(Kinds.Card);

    public static BoardTool Sticky => new(Kinds.Sticky);

    public static BoardTool Shape(BoardShape outline) => new(Kinds.Shape, outline);

    public static BoardTool Arrow => new(Kinds.Arrow);

    public static BoardTool Pen => new(Kinds.Pen);

    public static IReadOnlyList<BoardTool> All { get; } =
        [Select, Card, Sticky, Shape(BoardShape.Rectangle), Shape(BoardShape.Ellipse), Shape(BoardShape.Diamond), Arrow, Pen];

    public string Name => Kind == Kinds.Shape ? "shape." + Outline.ToString().ToLowerInvariant() : Kind.ToString().ToLowerInvariant();

    /// <summary>What the menu and the bar call it.</summary>
    public string Title => Kind switch
    {
        Kinds.Select => "Select",
        Kinds.Card => "Card",
        Kinds.Sticky => "Sticky Note",
        Kinds.Shape => Outline.ToString(),
        Kinds.Arrow => "Arrow",
        _ => "Pen",
    };

    /// <summary>The key that chooses it, while no text is being typed.</summary>
    public string Key => Kind switch
    {
        Kinds.Select => "V",
        Kinds.Card => "C",
        Kinds.Sticky => "S",
        Kinds.Shape => Outline switch
        {
            BoardShape.Rectangle => "R",
            BoardShape.Ellipse => "O",
            _ => "D",
        },
        Kinds.Arrow => "A",
        _ => "P",
    };
}

/// <summary>What a board asks of the app around it.</summary>
internal interface IWhiteboardHost
{
    /// <summary>The board changed. Time to save it.</summary>
    void WhiteboardDidChange(WhiteboardController board);

    void WhiteboardDidFocus(WhiteboardController board);

    /// <summary>
    /// The board is about to be worked on: it took the keyboard, its window
    /// did, or something is being dropped on it. The time to make sure it
    /// is the newest there is.
    /// </summary>
    void WhiteboardWillBeUsed(WhiteboardController board);

    /// <summary>What to show for a link to a note. Null for a note that is gone.</summary>
    Note? NoteNamed(WhiteboardController board, string noteId);

    void Open(WhiteboardController board, string noteId, bool beside);

    /// <summary>What each card's editor is given: pictures, links, pasted HTML.</summary>
    IBlockEditorHost? EditorHost { get; }
}

/// <summary>
/// Where a reader is on a board: the top left of what is in view, and how
/// far it is zoomed.
/// </summary>
internal readonly record struct BoardPlace(Point Origin, double Zoom);

/// <summary>
/// A whiteboard in a pane: the board, what is selected on it, the tool in
/// hand, and the views that show them.
///
/// The document is the truth. Everything that changes the board is done to
/// the document first, as one step that can be undone, and the views are
/// then made to match. A view is kept from one change to the next, so the
/// editor of a card being typed in is never thrown away.
///
/// The Mac's canvas is a view in a scroll view that magnifies. Here the
/// board has no scroll view: what is in view is a place on the board and a
/// zoom, and the things on it are drawn through that. It is endless
/// because nothing says where it ends.
/// </summary>
internal sealed partial class WhiteboardController
{
    private readonly Dictionary<string, BoardItemView> views = [];
    private readonly BoardHistory history = new();
    private bool isLayingOut;

    /// <summary>The view to put in a pane.</summary>
    public BoardSurface Surface { get; }

    public IWhiteboardHost? Host { get; set; }

    public BoardDocument Document { get; private set; } = new();

    public ImmutableHashSet<string> Selection { get; private set; } = [];

    /// <summary>The card whose text has the keyboard.</summary>
    public string? EditingCard { get; private set; }

    /// <summary>
    /// The board as it was when the typing in a card began, or when what
    /// had been typed was last made a step.
    /// </summary>
    private BoardDocument? editingBefore;

    public BoardTool Tool
    {
        get;
        set
        {
            if (field == value) return;
            field = value;
            Changed?.Invoke();
        }
    }

    = BoardTool.Select;

    public bool IsEditable
    {
        get;
        set
        {
            if (field == value) return;
            field = value;
            if (!value) EndEditingIfNeeded();
            foreach (var item in Document.Items) Show(item);
            Surface.Overlay.InvalidateVisual();
            Changed?.Invoke();
        }
    }

    = true;

    /// <summary>The colour of the next shape, arrow or stroke.</summary>
    public BoardColor Color { get; set; } = BoardColor.Gray;

    /// <summary>The colour of the next sticky note.</summary>
    public BoardColor StickyColor { get; set; } = BoardColor.Yellow;

    /// <summary>How far it is zoomed: 1 is true size.</summary>
    public double Zoom { get; private set; } = 1;

    /// <summary>The place on the board at the top left of what is in view.</summary>
    public Point Origin { get; private set; }

    public BoardLayout Layout { get; private set; } = new();

    /// <summary>
    /// Lines to show while something is moved, the box of a drag on empty
    /// canvas, and what an arrow being drawn would join.
    /// </summary>
    public IReadOnlyList<BoardGuide> Guides
    {
        get;
        private set
        {
            field = value;
            Surface.Overlay.InvalidateVisual();
        }
    }

    = [];

    public Rect? Box
    {
        get;
        private set
        {
            field = value;
            Surface.Overlay.InvalidateVisual();
        }
    }

    public string? JoinTarget
    {
        get;
        private set
        {
            field = value;
            Surface.Overlay.InvalidateVisual();
        }
    }

    /// <summary>The note this board is, so that it is not linked to from itself.</summary>
    public string? NoteId { get; set; }

    /// <summary>Makes an id for a new thing. Random in the app, in sequence in tests.</summary>
    internal Func<string> NewId { get; }

    /// <summary>Something the bar and the menus show has changed: the tool, the zoom, what can be done.</summary>
    public event Action? Changed;

    /// <summary>
    /// Where the board is still to be put in view, once its pane has a
    /// size: a board is given its document before that.
    /// </summary>
    private enum Placing
    {
        Done,

        /// <summary>A board just loaded: a new one with its origin in the middle, an old one fitted to the pane.</summary>
        Fresh,

        /// <summary>Back where the reader was.</summary>
        Back,
    }

    private Placing placing = Placing.Done;
    private BoardPlace placeBack;

    public const double LeastZoom = 0.1;
    public const double MostZoom = 4;
    public const double ZoomStep = 1.25;

    /// <summary>Room left round the board when it is fitted to the pane.</summary>
    public const double FitMargin = 40;

    public WhiteboardController(Func<string>? ids = null)
    {
        NewId = ids ?? (() => Guid.NewGuid().ToString().ToLowerInvariant());
        Surface = new BoardSurface(this);
    }

    // The document

    /// <summary>
    /// Show a stored board. False when the text is not one, and then the
    /// board that was showing stays. The steps to undo are forgotten: they
    /// were steps of what was showing before.
    /// </summary>
    public bool Load(string json)
    {
        if (BoardDocument.FromJson(json, NewId) is not { } loaded) return false;
        EndEditingIfNeeded();
        Document = loaded;
        history.Clear();
        Selection = Selection.Where(id => loaded.Item(id) is not null).ToImmutableHashSet();
        SyncViews();
        placing = Placing.Fresh;
        PlaceIfPossible();
        Changed?.Invoke();
        return true;
    }

    /// <summary>
    /// Show the same board as it now is, after someone else changed it:
    /// another window, or another pane of this one. The reader stays where
    /// they are, and a card that is being typed in keeps its caret if it is
    /// still there. The steps to undo are forgotten: a step kept from
    /// before would write over the other's work.
    /// </summary>
    public bool Refresh(string json)
    {
        if (BoardDocument.FromJson(json, NewId) is not { } loaded) return false;
        if (loaded.Equals(Document)) return true;
        Document = loaded;
        history.Clear();
        isNudging = false;
        drag = BoardDrag.None;
        Selection = Selection.Where(id => loaded.Item(id) is not null).ToImmutableHashSet();
        if (EditingCard is { } typing && loaded.Item(typing) is null) FinishEditing();
        SyncViews();
        TypingWasInterrupted();
        Changed?.Invoke();
        return true;
    }

    /// <summary>The document to store, with whatever is being typed in a card.</summary>
    public string Json => Document.Json;

    /// <summary>
    /// Change the board, as one step. Recorded so that it can be undone,
    /// shown, and the host told. A change that changes nothing is no step.
    /// </summary>
    public void Change(Func<BoardDocument, BoardDocument> work)
    {
        if (!IsEditable) return;
        isNudging = false;
        // What has been typed in a card until now is a step of its own.
        CommitTyping();
        var before = Document;
        Document = work(Document);
        if (Document.Equals(before))
        {
            Document = before;
            return;
        }
        history.Record(before);
        AfterChange();
    }

    /// <summary>The board was changed. Make everything else match, and say so.</summary>
    private void AfterChange()
    {
        Selection = Selection.Where(id => Document.Item(id) is not null).ToImmutableHashSet();
        if (EditingCard is { } typing && Document.Item(typing) is null) EndEditingIfNeeded();
        SyncViews();
        if (EditingCard is not null) editingBefore = Document;
        Host?.WhiteboardDidChange(this);
        Changed?.Invoke();
    }

    public bool CanUndo => history.CanUndo;

    public bool CanRedo => history.CanRedo;

    public void Undo()
    {
        isNudging = false;
        if (!IsEditable) return;
        CommitTyping();
        if (history.Undo(Document) is not { } before) return;
        Document = before;
        AfterChange();
        TypingWasInterrupted();
    }

    public void Redo()
    {
        isNudging = false;
        if (!IsEditable || history.Redo(Document) is not { } after) return;
        Document = after;
        AfterChange();
        TypingWasInterrupted();
    }

    /// <summary>
    /// Put a whole board in place of this one, as part of a step begun
    /// already: what a drag does at each move of the pointer.
    /// </summary>
    private void SetWithinStep(BoardDocument changed)
    {
        if (!IsEditable || changed.Equals(Document)) return;
        Document = changed;
        AfterChange();
    }

    /// <summary>
    /// Keep the board as it is, for a change that is made in many small
    /// parts: a drag. <see cref="ForgetStep"/> throws it away if nothing
    /// came of it.
    /// </summary>
    private void BeginStep()
    {
        CommitTyping();
        history.Record(Document);
    }

    private void ForgetStep() => history.ForgetLast();

    // Selection

    /// <summary>Select these things, and the whole of every group any of them is in.</summary>
    public void Select(IEnumerable<string> ids)
    {
        var present = ids.Where(id => Document.Item(id) is { Kind.IsUnknown: false });
        var whole = Document.WithGroups(present);
        if (whole.SetEquals(Selection)) return;
        isNudging = false;
        Selection = whole;
        Surface.Overlay.InvalidateVisual();
        Changed?.Invoke();
    }

    // Views

    internal BoardItemView? ViewOf(string id) => views.GetValueOrDefault(id);

    /// <summary>
    /// Make the views match the document: one for each thing, kept from
    /// before where there was one, in the document's order.
    /// </summary>
    private void SyncViews()
    {
        var ordered = new List<BoardItemView>(Document.Items.Length);
        var kept = new Dictionary<string, BoardItemView>();
        foreach (var item in Document.Items)
        {
            var view = views.GetValueOrDefault(item.Id) is { } had && Matches(had, item) ? had : MakeView(item);
            kept[item.Id] = view;
            ordered.Add(view);
        }
        views.Clear();
        foreach (var (id, view) in kept) views[id] = view;
        foreach (var item in Document.Items) Show(item);
        Surface.Canvas.SetThings(ordered);
        LayoutThings();
        Surface.Overlay.InvalidateVisual();
    }

    private static bool Matches(BoardItemView view, BoardItem item) => item.Kind switch
    {
        BoardKind.Card => view is WhiteboardCardView,
        BoardKind.Link => view is BoardLinkView,
        BoardKind.Shape => view is BoardShapeView,
        BoardKind.Arrow => view is BoardArrowView,
        BoardKind.Ink => view is BoardInkView,
        _ => view is BoardUnknownView,
    };

    private BoardItemView MakeView(BoardItem item)
    {
        BoardItemView made = item.Kind switch
        {
            BoardKind.Card => new WhiteboardCardView(item.Id, this),
            BoardKind.Link => new BoardLinkView(item.Id),
            BoardKind.Shape => new BoardShapeView(item.Id),
            BoardKind.Arrow => new BoardArrowView(item.Id),
            BoardKind.Ink => new BoardInkView(item.Id),
            _ => new BoardUnknownView(item.Id),
        };
        made.Board = this;
        return made;
    }

    private void Show(BoardItem item)
    {
        if (!views.TryGetValue(item.Id, out var view)) return;
        switch (item.Kind)
        {
            case BoardKind.Card card when view is WhiteboardCardView shown:
                shown.Color = card.Color;
                shown.Show(card.Blocks);
                shown.Editor.IsEditable = IsEditable && EditingCard == item.Id;
                break;
            case BoardKind.Link link when view is BoardLinkView shown:
                shown.Note = Host?.NoteNamed(this, link.NoteId);
                break;
            case BoardKind.Shape shape when view is BoardShapeView shown:
                shown.Outline = shape.Outline;
                shown.Color = shape.Color;
                break;
            case BoardKind.Arrow arrow when view is BoardArrowView shown:
                shown.Heads = arrow.Heads;
                shown.Color = arrow.Color;
                break;
            case BoardKind.Ink ink when view is BoardInkView shown:
                shown.Points = ink.Points;
                shown.Stroke = ink.Width;
                shown.Color = ink.Color;
                break;
        }
    }

    /// <summary>Ask the app again what each link's note is called.</summary>
    public void RefreshLinks()
    {
        foreach (var item in Document.Items)
        {
            if (item.Kind is BoardKind.Link) Show(item);
        }
    }

    /// <summary>
    /// Put every view where the document says. Cards first: an arrow joined
    /// to a card needs to know how tall the card's text has made it.
    /// </summary>
    internal void LayoutThings()
    {
        if (isLayingOut) return;
        isLayingOut = true;
        try
        {
            var layout = new BoardLayout();
            foreach (var item in Document.Items)
            {
                if (item.Kind is BoardKind.Card card && views.GetValueOrDefault(item.Id) is WhiteboardCardView view)
                {
                    layout.CardHeights[item.Id] = view.PageHeight(card.Frame.Width) - BoardLayout.CardPadding * 2;
                }
            }
            Layout = layout;
            foreach (var item in Document.Items)
            {
                if (!views.TryGetValue(item.Id, out var view)) continue;
                view.Frame = Document.FrameOf(item, layout) ?? new Rect(0, 0, 0, 0);
                if (view is BoardArrowView arrow && Document.EndsOf(item, layout) is { } ends)
                {
                    arrow.From = ends.From;
                    arrow.To = ends.To;
                }
            }
            Surface.Canvas.InvalidateArrange();
            Surface.Overlay.InvalidateVisual();
        }
        finally
        {
            isLayingOut = false;
        }
    }

    /// <summary>A card's text became taller or shorter.</summary>
    internal void CardHeightChanged(string id)
    {
        if (!isLayingOut) LayoutThings();
    }

    // What is in view

    /// <summary>The size of what the pane shows, as the screen measures it.</summary>
    private Size Screen
    {
        get
        {
            var size = Surface.RenderSize;
            return size.Width > 1 && size.Height > 1 ? size : new Size(800, 600);
        }
    }

    /// <summary>What can be seen of the board, in the board's own measure.</summary>
    public Rect VisibleBoard => new(Origin, new Size(Screen.Width / Zoom, Screen.Height / Zoom));

    private void Moved()
    {
        Surface.ShowPlace();
        Changed?.Invoke();
    }

    /// <summary>Move what is in view by this much of the board.</summary>
    public void Pan(Vector by)
    {
        Origin += by;
        Moved();
    }

    /// <summary>Put a point of the board in the middle of the pane.</summary>
    public void Center(Point on)
    {
        var visible = VisibleBoard;
        Origin = new Point(on.X - visible.Width / 2, on.Y - visible.Height / 2);
        Moved();
    }

    /// <summary>Where the reader is.</summary>
    public BoardPlace Place => new(Origin, Zoom);

    public void Restore(BoardPlace place)
    {
        placing = Placing.Back;
        placeBack = place;
        PlaceIfPossible();
    }

    /// <summary>
    /// Put the board in view, if that is still to be done and can be: a
    /// board just loaded, a new one with its origin in the middle and an
    /// old one fitted to the pane and no closer than its true size, or back
    /// where the reader was. Not before the pane has a size, which comes
    /// after the board has its document. Once.
    /// </summary>
    internal void PlaceIfPossible()
    {
        if (Surface.RenderSize.Width <= 1 || Surface.RenderSize.Height <= 1) return;
        var wanted = placing;
        placing = Placing.Done;
        switch (wanted)
        {
            case Placing.Fresh:
                if (Document.Bounds(Layout) is null)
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
                Zoom = Math.Clamp(placeBack.Zoom, LeastZoom, MostZoom);
                Origin = placeBack.Origin;
                Moved();
                break;
        }
    }

    // Zoom

    public void ZoomIn() => ZoomTo(Zoom * ZoomStep, null);

    public void ZoomOut() => ZoomTo(Zoom / ZoomStep, null);

    public void ActualSize() => ZoomTo(1, null);

    /// <summary>
    /// Zoom, keeping a point of the board where it is on the screen: the
    /// middle of what is in view, when none is given.
    /// </summary>
    public void ZoomTo(double scale, Point? around)
    {
        scale = Math.Clamp(scale, LeastZoom, MostZoom);
        var visible = VisibleBoard;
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
    /// Show everything on the board, with a margin, and no closer than its
    /// true size.
    /// </summary>
    public void ZoomToFit()
    {
        if (Document.Bounds(Layout) is not { } bounds)
        {
            Zoom = 1;
            Center(default);
            return;
        }
        var all = new Rect(bounds.X - FitMargin, bounds.Y - FitMargin, bounds.Width + FitMargin * 2, bounds.Height + FitMargin * 2);
        var screen = Screen;
        Zoom = Math.Clamp(Math.Min(Math.Min(screen.Width / all.Width, screen.Height / all.Height), 1), LeastZoom, MostZoom);
        Center(new Point(all.X + all.Width / 2, all.Y + all.Height / 2));
    }

    // Focus

    internal void CardDidFocus(string id)
    {
        Host?.WhiteboardWillBeUsed(this);
        Host?.WhiteboardDidFocus(this);
    }

    internal void CanvasDidFocus()
    {
        Host?.WhiteboardWillBeUsed(this);
        Host?.WhiteboardDidFocus(this);
    }

    /// <summary>
    /// The board's window became the one the keyboard goes to. The board
    /// may have had the keyboard in it all along, so nothing else says that
    /// it is about to be worked on.
    /// </summary>
    internal void WindowBecameActive() => Host?.WhiteboardWillBeUsed(this);
}
