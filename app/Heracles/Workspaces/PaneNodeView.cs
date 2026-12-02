using System.Globalization;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using Heracles.Model;

namespace Heracles.Workspaces;

/// <summary>
/// The panes of a window, drawn from its tree: splits within splits, down to
/// the panes themselves. A pane's view is kept while the pane exists. The
/// frame of splits around the panes is rebuilt only when the shape of the
/// tree changes, so a change of tabs or of a note never moves the keyboard.
///
/// Over the frame lies the tint that shows where a pane or a tab being
/// dragged would land, on a pane or on a whole group of panes.
/// </summary>
internal sealed class PaneHost : Border
{
    private const double DividerThickness = 5;

    private readonly AppModel model;
    private readonly Workspace workspace;
    private readonly Dictionary<string, PaneLeafView> views = [];

    /// <summary>What each pane and each split is drawn as, for the tint to be laid over.</summary>
    private readonly Dictionary<string, FrameworkElement> drawn = [];
    private readonly Border frame = new();
    private readonly Canvas over = new() { IsHitTestVisible = false };
    private readonly PaneDropTint tint = new();
    private string shape = "";

    public PaneHost(AppModel model, Workspace workspace)
    {
        this.model = model;
        this.workspace = workspace;

        over.Children.Add(tint);
        var layers = new Grid();
        layers.Children.Add(frame);
        layers.Children.Add(over);
        Child = layers;

        workspace.PaneDragChanged += ShowDrag;
        Render();
    }

    public void Render()
    {
        var tree = workspace.Tree;
        var wanted = Shape(tree.Root);
        if (wanted != shape)
        {
            shape = wanted;
            var focused = Keyboard.FocusedElement as UIElement;

            // Take every pane out of the old frame before building the new one.
            // A lone pane is the frame's own child; panes in a split are
            // children of its grid. An element still attached anywhere cannot
            // be placed again.
            frame.Child = null;
            foreach (var view in views.Values) (view.Parent as Panel)?.Children.Remove(view);
            var live = tree.Leaves.Select(leaf => leaf.Id).ToHashSet();
            foreach (var gone in views.Keys.Where(id => !live.Contains(id)).ToList())
            {
                views[gone].Close();
                views.Remove(gone);
            }
            drawn.Clear();
            frame.Child = Build(tree.Root);

            if (focused is { IsVisible: true } && focused is DependencyObject element && IsAncestorOf(element)) focused.Focus();
        }
        foreach (var leaf in tree.Leaves)
        {
            if (views.TryGetValue(leaf.Id, out var view)) view.Update(leaf);
        }
    }

    /// <summary>The editor in a pane, if that pane is showing a note that has one.</summary>
    public Heracles.Editor.BlockEditorController? EditorFor(string leafId) => views.GetValueOrDefault(leafId)?.Editor;

    /// <summary>A pane's view, while the pane exists.</summary>
    internal PaneLeafView? ViewFor(string leafId) => views.GetValueOrDefault(leafId);

    /// <summary>Where the tint is drawn, measured from this view's top left. Null while nothing is tinted.</summary>
    internal Rect? TintFrame => tint.Frame;

    /// <summary>The window is going: every pane saves what was typed in it.</summary>
    public void Close()
    {
        workspace.PaneDragChanged -= ShowDrag;
        foreach (var view in views.Values) view.Close();
    }

    /// <summary>
    /// A drag began or ended, or the place under it changed. While one is in
    /// flight every pane's note is covered by what takes the drop, and the
    /// place it would land is tinted.
    /// </summary>
    private void ShowDrag()
    {
        var dragging = workspace.PaneDrag is not null;
        foreach (var view in views.Values) view.IsTakingDrops = dragging;

        Rect? part = null;
        if (dragging && workspace.PaneDropPlace is { } place && drawn.TryGetValue(PaneDropZones.NodeOf(place), out var on)
            && PaneDropZones.Tint(place, PaneDropZones.NodeOf(place), on.RenderSize) is { } within)
        {
            var origin = on.TranslatePoint(new Point(0, 0), over);
            part = new Rect(origin.X + within.X, origin.Y + within.Y, within.Width, within.Height);
        }
        tint.Show(part);
    }

