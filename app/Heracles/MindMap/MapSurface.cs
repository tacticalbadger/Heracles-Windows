using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Heracles.Editor;

namespace Heracles.MindMap;

/// <summary>
/// A mind map as its pane shows it: the paper, the map seen through a zoom
/// and a place, the marks of what the pointer is doing drawn over it, the
/// one text box a title is typed in, and over all of that a panel that is
/// not zoomed, for the menu, a topic's note and the button back to the
/// whole map.
///
/// The Mac's canvas is the document of a scroll view that magnifies, and
/// draws the part of itself that is dirty. Here the map is drawn once into
/// a picture WPF keeps, and drawn again only when the map changes: moving
/// and zooming change how the picture is shown, and the marks of a drag are
/// a second, small picture over it.
///
/// It answers for every click on it, wherever the click lands, except in
/// the title being typed and in what floats over it, and it has the
/// keyboard while neither does.
/// </summary>
internal sealed class MapSurface : FrameworkElement
{
    /// <summary>How much wider than its title the text box is, for the caret after the last letter.</summary>
    public const double CaretRoom = 2;

    /// <summary>The most topics a screen reader, and the checks, are told of one by one.</summary>
    public const int MostTopicsToldOf = 400;

    private static readonly DependencyProperty ThemeSurfaceProperty = DependencyProperty.Register(
        nameof(ThemeSurfaceProperty), typeof(Brush), typeof(MapSurface),
        new PropertyMetadata(null, (surface, _) =>
        {
            // In the app the theme is found at once, while the surface is
            // still being made and its map has no surface yet.
            if (surface is MapSurface { isMade: true } made) made.controller.ColoursMayHaveChanged();
        }));

    private sealed class Layer(Action<DrawingContext> draw) : FrameworkElement
    {
        protected override void OnRender(DrawingContext context) => draw(context);
    }

    private readonly MindMapController controller;
    private readonly MatrixTransform lens = new();
    private readonly Layer map;
    private readonly Layer overlay;
    private Window? window;
    private bool isMade;
    private bool isPanningByButton;
    private double shownZoom = 1;
    private Color paper;

    /// <summary>
    /// Lies over the map and is magnified with it: the text box a title is
    /// typed in is put here, at the title's own place on the map.
    /// </summary>
    public Canvas TextLayer { get; } = new() { Focusable = false };

    /// <summary>
    /// Lies over the map and is not magnified with it. What floats is put
    /// here: the menu, a topic's note, the button back to the whole map.
    /// It takes a click only where one of those is.
    /// </summary>
    public Canvas Floating { get; } = new() { Focusable = false };

    /// <summary>Where on the map the title being typed was last put.</summary>
    public Point TextBoxOrigin { get; private set; }

    public MapSurface(MindMapController controller)
    {
        this.controller = controller;
        map = new Layer(context => new MapDrawing(controller).DrawMap(context)) { IsHitTestVisible = false, RenderTransform = lens };
        overlay = new Layer(context => new MapDrawing(controller).DrawOverlay(context)) { IsHitTestVisible = false, RenderTransform = lens };
        TextLayer.RenderTransform = lens;
        Focusable = true;
        FocusVisualStyle = null;
        ClipToBounds = true;
        AllowDrop = true;
        paper = controller.Colours.Paper;

        foreach (var child in Children)
        {
            AddVisualChild(child);
            AddLogicalChild(child);
        }
        ShowPlace();

        // The Edit menu's own items, which go to whatever has the keyboard.
        Bind(ApplicationCommands.Copy, MapCommandKind.Copy);
        Bind(ApplicationCommands.Cut, MapCommandKind.Cut);
        Bind(ApplicationCommands.Paste, MapCommandKind.Paste);
        Bind(ApplicationCommands.SelectAll, MapCommandKind.SelectAll);
        Bind(ApplicationCommands.Delete, MapCommandKind.Delete);
        Bind(ApplicationCommands.Undo, MapCommandKind.Undo);
        Bind(ApplicationCommands.Redo, MapCommandKind.Redo);

        // The window going light or dark changes this, and so says so.
        SetResourceReference(ThemeSurfaceProperty, "SolidBackgroundFillColorBaseBrush");

        Loaded += (_, _) =>
        {
            window = Window.GetWindow(this);
            if (window is not null) window.Activated += WindowActivated;
            controller.SurfaceWasLoaded();
        };
        Unloaded += (_, _) =>
        {
            if (window is not null) window.Activated -= WindowActivated;
            window = null;
        };
        isMade = true;
    }

    private FrameworkElement[] Children => [map, overlay, TextLayer, Floating];

