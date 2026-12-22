using Heracles.Model;

namespace Heracles.Workspaces;

/// <summary>
/// One window's state: its panes, and the actions its menus and toolbar
/// perform. The notes themselves live in the shared <see cref="AppModel"/>.
/// File dialogs and the clipboard are the window's business, not this class's.
/// </summary>
internal sealed partial class Workspace
{
    private PaneTree tree = new();
    private bool isSwitcherShown;

    /// <summary>
    /// For each note opened by a link to one of its blocks, the block to bring
    /// into view once the note is showing.
    /// </summary>
    private readonly Dictionary<string, string> reveals = [];

    public AppModel Model { get; }

    public event Action? TreeChanged;

    public event Action? SwitcherChanged;

    public Workspace(AppModel model)
    {
        Model = model;
    }

    public PaneTree Tree
    {
        get => tree;
        set
        {
            // A change that leaves the panes as they were is not a change.
            if (value.ToJson() == tree.ToJson()) return;
            tree = value;
            TreeChanged?.Invoke();
        }
    }

    public bool IsSwitcherShown
    {
        get => isSwitcherShown;
        set
        {
            if (isSwitcherShown == value) return;
            isSwitcherShown = value;
            SwitcherChanged?.Invoke();
        }
    }

    public Note? ActiveNote => Tree.ActiveNoteId is { } id ? Model.Library.Note(id) : null;

    // Opening and closing

    /// <summary>Show a note in the focused pane, or in a new pane beside it.</summary>
    public void Open(string noteId, SplitTarget? inSplit = null)
    {
        if (Model.Library.Note(noteId) is null) return;
        Tree = inSplit is { } target
            ? Tree.Split(Tree.FocusedLeafId, target, noteId, out _)
            : Tree.Open(noteId);
    }

    public void CloseActiveTab()
    {
        Tree = Tree.ActiveNoteId is { } active
            ? Tree.CloseTab(active, Tree.FocusedLeafId)
            : Tree.CloseLeaf(Tree.FocusedLeafId);
    }

    /// <summary>
    /// Open a second pane showing the same note, to look at two parts of it or
    /// to pick another note there.
    /// </summary>
    public void SplitFocused(SplitTarget target)
    {
        Tree = Tree.Split(Tree.FocusedLeafId, target, Tree.ActiveNoteId, out _);
    }

    /// <summary>
    /// Let go of notes that no longer exist. Called whenever the library
    /// changes, whichever window changed it.
    /// </summary>
    public void LibraryChanged()
    {
        var gone = Tree.Leaves.SelectMany(leaf => leaf.Tabs).Where(id => Model.Library.Note(id) is null).ToHashSet();
        if (gone.Count > 0) Tree = Tree.Remove(gone);
        foreach (var noteId in reveals.Keys.Where(id => Model.Library.Note(id) is null).ToList()) reveals.Remove(noteId);
        foreach (var noteId in PdfPlaces.Keys.Where(id => Model.Library.Note(id) is null).ToList()) PdfPlaces.Remove(noteId);
        ForgetMapsThatAreGone();
    }

    public void Follow(AppLink link)
    {
        if (Model.Library.Note(link.NoteId) is null) return;
        Open(link.NoteId);
        if (link.BlockId is { } block) reveals[link.NoteId] = block;
        else reveals.Remove(link.NoteId);
    }

    public string? BlockToReveal(string noteId) => reveals.GetValueOrDefault(noteId);

    public void DidReveal(string noteId) => reveals.Remove(noteId);

    // Dragging panes and tabs

    /// <summary>
    /// The pane or the tab being dragged over this window's panes, while one
    /// is. The panes are covered by what takes the drop for exactly as long
    /// as this is set, so it must never be left set: whoever begins a drag
    /// ends it, whatever became of it (the system's drag returns when it is
    /// over, dropped or not).
    /// </summary>
    public PaneDrag? PaneDrag { get; private set; }

    /// <summary>Where it would land if it were let go now, which the panes tint.</summary>
    public PaneDropPlace? PaneDropPlace { get; private set; }

    /// <summary>A drag began or ended, or the place under it changed.</summary>
    public event Action? PaneDragChanged;

    public void BeginPaneDrag(PaneDrag drag)
    {
        PaneDrag = drag;
        PaneDropPlace = null;
        PaneDragChanged?.Invoke();
    }

    /// <summary>
    /// The pointer is over a place. Returns whether what is dragged may land
    /// there, and shows the place if so. With no drag of this window's in
    /// flight, nothing may: a tab of another window is not this one's to move.
    /// </summary>
    public bool HoverPaneDrag(PaneDropPlace place)
    {
        if (PaneDrag is not { } drag || !Tree.Accepts(drag, place))
        {
            Show(null);
            return false;
        }
        Show(place);
        return true;
    }

    /// <summary>The pointer has left a place. If another was entered first, that one stays shown.</summary>
    public void LeavePaneDrop(PaneDropPlace place)
    {
        if (PaneDropPlace == place) Show(null);
    }

    /// <summary>
    /// What is dragged was let go at a place. The drag is over whether or not
    /// it could land there.
    /// </summary>
    public bool DropPaneDrag(PaneDropPlace place)
    {
        if (PaneDrag is not { } drag) return false;
        EndPaneDrag();
        if (Tree.Dropped(drag, place) is not { } next) return false;
        Tree = next;
        return true;
    }

