using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Shapes;
using Heracles.Model;
using Heracles.Whiteboard;
using Heracles.Workspaces;

namespace Heracles.MindMap;

/// <summary>
/// A mind map in a pane: its bar, and its canvas as wide and as tall as the
/// pane. Built as <see cref="WhiteboardNoteView"/> is.
/// </summary>
internal sealed class MindMapNoteView : DockPanel
{
    private readonly AppModel model;
    private readonly Workspace workspace;
    private readonly string leafId;
    private readonly MindMapCoordinator coordinator;
    private readonly MindMapBar bar;

    public MindMapController Map => coordinator.Map;

    internal MindMapCoordinator Coordinator => coordinator;

    internal MindMapBar Bar => bar;

    public MindMapNoteView(AppModel model, Workspace workspace, string leafId, Note note)
    {
        this.model = model;
        this.workspace = workspace;
        this.leafId = leafId;
        coordinator = new MindMapCoordinator(model)
        {
            // Working on a map makes its pane the one the next note opens in.
            OnFocus = () => workspace.Tree = workspace.Tree.Focus(leafId),
            OnOpen = (noteId, beside) =>
            {
                workspace.Tree = workspace.Tree.Focus(leafId);
                workspace.Open(noteId, beside ? SplitTarget.Right : null);
            },
            PlaceFor = id => workspace.MapPlaces.TryGetValue(id, out var place) ? place : null,
            KeepPlace = (id, place) => workspace.MapPlaces[id] = place,
        };
        coordinator.Map.Surface.Id("MindMap:" + leafId);

        bar = new MindMapBar(coordinator.Map);
        SetDock(bar, Dock.Top);
        Children.Add(bar);
        var line = new Border { Height = 1, Background = Ui.Hairline };
        SetDock(line, Dock.Top);
        Children.Add(line);
        Children.Add(coordinator.Map.Surface);

        Update(note);
    }

    /// <summary>Show the note as it is now. Called whenever the library or a document changes.</summary>
    public void Update(Note note)
    {
        // On first showing, when the pane shows another map, and when
        // another window, or another pane of this one, saved the map.
        coordinator.Show(note.Id, editable: !note.Trashed, model.DocumentChangeFor(note.Id));
        // A note a topic stands for may have another name.
        coordinator.LibraryChanged();
        workspace.Register(coordinator.Map, leafId);
        // A map just made opens ready to type in its centre.
        if (model.FreshMindMap == note.Id)
        {
            model.FreshMindMap = null;
            coordinator.Map.TypeInFreshCentre();
        }
        bar.Refresh();
    }

    /// <summary>The pane is going away: what was typed and changed is saved, and where the reader was is kept.</summary>
    public void Close()
    {
        coordinator.Dispose();
        workspace.Unregister(coordinator.Map, leafId);
    }
}

/// <summary>
/// The bar over a map's canvas: what can be added, what a topic carries,
/// the colour, the shape, the look, the view and the zoom. Every button is
/// greyed out by the same answer the menus read.
/// </summary>
internal sealed class MindMapBar : StackPanel
{
    private readonly MindMapController map;
    private readonly List<(Button Button, MapCommand Command)> commands = [];
    private readonly Button colour;
    private readonly Ellipse colourDot = new() { Width = 14, Height = 14 };
    private readonly Button shape;
    private readonly Button look;
    private readonly Button asMap;
    private readonly Button asOutline;
    private readonly TextBlock zoom;
    private readonly List<Button> zooms = [];
    private readonly DockPanel findRow;
    private readonly Border findLine;
    private readonly TextBlock found;
    private readonly Button previous;
    private readonly Button next;

    internal Button ColourButton => colour;

    internal Button ShapeButton => shape;

    internal Button LookButton => look;

    internal TextBlock ZoomLabel => zoom;

    internal TextBlock FoundLabel => found;

    internal FrameworkElement FindRow => findRow;

    internal Button? ButtonFor(MapCommandKind kind) => commands.FirstOrDefault(each => each.Command.Kind == kind).Button;