    /// <summary>
    /// Have one of the system's commands do something on the map. While a
    /// title or a note is being typed in the command is that text's, and
    /// the map leaves it alone.
    /// </summary>
    private void Bind(RoutedUICommand command, MapCommandKind does) => CommandBindings.Add(new CommandBinding(
        command,
        (_, e) =>
        {
            if (!IsKeyboardFocused) return;
            if (controller.CanPerform(does)) controller.Perform(does);
            e.Handled = true;
        },
        (_, e) =>
        {
            if (!IsKeyboardFocused) return;
            e.CanExecute = controller.CanPerform(does);
            e.Handled = true;
        }));

    // A click in a window that is not in front makes it so before it
    // reaches the map, which may have had that window's keyboard all along
    // and so hears of nothing else.
    private void WindowActivated(object? sender, EventArgs e) => controller.WindowBecameActive();

    protected override int VisualChildrenCount => 4;

    protected override Visual GetVisualChild(int index) => Children[index];

    protected override System.Collections.IEnumerator LogicalChildren => Children.GetEnumerator();

    protected override Size MeasureOverride(Size availableSize)
    {
        foreach (var child in Children) child.Measure(availableSize);
        return new Size(0, 0);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        foreach (var child in Children) child.Arrange(new Rect(finalSize));
        return finalSize;
    }

    protected override void OnRenderSizeChanged(SizeChangedInfo sizeInfo)
    {
        base.OnRenderSizeChanged(sizeInfo);
        controller.Viewport.PlaceIfPossible();
        controller.PaneWidthMayHaveChanged();
    }

    // What is shown

    /// <summary>Show the map through the controller's zoom and place.</summary>
    public void ShowPlace()
    {
        var zoom = controller.Zoom;
        var origin = controller.Viewport.Origin;
        lens.Matrix = new Matrix(zoom, 0, 0, zoom, -origin.X * zoom, -origin.Y * zoom);
        if (zoom == shownZoom) return;
        shownZoom = zoom;
        // A ring round what is selected is as thick on the screen at every zoom.
        overlay.InvalidateVisual();
    }

    /// <summary>The map changed, or how it is drawn did: its picture is made again.</summary>
    public void InvalidateMap()
    {
        map.InvalidateVisual();
        if (paper == controller.Colours.Paper) return;
        paper = controller.Colours.Paper;
        InvalidateVisual();
    }

    /// <summary>What is selected, hovered over or dragged changed: the marks over the map are drawn again.</summary>
    public void InvalidateOverlay() => overlay.InvalidateVisual();

    protected override void OnRender(DrawingContext context) =>
        context.DrawRectangle(MapColours.Brush(paper), null, new Rect(RenderSize));

    /// <summary>
    /// Put the text box over the title it holds: where the map draws that
    /// title, and as wide as it was measured, so that it breaks where the
    /// map would draw it break.
    /// </summary>
    public void PlaceTextBox(Rect rect)
    {
        var box = controller.TextBox;
        TextBoxOrigin = rect.TopLeft;
        // The words of a text box begin a little in from its edge.
        Canvas.SetLeft(box, rect.X - EditorTheme.TextPadding);
        Canvas.SetTop(box, rect.Y);
        box.Width = Math.Max(rect.Width, 1) + 2 * EditorTheme.TextPadding + CaretRoom;
    }

    /// <summary>A point of this view as a point of the map.</summary>
    public Point OnMap(Point here) => controller.Viewport.OnCanvas(here);

    // The mouse

    private Point MapPoint(MouseEventArgs e) => OnMap(e.GetPosition(this));

    /// <summary>Whether something happened in what floats over the map, which answers for itself.</summary>
    private bool IsInFloating(object? source)
    {
        for (var at = source as DependencyObject; at is not null && !ReferenceEquals(at, this);)
        {
            if (ReferenceEquals(at, Floating)) return true;
            at = at is Visual or System.Windows.Media.Media3D.Visual3D
                ? VisualTreeHelper.GetParent(at) ?? LogicalTreeHelper.GetParent(at)
                : LogicalTreeHelper.GetParent(at);
        }
        return false;
    }

