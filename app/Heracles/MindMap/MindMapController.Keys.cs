using System.Windows.Input;

namespace Heracles.MindMap;

// What the keyboard does on a map while no title has the caret, and the
// commands the keys, the menus and the bar share.
//
// The Mac's menus send their keys down its chain of responders. Here a
// menu's key is the window's, so while a map has the keyboard its keys are
// answered by the map itself, before the window's own are asked, as a
// whiteboard's are. Control stands where the Mac has Command, and Alt where
// it has Option.
internal sealed partial class MindMapController
{
    // Keys

    /// <summary>
    /// A key pressed with the canvas holding the keyboard. False when the
    /// key is not the map's, and goes on to whoever is next.
    /// <paramref name="typed"/> is what the key types, when it types
    /// anything; <paramref name="isRepeat"/> is for a key held down.
    /// </summary>
    public bool KeyDown(Key key, ModifierKeys modifiers, bool isRepeat = false)
    {
        // A key is something done on the map: every other view hands over
        // what it holds before the key finds what is selected.
        OthersHandOver();
        // A key on the canvas settles a note or a panel still open, whatever it does.
        var aimed = selection.ToList();
        CloseNote();
        SettlePanel();
        // A key pressed for a topic that settling took away is not pressed
        // for the topic before it.
        if (HasGone(aimed)) return true;
        // With the caret in a title every key is the text box's.
        if (Typing is not null) return false;
        // The menu opened with a slash takes the keys it knows first.
        if (menu is not null && HandleMenuKey(key, modifiers)) return true;
        // Held down, the keys that make a topic would make one at every
        // repeat: a topic is made for each press.
        if (isRepeat && key is Key.Enter or Key.Tab) return true;
        // The outline's own keys: the arrows go by rows and fold, and Tab
        // moves a row in and out.
        if (OutlineKey(key, modifiers) is { } used) return used;
        switch (key, modifiers)
        {
            case (Key.Tab, ModifierKeys.None):
                return PerformIfPossible(MapCommandKind.AddChild);
            case (Key.Enter, ModifierKeys.None):
                return PerformIfPossible(MapCommandKind.AddSibling);
            case (Key.Enter, ModifierKeys.Shift):
                return PerformIfPossible(MapCommandKind.AddSiblingAbove);
            case (Key.Enter, ModifierKeys.Control) or (Key.F2, ModifierKeys.None):
                // F2 too, which is how a name is typed again on Windows.
                return PerformIfPossible(MapCommandKind.EditTitle);
            case (Key.Delete, ModifierKeys.None) or (Key.Back, ModifierKeys.None):
                return PerformIfPossible(MapCommandKind.Delete);
            case (Key.Escape, ModifierKeys.None):
                Select([]);
                return true;
            case (Key.Left, ModifierKeys.None):
                GoToNearest(MapGrowth.Left);
                return true;
            case (Key.Right, ModifierKeys.None):
                GoToNearest(MapGrowth.Right);
                return true;
            case (Key.Down, ModifierKeys.None):
                GoToNearest(MapGrowth.Down);
                return true;
            case (Key.Up, ModifierKeys.None):
                GoToNearest(MapGrowth.Up);
                return true;
            case (Key.Up, ModifierKeys.Alt):
                return PerformIfPossible(MapCommandKind.MoveUp);
            case (Key.Down, ModifierKeys.Alt):
                return PerformIfPossible(MapCommandKind.MoveDown);
            case (Key.A, ModifierKeys.Control):
                Perform(MapCommandKind.SelectAll);
                return true;
            case (Key.OemQuestion, ModifierKeys.Control) or (Key.Divide, ModifierKeys.Control):
                return PerformIfPossible(MapCommandKind.Fold);
            case (Key.Z, ModifierKeys.Control):
                return PerformIfPossible(MapCommandKind.Undo) || true;
            case (Key.Y, ModifierKeys.Control) or (Key.Z, ModifierKeys.Control | ModifierKeys.Shift):
                return PerformIfPossible(MapCommandKind.Redo) || true;
            case (Key.C, ModifierKeys.Control):
                return PerformIfPossible(MapCommandKind.Copy) || true;
            case (Key.X, ModifierKeys.Control):
                return PerformIfPossible(MapCommandKind.Cut) || true;
            case (Key.V, ModifierKeys.Control):
                return PerformIfPossible(MapCommandKind.Paste) || true;
            case (Key.D, ModifierKeys.Control):
                // Ctrl+D is the map's while a map has the keyboard, by the
                // rule the whiteboard set.
                return PerformIfPossible(MapCommandKind.Duplicate) || true;
            case (Key.L, ModifierKeys.Control):
                return PerformIfPossible(MapCommandKind.Relationship);
            case (Key.F, ModifierKeys.Control):
                Perform(MapCommandKind.Find);
                return true;
            default:
                return false;
        }
    }

