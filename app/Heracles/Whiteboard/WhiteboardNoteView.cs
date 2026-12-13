using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Shapes;
using Heracles.Model;
using Heracles.Workspaces;

namespace Heracles.Whiteboard;

/// <summary>A whiteboard in a pane: its bar, and its canvas, as wide and as tall as the pane.</summary>
internal sealed class WhiteboardNoteView : DockPanel
{
    private readonly AppModel model;
    private readonly Workspace workspace;
    private readonly string leafId;
    private readonly WhiteboardCoordinator coordinator;
    private readonly WhiteboardBar bar;

    public WhiteboardController Board => coordinator.Board;

    internal WhiteboardCoordinator Coordinator => coordinator;

    internal WhiteboardBar Bar => bar;

    public WhiteboardNoteView(AppModel model, Workspace workspace, string leafId, Note note)
    {
        this.model = model;
        this.workspace = workspace;
        this.leafId = leafId;
        coordinator = new WhiteboardCoordinator(model)
        {
            // Working on a board makes its pane the one the next note opens in.
            OnFocus = () => workspace.Tree = workspace.Tree.Focus(leafId),
            OnOpen = (noteId, beside) =>
            {
                workspace.Tree = workspace.Tree.Focus(leafId);
                workspace.Open(noteId, beside ? SplitTarget.Right : null);
            },
            PlaceFor = id => workspace.BoardPlaces.TryGetValue(id, out var place) ? place : null,
            KeepPlace = (id, place) => workspace.BoardPlaces[id] = place,
        };
        coordinator.Board.Surface.Id("Whiteboard:" + leafId);

        bar = new WhiteboardBar(coordinator.Board);
        SetDock(bar, Dock.Top);
        Children.Add(bar);
        var line = new Border { Height = 1, Background = Ui.Hairline };
        SetDock(line, Dock.Top);
        Children.Add(line);
        Children.Add(coordinator.Board.Surface);

        Update(note);
    }

    /// <summary>Show the note as it is now. Called whenever the library or a document changes.</summary>
    public void Update(Note note)
    {
        // On first showing, when the pane shows another board, and when
        // another window, or another pane of this one, saved the board.
        coordinator.Show(note.Id, editable: !note.Trashed, model.DocumentChangeFor(note.Id));
        // A note a link names may have another name.
        coordinator.LibraryChanged();
        workspace.Register(coordinator.Board, leafId);
        bar.Refresh();
    }

    /// <summary>The pane is going away: what was changed is saved, and where the reader was is kept.</summary>
    public void Close()
    {
        coordinator.Dispose();
        workspace.Unregister(coordinator.Board, leafId);
    }
}

/// <summary>The bar over a board's canvas: the tools, the colour, and the zoom.</summary>
internal sealed class WhiteboardBar : DockPanel
{
    private readonly WhiteboardController board;
    private readonly Dictionary<BoardTool, Button> tools = [];
    private readonly Button colour;
    private readonly Ellipse colourDot = new() { Width = 14, Height = 14 };
    private readonly TextBlock zoom;
    private readonly List<Button> changing = [];

    internal IReadOnlyDictionary<BoardTool, Button> ToolButtons => tools;

    internal Button ColourButton => colour;

    internal TextBlock ZoomLabel => zoom;

    public WhiteboardBar(WhiteboardController board)
    {
        this.board = board;
        Margin = new Thickness(22, 4, 32, 6);
        LastChildFill = false;

        var left = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var tool in BoardTool.All)
        {
            var button = Ui.QuietButton(Icon(tool), () => board.Perform(BoardCommand.Tool(tool)), $"{tool.Title} ({tool.Key})")
                .Id("BoardTool:" + tool.Name).Named(tool.Title);
            button.Width = 30;
            button.Height = 26;
            button.Padding = new Thickness(0);
            button.Margin = new Thickness(0, 0, 2, 0);
            tools[tool] = button;
            changing.Add(button);
            left.Children.Add(button);
        }

        // The colour of what is selected, and of what is made next.
        colour = Ui.QuietButton(colourDot, ShowColours, "The colour of what is selected, and of what is made next")
            .Id("BoardColour").Named("Colour");
        colour.Padding = new Thickness(7, 5, 7, 5);
        colour.Margin = new Thickness(8, 0, 0, 0);
        changing.Add(colour);
        left.Children.Add(colour);
        SetDock(left, Dock.Left);
        Children.Add(left);