    protected override void OnMouseDown(MouseButtonEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Handled || IsInFloating(e.OriginalSource)) return;
        if (e.ChangedButton == MouseButton.Middle)
        {
            // The wheel pressed and dragged moves the map, as Space and a drag do.
            isPanningByButton = true;
            controller.BeginPan(MapPoint(e));
            CaptureMouse();
            e.Handled = true;
            return;
        }
        if (e.ChangedButton != MouseButton.Left) return;
        // The keyboard is the map's before the press means anything: a
        // title being typed ends as it does when the keyboard leaves it.
        if (!IsKeyboardFocused) Focus();
        controller.PointerDown(MapPoint(e), Keyboard.Modifiers, e.ClickCount);
        if (controller.IsPressing) CaptureMouse();
        e.Handled = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (!IsMouseCaptured)
        {
            // With no button down: the fold dot of the topic under the pointer.
            if (e.LeftButton == MouseButtonState.Released && !IsInFloating(e.OriginalSource)) controller.PointerMoved(MapPoint(e));
            return;
        }
        if (e.LeftButton != MouseButtonState.Pressed && !(isPanningByButton && e.MiddleButton == MouseButtonState.Pressed)) return;
        controller.PointerDragged(MapPoint(e), Keyboard.Modifiers);
    }

    protected override void OnMouseUp(MouseButtonEventArgs e)
    {
        base.OnMouseUp(e);
        if (e.ChangedButton == MouseButton.Right && !e.Handled && !IsMouseCaptured && !IsInFloating(e.OriginalSource))
        {
            // The right-click menu: what a topic can carry, or, on empty
            // canvas, what can be put there.
            if (!IsKeyboardFocused) Focus();
            OpenContextMenu(MapPoint(e));
            e.Handled = true;
            return;
        }
        if (!IsMouseCaptured) return;
        if (e.ChangedButton != MouseButton.Left && !(isPanningByButton && e.ChangedButton == MouseButton.Middle)) return;
        isPanningByButton = false;
        controller.PointerUp(MapPoint(e), Keyboard.Modifiers);
        ReleaseMouseCapture();
        e.Handled = true;
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        // The press ended somewhere this view was never told of: nothing is done.
        if (controller.IsPressing) controller.CancelPointer();
        isPanningByButton = false;
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        controller.Hovered = null;
    }

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        base.OnMouseWheel(e);
        if (e.Handled || IsInFloating(e.OriginalSource)) return;
        var modifiers = Keyboard.Modifiers;
        if ((modifiers & ModifierKeys.Control) != 0)
        {
            // With Control the wheel zooms, about the place under the pointer.
            controller.ScrollZoom(e.Delta / 120.0 * 0.1, MapPoint(e));
        }
        else
        {
            // Without, it moves the map: down and up, or with Shift across.
            var by = -e.Delta * 0.4 / controller.Zoom;
            controller.Viewport.Pan((modifiers & ModifierKeys.Shift) != 0 ? new Vector(by, 0) : new Vector(0, by));
        }
        e.Handled = true;
    }

    private void OpenContextMenu(Point point)
    {
        var menu = controller.ContextMenuAt(point);
        if (menu.Items.Count == 0) return;
        menu.PlacementTarget = this;
        menu.IsOpen = true;
    }

    // The keyboard

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        // A title or a note has the keyboard: its keys are its own.
        if (e.Handled || !IsKeyboardFocused) return;
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        var modifiers = Keyboard.Modifiers;
        // Escape lets go of a drag in hand before it means anything else.
        if (key == Key.Escape && controller.CancelPointer())
        {
            e.Handled = true;
            return;
        }
        // Space held: a drag moves the map. What it types is the map's too.
        if (key == Key.Space && (modifiers & (ModifierKeys.Control | ModifierKeys.Alt)) == 0) controller.IsSpaceDown = true;
        if (key == Key.Apps || (key == Key.F10 && modifiers == ModifierKeys.Shift))
        {
            // The menu key: the menu of what is selected, beside it.
            OpenContextMenu(controller.MenuPoint);
            e.Handled = true;
            return;
        }
        if (controller.KeyDown(key, modifiers, e.IsRepeat)) e.Handled = true;
    }

    protected override void OnTextInput(TextCompositionEventArgs e)
    {
        base.OnTextInput(e);
        if (e.Handled || !IsKeyboardFocused) return;
        if (controller.TextTyped(e.Text)) e.Handled = true;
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
        if (!ReferenceEquals(e.OldFocus, this)) return;
        // A Space let go of somewhere else is never heard of here.
        controller.IsSpaceDown = false;
        controller.CanvasLostKeyboard();
    }

    // Drags from outside: a note from the sidebar, and picture files from
    // Explorer. While one is over the map, where it would land is marked.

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
        e.Effects = controller.DragHovers(e.Data, OnMap(e.GetPosition(this)));
        e.Handled = true;
    }

    protected override void OnDragLeave(DragEventArgs e)
    {
        base.OnDragLeave(e);
        controller.DragEnded();
    }

    protected override void OnDrop(DragEventArgs e)
    {
        base.OnDrop(e);
        if (e.Handled) return;
        e.Effects = controller.TakeDrop(e.Data, OnMap(e.GetPosition(this))) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new MapSurfacePeer(this, controller);
}

