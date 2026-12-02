using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Heracles.Model;
using Heracles.Notes;
using Heracles.Sidebar;

namespace Heracles.Workspaces;

/// <summary>
/// One pane: a strip of tabs, and under it the note that is showing, or a
/// line saying none is. It is kept for as long as the pane exists and updated
/// in place, so what is being typed in it survives changes elsewhere.
///
/// A tab is picked up by itself, and the pane, with every tab in it, by the
/// grip at the start of the strip, which is there when the window has more
/// than one pane. Either is let go on a row of tabs, or over a pane's note,
/// where <see cref="PaneDropView"/> takes it.
/// </summary>
internal sealed class PaneLeafView : DockPanel
{
    // Symbols of the system's icon font, written as numbers: they are
    // characters an editor does not show, and a tool that rewrites this file
    // can lose one without it showing (see the notes).
    private static readonly string PageGlyph = ((char)0xE8A5).ToString();
    private static readonly string CloseGlyph = ((char)0xE711).ToString();

    private readonly AppModel model;
    private readonly Workspace workspace;
    private readonly string leafId;
    private readonly Border strip;
    private readonly Landmark grip;
    private readonly StackPanel tabs;
    private readonly ContentControl content;
    private readonly PaneDropView drops;
    private NoteDetailView? detail;
    private Point? pressedAt;
    private Point? gripPressedAt;

    protected override System.Windows.Automation.Peers.AutomationPeer OnCreateAutomationPeer() => new LandmarkPeer(this);

    public PaneLeafView(AppModel model, Workspace workspace, string leafId)
    {
        this.model = model;
        this.workspace = workspace;
        this.leafId = leafId;
        this.Id("Pane:" + leafId);

        tabs = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(8, 4, 8, 4) };
        grip = Grip();
        var row = new DockPanel();
        SetDock(grip, Dock.Left);
        row.Children.Add(grip);
        row.Children.Add(new ScrollViewer
        {
            HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Content = tabs,
        });
        strip = new Border
        {
            BorderThickness = new Thickness(0, 0, 0, 1),
            AllowDrop = true,
            Child = row,
        };
        strip.BorderBrush = Ui.Hairline;
        // Let go past the last tab: it goes to the end.
        TakeDrops(strip, null);
        SetDock(strip, Dock.Top);
        Children.Add(strip);

        // The note, and over it what takes a pane or a tab let go there.
        content = new ContentControl { Focusable = false };
        drops = new PaneDropView(workspace, leafId);
        var under = new Grid();
        under.Children.Add(content);
        under.Children.Add(drops);
        Children.Add(under);