    public void EndPaneDrag()
    {
        if (PaneDrag is null && PaneDropPlace is null) return;
        PaneDrag = null;
        PaneDropPlace = null;
        PaneDragChanged?.Invoke();
    }

    private void Show(PaneDropPlace? place)
    {
        if (PaneDropPlace == place) return;
        PaneDropPlace = place;
        PaneDragChanged?.Invoke();
    }

    // Creating

    /// <summary>
    /// Where a new note goes: inside the open note if that can hold notes,
    /// beside it if not, and in the first notebook when nothing is open.
    /// </summary>
    private string? ParentForNewNotes
    {
        get
        {
            if (ActiveNote is not { Trashed: false } active) return null;
            // A to-do list and the GitHub board show a board, a PDF its
            // pages and a whiteboard its canvas: not what is under them.
            return Heracles.Sidebar.SidebarDrop.HoldsNotes(active.Kind) ? active.Id : active.ParentId;
        }
    }

    public Note? CreateNote(NoteKind kind)
    {
        var note = Model.CreateNote(kind, ParentForNewNotes);
        if (note is not null && kind != NoteKind.Notebook) Tree = Tree.Open(note.Id);
        return note;
    }

    /// <summary>The library's one GitHub board: opened, and made the first time.</summary>
    public void OpenGitHubBoard()
    {
        if (Model.Attempt(Model.Store.OpenGithubBoard) is { } board) Open(board.Id);
    }

    // Import and export

    /// <summary>
    /// Import files as pages, and show the last one. They go inside
    /// <paramref name="parentId"/>, before <paramref name="beforeId"/>
    /// when one is given and otherwise at the end. With no parent given
    /// they go where a new note would.
    ///
    /// A PDF is not in what this returns. It comes in off to the side, and
    /// lands after the other files: see <c>Workspace.Pdf.cs</c>.
    /// </summary>
    public IReadOnlyList<Note> ImportFiles(IEnumerable<string> paths, string? parentId = null, string? beforeId = null)
    {
        var parent = parentId ?? ParentForNewNotes;
        var imported = new List<Note>();
        var refused = new List<string>();
        var files = paths.ToList();
        var pdfs = files.Where(Transfer.IsPdf).ToList();
        foreach (var path in files.Where(file => !Transfer.IsPdf(file)))
        {
            // One that cannot be read does not stop the others.
            try
            {
                var note = Model.Store.ImportFile(path, parent);
                imported.Add(note);
                // Each goes before the same neighbour, so they stay in order.
                if (beforeId is not null) Model.Store.MoveNote(note.Id, note.ParentId, beforeId);
            }
            catch (UniffiException error) { refused.Add($"{Path.GetFileName(path)} ({error.Message})"); }
        }
        if (imported.Count > 0) Tree = Tree.Open(imported[^1].Id);
        // Said once, at the end, naming each file that did not come in.
        // With PDFs still to come, the end is theirs.
        if (pdfs.Count == 0)
        {
            if (files.Count > 0) Model.LastError = refused.Count == 0 ? null : "Could not import " + string.Join("; ", refused);
        }
        else
        {
            if (refused.Count == 0) Model.LastError = null;
            StartImporting(pdfs, parent, beforeId, refused);
        }
        return imported;
    }

    public bool ExportActiveNote(string destination)
    {
        if (ActiveNote is not { } note) return false;
        // A map is written as the page it would make, from the library:
        // what is being typed on it is saved first.
        if (note.Kind == NoteKind.MindMap) SettleMapViews(note.Id);
        return Model.Attempt(() => Model.Store.ExportMarkdown(note.Id, destination));
    }

    // The quick switcher

    /// <summary>
    /// What the switcher lists: the most recently changed notes until
    /// something is typed, then the notes that match it.
    /// </summary>
    public IReadOnlyList<Note> SwitcherResults(string query)
    {
        if (string.IsNullOrWhiteSpace(query))
        {
            // The core lists notes most recently changed first.
            Note[] notes;
            try { notes = Model.Store.ListNotes(); }
            catch (UniffiException) { return []; }
            return notes.Where(note => !note.Trashed && note.Kind != NoteKind.Notebook).Take(20).ToList();
        }
        return Model.Search(query).Select(hit => hit.Note).Where(note => note.Kind != NoteKind.Notebook).ToList();
    }

    // Actions on the open note

    public void TrashActive()
    {
        if (ActiveNote is { } note) Model.Trash(note.Id);
    }

    public void DuplicateActive()
    {
        if (ActiveNote is not { } note) return;
        // A map is copied as the library has it: every view of it hands
        // over what it holds first, as for an export, so that a title
        // being typed is in the copy.
        if (note.Kind == NoteKind.MindMap) SettleMapViews(note.Id);
        if (Model.Duplicate(note.Id) is { } copy) Tree = Tree.Open(copy.Id);
    }

    public void ToggleFavoriteActive()
    {
        if (ActiveNote is { } note) Model.SetFavorited(note.Id, !note.Favorited);
    }

    /// <summary>The link to the open note, for the window to put on the clipboard.</summary>
    public string? LinkToActive() => ActiveNote is { } note ? new AppLink(note.Id, null).Url : null;
}