    /// <summary>
    /// Text typed with the canvas holding the keyboard and no caret in a
    /// title: a slash opens the menu for what is selected, and anything
    /// else begins a new title in place of the old. False for what is not
    /// the map's.
    /// </summary>
    public bool TextTyped(string characters)
    {
        if (Typing is not null || characters.Length == 0 || !IsTyped(characters[0])) return false;
        OthersHandOver();
        var aimed = selection.ToList();
        CloseNote();
        SettlePanel();
        if (HasGone(aimed)) return true;
        // The menu opened with a slash is narrowed by what is typed.
        if (menu is not null && HandleMenuText(characters)) return true;
        // Space, held, moves the canvas, and begins no title.
        if (characters == " ") return true;
        if (characters == "/")
        {
            if (!IsEditable || selection.Count == 0) return false;
            OpenMenu();
            return true;
        }
        if (!IsEditable || selection.Count != 1) return false;
        var id = selection.First();
        if (TitleRect(id) is null) return false;
        BeginTyping(id, replacingWith: characters);
        return true;
    }

    /// <summary>A character that is typed: not a control character.</summary>
    public static bool IsTyped(char character) => character >= 0x20 && character != 0x7F;

    private bool PerformIfPossible(MapCommand command)
    {
        if (!CanPerform(command)) return false;
        Perform(command);
        return true;
    }

    /// <summary>
    /// An arrow key: the nearest topic that way from the one selected, or
    /// the centre with none.
    /// </summary>
    private void GoToNearest(MapGrowth way)
    {
        if (Layout.Order.FirstOrDefault(selection.Contains) is not { } from)
        {
            // The root shown: the centre, or a branch shown alone.
            var start = Branch ?? Document.RootId;
            if (Layout.Frames.ContainsKey(start)) Select([start]);
            return;
        }
        if (Layout.Nearest(from, way) is not { } next) return;
        Select([next]);
        if (Layout.Frames.TryGetValue(next, out var frame)) Viewport.Show(frame);
    }

    // Commands

    /// <summary>The one topic selected, and nothing else.</summary>
    public string? SelectedTopic => selection.Count == 1 && Document.Topics.ContainsKey(selection.First()) ? selection.First() : null;

    /// <summary>
    /// The topic whose shape the Shape menu sets: the one topic selected,
    /// or the centre with nothing selected. Null with more than one, or
    /// with something that is not a topic.
    /// </summary>
    public string? ShapeTarget => selection.Count == 0 ? Document.RootId : SelectedTopic;

    /// <summary>
    /// The shape the Shape menu ticks: the map's for the centre, and a
    /// branch's own, null for one that takes the map's.
    /// </summary>
    public MapStructure? CurrentShape =>
        ShapeTarget is not { } id ? null : id == Document.RootId ? Document.StructureOf(id) : Document.Topics[id].Structure;

    public List<string> SelectedTopics => [.. Layout.Order.Where(selection.Contains)];

    private HashSet<string> SelectedTopicSet => [.. selection.Where(Document.Topics.ContainsKey)];

