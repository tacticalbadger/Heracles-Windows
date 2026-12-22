using System.Windows.Controls;
using System.Windows.Input;
using Heracles.Editor;
using Heracles.Whiteboard;

namespace Heracles.MindMap;

/// <summary>
/// One row of the menu opened with a slash in a map: what it shows, the
/// other words that find it, and the command it gives.
/// </summary>
/// <param name="Glyph">A letter or two that stands for it, drawn beside its name.</param>
/// <param name="OtherNames">
/// Other words people look for this by. Each is one lowercase word: a space
/// typed after the slash closes the menu.
/// </param>
internal sealed record MapMenuItem(string Title, string Detail, string Glyph, MapCommand Command, params string[] OtherNames)
{
    /// <summary>The item's row in the menu, which is the editor's own.</summary>
    public SlashCommand Row => new(Title, Detail, Glyph, BlockTarget.Paragraph);

    /// <summary>The shapes, in the order a menu lists them.</summary>
    public static IReadOnlyList<MapStructure> ShapeOrder { get; } =
    [
        MapStructure.Map, MapStructure.Right, MapStructure.Left, MapStructure.Org, MapStructure.Tree, MapStructure.Timeline, MapStructure.Fishbone,
    ];

    public static string ShapeTitle(MapStructure shape) => shape switch
    {
        MapStructure.Map => "Mind Map",
        MapStructure.Right => "Tree to the Right",
        MapStructure.Left => "Tree to the Left",
        MapStructure.Org => "Org Chart",
        MapStructure.Tree => "List",
        MapStructure.Timeline => "Timeline",
        _ => "Fishbone",
    };

    private static string GlyphOf(MapStructure shape) => shape switch
    {
        MapStructure.Map => "\u2217",
        MapStructure.Right => "\u2192",
        MapStructure.Left => "\u2190",
        MapStructure.Org => "\u22A4",
        MapStructure.Tree => "\u2261",
        MapStructure.Timeline => "\u2026",
        _ => "\u226B",
    };

    /// <summary>
    /// Everything a topic can carry, and what lies between topics, in the
    /// order the menu lists them.
    /// </summary>
    public static IReadOnlyList<MapMenuItem> All { get; } =
    [
        new("Checkbox", "A box to tick", "[ ]", MapCommandKind.Checkbox, "todo", "task", "tick"),
        new("Marker\u2026", "An emoji on the topic", "\u263A", MapCommandKind.Marker, "emoji", "icon", "priority", "flag", "star"),
        new("Label\u2026", "Words to sort by", "#", MapCommandKind.Label, "tag"),
        new("Link\u2026", "An address or a note", "\u2197", MapCommandKind.Link, "url", "web", "note"),
        new("Picture\u2026", "A picture file", "\u25A3", MapCommandKind.Picture, "image", "photo"),
        new("Note", "Words under the topic", "\u00B6", MapCommandKind.Note, "text", "details"),
        new("Relationship", "An arrow to a topic", "\u21DD", MapCommandKind.Relationship, "arrow", "connect", "link"),
        new("Boundary", "A frame round siblings", "\u25AD", MapCommandKind.Boundary, "frame", "group"),
        new("Summary", "A bracket and a topic", "}", MapCommandKind.Summary, "bracket", "brace"),
        .. BoardPalette.All.Select(colour => new MapMenuItem(BoardPalette.Title(colour), "Colour", "\u25CF", MapCommand.Color(colour), "colour", "color")),
        new("No Colour", "The parent's colour", "\u25CB", MapCommand.Color(null), "colour", "color"),
        .. ShapeOrder.Select(shape => new MapMenuItem(ShapeTitle(shape), "Shape", GlyphOf(shape), MapCommand.Shape(shape), "shape", "layout", "structure")),
        new("Same as the Map", "The map's shape", "\u21BA", MapCommand.Shape(null), "shape", "layout", "structure"),
    ];

