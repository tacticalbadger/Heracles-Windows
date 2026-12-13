using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Heracles.Whiteboard;

/// <summary>
/// A whiteboard as its pane shows it: the paper, the canvas with
/// everything on it seen through a zoom and a place, and over that a panel
/// that is not zoomed, for what floats over a card's text.
///
/// It answers for every click on it, wherever the click lands, except in
/// the card that is being typed in, and it has the keyboard while no card
/// does.
/// </summary>
internal sealed class BoardSurface : FrameworkElement
{
    /// <summary>How far apart the dots are.</summary>
    public const double Grid = 24;

    private readonly WhiteboardController controller;
    private readonly MatrixTransform lens = new();
    private readonly DrawingBrush dots;
    private Window? window;
    private bool isPanningByButton;

    public BoardCanvas Canvas { get; }

    public BoardOverlayView Overlay { get; }

    /// <summary>
    /// Lies over the canvas and is not magnified with it. What floats over
    /// a card's text is put here: the slash menu. It takes a click only
    /// where one of those is.
    /// </summary>
    public Canvas Floating { get; } = new() { Focusable = false };

    /// <summary>
    /// True while the board is drawn to be written out: the dots are the
    /// screen's, and are left out.
    /// </summary>
    public bool IsExporting
    {
        get;
        set
        {
            if (field == value) return;
            field = value;
            InvalidateVisual();
        }
    }

    public BoardSurface(WhiteboardController controller)
    {
        this.controller = controller;
        Overlay = new BoardOverlayView(controller);
        Canvas = new BoardCanvas(Overlay) { RenderTransform = lens };
        Focusable = true;
        FocusVisualStyle = null;
        ClipToBounds = true;
        AllowDrop = true;

        // A faint grid of dots, to show which way the canvas is moving:
        // one dot, laid like tiles.
        var dot = new GeometryDrawing(BoardPalette.Frozen(Colors.Gray, 0.35), null, new RectangleGeometry(new Rect(0, 0, 2, 2)));
        dots = new DrawingBrush(dot)
        {
            TileMode = TileMode.Tile,
            ViewboxUnits = BrushMappingMode.Absolute,
            Viewbox = new Rect(0, 0, Grid, Grid),
            ViewportUnits = BrushMappingMode.Absolute,
            Viewport = new Rect(0, 0, Grid, Grid),
            Stretch = Stretch.Fill,
        };

        AddVisualChild(Canvas);
        AddLogicalChild(Canvas);
        AddVisualChild(Floating);
        AddLogicalChild(Floating);
        ShowPlace();

        // The Edit menu's own items, which go to whatever has the keyboard.
        Bind(ApplicationCommands.Copy, BoardCommand.Copy);
        Bind(ApplicationCommands.Cut, BoardCommand.Cut);
        Bind(ApplicationCommands.Paste, BoardCommand.Paste);
        Bind(ApplicationCommands.SelectAll, BoardCommand.SelectAll);
        Bind(ApplicationCommands.Delete, BoardCommand.Delete);
        Bind(ApplicationCommands.Undo, BoardCommand.Undo);
        Bind(ApplicationCommands.Redo, BoardCommand.Redo);

        controller.Changed += () => Cursor = controller.Tool == BoardTool.Select ? null : Cursors.Cross;
        Loaded += (_, _) =>
        {
            window = Window.GetWindow(this);
            if (window is not null) window.Activated += WindowActivated;
            controller.PlaceIfPossible();
        };
        Unloaded += (_, _) =>
        {
            if (window is not null) window.Activated -= WindowActivated;
            window = null;
        };
    }

    /// <summary>
    /// Have one of the system's commands do something on the board. While
    /// a card is being typed in the command is that card's text's, and the
    /// board leaves it alone.
    /// </summary>
    private void Bind(RoutedUICommand command, BoardCommand does) => CommandBindings.Add(new CommandBinding(
        command,
        (_, e) =>
        {
            if (controller.EditingCard is not null) return;
            controller.Perform(does);
            e.Handled = true;
        },
        (_, e) =>
        {
            if (controller.EditingCard is not null) return;
            e.CanExecute = controller.CanPerform(does);
            e.Handled = true;
        }));