    public bool CanPerform(MapCommand command)
    {
        switch (command.Kind)
        {
            case MapCommandKind.SelectAll or MapCommandKind.Find:
                return true;
            case MapCommandKind.ZoomIn or MapCommandKind.ZoomOut or MapCommandKind.ActualSize or MapCommandKind.ZoomToFit:
                // The outline is always at its true size.
                return !IsOutline;
            case MapCommandKind.Outline:
                return command.On != IsOutline;
            case MapCommandKind.ShowBranchOnly:
                return SelectedTopic is { } shown && shown != Document.RootId && shown != Branch;
            case MapCommandKind.ShowWholeMap:
                return Branch is not null;
            case MapCommandKind.Copy:
                // A map that cannot be changed is still copied from.
                return CopiedTopics.Count > 0;
            case MapCommandKind.ExportPdf or MapCommandKind.ExportPng or MapCommandKind.ExportOpml:
                // A map always has its centre to write out, and one in the
                // trash is written out as a whiteboard in the trash is.
                return true;
            case MapCommandKind.Note:
                // A note that is not empty is read on a map that cannot be changed.
                return SelectedTopic is { } noted && (IsEditable || !Document.Topics[noted].Note.IsEmpty);
        }
        if (!IsEditable) return false;
        switch (command.Kind)
        {
            case MapCommandKind.AddChild:
                return SelectedTopic is not null;
            case MapCommandKind.AddSibling or MapCommandKind.AddSiblingAbove:
                // Nothing is added beside a branch shown alone, where it
                // could not be seen.
                return SelectedTopic is { } beside && beside != Branch && Document.Topics[beside].Summary is null;
            case MapCommandKind.AddParent:
                return SelectedTopic is { } under && under != Branch && under != Document.RootId && Document.Topics[under].Summary is null;
            case MapCommandKind.EditTitle:
                return selection.Count == 1;
            case MapCommandKind.Delete:
                // Delete with the caret in a title is the text box's.
                return Typing is null && selection.Count > 0 && !(selection.Count == 1 && selection.Contains(Document.RootId));
            case MapCommandKind.DeleteTopicOnly:
                return selection.Any(id => id != Document.RootId && Document.Topics.ContainsKey(id));
            case MapCommandKind.MoveUp or MapCommandKind.MoveDown:
                // The root shown stays where it is, as the centre does.
                if (SelectedTopic is not { } moved || moved == Branch) return false;
                var run = Document.RunOf(moved);
                var at = run.IndexOf(moved);
                if (at < 0) return false;
                return command.Kind == MapCommandKind.MoveUp ? at > 0 : at < run.Count - 1;
            case MapCommandKind.Fold:
                return selection.Any(CanFold);
            case MapCommandKind.FoldAll or MapCommandKind.UnfoldAll or MapCommandKind.Look:
                return true;
            case MapCommandKind.Undo:
                return CanUndoNow;
            case MapCommandKind.Redo:
                return CanRedoNow;
            case MapCommandKind.Shape:
                // A branch's own shape is taken away; the map always has one.
                return ShapeTarget is { } shaped && (command.Structure is not null || shaped != Document.RootId);
            case MapCommandKind.Color or MapCommandKind.Checkbox or MapCommandKind.Marker or MapCommandKind.Label:
                return selection.Any(Document.Topics.ContainsKey);
            case MapCommandKind.Link or MapCommandKind.Picture:
                return SelectedTopic is not null;
            case MapCommandKind.Relationship:
                // With two topics selected it joins them; otherwise the pointer draws it.
                return true;
            case MapCommandKind.Boundary or MapCommandKind.Summary:
                var topics = SelectedTopicSet;
                return topics.Count > 0 && Document.CanGroup(topics);
            case MapCommandKind.Cut:
                return CopiedTopics.Count > 0;
            case MapCommandKind.Duplicate:
                // A copy of the root shown would land beside it, out of sight.
                return CopiedTopics.Count > 0 && !(Branch is { } branch && selection.Contains(branch));
            case MapCommandKind.Paste:
                return CanPaste();
            default:
                return false;
        }
    }

    /// <summary>A topic with something under it, other than the centre.</summary>
    private bool CanFold(string id) => id != Document.RootId && Document.ChildOrder.ContainsKey(id);

    /// <summary>
    /// Whether settling what was open took away something that was
    /// selected: a topic just made and given nothing, which goes when its
    /// note, its panel or its typing is settled.
    /// </summary>
    internal bool HasGone(IEnumerable<string> aimed) => aimed.Any(id => !IsInDocument(id));

    /// <summary>
    /// Whether a command acts on what is selected. The rest are the view's
    /// and the whole map's: the zooms, the outline, Find, the look, Fold
    /// All and Unfold All, Select All, Show Whole Map, Undo and Redo, and
    /// the exports. A shape is the selected topic's whenever anything is
    /// selected.
    /// </summary>
    public static bool ActsOnSelection(MapCommand command) => command.Kind is not
        (MapCommandKind.ZoomIn or MapCommandKind.ZoomOut or MapCommandKind.ActualSize or MapCommandKind.ZoomToFit
        or MapCommandKind.Outline or MapCommandKind.Find or MapCommandKind.Look or MapCommandKind.FoldAll or MapCommandKind.UnfoldAll
        or MapCommandKind.SelectAll or MapCommandKind.ShowWholeMap or MapCommandKind.Undo or MapCommandKind.Redo
        or MapCommandKind.ExportPdf or MapCommandKind.ExportPng or MapCommandKind.ExportOpml);