        var right = new StackPanel { Orientation = Orientation.Horizontal };
        right.Children.Add(BarButton(0xE71F, "Zoom out", "BoardZoomOut", () => board.Perform(BoardCommand.ZoomOut)));
        zoom = new TextBlock
        {
            MinWidth = 44,
            TextAlignment = TextAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Opacity = 0.7,
        }.Id("BoardZoom").Named("Zoom");
        right.Children.Add(zoom);
        right.Children.Add(BarButton(0xE8A3, "Zoom in", "BoardZoomIn", () => board.Perform(BoardCommand.ZoomIn)));
        right.Children.Add(BarButton(0xE9A6, "Show the whole board", "BoardZoomFit", () => board.Perform(BoardCommand.ZoomToFit)));
        SetDock(right, Dock.Right);
        Children.Add(right);

        board.Changed += Refresh;
        Refresh();
    }

    private static Button BarButton(int glyph, string says, string id, Action pressed)
    {
        var button = Ui.QuietButton(Ui.Glyph(((char)glyph).ToString(), 14), pressed, says).Id(id).Named(says);
        button.Padding = new Thickness(7, 5, 7, 5);
        return button;
    }

    /// <summary>A tool's picture: a symbol of the system's icon font, or for a shape the shape itself.</summary>
    internal static FrameworkElement Icon(BoardTool tool)
    {
        if (tool.Kind == BoardTool.Kinds.Shape)
        {
            var outline = new System.Windows.Shapes.Path
            {
                // Each as it is drawn on a board, but for a rectangle's corners,
                // which at this size would make an oval of it.
                Data = tool.Outline switch
                {
                    BoardShape.Rectangle => new RectangleGeometry(new Rect(1, 2.5, 14, 11), 1.5, 1.5),
                    BoardShape.Ellipse => new EllipseGeometry(new Rect(1, 3, 14, 10)),
                    _ => BoardShapeView.OutlineOf(BoardShape.Diamond, new Rect(1, 1, 14, 14)),
                },
                StrokeThickness = 1.3,
                Width = 16,
                Height = 16,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            };
            outline.SetResourceReference(Shape.StrokeProperty, "TextFillColorPrimaryBrush");
            return outline;
        }
        var glyph = tool.Kind switch
        {
            BoardTool.Kinds.Select => 0xE8B0,
            BoardTool.Kinds.Card => 0xE8A5,
            BoardTool.Kinds.Sticky => 0xE70B,
            BoardTool.Kinds.Arrow => 0xEBE7,
            _ => 0xED63,
        };
        var symbol = Ui.Glyph(((char)glyph).ToString(), 14);
        symbol.HorizontalAlignment = HorizontalAlignment.Center;
        symbol.VerticalAlignment = VerticalAlignment.Center;
        return symbol;
    }

    /// <summary>Make the bar say what the board now has: the tool in hand, the colour, the zoom.</summary>
    public void Refresh()
    {
        foreach (var (tool, button) in tools)
        {
            var chosen = board.Tool == tool;
            button.Background = chosen ? Ui.Accent(0.22) : Brushes.Transparent;
            AutomationProperties.SetItemStatus(button, chosen ? "chosen" : "");
        }
        foreach (var button in changing) button.IsEnabled = board.IsEditable;
        // The colour the tool in hand makes next.
        var next = board.Tool == BoardTool.Sticky ? board.StickyColor : board.Color;
        colourDot.Fill = BoardPalette.Brush(next, BoardPalette.IsDark(this));
        AutomationProperties.SetItemStatus(colour, next.ToString().ToLowerInvariant());
        zoom.Text = $"{Math.Round(board.Zoom * 100)}%";
        // It is named "Zoom", so how far is said as its state.
        AutomationProperties.SetItemStatus(zoom, zoom.Text);
    }

    /// <summary>The colours, under the colour's button.</summary>
    private void ShowColours()
    {
        var menu = ColourMenu();
        menu.PlacementTarget = colour;
        menu.Placement = PlacementMode.Bottom;
        menu.IsOpen = true;
    }

    internal ContextMenu ColourMenu()
    {
        var menu = new ContextMenu();
        foreach (var item in ColourItems(board, BoardPalette.IsDark(this))) menu.Items.Add(item);
        return menu;
    }

    /// <summary>A menu item for each colour, and one for none: for the bar, and for the menu bar.</summary>
    internal static IEnumerable<object> ColourItems(WhiteboardController board, bool dark)
    {
        foreach (var each in BoardPalette.All)
        {
            var item = Ui.Item(BoardPalette.Title(each), () => board.Perform(BoardCommand.Color(each)))
                .Id("BoardColour:" + each.ToString().ToLowerInvariant());
            item.Icon = new Ellipse { Width = 12, Height = 12, Fill = BoardPalette.Brush(each, dark) };
            item.IsEnabled = board.CanPerform(BoardCommand.Color(each));
            yield return item;
        }
        yield return new Separator();
        var none = Ui.Item("None", () => board.Perform(BoardCommand.Color(null))).Id("BoardColour:none");
        none.IsEnabled = board.CanPerform(BoardCommand.Color(null));
        yield return none;
    }
}