    // A click in a window that is not in front makes it so before it
    // reaches the board, which may have had that window's keyboard all
    // along and so hears of nothing else.
    private void WindowActivated(object? sender, EventArgs e) => controller.WindowBecameActive();

    protected override int VisualChildrenCount => 2;

    protected override Visual GetVisualChild(int index) => index == 0 ? Canvas : Floating;

    protected override System.Collections.IEnumerator LogicalChildren
    {
        get
        {
            yield return Canvas;
            yield return Floating;
        }
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        Canvas.Measure(availableSize);
        Floating.Measure(availableSize);
        return new Size(0, 0);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        Canvas.Arrange(new Rect(finalSize));
        Floating.Arrange(new Rect(finalSize));
        return finalSize;
    }

    protected override void OnRenderSizeChanged(SizeChangedInfo sizeInfo)
    {
        base.OnRenderSizeChanged(sizeInfo);
        controller.PlaceIfPossible();
    }

    /// <summary>Show the board through the controller's zoom and place.</summary>
    public void ShowPlace()
    {
        var zoom = controller.Zoom;
        var origin = controller.Origin;
        lens.Matrix = new Matrix(zoom, 0, 0, zoom, -origin.X * zoom, -origin.Y * zoom);
        // A dot is two units across, with its middle on the grid.
        dots.Viewport = new Rect((-1 - origin.X) * zoom, (-1 - origin.Y) * zoom, Grid * zoom, Grid * zoom);
        var shown = zoom >= 0.4;
        if (shown != dotsShown)
        {
            dotsShown = shown;
            InvalidateVisual();
        }
        // A handle is the same size on the screen at every zoom.
        Overlay.InvalidateVisual();
    }

    private bool dotsShown = true;

    protected override void OnRender(DrawingContext context)
    {
        var all = new Rect(RenderSize);
        context.DrawRectangle(BoardPalette.Frozen(BoardPalette.Paper(BoardPalette.IsDark(this))), null, all);
        // Too small to be worth drawing when the board is far away.
        if (!IsExporting && dotsShown) context.DrawRectangle(dots, null, all);
    }

    /// <summary>A point of this view as a point of the board.</summary>
    public Point OnBoard(Point here) => new(here.X / controller.Zoom + controller.Origin.X, here.Y / controller.Zoom + controller.Origin.Y);

    // The mouse

    private Point BoardPoint(MouseEventArgs e) => OnBoard(e.GetPosition(this));

