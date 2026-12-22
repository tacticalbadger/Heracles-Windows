using System.Windows.Threading;
using Heracles.Editor;
using Heracles.Model;
using Heracles.Notes;
using Heracles.Whiteboard;

namespace Heracles.MindMap;

/// <summary>
/// What is kept for each map in each window while the app runs, so that a
/// map shown again comes back as it was left: where the reader was in the
/// view shown, its place and its zoom; whether that was the outline; and
/// the branch shown alone, if any. Finding is not kept.
/// </summary>
internal readonly record struct MapPlaceKept(CanvasPlace Place, bool IsOutline = false, string? Branch = null);

/// <summary>
/// The app's end of one mind map in a pane. It gives the map the note to
/// show, saves what is changed, and answers what the map asks of the app.
///
/// Its rules are <see cref="WhiteboardCoordinator"/>'s, rule for rule: the
/// document lives in the core, the map holds a working copy, a change is
/// saved a third of a second after the last one with this coordinator's
/// name on it, the copy is replaced when someone else saves the note
/// unless this one has changes of its own not yet saved, and before
/// anything is done in one view of a map every other view of it hands over
/// what it holds. The two are kept apart and alike on purpose: a rule
/// changed in one is changed in the other. A map goes further than a
/// whiteboard does today in two places, both below: the hand-over is asked
/// for at every change of the map and not only when the keyboard is taken,
/// and a view that has not yet been told of another's save reads it then
/// too.
///
/// What a map adds is the title being typed. It is in the map at every
/// keystroke, so the delayed save saves it without taking the caret out;
/// but whenever this view is done with the map, the typing is ended before
/// the last save, so that a topic just made and left empty is never stored.
/// A letter typed is a change like any other: the map asks for the other
/// views' hand-over at every one, and at an undo in a title or a note, by
/// the one call everything that changes it begins with
/// (<see cref="MindMapController.OthersHandOver"/>).
/// </summary>
internal sealed class MindMapCoordinator : IMindMapHost, IDisposable
{
    /// <summary>How long changes must pause before the map is saved.</summary>
    public static readonly TimeSpan SaveDelay = TimeSpan.FromMilliseconds(300);

    /// <summary>
    /// The title the core gives a mind map it makes, which the map's first
    /// centre title replaces.
    /// </summary>
    public const string DefaultTitle = "New mind map";

    private readonly AppModel model;
    private readonly Action<Action, TimeSpan> later;
    private readonly IDisposable registration;
    private readonly IDisposable arrivals;
    private readonly EditorCoordinator services;
    private readonly CardEditorHost pictures;
    private (string NoteId, bool Editable, long Revision)? shown;
    private bool isDirty;

    /// <summary>Goes up with every change, so that only the last save put off is the one that runs.</summary>
    private int saveNumber;

    public MindMapController Map { get; }

    /// <summary>
    /// Passed with every save, and compared against the change feed, so
    /// this map never reloads because of its own changes.
    /// </summary>
    public string CoordinatorId { get; } = Guid.NewGuid().ToString();

    /// <summary>Called when the map takes the keyboard.</summary>
    public Action? OnFocus { get; set; }

    /// <summary>Called to open a note a link on the map names.</summary>
    public Action<string, bool>? OnOpen { get; set; }

    /// <summary>Where the reader was on a map, and somewhere to keep it.</summary>
    public Func<string, MapPlaceKept?> PlaceFor { get; set; } = _ => null;

    public Action<string, MapPlaceKept> KeepPlace { get; set; } = (_, _) => { };

    /// <summary>The services a topic's note, and its pictures, are given. A test reaches the links through it.</summary>
    internal EditorCoordinator Services => services;

    /// <param name="later">
    /// How something is put off for a while. Left out, a timer on this
    /// thread's dispatcher.
    /// </param>
    /// <param name="ids">Makes an id for a new thing. Left out, a random one.</param>
    public MindMapCoordinator(AppModel model, Action<Action, TimeSpan>? later = null, Func<string>? ids = null)
    {
        this.model = model;
        this.later = later ?? OnATimer;
        Map = new MindMapController(ids) { Host = this };
        // What a page's editor asks of the app, a topic's note asks too.
        // The editor this one has of its own is never shown.
        services = new EditorCoordinator(model, later);
        pictures = new CardEditorHost(services) { NoteId = () => shown?.NoteId };
        registration = model.RegisterSaver(Save);
        // A topic's picture whose file had not come from the library folder
        // yet is asked for again when one comes, as on a page.
        arrivals = model.WhenFilesArrive(Map.LookAgainForMissingPictures);
        model.MindMaps.Add(this);
    }