    /// <summary>
    /// The items that match what was typed after the slash, in the order
    /// the editor's slash menu has: those whose title begins with it, then
    /// those whose title holds it, then those another of their names begins
    /// with.
    /// </summary>
    public static List<MapMenuItem> Matching(string query, IReadOnlyList<MapMenuItem> items)
    {
        if (query.Length == 0) return [.. items];
        bool Starts(MapMenuItem item) => item.Title.StartsWith(query, StringComparison.OrdinalIgnoreCase);
        bool Holds(MapMenuItem item) => item.Title.Contains(query, StringComparison.OrdinalIgnoreCase);
        return
        [
            .. items.Where(Starts),
            .. items.Where(item => !Starts(item) && Holds(item)),
            .. items.Where(item => !Holds(item) && item.OtherNames.Any(name => name.StartsWith(query, StringComparison.OrdinalIgnoreCase))),
        ];
    }

    public bool Equals(MapMenuItem? other) => other is not null && Title == other.Title && Command == other.Command;

    public override int GetHashCode() => HashCode.Combine(Title, Command);
}

/// <summary>The menu opened with a slash, while it is open.</summary>
internal sealed class MapMenuState
{
    /// <summary>
    /// Where the slash is in the title with the caret. Null for the menu
    /// opened with no caret, whose query is typed nowhere but here.
    /// </summary>
    public int? Slash;
    public string Query = "";
    public List<MapMenuItem> Matches = [];
}

// The menu opened with a slash, and what it gives.
//
// There are no panels to go looking for: everything a topic can carry is in
// one menu at the topic, opened with a slash in a title or with topics
// selected. The same list is the right-click menu. The menu is the editor's
// own view, shown in the layer over the canvas that is not magnified, with
// rules of its own for where it opens: it lists what a topic carries, not
// kinds of block.
internal sealed partial class MindMapController
{
    public const string MenuEmptyText = "Nothing by that name";

    /// <summary>A run after the slash longer than this is not looking for an item.</summary>
    public const int LongestMenuQuery = 24;

    /// <summary>The menu opened with a slash, while it is open.</summary>
    private MapMenuState? menu;

    /// <summary>The menu's rows, over the canvas, at their own size whatever the zoom.</summary>
    internal SlashMenuView MenuView { get; } = new() { Visibility = Visibility.Collapsed, EmptyText = MenuEmptyText };

    private void SetUpMenuAndPanels()
    {
        MenuView.Id("MapMenu");
        MenuView.Choose = ChooseMenuItem;
        Surface.Floating.Children.Add(MenuView);
    }

    // Opening and narrowing

    /// <summary>What the open menu lists. Null with none open.</summary>
    public IReadOnlyList<MapMenuItem>? MenuItems => menu?.Matches;

    /// <summary>What can be chosen now.</summary>
    private List<MapMenuItem> OfferedItems => [.. MapMenuItem.All.Where(item => CanPerform(item.Command))];

    /// <summary>
    /// Open the menu for what is selected, with no caret, under the first
    /// topic selected.
    /// </summary>
    public void OpenMenu()
    {
        if (Typing is not null || !IsEditable || selection.Count == 0) return;
        menu = new MapMenuState();
        MenuView.Selected = 0;
        RefreshMenu();
    }

    /// <summary>
    /// A slash was just typed in a title: open the menu where the editor
    /// would, at the start or after a space or a line break, so that a
    /// slash in a date or a path is only a slash. Only in a topic's title:
    /// what the menu gives is a topic's.
    /// </summary>
    private void OpenMenuInTitle()
    {
        if (Typing is not { } id || !Document.Topics.ContainsKey(id) || !IsEditable) return;
        var text = TitleText(id).String;
        var (from, to) = TextBox.SelectedRange;
        var start = to - 1;
        if (from != to || start < 0 || start >= text.Length || text[start] != '/') return;
        if (start > 0 && !char.IsWhiteSpace(text[start - 1])) return;
        menu = new MapMenuState { Slash = start };
        MenuView.Selected = 0;
    }