    protected override void OnMouseDown(MouseButtonEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Handled) return;
        if (e.ChangedButton == MouseButton.Middle)
        {
            // The wheel pressed and dragged moves the canvas, as Space and a drag do.
            isPanningByButton = true;
            controller.BeginPan(BoardPoint(e));
            CaptureMouse();
            e.Handled = true;
            return;
        }
        if (e.ChangedButton != MouseButton.Left) return;
        controller.PointerDown(BoardPoint(e), Keyboard.Modifiers, e.ClickCount);
        // The keyboard is the board's unless the press went into a card's text.
        if (controller.EditingCard is null && !IsKeyboardFocused) Focus();
        CaptureMouse();
        e.Handled = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (!IsMouseCaptured) return;
        if (e.LeftButton != MouseButtonState.Pressed && !(isPanningByButton && e.MiddleButton == MouseButtonState.Pressed)) return;
        controller.PointerDragged(BoardPoint(e), Keyboard.Modifiers);
    }

    protected override void OnMouseUp(MouseButtonEventArgs e)
    {
        base.OnMouseUp(e);
        if (!IsMouseCaptured) return;
        if (e.ChangedButton != MouseButton.Left && !(isPanningByButton && e.ChangedButton == MouseButton.Middle)) return;
        isPanningByButton = false;
        ReleaseMouseCapture();
        controller.PointerUp(BoardPoint(e), Keyboard.Modifiers);
        e.Handled = true;
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        // The press ended somewhere this view was never told of.
        if (controller.IsDragging) controller.PointerUp(BoardPoint(e), ModifierKeys.None);
        isPanningByButton = false;
    }

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        base.OnMouseWheel(e);
        if (e.Handled) return;
        var modifiers = Keyboard.Modifiers;
        if ((modifiers & ModifierKeys.Control) != 0)
        {
            // With Control the wheel zooms, about the place under the pointer.
            controller.ScrollZoom(e.Delta / 120.0 * 0.1, BoardPoint(e));
        }
        else
        {
            // Without, it moves the canvas: down and up, or with Shift across.
            var by = -e.Delta * 0.4 / controller.Zoom;
            controller.Pan((modifiers & ModifierKeys.Shift) != 0 ? new Vector(by, 0) : new Vector(0, by));
        }
        e.Handled = true;
    }

    // The keyboard

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        // A card's text has the keyboard: its keys are its own.
        if (e.Handled || !IsKeyboardFocused) return;
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        var modifiers = Keyboard.Modifiers;
        if (key == Key.Space && (modifiers & (ModifierKeys.Control | ModifierKeys.Alt)) == 0)
        {
            // Space held: a drag moves the canvas.
            controller.IsSpaceDown = true;
            e.Handled = true;
            return;
        }
        if (controller.KeyDown(key, modifiers)) e.Handled = true;
    }

    protected override void OnKeyUp(KeyEventArgs e)
    {
        base.OnKeyUp(e);
        if (e.Key == Key.Space) controller.IsSpaceDown = false;
    }

    protected override void OnGotKeyboardFocus(KeyboardFocusChangedEventArgs e)
    {
        base.OnGotKeyboardFocus(e);
        if (ReferenceEquals(e.NewFocus, this)) controller.CanvasDidFocus();
    }

    protected override void OnLostKeyboardFocus(KeyboardFocusChangedEventArgs e)
    {
        base.OnLostKeyboardFocus(e);
        controller.IsSpaceDown = false;
    }

    // Drags from outside: a note from the sidebar, and picture files from Explorer

    protected override void OnDragEnter(DragEventArgs e)
    {
        base.OnDragEnter(e);
        Answer(e);
    }

    protected override void OnDragOver(DragEventArgs e)
    {
        base.OnDragOver(e);
        Answer(e);
    }

    private void Answer(DragEventArgs e)
    {
        if (e.Handled) return;
        e.Effects = controller.DragEffects(e.Data);
        e.Handled = true;
    }

    protected override void OnDrop(DragEventArgs e)
    {
        base.OnDrop(e);
        if (e.Handled) return;
        e.Effects = controller.TakeDrop(e.Data, OnBoard(e.GetPosition(this))) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new BoardSurfacePeer(this, controller);
}

/// <summary>What a screen reader, and the checks, are told of a whiteboard.</summary>
internal sealed class BoardSurfacePeer(BoardSurface surface, WhiteboardController controller)
    : FrameworkElementAutomationPeer(surface), IInvokeProvider
{
    protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Pane;

    protected override string GetClassNameCore() => nameof(BoardSurface);

    protected override string GetNameCore() => "Whiteboard";

    /// <summary>What is on the board and how it is seen: "4 things, 1 selected, select, 100%".</summary>
    protected override string GetItemStatusCore()
    {
        var things = controller.Document.Items.Count(item => !item.Kind.IsUnknown);
        var says = things == 1 ? "1 thing" : $"{things} things";
        if (!controller.Selection.IsEmpty) says += $", {controller.Selection.Count} selected";
        if (controller.EditingCard is not null) says += ", typing in a card";
        return $"{says}, {controller.Tool.Name}, {Math.Round(controller.Zoom * 100)}%";
    }

    protected override bool IsControlElementCore() => true;

    protected override bool IsContentElementCore() => true;

    public override object? GetPattern(PatternInterface patternInterface) =>
        patternInterface == PatternInterface.Invoke ? this : base.GetPattern(patternInterface);

    /// <summary>
    /// What a click in the middle of what is in view would do: with a tool
    /// in hand, make its thing there. For whoever cannot point.
    /// </summary>
    public void Invoke() => controller.ClickInTheMiddle();
}