    public void Perform(MapCommand command)
    {
        // Whatever the route, a key, the bar, a menu, every other view of
        // the map hands over what it holds before this one is changed: a
        // button in a bar does not take the keyboard, so nothing else says
        // so. It costs nothing when no other view holds anything.
        OthersHandOver();
        // A command from anywhere but the menu itself closes it: what it
        // listed was for the map as it was. The menu closes before it
        // performs what was chosen.
        CloseMenu();
        // What the command is aimed at: what is selected as it is chosen.
        var aimed = selection.ToList();
        // A note or a panel open is settled before the command finds its
        // target: a topic held for either with nothing in it is not one.
        if (!KeepsNoteOpen(command)) CloseNote();
        SettlePanel();
        // A topic just made and given nothing goes when what held it is
        // settled, and the topic before it is selected. A command aimed at
        // the topic that has gone does nothing more: it is not aimed at
        // the one before it.
        if (ActsOnSelection(command) && HasGone(aimed)) return;
        if (!CanPerform(command)) return;
        // A topic just made and given nothing, kept for its note.
        string? held = null;
        switch (command.Kind)
        {
            case MapCommandKind.ZoomIn or MapCommandKind.ZoomOut or MapCommandKind.ActualSize or MapCommandKind.ZoomToFit or MapCommandKind.Outline:
                // The view only, which a title being typed stays through:
                // in the outline the caret stays on its row.
                break;
            case MapCommandKind.EditTitle or MapCommandKind.Undo or MapCommandKind.Redo:
                // With the caret in a title, the title's own history first:
                // the same whatever the route.
                break;
            case MapCommandKind.Look or MapCommandKind.Shape or MapCommandKind.Color or MapCommandKind.Checkbox:
                // Chosen while a title has the caret, the typing goes on:
                // a change makes what was typed a step of its own first.
                break;
            case MapCommandKind.Marker or MapCommandKind.Label or MapCommandKind.Link or MapCommandKind.Picture:
                // The panel takes the keyboard, which ends the typing. A
                // topic just made with nothing in it lives while its panel
                // is open, and goes if the panel gives it nothing.
                ClosePanel();
                if (!HoldNewTopicForPanel()) EndTyping();
                break;
            case MapCommandKind.Note:
                // The sheet takes the keyboard, which ends the typing. A
                // topic just made with nothing in it lives while its note
                // is open, and goes if the note is left empty.
                held = HoldNewTopic();
                if (held is null) EndTyping();
                break;
            default:
                // Everything else is done to the map with no caret in it.
                FinishTyping(removingEmptyNew: true);
                break;
        }
        // Ending the typing takes away a topic just made and left empty,
        // by the same rule: no panel is opened and nothing is deleted,
        // folded, copied or put round the topic before it in its place.
        if (ActsOnSelection(command) && HasGone(aimed)) return;
        if (!CanPerform(command))
        {
            if (held is not null) SettleHeldTopic(held);
            return;
        }
        switch (command.Kind)
        {
            case MapCommandKind.AddChild:
                if (SelectedTopic is { } parent) AddTopic(map => map.AddChild(parent, NewId));
                break;
            case MapCommandKind.AddSibling:
                if (SelectedTopic is { } below) AddTopic(map => map.AddSibling(below, NewId));
                break;
            case MapCommandKind.AddSiblingAbove:
                if (SelectedTopic is { } above) AddTopic(map => map.AddSibling(above, NewId, above: true));
                break;
            case MapCommandKind.AddParent:
                if (SelectedTopic is { } child) AddTopic(map => map.AddParent(child, NewId));
                break;
            case MapCommandKind.EditTitle:
                if (selection.Count > 0) BeginTyping(selection.First());
                break;
            case MapCommandKind.Delete:
                DeleteSelection((map, doomed) => map.Remove(doomed));
                break;
            case MapCommandKind.DeleteTopicOnly:
                DeleteSelection((map, doomed) => map.RemoveKeepingChildren(doomed));
                break;
            case MapCommandKind.SelectAll:
                Select(Layout.Order);
                break;
            case MapCommandKind.Undo:
                Undo();
                break;
            case MapCommandKind.Redo:
                Redo();
                break;
            case MapCommandKind.MoveUp or MapCommandKind.MoveDown:
                if (SelectedTopic is not { } moved) return;
                Change(map => map.Shift(moved, command.Kind == MapCommandKind.MoveUp ? -1 : 1));
                if (Layout.Frames.TryGetValue(moved, out var frame)) Viewport.Show(frame);
                break;
            case MapCommandKind.Fold:
                var foldable = selection.Where(CanFold).ToList();
                // Folded if any was open, and opened only when all were folded.
                var folding = foldable.Any(id => !Document.Topics[id].Folded);
                Change(map => map.SetFolded(foldable, folding));
                break;
            case MapCommandKind.FoldAll:
                Change(map => map.FoldAll());
                break;
            case MapCommandKind.UnfoldAll:
                Change(map => map.UnfoldAll());
                break;
            case MapCommandKind.Look:
                Change(map => map.Look = command.Named);
                break;
            case MapCommandKind.Shape:
                if (ShapeTarget is { } shaped) Change(map => map.Update([shaped], topic => topic with { Structure = command.Structure }));
                break;
            case MapCommandKind.Color:
                var coloured = SelectedTopicSet;
                Change(map => map.Update(coloured, topic => topic with { Color = command.Colour }));
                break;
            case MapCommandKind.Checkbox or MapCommandKind.Marker or MapCommandKind.Label or MapCommandKind.Link or MapCommandKind.Picture
                or MapCommandKind.Relationship or MapCommandKind.Boundary or MapCommandKind.Summary:
                PerformCarried(command);
                break;
            case MapCommandKind.Note:
                if (SelectedTopic is { } noted) OpenNote(noted, holding: held == noted);
                break;
            case MapCommandKind.Copy:
                CopySelection();
                break;
            case MapCommandKind.Cut:
                CopySelection();
                DeleteSelection((map, doomed) => map.Remove(doomed));
                break;
            case MapCommandKind.Paste:
                Paste();
                break;
            case MapCommandKind.Duplicate:
                DuplicateSelection();
                break;
            case MapCommandKind.ZoomIn:
                Viewport.ZoomIn();
                break;
            case MapCommandKind.ZoomOut:
                Viewport.ZoomOut();
                break;
            case MapCommandKind.ActualSize:
                Viewport.ActualSize();
                break;
            case MapCommandKind.ZoomToFit:
                Viewport.ZoomToFit();
                break;
            case MapCommandKind.Outline:
                SetOutline(command.On);
                break;
            case MapCommandKind.Find:
                BeginFinding();
                break;
            case MapCommandKind.ShowBranchOnly:
                if (SelectedTopic is { } branch) ShowBranch(branch);
                break;
            case MapCommandKind.ShowWholeMap:
                ShowWholeMap();
                break;
            case MapCommandKind.ExportPdf or MapCommandKind.ExportPng or MapCommandKind.ExportOpml:
                // The app around the map asks where to, and writes the
                // file: the workspace takes these before they come here.
                break;
        }
    }