/// <summary>What a screen reader, and the checks, are told of a mind map.</summary>
internal sealed class MapSurfacePeer(MapSurface surface, MindMapController controller)
    : FrameworkElementAutomationPeer(surface), ISelectionProvider
{
    private readonly Dictionary<string, MapTopicPeer> topics = new(StringComparer.Ordinal);

    public MapSurface Surface => surface;

    protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Pane;

    protected override string GetClassNameCore() => nameof(MapSurface);

    protected override string GetNameCore() => "Mind map";

    /// <summary>
    /// What is on the map and how it is seen: "7 topics, 1 selected, map,
    /// classic, 100%", and then whatever is open on it.
    /// </summary>
    protected override string GetItemStatusCore()
    {
        var map = controller.Document;
        var count = map.Topics.Count;
        List<string> says = [count == 1 ? "1 topic" : $"{count} topics"];
        if (map.Boundaries.Count > 0) says.Add(map.Boundaries.Count == 1 ? "1 boundary" : $"{map.Boundaries.Count} boundaries");
        if (map.Relations.Count > 0) says.Add(map.Relations.Count == 1 ? "1 relationship" : $"{map.Relations.Count} relationships");
        says.Add($"{controller.Selection.Count} selected");
        says.Add(controller.IsOutline ? "outline" : MapNames.Name(controller.Document.StructureOf(controller.Document.RootId)));
        says.Add(MapNames.Name(map.Look));
        says.Add($"{Math.Round(controller.Zoom * 100)}%");
        if (controller.Typing is not null) says.Add("typing");
        if (controller.Branch is not null) says.Add("branch");
        if (controller.NoteSheet is not null) says.Add("note");
        if (controller.IsMenuOpen) says.Add("menu");
        if (controller.IsFinding) says.Add($"found {controller.FoundCount}");
        if (!controller.IsEditable) says.Add("read only");
        return string.Join(", ", says);
    }

    protected override bool IsControlElementCore() => true;

    protected override bool IsContentElementCore() => true;

    public override object? GetPattern(PatternInterface patternInterface) =>
        patternInterface == PatternInterface.Selection ? this : base.GetPattern(patternInterface);

    /// <summary>
    /// The title being typed and what floats, which are views, and then the
    /// topics, which are only drawn: each as it reads, where it is.
    /// </summary>
    protected override List<AutomationPeer> GetChildrenCore()
    {
        var children = base.GetChildrenCore() ?? [];
        var layout = controller.Layout;
        var shown = new HashSet<string>(StringComparer.Ordinal);
        foreach (var id in layout.Order.Take(MapSurface.MostTopicsToldOf))
        {
            if (!controller.Document.Topics.ContainsKey(id)) continue;
            shown.Add(id);
            if (!topics.TryGetValue(id, out var peer)) topics[id] = peer = new MapTopicPeer(this, controller, id);
            children.Add(peer);
        }
        foreach (var gone in topics.Keys.Where(id => !shown.Contains(id)).ToList()) topics.Remove(gone);
        return children;
    }

    internal MapTopicPeer? PeerOf(string id) => topics.GetValueOrDefault(id);

    // What is selected

    public bool CanSelectMultiple => true;

    public bool IsSelectionRequired => false;

    public IRawElementProviderSimple[] GetSelection()
    {
        // The peers are made when the children are asked for.
        _ = GetChildren();
        return [.. controller.SelectionInOrder.Select(PeerOf).OfType<MapTopicPeer>().Select(ProviderFromPeer)];
    }

    internal IRawElementProviderSimple Provider => ProviderFromPeer(this);
}