    /// <summary>
    /// The title changed or its caret moved: narrow the menu by what is
    /// between the slash and the caret, or close it when the caret has left
    /// that run, the run holds a space, or it is too long to be a name.
    /// </summary>
    private void UpdateMenuInTitle()
    {
        if (menu?.Slash is not { } start) return;
        if (Typing is not { } id)
        {
            CloseMenu();
            return;
        }
        var text = TitleText(id).String;
        var (from, to) = TextBox.SelectedRange;
        if (from != to || to <= start || start >= text.Length || text[start] != '/' || to > text.Length)
        {
            CloseMenu();
            return;
        }
        var query = text[(start + 1)..to];
        if (query.Any(char.IsWhiteSpace) || query.Length > LongestMenuQuery)
        {
            CloseMenu();
            return;
        }
        menu.Query = query;
        RefreshMenu();
    }

    public void CloseMenu()
    {
        if (menu is null) return;
        menu = null;
        MenuView.Visibility = Visibility.Collapsed;
    }

    /// <summary>List what matches the query, and show the menu where it belongs.</summary>
    private void RefreshMenu()
    {
        if (menu is null) return;
        var matches = MapMenuItem.Matching(menu.Query, OfferedItems);
        menu.Matches = matches;
        MenuView.Items = [.. matches.Select(item => item.Row)];
        MenuView.Selected = Math.Min(MenuView.Selected, Math.Max(matches.Count - 1, 0));
        MenuView.Visibility = Visibility.Visible;
        PlaceMenu();
    }

    /// <summary>Whether the menu opened with a slash is open.</summary>
    public bool IsMenuOpen => menu is not null;

    /// <summary>
    /// Where the right-click menu opens when it is asked for with the
    /// keyboard: in the middle of the first topic selected that shows, or
    /// of what is in view.
    /// </summary>
    public Point MenuPoint =>
        SelectionInOrder.FirstOrDefault(Layout.Frames.ContainsKey) is { } first ? Layout.Frames[first].Middle() : VisibleMap.Middle();

    /// <summary>What the menu is for: the topic with the caret, or the first selected that shows.</summary>
    private Rect? MenuTarget
    {
        get
        {
            var order = SelectionInOrder;
            var target = Typing ?? order.FirstOrDefault(Layout.Frames.ContainsKey) ?? order.FirstOrDefault();
            if (target is null) return null;
            return Layout.Frames.TryGetValue(target, out var frame) ? frame : TitleRect(target);
        }
    }

    /// <summary>
    /// Under the topic, or above it when there is no room below, inside the
    /// pane: the topic with the caret, or the first selected.
    /// </summary>
    private void PlaceMenu()
    {
        if (menu is null) return;
        var visible = VisibleMap;
        var rect = MenuTarget ?? new Rect(visible.MidX(), visible.MidY(), 0, 0);
        var anchor = new Rect(Viewport.InPane(rect.TopLeft), Viewport.InPane(rect.BottomRight));
        var size = MenuView.FittingSize;
        var room = new Rect(Viewport.Screen);
        var x = Math.Min(Math.Max(anchor.Left, room.Left + 8), Math.Max(room.Right - size.Width - 8, room.Left));
        var y = anchor.Bottom + 6;
        if (y + size.Height > room.Bottom && anchor.Top - size.Height - 6 >= room.Top) y = anchor.Top - size.Height - 6;
        y = Math.Min(Math.Max(y, room.Top), Math.Max(room.Bottom - size.Height, room.Top));
        // In front of anything else shown over the canvas.
        Panel.SetZIndex(MenuView, 10);
        MenuView.Width = size.Width;
        MenuView.Height = size.Height;
        Canvas.SetLeft(MenuView, x);
        Canvas.SetTop(MenuView, y);
    }