    /// <summary>The frame of the tree as text: which splits hold which panes, and their shares.</summary>
    private static string Shape(PaneNode node) => node switch
    {
        PaneLeaf leaf => leaf.Id,
        PaneSplit split => (split.Axis == SplitAxis.Horizontal ? "h" : "v") + split.Id + "["
            + string.Join(",", split.Children.Select(Shape)) + "|"
            + string.Join(",", split.Ratios.Select(ratio => ratio.ToString("F4", CultureInfo.InvariantCulture))) + "]",
        _ => "",
    };

    private FrameworkElement Build(PaneNode node)
    {
        if (node is PaneLeaf leaf)
        {
            if (!views.TryGetValue(leaf.Id, out var view))
            {
                view = new PaneLeafView(model, workspace, leaf.Id);
                views[leaf.Id] = view;
            }
            view.IsTakingDrops = workspace.PaneDrag is not null;
            drawn[leaf.Id] = view;
            return view;
        }
        var split = (PaneSplit)node;
        var horizontal = split.Axis == SplitAxis.Horizontal;
        var grid = new Grid();
        for (var index = 0; index < split.Children.Length; index++)
        {
            if (index > 0)
            {
                var before = index - 1;
                AddTrack(grid, horizontal, new GridLength(DividerThickness));
                var divider = new GridSplitter
                {
                    ResizeBehavior = GridResizeBehavior.PreviousAndNext,
                    ResizeDirection = horizontal ? GridResizeDirection.Columns : GridResizeDirection.Rows,
                    HorizontalAlignment = HorizontalAlignment.Stretch,
                    VerticalAlignment = VerticalAlignment.Stretch,
                    Cursor = horizontal ? Cursors.SizeWE : Cursors.SizeNS,
                    Focusable = false,
                }.Id("Divider:" + split.Id + ":" + before);
                divider.Background = Ui.Hairline;
                divider.DragCompleted += (_, _) => TakeShares(split, grid, horizontal, before);
                Place(divider, horizontal, index * 2 - 1);
                grid.Children.Add(divider);
            }
            AddTrack(grid, horizontal, new GridLength(split.Shares[index], GridUnitType.Star));
            var child = Build(split.Children[index]);
            Place(child, horizontal, index * 2);
            grid.Children.Add(child);
        }
        drawn[split.Id] = grid;
        return grid;
    }

    private static void AddTrack(Grid grid, bool horizontal, GridLength length)
    {
        if (horizontal) grid.ColumnDefinitions.Add(new ColumnDefinition { Width = length });
        else grid.RowDefinitions.Add(new RowDefinition { Height = length });
    }

    private static void Place(UIElement element, bool horizontal, int track)
    {
        if (horizontal) Grid.SetColumn(element, track);
        else Grid.SetRow(element, track);
    }

    /// <summary>
    /// After a divider is let go, the two panes beside it have what they now
    /// measure, within what a pane may be dragged down to. The rest keep
    /// what they had.
    /// </summary>
    private void TakeShares(PaneSplit split, Grid grid, bool horizontal, int divider)
    {
        var sizes = new List<double>();
        for (var index = 0; index < split.Children.Length; index++)
        {
            sizes.Add(horizontal ? grid.ColumnDefinitions[index * 2].ActualWidth : grid.RowDefinitions[index * 2].ActualHeight);
        }
        workspace.Tree = workspace.Tree.SetRatios(split.Id, Dragged(split.Shares, sizes, divider));
    }

    /// <summary>
    /// A split's shares once the divider after pane <paramref name="divider"/>
    /// has been dragged and the panes measure <paramref name="sizes"/>.
    /// </summary>
    internal static IReadOnlyList<double> Dragged(IReadOnlyList<double> shares, IReadOnlyList<double> sizes, int divider)
    {
        var total = sizes.Sum();
        if (total <= 0 || sizes.Count != shares.Count || divider < 0 || divider >= sizes.Count) return shares;
        return PaneSplit.Resized(shares, divider, sizes[divider] / total - shares[divider]);
    }
}