    public MindMapBar(MindMapController map)
    {
        this.map = map;
        Orientation = Orientation.Vertical;

        var tools = new DockPanel { Margin = new Thickness(22, 4, 32, 6), LastChildFill = false };
        var left = new StackPanel { Orientation = Orientation.Horizontal };
        left.Children.Add(CommandButton(Drawn("M2,6 h5 v4 h-5 z M7,8 h3 M10,6 h4 v4 h-4 z"), "Add Child", "Add a child (Tab)", MapCommandKind.AddChild));
        left.Children.Add(CommandButton(
            Drawn("M2,8 h3 M5,4 v8 M5,4 h3 M5,12 h3 M8,2 h6 v4 h-6 z M8,10 h6 v4 h-6 z"), "Add Sibling", "Add a sibling (Enter)",
            MapCommandKind.AddSibling, gap: true));
        left.Children.Add(CommandButton(
            Drawn("M3,13 C3,5 13,11 13,3 M10,3 h3 v3"), "Relationship", "Draw a relationship from the selected topic (Ctrl+L)",
            MapCommandKind.Relationship));
        left.Children.Add(CommandButton(
            Drawn("M2,4 h12 v8 h-12 z", dashed: true), "Boundary", "Put a boundary round the selected topics", MapCommandKind.Boundary));
        left.Children.Add(CommandButton(
            Drawn("M4,2 c2,0 2,1 2,3 s0,3 2,3 c-2,0 -2,1 -2,3 s0,3 -2,3 M10.5,6 h4 v4 h-4 z"), "Summary", "Sum up the selected topics",
            MapCommandKind.Summary, gap: true));
        left.Children.Add(CommandButton(Symbol(0xE73A), "Checkbox", "Give the selected topics a checkbox", MapCommandKind.Checkbox));
        left.Children.Add(CommandButton(Symbol(0xE7C1), "Marker", "Add a marker", MapCommandKind.Marker));
        left.Children.Add(CommandButton(Symbol(0xE70B), "Note", "Write a note on the selected topic", MapCommandKind.Note, gap: true));

        // The colour of every topic selected.
        colour = Ui.QuietButton(colourDot, () => Open(ColourMenu(), colour!), "The colour of the selected topics").Id("MapColour").Named("Colour");
        Size(colour);
        left.Children.Add(colour);
        // The map's shape, or a branch's, with the one it has ticked.
        shape = Ui.QuietButton(
                Drawn("M2,6.5 h4 v3 h-4 z M6,8 h2 M8,3 v10 M8,3 h2 M8,13 h2 M8,8 h2 M10,1.5 h4 v3 h-4 z M10,6.5 h4 v3 h-4 z M10,11.5 h4 v3 h-4 z"),
                () => Open(ShapeMenu(), shape!), "The shape of the map, or of the selected branch")
            .Id("MapShape").Named("Shape");
        Size(shape);
        left.Children.Add(shape);
        // The look of the whole map.
        look = Ui.QuietButton(Symbol(0xE790), () => Open(LookMenu(), look!), "How the whole map is drawn").Id("MapLook").Named("Look");
        Size(look);
        look.Margin = new Thickness(0, 0, 10, 0);
        left.Children.Add(look);

        // The map, or the same topics as an outline.
        asMap = ViewButton("Map", "MapViewMap", "Show the map", on: false);
        asOutline = ViewButton("Outline", "MapViewOutline", "Show the same topics as an outline (Ctrl+Shift+O)", on: true);
        left.Children.Add(asMap);
        left.Children.Add(asOutline);
        DockPanel.SetDock(left, Dock.Left);
        tools.Children.Add(left);

        var right = new StackPanel { Orientation = Orientation.Horizontal };
        right.Children.Add(ZoomButton(0xE71F, "Zoom out", "MapZoomOut", MapCommandKind.ZoomOut));
        zoom = new TextBlock
        {
            MinWidth = 44,
            TextAlignment = TextAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Opacity = 0.7,
        }.Id("MapZoom").Named("Zoom");
        right.Children.Add(zoom);
        right.Children.Add(ZoomButton(0xE8A3, "Zoom in", "MapZoomIn", MapCommandKind.ZoomIn));
        right.Children.Add(ZoomButton(0xE9A6, "Show the whole map", "MapZoomFit", MapCommandKind.ZoomToFit));
        DockPanel.SetDock(right, Dock.Right);
        tools.Children.Add(right);
        Children.Add(tools);

        // Find in Mind Map: a row of the bar of its own while it lasts, so
        // that it crowds none of the tools in a narrow pane.
        findLine = new Border { Height = 1, Background = Ui.Hairline, Visibility = Visibility.Collapsed };
        Children.Add(findLine);
        findRow = new DockPanel { Margin = new Thickness(32, 6, 32, 6), LastChildFill = false, Visibility = Visibility.Collapsed };
        var field = map.FindField;
        field.MinWidth = 140;
        field.Width = 220;
        field.VerticalAlignment = VerticalAlignment.Center;
        field.ToolTip = "Find in this map. Enter for the next, Shift+Enter for the one before.";
        DockPanel.SetDock(field, Dock.Left);
        findRow.Children.Add(field);
        found = new TextBlock { Margin = new Thickness(8, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center, Opacity = 0.7 }
            .Id("MapFound").Named("Found");
        DockPanel.SetDock(found, Dock.Left);
        findRow.Children.Add(found);
        previous = Ui.QuietButton(Ui.Glyph(((char)0xE70E).ToString(), 12), () => map.FindNext(backward: true), "The one before (Shift+Enter)")
            .Id("MapFindPrevious").Named("Previous");
        Size(previous);
        DockPanel.SetDock(previous, Dock.Left);
        findRow.Children.Add(previous);
        next = Ui.QuietButton(Ui.Glyph(((char)0xE70D).ToString(), 12), () => map.FindNext(), "The next (Enter)").Id("MapFindNext").Named("Next");
        Size(next);
        DockPanel.SetDock(next, Dock.Left);
        findRow.Children.Add(next);
        var done = Ui.QuietButton("Done", map.EndFinding, "Stop finding (Esc)").Id("MapFindDone").Named("Done");
        done.Padding = new Thickness(10, 4, 10, 4);
        DockPanel.SetDock(done, Dock.Right);
        findRow.Children.Add(done);
        Children.Add(findRow);

        map.Changed += Refresh;
        Refresh();
    }

    private static void Size(Button button)
    {
        button.Width = 30;
        button.Height = 26;
        button.Padding = new Thickness(0);
        button.Margin = new Thickness(0, 0, 2, 0);
    }

    /// <summary>A symbol of the system's icon font.</summary>
    private static FrameworkElement Symbol(int glyph)
    {
        var symbol = Ui.Glyph(((char)glyph).ToString(), 14);
        symbol.HorizontalAlignment = HorizontalAlignment.Center;
        symbol.VerticalAlignment = VerticalAlignment.Center;
        return symbol;
    }

    /// <summary>
    /// A picture drawn here, sixteen units square, in the colour of the
    /// text: for what the system's icon font has no symbol of.
    /// </summary>
    internal static FrameworkElement Drawn(string outline, bool dashed = false)
    {
        var path = new System.Windows.Shapes.Path
        {
            Data = Geometry.Parse(outline),
            StrokeThickness = 1.2,
            StrokeLineJoin = PenLineJoin.Round,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            Width = 16,
            Height = 16,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };
        if (dashed) path.StrokeDashArray = [2, 2];
        path.SetResourceReference(Shape.StrokeProperty, "TextFillColorPrimaryBrush");
        return path;
    }

    private Button CommandButton(FrameworkElement icon, string title, string says, MapCommandKind kind, bool gap = false)
    {
        MapCommand command = kind;
        var button = Ui.QuietButton(icon, () => map.Perform(command), says).Id("MapDo:" + kind).Named(title);
        Size(button);
        if (gap) button.Margin = new Thickness(0, 0, 10, 0);
        commands.Add((button, command));
        return button;
    }

    private Button ZoomButton(int glyph, string says, string id, MapCommandKind kind)
    {
        var button = Ui.QuietButton(Ui.Glyph(((char)glyph).ToString(), 14), () => map.Perform(kind), says).Id(id).Named(says);
        button.Padding = new Thickness(7, 5, 7, 5);
        zooms.Add(button);
        commands.Add((button, kind));
        return button;
    }

    private Button ViewButton(string title, string id, string says, bool on)
    {
        // A button and not a switch: the view it shows is what the map
        // says, and a switch flipped by a screen reader presses nothing.
        var button = Ui.QuietButton(
            title,
            () =>
            {
                if (map.CanPerform(MapCommand.Outline(on))) map.Perform(MapCommand.Outline(on));
            },
            says).Id(id).Named(title);
        button.Padding = new Thickness(9, 3, 9, 3);
        button.Margin = new Thickness(0, 0, 2, 0);
        button.VerticalAlignment = VerticalAlignment.Center;
        return button;
    }

    private static void Open(ContextMenu menu, Button under)
    {
        menu.PlacementTarget = under;
        menu.Placement = PlacementMode.Bottom;
        menu.IsOpen = true;
    }

    /// <summary>Make the bar say what the map now has, and offer what can now be done.</summary>
    public void Refresh()
    {
        foreach (var (button, command) in commands) button.IsEnabled = map.IsEditable && map.CanPerform(command);
        // Zooming changes nothing of the map: a map in the trash zooms too.
        foreach (var button in zooms) button.IsEnabled = map.CanPerform(commands.First(each => ReferenceEquals(each.Button, button)).Command);

        var shown = map.SelectionInOrder.Where(map.Document.Topics.ContainsKey).Select(id => map.Document.ColorOf(id)).FirstOrDefault();
        colourDot.Fill = shown is { } tint ? MapColours.Brush(map.Colours.Of(tint)) : MapColours.Brush(map.Colours.Secondary);
        AutomationProperties.SetItemStatus(colour, shown?.ToString().ToLowerInvariant() ?? "none");
        colour.IsEnabled = map.IsEditable && map.CanPerform(MapCommand.Color(null));
        shape.IsEnabled = map.IsEditable && map.CanPerform(MapCommand.Shape(MapStructure.Map));
        AutomationProperties.SetItemStatus(shape, map.CurrentShape is { } current ? MapNames.Name(current) : "same");
        look.IsEnabled = map.IsEditable && map.CanPerform(MapCommand.Look(MapLookName.Classic));
        AutomationProperties.SetItemStatus(look, MapNames.Name(map.Document.Look));

        var outline = map.IsOutline;
        asMap.Background = outline ? Brushes.Transparent : Ui.Accent(0.22);
        asOutline.Background = outline ? Ui.Accent(0.22) : Brushes.Transparent;
        AutomationProperties.SetItemStatus(asMap, outline ? "" : "chosen");
        AutomationProperties.SetItemStatus(asOutline, outline ? "chosen" : "");

        zoom.Text = $"{Math.Round(map.Zoom * 100)}%";
        // It is named "Zoom", so how far is said as its state.
        AutomationProperties.SetItemStatus(zoom, zoom.Text);

        var finding = map.IsFinding;
        findRow.Visibility = findLine.Visibility = finding ? Visibility.Visible : Visibility.Collapsed;
        found.Text = map.FoundCount;
        AutomationProperties.SetItemStatus(found, found.Text);
        previous.IsEnabled = next.IsEnabled = map.Found.Count > 0;
    }

    // The menus under the bar's buttons, which the menu bar lists too

    internal ContextMenu ColourMenu()
    {
        var menu = new ContextMenu();
        foreach (var item in ColourItems(map)) menu.Items.Add(item);
        return menu;
    }

    internal ContextMenu ShapeMenu()
    {
        var menu = new ContextMenu();
        foreach (var item in ShapeItems(map)) menu.Items.Add(item);
        return menu;
    }

    internal ContextMenu LookMenu()
    {
        var menu = new ContextMenu();
        foreach (var item in LookItems(map)) menu.Items.Add(item);
        return menu;
    }

    private static MenuItem Item(MindMapController map, string title, MapCommand command, string id)
    {
        var item = Ui.Item(title, () => map.Perform(command), enabled: map.IsEditable && map.CanPerform(command)).Id(id);
        return item;
    }

    /// <summary>A menu item for each colour, and one for none.</summary>
    internal static IEnumerable<object> ColourItems(MindMapController map)
    {
        foreach (var each in BoardPalette.All)
        {
            var item = Item(map, BoardPalette.Title(each), MapCommand.Color(each), "MapColour:" + each.ToString().ToLowerInvariant());
            item.Icon = new Ellipse { Width = 12, Height = 12, Fill = MapColours.Brush(map.Colours.Of(each)) };
            yield return item;
        }
        yield return new Separator();
        yield return Item(map, "None", MapCommand.Color(null), "MapColour:none");
    }

    /// <summary>A menu item for each shape, the one the map or the branch has ticked, and one for the map's own.</summary>
    internal static IEnumerable<object> ShapeItems(MindMapController map)
    {
        foreach (var each in MapMenuItem.ShapeOrder)
        {
            var item = Item(map, MapMenuItem.ShapeTitle(each), MapCommand.Shape(each), "MapShape:" + MapNames.Name(each));
            item.IsCheckable = true;
            item.IsChecked = map.CurrentShape == each;
            yield return item;
        }
        yield return new Separator();
        var same = Item(map, "Same as the Map", MapCommand.Shape(null), "MapShape:same");
        same.IsCheckable = true;
        same.IsChecked = same.IsEnabled && map.CurrentShape is null;
        yield return same;
    }

    /// <summary>A menu item for each look, the map's ticked.</summary>
    internal static IEnumerable<object> LookItems(MindMapController map)
    {
        foreach (var each in Enum.GetValues<MapLookName>())
        {
            var item = Item(map, MapLook.Title(each), MapCommand.Look(each), "MapLook:" + MapNames.Name(each));
            item.IsCheckable = true;
            item.IsChecked = map.Document.Look == each;
            yield return item;
        }
    }
}