    /// <summary>
    /// The map was moved: the menu goes with its topic, and closes when the
    /// topic has gone out of sight.
    /// </summary>
    private void MenuFollowsScroll()
    {
        if (menu is null) return;
        if (MenuTarget is { } rect && !rect.Meets(VisibleMap))
        {
            CloseMenu();
            return;
        }
        PlaceMenu();
    }

    /// <summary>
    /// The canvas gave the keyboard to something else: the menu opened
    /// there with no caret goes, as it would at a click.
    /// </summary>
    internal void CanvasLostKeyboard()
    {
        if (menu is { Slash: null }) CloseMenu();
    }

    private void MoveMenuSelection(int step)
    {
        var count = MenuView.Items.Count;
        if (count == 0) return;
        MenuView.Selected = (MenuView.Selected + step + count) % count;
    }

    // Keys while it is open

    /// <summary>
    /// A key in the title's text box while the menu is open in it: the
    /// arrows move, Enter and Tab choose, Escape closes. With nothing
    /// matching, Enter and Tab close the menu and are the title's again.
    /// False for what the menu leaves to the title.
    /// </summary>
    private bool HandleMenuKeyInTitle(Key key, ModifierKeys modifiers)
    {
        // Only the menu opened in this title.
        if (menu?.Slash is null || modifiers != ModifierKeys.None) return false;
        switch (key)
        {
            case Key.Down:
                MoveMenuSelection(1);
                return true;
            case Key.Up:
                MoveMenuSelection(-1);
                return true;
            case Key.Enter or Key.Tab:
                if (menu.Matches.Count == 0)
                {
                    CloseMenu();
                    return false;
                }
                ChooseMenuItem(MenuView.Selected);
                return true;
            case Key.Escape:
                CloseMenu();
                return true;
            default:
                return false;
        }
    }

    /// <summary>
    /// A key with no caret while the menu is open. Backspace shortens what
    /// was typed and closes the menu when nothing is left; the arrows move,
    /// Enter and Tab choose, Escape closes. With nothing matching, Enter
    /// and Tab only close it: a sibling or a child made then would be a
    /// surprise. A key that types is left to be typed, and narrows the
    /// menu; any other closes it and goes on to mean what it means with no
    /// menu.
    /// </summary>
    private bool HandleMenuKey(Key key, ModifierKeys modifiers)
    {
        if (menu is not { Slash: null } state) return false;
        switch (key, modifiers)
        {
            case (Key.Down, ModifierKeys.None):
                MoveMenuSelection(1);
                return true;
            case (Key.Up, ModifierKeys.None):
                MoveMenuSelection(-1);
                return true;
            case (Key.Enter, ModifierKeys.None) or (Key.Tab, ModifierKeys.None):
                if (state.Matches.Count == 0) CloseMenu();
                else ChooseMenuItem(MenuView.Selected);
                return true;
            case (Key.Escape, ModifierKeys.None) or (Key.Delete, ModifierKeys.None):
                // Delete must not delete what the menu is for.
                CloseMenu();
                return true;
            case (Key.Back, ModifierKeys.None):
                if (state.Query.Length == 0)
                {
                    CloseMenu();
                    return true;
                }
                state.Query = state.Query[..^1];
                RefreshMenu();
                return true;
        }
        // A key that types is told of as what it types.
        if ((modifiers & (ModifierKeys.Control | ModifierKeys.Alt)) == 0 && TypesText(key)) return false;
        CloseMenu();
        return false;
    }

    /// <summary>Whether a key, with no Ctrl or Alt, is one that types something.</summary>
    private static bool TypesText(Key key) =>
        key is >= Key.A and <= Key.Z or >= Key.D0 and <= Key.D9 or >= Key.NumPad0 and <= Key.Divide or >= Key.Oem1 and <= Key.Oem102
            or Key.Space or Key.ImeProcessed or Key.DeadCharProcessed;