    private static void OnATimer(Action work, TimeSpan after)
    {
        var timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = after };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            work();
        };
        timer.Start();
    }

    public string? ShownNoteId => shown?.NoteId;

    /// <summary>
    /// Show a map, or catch up with a save someone else made to the one
    /// already showing.
    /// </summary>
    public void Show(string noteId, bool editable, DocumentChange? change)
    {
        if (shown is { } current && current.NoteId == noteId)
        {
            if (current.Editable != editable)
            {
                // Put in the trash: the typing ends while the map can
                // still be changed, and what it leaves is saved now.
                Map.IsEditable = editable;
                current = current with { Editable = editable };
                shown = current;
                if (!editable) Save();
                if (shown is { } saved) current = saved;
            }
            var isNewer = (change?.Revision ?? 0) > current.Revision;
            if (!isNewer || change?.Origin == CoordinatorId) return;
            // What is being changed here is not dropped for a copy saved
            // elsewhere. It is saved in a moment, and the other then
            // follows this one.
            if (isDirty) return;
            if (model.Document(noteId) is not { } newer) return;
            // The same map, changed elsewhere: the reader stays where they
            // are, and a title being typed in keeps its caret. The revision
            // is kept first: reading the map in can put a keystroke on its
            // way into it, which asks the other views to hand over again,
            // and that must find this revision read already.
            shown = current with { Revision = newer.Revision };
            Map.Refresh(newer.Content);
            return;
        }
        // Another map. What was typed and changed on the one before is
        // saved, and where the reader was on it is kept.
        Map.CloseNote();
        Map.EndTyping();
        if (shown is { } before) KeepPlace(before.NoteId, PlaceNow);
        Save();
        if (model.Document(noteId) is not { } document) return;
        Map.IsEditable = editable;
        Map.NoteId = noteId;
        Map.Load(document.Content);
        shown = (noteId, editable, document.Revision);
        if (PlaceFor(noteId) is { } kept)
        {
            // The view first, which the place is a place in.
            Map.RestoreViews(kept.IsOutline, kept.Branch);
            Map.Viewport.Restore(kept.Place);
        }
    }

    /// <summary>
    /// The pane is going away: close an open note, end the typing, keep
    /// where the reader was, save, and stop being asked to.
    /// </summary>
    public void Dispose()
    {
        Map.CloseNote();
        Map.EndTyping();
        // A menu or a panel left open would act on a map no longer shown.
        Map.CloseMenu();
        Map.ClosePanel();
        if (shown is { } current) KeepPlace(current.NoteId, PlaceNow);
        Save();
        registration.Dispose();
        arrivals.Dispose();
        model.MindMaps.Remove(this);
        services.Dispose();
    }

    /// <summary>Where the reader is now, to keep.</summary>
    private MapPlaceKept PlaceNow => new(Map.Viewport.Place, Map.IsOutline, Map.Branch);

    /// <summary>
    /// The library changed: a note a topic stands for may have another
    /// name. The measurer remembers a box by the note's name and icon too,
    /// so laying out again measures only the topics whose note changed; a
    /// map with no such topic has nothing to do.
    /// </summary>
    public void LibraryChanged()
    {
        if (!Map.Document.Topics.Values.Any(topic => TopicMeasurer.NoteIdOf(topic) is not null)) return;
        Map.Relayout();
    }

    // Saving

    /// <summary>
    /// Save now what the map is holding, if anything. A title being typed
    /// is saved as it stands, and keeps its caret.
    /// </summary>
    public void Save()
    {
        saveNumber++;
        if (!isDirty || shown is not { } current) return;
        isDirty = false;
        // As a page's editor saves: from the revision the map was made from,
        // so that a version from the library folder stored since is kept
        // beside the note first.
        if (model.SaveDocument(current.NoteId, Map.JsonToSave, CoordinatorId, current.Revision) is not { } saved)
        {
            // It is still unsaved, and the next change or the next ask
            // tries again, still from the revision it was made from.
            isDirty = true;
            return;
        }
        // The revision is the one the library itself gave back for this
        // save: the window is told of a save a moment after it is made,
        // and until then the last change it knows of is an older one.
        // Taken for that, the next look at whether another view has saved
        // would find this very save newer than what is shown, and read it
        // back in over a topic just made, which a save leaves out while it
        // has nothing.
        if (shown is { } now && now.NoteId == current.NoteId) shown = now with { Revision = saved.Revision };
    }

    /// <summary>True while the map holds a change that is not saved yet.</summary>
    internal bool IsDirty => isDirty;

    /// <summary>
    /// Close an open note, end the typing, and save now. For what reads
    /// the map from the library at once, an export or a conversion, so that
    /// what was just typed is in it.
    /// </summary>
    public void Settle()
    {
        Map.CloseNote();
        Map.EndTyping();
        Save();
    }

    /// <summary>
    /// Read in what another view of the map saved since this one last read
    /// it, unless this one holds changes of its own, which win.
    /// </summary>
    public void CatchUp()
    {
        if (shown is not { } current || isDirty || model.Document(current.NoteId) is not { } document || document.Revision <= current.Revision)
        {
            return;
        }
        // The revision first, as in `Show`: a hand-over asked for from
        // inside the reading finds it read already.
        shown = current with { Revision = document.Revision };
        Map.Refresh(document.Content);
    }

    // What the map asks of the app

    public void MindMapDidChange(MindMapController map)
    {
        isDirty = true;
        var number = ++saveNumber;
        later(
            () =>
            {
                if (number == saveNumber) Save();
            },
            SaveDelay);
    }

    /// <summary>
    /// Before anything is done in this view of the map, every other view
    /// of it hands over what it holds, and this one reads that. One person
    /// works in one view at a time, so no view ever changes a map that
    /// lacks what another has not yet saved: without this, two views
    /// changed within a third of a second of each other would each save a
    /// map without the other's change, and the later would win.
    ///
    /// Each other view first settles what it has open: a note, a panel, and
    /// a new topic held behind either. Settled late, after this view had
    /// changed the map, they would be saved over what was done here.
    ///
    /// Asked at every change of the map, each letter typed among them. With
    /// no other view of the map it is a look through the open maps, and
    /// with none of them holding anything nothing is saved or read.
    /// </summary>
    public void MindMapWillBeUsed(MindMapController map)
    {
        if (shown is not { } current) return;
        var others = model.MindMaps.Where(other => !ReferenceEquals(other, this) && other.shown?.NoteId == current.NoteId).ToList();
        foreach (var other in others)
        {
            other.Map.CloseNote();
            other.Map.SettlePanel();
        }
        var handedOver = false;
        foreach (var other in others.Where(other => other.isDirty))
        {
            other.Save();
            handedOver = true;
        }
        // Another view may also have saved by itself a moment ago, with
        // this one not yet told: the window tells its views of a save
        // after it is made, and a key can come in between. The library's
        // latest revision says so, and is a look in memory.
        // A save of this view's own is never one to read back.
        var latest = model.DocumentChangeFor(current.NoteId) is { } change && change.Origin != CoordinatorId ? change.Revision : 0;
        if (handedOver || latest > (shown?.Revision ?? 0)) CatchUp();
    }

    public void MindMapDidFocus(MindMapController map) => OnFocus?.Invoke();

    /// <summary>
    /// Asked for every topic that stands for a note at every layout: the
    /// library's answer, which is held in memory.
    /// </summary>
    public (string Title, string? Icon)? MindMapNote(MindMapController map, string noteId) =>
        model.Library.Note(noteId) is { } note ? (note.DisplayTitle(), note.Icon) : null;

    /// <summary>
    /// A link to a note opens the note, beside this pane with Control; any
    /// other is followed only if it is a web or mail address.
    /// </summary>
    public void MindMapOpen(MindMapController map, string href, bool beside)
    {
        if (AppLink.Parse(href) is { } link) OnOpen?.Invoke(link.NoteId, beside);
        else services.OpenLink(services.Editor, href);
    }

    /// <summary>
    /// A map made and not yet named takes the name of its centre topic the
    /// first time that is typed. After that the two are separate.
    ///
    /// Renamed once what the map is in the middle of is over: the typing
    /// can end inside a change of the window's, when the pane goes away,
    /// and a rename is told to every view at once.
    /// </summary>
    public void MindMapCentreWasFirstTitled(MindMapController map, string title)
    {
        if (shown is not { Editable: true } current) return;
        var name = string.Join(' ', title.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)).Trim();
        if (name.Length == 0) return;
        var noteId = current.NoteId;
        later(
            () =>
            {
                // Still the name a new map has: nobody named it meanwhile.
                if (model.Library.Note(noteId)?.Title == DefaultTitle) model.Rename(noteId, name);
            },
            TimeSpan.Zero);
    }

    // The core gives an empty answer when it cannot convert.

    public string? MindMapTopicsOfText(MindMapController map, string text) => Converted(() => CoreApi.MindMapFromText(text));

    public string? MindMapTopicsOfBlocks(MindMapController map, string document) => Converted(() => CoreApi.MindMapFromDocument("", document));

    public string? MindMapBlocksOfTopics(MindMapController map, string document) => Converted(() => CoreApi.DocumentFromMindMap(document, 0));

    private static string? Converted(Func<string> convert)
    {
        try
        {
            var made = convert();
            return made.Length == 0 ? null : made;
        }
        catch (UniffiException)
        {
            return null;
        }
    }

    public IBlockEditorHost? EditorHost => pictures;
}