    /// <summary>
    /// Make a topic by one of the document's edits, select it, bring it
    /// into view and put the caret in it. The topic and the first title
    /// typed into it are one step.
    /// </summary>
    public void AddTopic(Func<MindMapDocument, string?> make)
    {
        var selected = selection.ToList();
        BeginStep();
        string? made = null;
        ChangeWithinStep(map => made = make(map));
        if (made is not { } id || !Document.Topics.ContainsKey(id))
        {
            ForgetStep();
            return;
        }
        Select([id]);
        if (Layout.Frames.TryGetValue(id, out var frame)) Viewport.Show(frame);
        BeginTyping(id, isNew: true);
        // A topic that could not be given the caret is one that does not
        // show. It is not left there, empty and unseen, to be saved: the
        // map is put back as it was, with what was selected.
        if (Typing == id) return;
        if (!RevertStep())
        {
            ChangeWithinStep(map =>
            {
                // A parent made over a topic leaves that topic where it was.
                if (map.ChildOrder.ContainsKey(id)) map.RemoveKeepingChildren([id]);
                else map.Remove([id]);
            });
        }
        Select(selected);
    }

    /// <summary>
    /// Take away what is selected, and select the topic that was before the
    /// first of it in reading order, or that one's parent.
    /// </summary>
    public void DeleteSelection(Action<MindMapDocument, IReadOnlyCollection<string>> remove)
    {
        var doomed = selection.ToList();
        var first = SelectedTopics.FirstOrDefault(id => id != Document.RootId);
        string? next = null;
        if (first is not null)
        {
            var at = Layout.Order.IndexOf(first);
            if (at >= 0) next = at > 0 ? Layout.Order[at - 1] : Document.Topics[first].Parent;
        }
        Change(map => remove(map, doomed));
        Select(next is null ? [] : [next]);
    }
}