    /// <summary>
    /// Text typed with no caret while the menu is open: it narrows the
    /// menu. A space ends a run after a slash, as in a title.
    /// </summary>
    private bool HandleMenuText(string characters)
    {
        if (menu is not { Slash: null } state) return false;
        var query = state.Query + characters;
        if (characters.Any(char.IsWhiteSpace) || query.Length > LongestMenuQuery)
        {
            CloseMenu();
            return true;
        }
        state.Query = query;
        RefreshMenu();
        return true;
    }

    // Choosing

    /// <summary>
    /// Take an item: the slash and what followed it go out of the title,
    /// and the command is done. A checkbox, a colour and a shape leave the
    /// caret where it was. Everything else ends the typing, by the rule
    /// every command has: a topic just made with nothing in it goes, except
    /// that one waits for the panel of a marker, a label, a link or a
    /// picture.
    /// </summary>
    public void ChooseMenuItem(int index)
    {
        if (menu is not { } state || index < 0 || index >= state.Matches.Count) return;
        var item = state.Matches[index];
        CloseMenu();
        if (state.Slash is { } start && Typing is not null) RemoveTypedRun(start);
        Perform(item.Command);
    }

    /// <summary>
    /// Take the run from the slash to the caret out of the title, as a step
    /// of the title's own history, and put the title in the map as every
    /// keystroke does, with no step of the map's. A run at the end of the
    /// title takes the space before its slash too, which was typed only to
    /// open the menu.
    /// </summary>
    private void RemoveTypedRun(int slash)
    {
        if (Typing is not { } id) return;
        var text = TitleText(id).String;
        if (slash >= text.Length) return;
        var end = Math.Clamp(TextBox.SelectedRange.End, slash + 1, text.Length);
        var start = end == text.Length && slash > 0 && text[slash - 1] == ' ' ? slash - 1 : slash;
        TypeInTitle("", start, end);
    }

    // The commands

    /// <summary>The topics selected, in the order they were selected.</summary>
    public List<string> SelectedTopicsInOrder => [.. SelectionInOrder.Where(Document.Topics.ContainsKey)];

    /// <summary>
    /// A relationship, a boundary, a summary, a checkbox, a marker, labels,
    /// a link and a picture, once it is known they can be done. Every
    /// change is one step, and its ids are made before it, never inside.
    /// </summary>
    private void PerformCarried(MapCommand command)
    {
        var topics = SelectedTopicsInOrder;
        switch (command.Kind)
        {
            case MapCommandKind.Checkbox:
                var everyOneHasOne = topics.All(id => Document.Topics[id].Check is not null);
                Change(map => map.Update(topics, topic => topic with { Check = everyOneHasOne ? null : topic.Check ?? MapCheck.Todo }));
                break;
            case MapCommandKind.Marker:
                if (topics.Count > 0 && Layout.Frames.TryGetValue(topics[0], out var frame)) ShowMarkerPicker(topics, frame);
                break;
            case MapCommandKind.Label:
                ShowLabelField();
                break;
            case MapCommandKind.Link:
                ShowLinkField();
                break;
            case MapCommandKind.Picture:
                ChoosePicture();
                break;
            case MapCommandKind.Relationship:
                if (selection.Count != 2 || topics.Count != 2)
                {
                    // One or none: the pointer draws it, from a topic to another.
                    IsDrawingRelationship = true;
                    return;
                }
                var relation = NewId();
                Change(map => map.AddRelation(topics[0], topics[1], () => relation));
                if (Document.Relations.Any(each => each.Id == relation)) Select([relation]);
                break;
            case MapCommandKind.Boundary:
                var boundary = NewId();
                Change(map => map.AddBoundary(topics, () => boundary));
                break;
            case MapCommandKind.Summary:
                // Its topic and the first title typed into it are one step,
                // as a topic made by a key is, and taken away if left empty.
                var summary = NewId();
                AddTopic(map => map.AddSummary(topics, () => summary));
                break;
        }
    }

    // The right-click menu

