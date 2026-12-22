using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using Heracles.Model;
using Heracles.Workspaces;

namespace Heracles.Sidebar;

/// <summary>
/// The sidebar: a search box, and under it the library as a list of rows
/// (favorites, each notebook's tree, the archive, the trash), or the notes
/// that match what was typed. It highlights the note in the focused pane.
/// Choosing a note opens it there, or in a new pane beside it with Ctrl held.
/// </summary>
internal sealed class SidebarView : DockPanel
{
    private readonly AppModel model;
    private readonly Workspace workspace;
    private readonly TextBox search;
    private readonly ListBox list;

    /// <summary>At the foot: what is coming in, while a PDF is read off to the side. A long one takes a while.</summary>
    private readonly TextBlock importing = Ui.Line("", 0.7);
    private readonly DockPanel importingRow = new() { Margin = new Thickness(12, 6, 12, 6), Visibility = Visibility.Collapsed };

    /// <summary>
    /// At the very foot, only when something is wrong with the library's
    /// folder: one quiet line. A click opens Library Location, which says
    /// more.
    /// </summary>
    private readonly TextBlock folderLine = new() { FontSize = 11, Opacity = 0.7, TextWrapping = TextWrapping.Wrap, MaxHeight = 32, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly Button folderRow;

    /// <summary>Opens the window of File ▸ Library Location…. The window this sidebar is in says how.</summary>
    public Action ShowLibraryLocation { get; set; } = () => { };
    private readonly HashSet<string> collapsed = [];
    private readonly Dictionary<string, ListBoxItem> items = [];
    private IReadOnlyList<SidebarRow>? shownRows;
    private bool refreshing;
    private readonly DropMark mark = new();
    private (SidebarRow Row, Point At)? pressed;
    private readonly System.Diagnostics.Stopwatch sinceScroll = System.Diagnostics.Stopwatch.StartNew();

    public SidebarView(AppModel model, Workspace workspace)
    {
        this.model = model;
        this.workspace = workspace;

        var newButton = new Button { Content = Ui.Glyph("", 12), Padding = new Thickness(8, 4, 8, 4), ToolTip = "New", Margin = new Thickness(6, 0, 0, 0) }
            .Id("NewMenu").Named("New");
        var newMenu = new ContextMenu { PlacementTarget = newButton, Placement = PlacementMode.Bottom };
        newMenu.Items.Add(Ui.Item("Page", () => workspace.CreateNote(NoteKind.Page)));
        newMenu.Items.Add(Ui.Item("Section", () => workspace.CreateNote(NoteKind.Section)));
        newMenu.Items.Add(Ui.Item("To-Do List", () => workspace.CreateNote(NoteKind.TodoList)));
        newMenu.Items.Add(Ui.Item("Whiteboard", () => workspace.CreateNote(NoteKind.Whiteboard)));
        newMenu.Items.Add(Ui.Item("Mind Map", () => workspace.CreateNote(NoteKind.MindMap)));
        newMenu.Items.Add(Ui.Item("GitHub Issues", workspace.OpenGitHubBoard));
        newMenu.Items.Add(new Separator());
        newMenu.Items.Add(Ui.Item("Notebook", () => workspace.CreateNote(NoteKind.Notebook)));
        newButton.Click += (_, _) => newMenu.IsOpen = true;

        search = new TextBox { ToolTip = "Search notes" }.Id("SidebarSearch").Named("Search notes");
        // Says what the box is for while it is empty.
        var hint = Ui.Line("Search notes", 0.5);
        hint.IsHitTestVisible = false;
        hint.Margin = new Thickness(11, 0, 0, 0);
        search.TextChanged += (_, _) =>
        {
            hint.Visibility = search.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            Refresh();
        };
        var searchBox = new Grid();
        searchBox.Children.Add(search);
        searchBox.Children.Add(hint);

        var top = new DockPanel { Margin = new Thickness(8, 8, 8, 6) };
        SetDock(newButton, Dock.Right);
        top.Children.Add(newButton);
        top.Children.Add(searchBox);
        SetDock(top, Dock.Top);
        Children.Add(top);

        importing.FontSize = 11;
        importing.TextTrimming = TextTrimming.CharacterEllipsis;
        var busy = new ProgressBar { IsIndeterminate = true, Width = 34, Height = 4, Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
        SetDock(busy, Dock.Left);
        importingRow.Children.Add(busy);
        importingRow.Children.Add(importing);
        importingRow.Id("SidebarImporting");
        // The folder's line is under what is coming in: the last thing in the sidebar.
        var warning = Ui.Glyph(((char)0xE7BA).ToString(), 12);
        warning.Opacity = 0.7;
        warning.VerticalAlignment = VerticalAlignment.Top;
        warning.Margin = new Thickness(0, 2, 6, 0);
        var folderWords = new DockPanel();
        SetDock(warning, Dock.Left);
        folderWords.Children.Add(warning);
        folderWords.Children.Add(folderLine);
        folderRow = Ui.QuietButton(folderWords, () => ShowLibraryLocation()).Id("SidebarFolder");
        folderRow.HorizontalContentAlignment = HorizontalAlignment.Left;
        folderRow.HorizontalAlignment = HorizontalAlignment.Stretch;
        folderRow.Margin = new Thickness(8, 2, 8, 6);
        folderRow.Visibility = Visibility.Collapsed;
        System.Windows.Automation.AutomationProperties.SetHelpText(folderRow, "Opens Library Location");
        SetDock(folderRow, Dock.Bottom);
        Children.Add(folderRow);
        SetDock(importingRow, Dock.Bottom);
        Children.Add(importingRow);

        list = new ListBox { BorderThickness = new Thickness(0), Background = System.Windows.Media.Brushes.Transparent }.Id("Sidebar").Named("Notes");
        ScrollViewer.SetHorizontalScrollBarVisibility(list, ScrollBarVisibility.Disabled);
        list.SelectionChanged += OnSelectionChanged;
        // Notes and notebooks are arranged by dragging them: see "Dragging".
        list.AllowDrop = true;
        list.DragEnter += OnDragOver;
        list.DragOver += OnDragOver;
        list.DragLeave += (_, _) => mark.Clear();
        list.Drop += OnDrop;
        // Where a drop would go is drawn over the list, which stays as it is.
        var body = new Grid();
        body.Children.Add(list);
        body.Children.Add(mark);
        Children.Add(body);

        Refresh();
    }

    public bool IsSearching => !string.IsNullOrWhiteSpace(search.Text);

    /// <summary>
    /// Show what the library's folder has to say, or nothing when all is
    /// well. Called whenever the folder's state changes, and with the rest.
    /// </summary>
    public void ShowFolderLine()
    {
        var attention = model.LibraryFolder?.Attention;
        folderRow.Visibility = attention is null ? Visibility.Collapsed : Visibility.Visible;
        if (attention is null) return;
        folderLine.Text = attention;
        // The whole line, which two lines may cut short.
        folderRow.ToolTip = attention;
        System.Windows.Automation.AutomationProperties.SetName(folderRow, attention);
    }

    /// <summary>
    /// Show the model as it is now. Called whenever the library or this
    /// window's panes change, which while someone types is every time their
    /// note is saved. The rows are only drawn again when they would come out
    /// different, and then the list stays scrolled to where it was.
    /// </summary>
    public void Refresh()
    {
        // What is coming in is said whatever else is shown.
        var label = AppModel.ImportingLabel(model.Importing);
        importingRow.Visibility = label is null ? Visibility.Collapsed : Visibility.Visible;
        if (label is not null)
        {
            importing.Text = label;
            System.Windows.Automation.AutomationProperties.SetName(importingRow, label);
        }
        ShowFolderLine();
        refreshing = true;
        try
        {
            if (IsSearching)
            {
                shownRows = null;
                Redraw(ShowResults);
                return;
            }
            var rows = SidebarRows.For(model.Library, collapsed);
            var active = SidebarRows.RowFor(rows, workspace.Tree.ActiveNoteId)?.Key;
            if (shownRows is null || !SidebarRows.ShowTheSame(shownRows, rows))
            {
                Redraw(() => ShowLibrary(rows));
                shownRows = rows;
            }
            // The highlight is on the note in the focused pane, whatever was
            // clicked last.
            var wanted = active is not null && items.TryGetValue(active, out var item) ? item : null;
            if (!ReferenceEquals(list.SelectedItem, wanted)) list.SelectedItem = wanted;
        }
        finally { refreshing = false; }
    }

    private void Redraw(Action draw)
    {
        var scroll = Scroller(list);
        var offset = scroll?.VerticalOffset ?? 0;
        list.Items.Clear();
        items.Clear();
        draw();
        if (scroll is null || offset <= 0) return;
        // Once the new rows have their places, back to where the list was.
        list.UpdateLayout();
        scroll.ScrollToVerticalOffset(offset);
    }

    private static ScrollViewer? Scroller(DependencyObject parent)
    {
        for (var index = 0; index < System.Windows.Media.VisualTreeHelper.GetChildrenCount(parent); index++)
        {
            var child = System.Windows.Media.VisualTreeHelper.GetChild(parent, index);
            if (child is ScrollViewer found) return found;
            if (Scroller(child) is { } inner) return inner;
        }
        return null;
    }

    private void ShowLibrary(IReadOnlyList<SidebarRow> rows)
    {
        foreach (var row in rows)
        {
            var item = Item(row);
            list.Items.Add(item);
            items[row.Key] = item;
        }
    }

    private void ShowResults()
    {
        var hits = model.Search(search.Text);
        if (hits.Count == 0)
        {
            var none = Ui.Row(Ui.Line("No notes match", 0.6));
            none.IsEnabled = false;
            list.Items.Add(none.Id("NoResults"));
            return;
        }
        foreach (var hit in hits)
        {
            var snippet = new TextBlock { TextTrimming = TextTrimming.CharacterEllipsis, TextWrapping = TextWrapping.Wrap, MaxHeight = 34, FontSize = 11, Opacity = 0.75 };
            foreach (var part in hit.Snippet)
            {
                snippet.Inlines.Add(new Run(part.Text) { FontWeight = part.Matched ? FontWeights.Bold : FontWeights.Normal });
            }
            var content = new StackPanel();
            content.Children.Add(Label(hit.Note, hit.Note.DisplayTitle(), 0, null));
            content.Children.Add(snippet);
            var item = Ui.Row(content, hit.Note.Id)
                .Id("hit:" + hit.Note.Id).Named(hit.Note.DisplayTitle());
            item.ContextMenu = NoteMenu(hit.Note);
            list.Items.Add(item);
        }
    }

    private ListBoxItem Item(SidebarRow row)
    {
        var item = Ui.Row("", row.Note is { } note && !row.IsHeader ? note.Id : null)
            .Id(row.Key).Named(row.Title);
        Button? toggle = null;
        if (row.HasChildren && row.Note is { } parent)
        {
            toggle = Ui.QuietButton(Ui.Glyph(row.IsExpanded ? "" : "", 9), () => Toggle(parent.Id), row.IsExpanded ? "Collapse" : "Expand")
                .Id("toggle:" + parent.Id).Named(row.IsExpanded ? "Collapse " + row.Title : "Expand " + row.Title);
        }
        if (row.IsHeader)
        {
            var header = Label(row.Note, row.Title, 0, toggle);
            header.Opacity = 0.75;
            TextElement.SetFontWeight(header, FontWeights.SemiBold);
            header.Margin = new Thickness(0, 6, 0, 0);
            item.Content = header;
            if (row.Note is { } notebook) item.ContextMenu = NotebookMenu(notebook);
        }
        else if (row.Note is { } rowNote)
        {
            item.Content = Label(rowNote, row.Title, row.Depth, toggle);
            item.ContextMenu = NoteMenu(rowNote);
            // A row that is already highlighted gets no selection change, so
            // a click on it is taken here: Ctrl-click opens it beside.
            item.PreviewMouseLeftButtonUp += (_, _) =>
            {
                if (item.IsSelected && Ui.ControlIsDown) workspace.Open(rowNote.Id, SplitTarget.Right);
            };
        }
        if (SidebarDrop.Dragged(row) is { } carried)
        {
            // Picked up once the pointer has moved a little with the button
            // down: a click stays a click.
            //
            // A row that can be picked up is chosen when the button comes up
            // on it, not when it goes down, as a list would have it. A
            // press may be the start of a drag, and opening the note at the
            // press took away what it was being dragged to: a whiteboard in
            // the one pane there is. (Found by the first real drag of a
            // note onto a board.)
            item.PreviewMouseLeftButtonDown += (_, e) =>
            {
                // Its arrow, which folds and unfolds, is a button of its own.
                if (IsInButton(e.OriginalSource as DependencyObject, item)) return;
                pressed = (row, e.GetPosition(list));
                item.CaptureMouse();
                e.Handled = true;
            };
            item.PreviewMouseLeftButtonUp += (_, e) =>
            {
                var clicked = pressed is { } down && ReferenceEquals(down.Row, row);
                pressed = null;
                if (item.IsMouseCaptured) item.ReleaseMouseCapture();
                if (clicked && new Rect(item.RenderSize).Contains(e.GetPosition(item))) Choose(item);
            };
            item.PreviewMouseMove += (_, e) =>
            {
                if (e.LeftButton != MouseButtonState.Pressed || pressed is not { } down || !ReferenceEquals(down.Row, row)) return;
                var moved = e.GetPosition(list) - down.At;
                if (Math.Abs(moved.X) < SystemParameters.MinimumHorizontalDragDistance
                    && Math.Abs(moved.Y) < SystemParameters.MinimumVerticalDragDistance)
                {
                    return;
                }
                pressed = null;
                if (item.IsMouseCaptured) item.ReleaseMouseCapture();
                // Under a name of its own, not as text: a text box takes any text dropped on it.
                DragDrop.DoDragDrop(item, new DataObject(SidebarDrop.Format, carried.Id), DragDropEffects.Move | DragDropEffects.Copy);
                mark.Clear();
            };
        }
        return item;
    }

    // Dragging: a note or a notebook is let go where it should be. Where
    // that is, is SidebarDrop's to say.

    /// <summary>The row and the part of it under a point of the list, or null where there is no row.</summary>
    private (int Index, DropZone Zone)? RowAt(Point point)
    {
        if (shownRows is not { Count: > 0 } rows || IsSearching) return null;
        DependencyObject? hit = list.InputHitTest(point) as DependencyObject;
        while (hit is not null and not ListBoxItem)
        {
            hit = hit is System.Windows.Media.Visual ? System.Windows.Media.VisualTreeHelper.GetParent(hit) : LogicalTreeHelper.GetParent(hit);
        }
        if (hit is ListBoxItem item && list.Items.IndexOf(item) is >= 0 and var index && index < rows.Count)
        {
            var y = list.TranslatePoint(point, item).Y;
            return (index, SidebarDrop.ZoneAt(y, item.ActualHeight, rows[index].Note?.Kind.HoldsNotes() == true));
        }
        // Below the last row: after it.
        return items.TryGetValue(rows[^1].Key, out var last) && point.Y > last.TranslatePoint(new Point(0, last.ActualHeight), list).Y
            ? (rows.Count - 1, DropZone.Below)
            : null;
    }

    private static string? Carried(IDataObject data) => data.GetDataPresent(SidebarDrop.Format) ? data.GetData(SidebarDrop.Format) as string : null;

    /// <summary>The files being dragged in from elsewhere that can be imported.</summary>
    private static IReadOnlyList<string> Files(IDataObject data) =>
        data.GetDataPresent(DataFormats.FileDrop) && data.GetData(DataFormats.FileDrop) is string[] files
            ? [.. files.Where(Transfer.IsImportable)]
            : [];

    /// <summary>Where files would land, let go on a part of a row. Null when they may not go there.</summary>
    internal SidebarLanding? LandingForFiles(string rowKey, DropZone zone)
    {
        if (IsSearching || shownRows is not { } rows) return null;
        for (var index = 0; index < rows.Count; index++)
        {
            if (rows[index].Key == rowKey) return SidebarDrop.LandingOfNew(rows, index, zone, model.Library);
        }
        return null;
    }

    /// <summary>
    /// Import files where a landing says: inside the notebook, section or
    /// page they were let go on, or at the line between two rows. A row
    /// they went into opens to show them.
    /// </summary>
    internal void LandFiles(IReadOnlyList<string> files, SidebarLanding landing)
    {
        if (landing.ParentId is not { } parent) return;
        if (landing.OnKey is not null) collapsed.Remove(parent);
        workspace.ImportFiles(files, parent, landing.BeforeId);
        Refresh();
    }

    /// <summary>Where a note would land, let go on a part of a row. Null when it may not go there.</summary>
    internal SidebarLanding? LandingFor(string noteId, string rowKey, DropZone zone)
    {
        if (IsSearching || shownRows is not { } rows || model.Library.Note(noteId) is not { } dragged) return null;
        for (var index = 0; index < rows.Count; index++)
        {
            if (rows[index].Key == rowKey) return SidebarDrop.Landing(dragged, rows, index, zone, model.Library);
        }
        return null;
    }

    /// <summary>Put a note where a landing says. A row it went into opens to show it.</summary>
    internal void Land(string noteId, SidebarLanding landing)
    {
        model.Move(noteId, landing.ParentId, landing.BeforeId);
        if (landing.OnKey is not null && landing.ParentId is { } opened) collapsed.Remove(opened);
        Refresh();
    }

    private void OnDragOver(object sender, DragEventArgs e)
    {
        var noteId = Carried(e.Data);
        // Files from elsewhere are imported where they are let go.
        var files = noteId is null ? Files(e.Data) : [];
        if (noteId is null && files.Count == 0) return;
        e.Handled = true;
        e.Effects = DragDropEffects.None;
        var point = e.GetPosition(list);
        SidebarLanding? landing = null;
        if (RowAt(point) is { } at && shownRows is { } rows)
        {
            landing = noteId is not null ? LandingFor(noteId, rows[at.Index].Key, at.Zone) : LandingForFiles(rows[at.Index].Key, at.Zone);
        }
        Show(landing);
        if (landing is not null) e.Effects = noteId is not null ? DragDropEffects.Move : DragDropEffects.Copy;

        // Held near the top or the bottom, the list moves to bring more of itself in reach.
        if (Scroller(list) is { } scroll && sinceScroll.ElapsedMilliseconds > 90)
        {
            var step = point.Y < 22 ? -1 : point.Y > list.ActualHeight - 22 ? 1 : 0;
            if (step != 0)
            {
                scroll.ScrollToVerticalOffset(scroll.VerticalOffset + step);
                sinceScroll.Restart();
            }
        }
    }

    private void OnDrop(object sender, DragEventArgs e)
    {
        mark.Clear();
        if (Carried(e.Data) is not { } noteId)
        {
            if (Files(e.Data) is not { Count: > 0 } files) return;
            e.Handled = true;
            if (RowAt(e.GetPosition(list)) is { } over && shownRows is { } shown
                && LandingForFiles(shown[over.Index].Key, over.Zone) is { } where)
            {
                LandFiles(files, where);
            }
            return;
        }
        e.Handled = true;
        if (RowAt(e.GetPosition(list)) is { } at && shownRows is { } rows && LandingFor(noteId, rows[at.Index].Key, at.Zone) is { } landing)
        {
            Land(noteId, landing);
        }
    }

    /// <summary>Draw where a drop would go: around the row it goes into, or as a line between two rows.</summary>
    private void Show(SidebarLanding? landing)
    {
        if (landing is null || shownRows is not { } rows)
        {
            mark.Clear();
            return;
        }
        if (landing.OnKey is { } on && items.TryGetValue(on, out var into))
        {
            mark.Around(into.TransformToVisual(mark).TransformBounds(new Rect(into.RenderSize)));
            return;
        }
        if (landing.LineAt < 0 || rows.Count == 0)
        {
            mark.Clear();
            return;
        }
        var indent = 12 + Math.Max(0, landing.LineDepth - 1) * 14;
        if (landing.LineAt < rows.Count && items.TryGetValue(rows[landing.LineAt].Key, out var below))
        {
            mark.Line(below.TransformToVisual(mark).Transform(new Point(0, 0)).Y, indent);
        }
        else if (items.TryGetValue(rows[^1].Key, out var last))
        {
            mark.Line(last.TransformToVisual(mark).Transform(new Point(0, last.ActualHeight)).Y, indent);
        }
        else mark.Clear();
    }

    /// <summary>An icon and a name on one line, indented by depth, with an expand toggle if there is one.</summary>
    private static Grid Label(Note? note, string title, int depth, Button? toggle)
    {
        var grid = new Grid { Margin = new Thickness(Math.Max(0, depth - 1) * 14, 0, 0, 0) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(18) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(22) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        if (toggle is not null) grid.Children.Add(toggle);
        if (note is not null)
        {
            var icon = NoteIcon.For(note, 13);
            Grid.SetColumn(icon, 1);
            grid.Children.Add(icon);
        }
        var text = Ui.Line(title);
        text.ToolTip = title.Length > 40 ? title[..Math.Min(title.Length, 200)] : null;
        Grid.SetColumn(text, note is null ? 0 : 2);
        if (note is null) Grid.SetColumnSpan(text, 3);
        grid.Children.Add(text);
        return grid;
    }

    /// <summary>The row shown for a key, for a test to press: "note:&lt;id&gt;".</summary>
    internal ListBoxItem? RowFor(string key) => items.GetValueOrDefault(key);

    /// <summary>Whether something in a row is a button of the row's, or in one.</summary>
    private static bool IsInButton(DependencyObject? what, ListBoxItem row)
    {
        for (var at = what; at is not null && !ReferenceEquals(at, row);)
        {
            if (at is System.Windows.Controls.Primitives.ButtonBase) return true;
            at = at is System.Windows.Media.Visual ? System.Windows.Media.VisualTreeHelper.GetParent(at) : LogicalTreeHelper.GetParent(at);
        }
        return false;
    }

    /// <summary>
    /// A row was clicked: it is the one chosen, as a press on a row of a
    /// list chooses it. A row that is chosen already says nothing more.
    /// </summary>
    internal void Choose(ListBoxItem item)
    {
        item.Focus();
        if (!item.IsSelected) list.SelectedItem = item;
    }

    private void Toggle(string noteId)
    {
        if (!collapsed.Remove(noteId)) collapsed.Add(noteId);
        Refresh();
    }

    private void OnSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (refreshing) return;
        if ((list.SelectedItem as ListBoxItem)?.Tag is string noteId)
        {
            workspace.Open(noteId, Ui.ControlIsDown ? SplitTarget.Right : null);
        }
        // Whatever was chosen, the highlight goes back to the open note.
        if (!IsSearching) Refresh();
    }

    // Menus, as the Mac's sidebar has them.

    private void Create(NoteKind kind, Note parent)
    {
        if (model.CreateNote(kind, parent.Id) is { } note) workspace.Open(note.Id);
    }

    private void Rename(Note note)
    {
        // With the title as the dialog opened with it, nothing is written:
        // the note may have been renamed elsewhere meanwhile.
        var field = new FieldText(note.Title);
        field.Focus();
        if (Prompts.Ask(Window.GetWindow(this), "Rename", note.Title, "Rename") is not { } title) return;
        field.Type(title);
        if (field.Blur() is { } typed) model.Rename(note.Id, typed);
    }

    private ContextMenu NotebookMenu(Note notebook)
    {
        var menu = new ContextMenu();
        menu.Items.Add(Ui.Item("New Page", () => Create(NoteKind.Page, notebook)));
        menu.Items.Add(Ui.Item("New Section", () => Create(NoteKind.Section, notebook)));
        menu.Items.Add(Ui.Item("New To-Do List", () => Create(NoteKind.TodoList, notebook)));
        menu.Items.Add(Ui.Item("New Whiteboard", () => Create(NoteKind.Whiteboard, notebook)));
        menu.Items.Add(Ui.Item("New Mind Map", () => Create(NoteKind.MindMap, notebook)));
        menu.Items.Add(new Separator());
        menu.Items.Add(Ui.Item("Rename…", () => Rename(notebook)));
        menu.Items.Add(Ui.Item("Delete Notebook", () => model.Delete(notebook.Id)));
        return menu;
    }

    private ContextMenu NoteMenu(Note note)
    {
        var menu = new ContextMenu();
        if (note.Trashed)
        {
            menu.Items.Add(Ui.Item("Put Back", () => model.Restore(note.Id)));
            menu.Items.Add(Ui.Item("Delete Permanently", () => model.Delete(note.Id)));
            menu.Items.Add(new Separator());
            menu.Items.Add(Ui.Item("Empty Trash", () => model.EmptyTrash()));
            return menu;
        }
        // A to-do list, the GitHub board, a PDF, a whiteboard and a mind map hold no notes.
        if (note.Kind.HoldsNotes())
        {
            menu.Items.Add(Ui.Item("New Page Inside", () => Create(NoteKind.Page, note)));
            menu.Items.Add(Ui.Item("New To-Do List Inside", () => Create(NoteKind.TodoList, note)));
            menu.Items.Add(Ui.Item("New Whiteboard Inside", () => Create(NoteKind.Whiteboard, note)));
            menu.Items.Add(Ui.Item("New Mind Map Inside", () => Create(NoteKind.MindMap, note)));
            menu.Items.Add(new Separator());
        }
        menu.Items.Add(Ui.Item("Rename…", () => Rename(note)));
        // A copy of the GitHub board would hold cards with no issue behind them.
        if (note.Kind != NoteKind.GithubBoard)
        {
            menu.Items.Add(Ui.Item("Duplicate", () =>
            {
                if (model.Duplicate(note.Id) is { } copy) workspace.Open(copy.Id);
            }));
        }
        menu.Items.Add(Ui.Item(note.Favorited ? "Remove from Favorites" : "Add to Favorites", () => model.SetFavorited(note.Id, !note.Favorited)));
        menu.Items.Add(Ui.Item("Copy Link", () => Clipboard.SetText(new AppLink(note.Id, null).Url)));
        var move = new MenuItem { Header = "Move to Notebook" };
        foreach (var notebook in model.Library.Notebooks)
        {
            move.Items.Add(Ui.Item(notebook.Note.DisplayTitle(), () => model.Move(note.Id, notebook.Id)));
        }
        menu.Items.Add(move);
        menu.Items.Add(new Separator());
        menu.Items.Add(Ui.Item(note.Archived ? "Unarchive" : "Archive", () => model.SetArchived(note.Id, !note.Archived)));
        menu.Items.Add(Ui.Item("Move to Trash", () => model.Trash(note.Id)));
        return menu;
    }

    public void FocusSearch() => Keyboard.Focus(search);
}

/// <summary>
/// Where a dragged note would go, drawn over the sidebar's list: a frame
/// around the row it goes into, or a line between two rows. Clicks and
/// drags pass through it.
/// </summary>
internal sealed class DropMark : FrameworkElement
{
    private Rect? around;
    private (double Y, double Indent)? line;

    public DropMark()
    {
        IsHitTestVisible = false;
    }

    /// <summary>What is drawn now, in words: for a check that cannot see the screen.</summary>
    public string Shown => around is not null ? "around a row" : line is not null ? "a line" : "nothing";

    public void Around(Rect row)
    {
        around = row;
        line = null;
        InvalidateVisual();
    }

    public void Line(double y, double indent)
    {
        line = (y, indent);
        around = null;
        InvalidateVisual();
    }

    public void Clear()
    {
        if (around is null && line is null) return;
        around = null;
        line = null;
        InvalidateVisual();
    }

    protected override void OnRender(System.Windows.Media.DrawingContext drawing)
    {
        var ink = new System.Windows.Media.Pen(Ui.Accent(0.9), 2);
        if (around is { } row)
        {
            var frame = new Rect(row.Left + 3, row.Top + 1, Math.Max(row.Width - 6, 0), Math.Max(row.Height - 2, 0));
            drawing.DrawRoundedRectangle(Ui.Accent(0.12), ink, frame, 5, 5);
        }
        else if (line is { } at)
        {
            var y = Math.Clamp(at.Y, 1, Math.Max(RenderSize.Height - 1, 1));
            drawing.DrawLine(ink, new Point(at.Indent, y), new Point(Math.Max(RenderSize.Width - 8, at.Indent), y));
            drawing.DrawEllipse(Ui.Accent(0.9), null, new Point(at.Indent, y), 3, 3);
        }
    }
}