/// <summary>
/// One topic of a map, for a screen reader and the checks: its title, where
/// it is on the screen, what it carries, and a way to select it without a
/// pointer.
/// </summary>
internal sealed class MapTopicPeer(MapSurfacePeer owner, MindMapController controller, string id)
    : AutomationPeer, ISelectionItemProvider, IInvokeProvider, IValueProvider
{
    private MapTopic? Topic => controller.Document.Topics.GetValueOrDefault(id);

    protected override string GetAutomationIdCore() => "MapTopic:" + id;

    protected override string GetNameCore()
    {
        if (Topic is not { } topic) return "";
        return controller.Measurer.ShownName(topic)?.Name ?? controller.Document.PlainTitle(id);
    }

    protected override string GetClassNameCore() => "MapTopic";

    protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.TreeItem;

    protected override string GetLocalizedControlTypeCore() => "topic";

    /// <summary>What the topic is and carries, a word each: "main, selected, folded, done, note".</summary>
    protected override string GetItemStatusCore()
    {
        if (Topic is not { } topic) return "";
        var map = controller.Document;
        List<string> says = [];
        if (id == map.RootId) says.Add("centre");
        else if (topic.Summary is not null) says.Add("summary");
        else if (topic.Parent is null) says.Add("floating");
        else says.Add($"level {map.DepthOf(id)}");
        if (controller.Selection.Contains(id)) says.Add("selected");
        if (controller.Typing == id) says.Add("typing");
        if (topic.Folded && map.ChildrenOf(id).Count > 0) says.Add("folded");
        if (topic.Check is { } check) says.Add(check == MapCheck.Done ? "done" : "to do");
        if (topic.Color is { } colour) says.Add("colour " + colour.ToString().ToLowerInvariant());
        if (topic.Structure is { } structure) says.Add("shape " + MapNames.Name(structure));
        if (!topic.Markers.IsEmpty) says.Add("markers " + string.Concat(topic.Markers));
        if (!topic.Labels.IsEmpty) says.Add("labels " + string.Join("|", topic.Labels));
        if (!topic.Note.IsEmpty) says.Add("note");
        if (topic.Href is not null) says.Add("link");
        if (topic.Image is not null) says.Add("picture");
        return string.Join(", ", says);
    }

    protected override Rect GetBoundingRectangleCore()
    {
        var surface = owner.Surface;
        if (!controller.Layout.Frames.TryGetValue(id, out var frame) || PresentationSource.FromVisual(surface) is null) return Rect.Empty;
        var view = controller.Viewport;
        return new Rect(surface.PointToScreen(view.InPane(frame.TopLeft)), surface.PointToScreen(view.InPane(frame.BottomRight)));
    }

    protected override Point GetClickablePointCore()
    {
        var bounds = GetBoundingRectangleCore();
        return bounds.IsEmpty ? new Point(double.NaN, double.NaN) : new Point(bounds.X + bounds.Width / 2, bounds.Y + bounds.Height / 2);
    }

    protected override bool IsOffscreenCore()
    {
        if (!controller.Layout.Frames.TryGetValue(id, out var frame)) return true;
        return !controller.VisibleMap.IntersectsWith(frame);
    }

    public override object? GetPattern(PatternInterface patternInterface) =>
        patternInterface is PatternInterface.SelectionItem or PatternInterface.Invoke or PatternInterface.Value ? this : null;

    protected override List<AutomationPeer>? GetChildrenCore() => null;

    protected override string GetAcceleratorKeyCore() => "";

    protected override string GetAccessKeyCore() => "";

    protected override string GetHelpTextCore() => "";

    protected override string GetItemTypeCore() => "";

    protected override AutomationPeer? GetLabeledByCore() => null;

    protected override AutomationOrientation GetOrientationCore() => AutomationOrientation.None;

    protected override bool HasKeyboardFocusCore() => false;

    protected override bool IsContentElementCore() => true;

    protected override bool IsControlElementCore() => true;

    protected override bool IsEnabledCore() => true;

    protected override bool IsKeyboardFocusableCore() => false;

    protected override bool IsPasswordCore() => false;

    protected override bool IsRequiredForFormCore() => false;

    protected override void SetFocusCore()
    {
        // A topic has no keyboard of its own: its title has it while it is
        // being typed, which a value set by automation asks for first, and
        // otherwise the map has it, with the topic selected.
        if (controller.Typing == id)
        {
            controller.TextBox.Focus();
            return;
        }
        controller.SelectAsAClickWould([id]);
        owner.Surface.Focus();
    }

    // Selecting it

    public bool IsSelected => controller.Selection.Contains(id);

    public IRawElementProviderSimple SelectionContainer => owner.Provider;

    public void Select()
    {
        if (Topic is null) throw new ElementNotAvailableException();
        controller.SelectAsAClickWould([id]);
    }

    public void AddToSelection()
    {
        if (Topic is null) throw new ElementNotAvailableException();
        controller.SelectAsAClickWould([.. controller.Selection, id]);
    }

    public void RemoveFromSelection() => controller.SelectAsAClickWould(controller.Selection.Where(each => each != id));

    /// <summary>What a click on the topic does: it is the one selected.</summary>
    public void Invoke() => Select();

    // Its title, read and set

    public bool IsReadOnly => !controller.IsEditable;

    public string Value => GetNameCore();

    public void SetValue(string value)
    {
        if (!controller.ReplaceTitle(id, value ?? "")) throw new InvalidOperationException("This map cannot be changed.");
    }
}
