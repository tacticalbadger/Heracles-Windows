using Heracles.MindMap;
using Heracles.Whiteboard;

namespace Heracles.Workspaces;

// Mind maps in a window: which pane shows which, and what the menus ask of
// the one with the keyboard. The Mac's Workspace+MindMap.swift, and the
// part of its MindMapExport.swift that is the window's. Named apart from
// the whiteboard's, so that a command both have, such as zooming in, never
// goes to the one not meant without a word.
internal sealed partial class Workspace
{
    private readonly Dictionary<string, MindMapController> maps = [];

    /// <summary>
    /// Where the reader was on each mind map this window has shown: the
    /// place, the zoom and the view. Kept while the app runs.
    /// </summary>
    public Dictionary<string, MapPlaceKept> MapPlaces { get; } = [];

    /// <summary>The map each pane is showing, for a pane that shows one.</summary>
    public IReadOnlyDictionary<string, MindMapController> Maps => maps;

    /// <summary>A pane shows a map.</summary>
    public void Register(MindMapController map, string leafId) => maps[leafId] = map;

    /// <summary>A pane no longer shows the map it did.</summary>
    public void Unregister(MindMapController map, string leafId)
    {
        if (maps.TryGetValue(leafId, out var held) && ReferenceEquals(held, map)) maps.Remove(leafId);
    }

    /// <summary>Let go of where the reader was on maps that no longer exist.</summary>
    private void ForgetMapsThatAreGone()
    {
        foreach (var noteId in MapPlaces.Keys.Where(id => Model.Library.Note(id) is null).ToList()) MapPlaces.Remove(noteId);
    }

    /// <summary>
    /// The mind map in the pane with the keyboard, when that pane is
    /// showing one. The menus are about this one.
    /// </summary>
    public MindMapController? FocusedMap =>
        ActiveNote is { Kind: NoteKind.MindMap } && maps.TryGetValue(Tree.FocusedLeafId, out var map) ? map : null;

    public bool CanPerform(MapCommand command) => FocusedMap?.CanPerform(command) == true;

    /// <summary>
    /// Pass a command on to the map with the keyboard. With none, nothing
    /// happens. Where an export goes to is the window's to ask.
    /// </summary>
    public void SendToMap(MapCommand command)
    {
        if (FocusedMap is { } map && map.CanPerform(command)) map.Perform(command);
    }

    /// <summary>
    /// One of the View menu's zoom items: the map's when a map has the
    /// keyboard, and otherwise the whiteboard's.
    /// </summary>
    public void Zoom(BoardCommand board, MapCommandKind map)
    {
        if (FocusedMap is not null) SendToMap(map);
        else Perform(board);
    }

    /// <summary>
    /// Whether a View menu zoom item can be chosen: with a whiteboard, or a
    /// mind map shown as a map, in the pane with the keyboard.
    /// </summary>
    public bool CanZoom(BoardCommand board, MapCommandKind map) => FocusedMap is null ? CanPerform(board) : CanPerform(map);

    // A map written out

    /// <summary>
    /// Write the mind map in the pane with the keyboard to a file: every
    /// view of it hands over what it holds first, so that a title being
    /// typed is in what is written. False when that pane shows no map, or
    /// the file could not be written, which is said as other failures are.
    /// </summary>
    public bool ExportActiveMindMap(MapExport kind, string destination)
    {
        if (FocusedMap is not { } map || ActiveNote is not { } note || !map.CanPerform(kind.Command())) return false;
        SettleMapViews(note.Id);
        if (kind == MapExport.Opml) return Model.Attempt(() => Model.Store.ExportOpml(note.Id, destination));
        if ((kind == MapExport.Pdf ? map.PdfData() : map.PngData()) is not { } data)
        {
            Model.LastError = "Could not draw the mind map to export it";
            return false;
        }
        try
        {
            File.WriteAllBytes(destination, data);
            return true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            Model.LastError = error.Message;
            return false;
        }
    }

    // A map and a page made of each other. The core does the work, from
    // what the library holds; the app first has every view of the note hand
    // over what it holds, and then opens what was made, as Make a Page of
    // Its Text does for a PDF.

    /// <summary>
    /// Every view of a map closes its open note, ends its typing and saves,
    /// and the one in the pane with the keyboard reads in what the others
    /// handed over: what the library holds is then what was just typed.
    /// </summary>
    public void SettleMapViews(string noteId)
    {
        var views = Model.MindMaps.Where(view => view.ShownNoteId == noteId).ToList();
        var focused = views.FirstOrDefault(view => ReferenceEquals(view.Map, FocusedMap));
        foreach (var view in views.Where(view => !ReferenceEquals(view, focused))) view.Settle();
        focused?.CatchUp();
        focused?.Settle();
    }

    /// <summary>Whether a mind map can be made of a note: a page out of the trash.</summary>
    public static bool CanMakeMindMap(Note? note) => note is { Kind: NoteKind.Page, Trashed: false };

    /// <summary>Whether a page can be made of a note: a mind map out of the trash.</summary>
    public static bool CanMakePageOfMindMap(Note? note) => note is { Kind: NoteKind.MindMap, Trashed: false };

    /// <summary>
    /// Make a mind map of the page in the focused pane, right after it, and
    /// show it there. What is being typed in the page is saved first.
    /// </summary>
    public Note? MakeMindMapOfActivePage()
    {
        if (ActiveNote is not { } note || !CanMakeMindMap(note)) return null;
        Model.SaveEverything();
        if (Model.Attempt(() => Model.Store.MindMapFromPage(note.Id)) is not { } made) return null;
        Tree = Tree.Open(made.Id);
        return made;
    }

    /// <summary>
    /// Make a page of the mind map in the focused pane, right after it, and
    /// show it there. What is being typed on the map is saved first.
    /// </summary>
    public Note? MakePageOfActiveMindMap()
    {
        if (ActiveNote is not { } note || !CanMakePageOfMindMap(note)) return null;
        SettleMapViews(note.Id);
        if (Model.Attempt(() => Model.Store.PageFromMindMap(note.Id)) is not { } made) return null;
        Tree = Tree.Open(made.Id);
        return made;
    }
}