    /// <summary>
    /// The menu for a right-click at a point of the map. On a topic, a
    /// boundary or a relationship, the same list as the slash menu's, after
    /// what makes topics and before what folds and deletes them; a topic
    /// not selected is selected alone first. On empty canvas, what can be
    /// put there. Its items act as every command does.
    /// </summary>
    public ContextMenu ContextMenuAt(Point point)
    {
        // A right-click ends the typing, which can change the map: every
        // other view hands over what it holds first, as for a command.
        OthersHandOver();
        CloseMenu();
        // A right-click is a click elsewhere, which closes an open note.
        CloseNote();
        EndTyping();
        var line = OnMap(LineReach);
        var hit = Layout.TopicAt(point) ?? Document.RelationAt(point, Layout, line, RelationWordsSize) ?? Layout.BoundaryAt(point, line);
        if (hit is null) return CanvasMenu(point);
        if (!selection.Contains(hit)) Select([hit]);
        return TopicMenu();
    }

    private ContextMenu TopicMenu()
    {
        var items = new ContextMenu();
        items.Items.Add(CommandItem("Add Child", MapCommandKind.AddChild));
        items.Items.Add(CommandItem("Add Sibling", MapCommandKind.AddSibling));
        items.Items.Add(CommandItem("Add Parent", MapCommandKind.AddParent));
        items.Items.Add(CommandItem("Edit Title", MapCommandKind.EditTitle));
        items.Items.Add(new Separator());
        foreach (var item in MapMenuItem.All)
        {
            if (item.Command.Kind is not (MapCommandKind.Color or MapCommandKind.Shape)) items.Items.Add(CommandItem(item.Title, item.Command));
        }
        var colours = new MenuItem { Header = "Colour", IsEnabled = CanPerform(MapCommand.Color(null)) };
        foreach (var item in MapMenuItem.All.Where(item => item.Command.Kind == MapCommandKind.Color)) colours.Items.Add(CommandItem(item.Title, item.Command));
        items.Items.Add(colours);
        var shapes = new MenuItem { Header = "Shape", IsEnabled = CanPerform(MapCommand.Shape(MapStructure.Map)) };
        foreach (var item in MapMenuItem.All.Where(item => item.Command.Kind == MapCommandKind.Shape))
        {
            var entry = CommandItem(item.Title, item.Command);
            entry.IsCheckable = true;
            entry.IsChecked = CanPerform(item.Command) && CurrentShape == item.Command.Structure;
            shapes.Items.Add(entry);
        }
        items.Items.Add(shapes);
        items.Items.Add(new Separator());
        items.Items.Add(CommandItem("Fold", MapCommandKind.Fold));
        items.Items.Add(CommandItem("Delete Topic Only", MapCommandKind.DeleteTopicOnly));
        items.Items.Add(CommandItem("Delete", MapCommandKind.Delete));
        return items;
    }

    private ContextMenu CanvasMenu(Point point)
    {
        var items = new ContextMenu();
        items.Items.Add(Ui.Item(
            "Add Floating Topic Here",
            () =>
            {
                // As a command does: any other view of the map hands over first.
                OthersHandOver();
                AddFloatingTopic(point);
            },
            enabled: IsEditable && LetsTopicsFloat));
        // What is pasted floats at the click, not in the middle of the view.
        items.Items.Add(Ui.Item("Paste", () => Paste(point), enabled: CanPerform(MapCommandKind.Paste)));
        items.Items.Add(new Separator());
        var looks = new MenuItem { Header = "Look", IsEnabled = CanPerform(MapCommand.Look(MapLookName.Classic)) };
        foreach (var look in Enum.GetValues<MapLookName>())
        {
            var entry = CommandItem(MapLook.Title(look), MapCommand.Look(look));
            entry.IsCheckable = true;
            entry.IsChecked = Document.Look == look;
            looks.Items.Add(entry);
        }
        items.Items.Add(looks);
        return items;
    }

    private MenuItem CommandItem(string title, MapCommand command) => Ui.Item(title, () => Perform(command), enabled: CanPerform(command));
}