        // A click anywhere in a pane makes it the one the next note opens in.
        PreviewMouseDown += (_, _) => workspace.Tree = workspace.Tree.Focus(leafId);
    }

    public void Update(PaneLeaf leaf)
    {
        var several = workspace.Tree.Leaves.Count > 1;
        var focused = workspace.Tree.FocusedLeafId == leafId;

        tabs.Children.Clear();
        for (var index = 0; index < leaf.Tabs.Length; index++)
        {
            if (model.Library.Note(leaf.Tabs[index]) is { } tabNote) tabs.Children.Add(Tab(leaf, tabNote, index, several));
        }
        // A pane with no tabs still has the row when it has neighbours: the
        // grip it is moved by is there.
        grip.Visibility = several ? Visibility.Visible : Visibility.Collapsed;
        strip.Visibility = leaf.Tabs.IsEmpty && !several ? Visibility.Collapsed : Visibility.Visible;
        // The focused pane's strip is tinted when there is more than one pane.
        strip.Background = focused && several ? Ui.Accent(0.10) : Brushes.Transparent;

        if (leaf.ActiveTab is { } active && model.Library.Note(active) is { } note)
        {
            if (detail is null || detail.NoteId != note.Id)
            {
                // The note that was showing is saved before it is let go.
                detail?.Close();
                detail = new NoteDetailView(model, workspace, leafId, note);
                content.Content = detail;
            }
            else
            {
                detail.Update(note);
                if (!ReferenceEquals(content.Content, detail)) content.Content = detail;
            }
        }
        else
        {
            detail?.Close();
            detail = null;
            content.Content = Empty();
        }
    }

    /// <summary>The editor of the note this pane is showing, if it is showing one that has an editor.</summary>
    public Heracles.Editor.BlockEditorController? Editor => detail?.Editor;

    /// <summary>
    /// Whether the note is covered by what takes a pane or a tab let go over
    /// it. Only while one is being dragged in this window: covered, the note
    /// takes no clicks.
    /// </summary>
    public bool IsTakingDrops
    {
        get => drops.IsTaking;
        set => drops.IsTaking = value;
    }

    /// <summary>What lies over the note for a drag.</summary>
    internal PaneDropView Drops => drops;

    /// <summary>Whether the row of tabs is showing, and whether the grip at its start is.</summary>
    internal bool ShowsTabRow => strip.Visibility == Visibility.Visible;

    internal bool ShowsGrip => grip.Visibility == Visibility.Visible;

    /// <summary>The pane is going: what was typed in it and not yet saved is saved now.</summary>
    public void Close()
    {
        detail?.Close();
        detail = null;
    }

    private FrameworkElement Empty()
    {
        var panel = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center, Opacity = 0.7 };
        panel.Children.Add(Ui.Glyph(PageGlyph, 36));
        panel.Children.Add(new TextBlock { Text = "No Note Open", FontSize = 18, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 10, 0, 4) });
        panel.Children.Add(new TextBlock { Text = "Choose a note in the sidebar, or press Ctrl+K to find one.", HorizontalAlignment = HorizontalAlignment.Center, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center });
        // The whole pane takes the click, not only the words.
        return new Landmark { Background = Brushes.Transparent, Child = panel }.Id("EmptyPane:" + leafId).Named("No Note Open");
    }

    /// <summary>
    /// What the pane is picked up by, with every tab in it. It shows only
    /// when there is somewhere else for the pane to go.
    /// </summary>
    private Landmark Grip()
    {
        var symbol = Ui.Glyph(PaneGrip.Glyph, 12);
        symbol.Opacity = 0.6;
        var handle = new Landmark
        {
            // All of it is the grip, not only the symbol's own strokes.
            Background = Brushes.Transparent,
            Width = 22,
            MinHeight = 24,
            Margin = new Thickness(6, 0, 0, 0),
            Cursor = Cursors.SizeAll,
            ToolTip = PaneGrip.Tip,
            Child = symbol,
            Visibility = Visibility.Collapsed,
        }.Id("PaneGrip:" + leafId).Named(PaneGrip.Name);

        // The grip is small, and a quick hand is out of it before the mouse
        // has moved far enough to count as a drag: it keeps the mouse from
        // the press on.
        handle.MouseLeftButtonDown += (_, e) =>
        {
            gripPressedAt = e.GetPosition(this);
            handle.CaptureMouse();
            e.Handled = true;
        };
        handle.MouseLeftButtonUp += (_, _) =>
        {
            gripPressedAt = null;
            handle.ReleaseMouseCapture();
        };
        handle.MouseMove += (_, e) =>
        {
            if (gripPressedAt is not { } start || e.LeftButton != MouseButtonState.Pressed) return;
            if (!MovedFarEnough(e.GetPosition(this) - start)) return;
            gripPressedAt = null;
            handle.ReleaseMouseCapture();
            Carry(new PaneDrag.Pane(leafId), handle);
        };
        return handle;
    }

    private static bool MovedFarEnough(Vector moved) =>
        Math.Abs(moved.X) >= SystemParameters.MinimumHorizontalDragDistance || Math.Abs(moved.Y) >= SystemParameters.MinimumVerticalDragDistance;

    /// <summary>
    /// A drag begins: the window is told what is dragged, so that its panes
    /// can take it, and is told again when the drag is over, wherever it was
    /// let go. The system's drag returns only then.
    /// </summary>
    private void Carry(PaneDrag drag, DependencyObject from)
    {
        workspace.BeginPaneDrag(drag);
        try { DragDrop.DoDragDrop(from, drag.Data(), DragDropEffects.Move); }
        finally { workspace.EndPaneDrag(); }
    }

    private FrameworkElement Tab(PaneLeaf leaf, Note note, int index, bool several)
    {
        var isActive = leaf.ActiveTab == note.Id;
        var label = new StackPanel { Orientation = Orientation.Horizontal };
        var icon = NoteIcon.For(note, 12);
        icon.Margin = new Thickness(0, 0, 6, 0);
        label.Children.Add(icon);
        var name = Ui.Line(note.DisplayTitle(), isActive ? 1 : 0.7);
        name.MaxWidth = 180;
        label.Children.Add(name);

        var open = Ui.QuietButton(label, () => workspace.Tree = workspace.Tree.Activate(note.Id, leafId), note.DisplayTitle().Length > 28 ? note.DisplayTitle()[..Math.Min(200, note.DisplayTitle().Length)] : null)
            .Id($"Tab:{leafId}:{note.Id}").Named(note.DisplayTitle());
        var close = Ui.QuietButton(Ui.Glyph(CloseGlyph, 8), () => workspace.Tree = workspace.Tree.CloseTab(note.Id, leafId), "Close tab")
            .Id($"TabClose:{leafId}:{note.Id}").Named("Close " + note.DisplayTitle());
        close.Opacity = 0.6;

        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(open);
        row.Children.Add(close);
        var tab = new Border
        {
            Child = row,
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(4, 1, 2, 1),
            Margin = new Thickness(0, 0, 2, 0),
            Background = isActive ? Ui.Accent(0.18) : Brushes.Transparent,
            AllowDrop = true,
        };

        var menu = new ContextMenu();
        menu.Items.Add(Ui.Item("Split Right", () => workspace.Tree = workspace.Tree.Split(leafId, SplitTarget.Right, note.Id, out _)));
        menu.Items.Add(Ui.Item("Split Down", () => workspace.Tree = workspace.Tree.Split(leafId, SplitTarget.Down, note.Id, out _)));
        menu.Items.Add(Ui.Item("Split Left", () => workspace.Tree = workspace.Tree.Split(leafId, SplitTarget.Left, note.Id, out _)));
        menu.Items.Add(Ui.Item("Split Up", () => workspace.Tree = workspace.Tree.Split(leafId, SplitTarget.Up, note.Id, out _)));
        menu.Items.Add(new Separator());
        menu.Items.Add(Ui.Item("Close Tab", () => workspace.Tree = workspace.Tree.CloseTab(note.Id, leafId)));
        menu.Items.Add(Ui.Item("Close Other Tabs", () =>
        {
            var tree = workspace.Tree;
            foreach (var other in leaf.Tabs.Where(other => other != note.Id)) tree = tree.CloseTab(other, leafId);
            workspace.Tree = tree;
        }));
        if (several) menu.Items.Add(Ui.Item("Close Pane", () => workspace.Tree = workspace.Tree.CloseLeaf(leafId)));
        tab.ContextMenu = menu;

        // A tab is picked up once the mouse has moved a little with the button down.
        open.PreviewMouseLeftButtonDown += (_, e) => pressedAt = e.GetPosition(this);
        open.PreviewMouseLeftButtonUp += (_, _) => pressedAt = null;
        open.PreviewMouseMove += (_, e) =>
        {
            if (pressedAt is not { } start || e.LeftButton != MouseButtonState.Pressed) return;
            if (!MovedFarEnough(e.GetPosition(this) - start)) return;
            pressedAt = null;
            Carry(new PaneDrag.Tab(leafId, note.Id), open);
        };
        // Let go on a tab: it goes before that tab.
        TakeDrops(tab, index);
        return tab;
    }

    /// <summary>
    /// A part of the row of tabs takes what is let go on it: on a tab, at
    /// that tab's place; elsewhere in the row, at the end.
    /// </summary>
    private void TakeDrops(UIElement part, int? index)
    {
        var place = new PaneDropPlace.Tabs(leafId, index);
        void Over(object sender, DragEventArgs e)
        {
            e.Effects = workspace.HoverPaneDrag(place) ? DragDropEffects.Move : DragDropEffects.None;
            e.Handled = true;
        }
        part.DragEnter += Over;
        part.DragOver += Over;
        part.DragLeave += (_, e) =>
        {
            workspace.LeavePaneDrop(place);
            e.Handled = true;
        };
        part.Drop += (_, e) =>
        {
            workspace.DropPaneDrag(place);
            e.Handled = true;
        };
    }
}
