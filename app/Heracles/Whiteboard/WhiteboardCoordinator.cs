using System.Windows.Media;
using System.Windows.Threading;
using Heracles.Editor;
using Heracles.Model;
using Heracles.Notes;

namespace Heracles.Whiteboard;

/// <summary>
/// Answers the editor of each card on a board, where the answer does not
/// depend on the card: pictures, links, pasted text.
/// </summary>
internal sealed class CardEditorHost(EditorCoordinator services) : IBlockEditorHost
{
    /// <summary>The note the board is, for a link to one of a card's blocks.</summary>
    public Func<string?> NoteId { get; set; } = () => null;

    // A card's own view hears of its changes and its focus.

    public void EditorDidChange(BlockEditorController editor)
    {
    }

    public void EditorDidFocus(BlockEditorController editor)
    {
    }

    public void OpenLink(BlockEditorController editor, string href) => services.OpenLink(editor, href);

    public string? StoreImage(BlockEditorController editor, byte[] data, string mime) => services.StoreImage(editor, data, mime);

    public void LoadImage(BlockEditorController editor, string source, Action<ImageSource?> completion) =>
        services.LoadImage(editor, source, completion);

    public string? DocumentFromHtml(BlockEditorController editor, string html) => services.DocumentFromHtml(editor, html);

    public void CopyLinkToBlock(BlockEditorController editor, string id)
    {
        if (NoteId() is { } note) services.CopyText(new AppLink(note, id).Url);
    }
}

/// <summary>
/// The app's end of one whiteboard in a pane. It gives the board the note
/// to show, saves what is changed, and answers what the board asks of the
/// app.
///
/// The rules are a page's (<see cref="EditorCoordinator"/>): the document
/// lives in the core, the board holds a working copy, a change is saved a
/// third of a second after the last one, and the copy is replaced when
/// someone else saves the note, unless this one has changes of its own not
/// yet saved.
/// </summary>
internal sealed class WhiteboardCoordinator : IWhiteboardHost, IDisposable
{
    /// <summary>How long changes must pause before the board is saved.</summary>
    public static readonly TimeSpan SaveDelay = TimeSpan.FromMilliseconds(300);

    private readonly AppModel model;
    private readonly Action<Action, TimeSpan> later;
    private readonly IDisposable registration;
    private readonly IDisposable arrivals;
    private readonly EditorCoordinator services;
    private readonly CardEditorHost cards;
    private (string NoteId, bool Editable, long Revision)? shown;
    private bool isDirty;

    /// <summary>Goes up with every change, so that only the last save put off is the one that runs.</summary>
    private int saveNumber;

    public WhiteboardController Board { get; }

    /// <summary>
    /// Passed with every save, and compared against the change feed, so
    /// this board never reloads because of its own changes.
    /// </summary>
    public string CoordinatorId { get; } = Guid.NewGuid().ToString();

    /// <summary>Called when the board, or a card on it, takes the keyboard.</summary>
    public Action? OnFocus { get; set; }

    /// <summary>Called to open a note a link on the board names.</summary>
    public Action<string, bool>? OnOpen { get; set; }

    /// <summary>Where the reader was on a board, and somewhere to keep it.</summary>
    public Func<string, BoardPlace?> PlaceFor { get; set; } = _ => null;

    public Action<string, BoardPlace> KeepPlace { get; set; } = (_, _) => { };

    /// <summary>The services every card's editor is given. A test reaches the clipboard and the links through it.</summary>
    internal EditorCoordinator Services => services;

    /// <param name="later">
    /// How something is put off for a while. Left out, a timer on this
    /// thread's dispatcher.
    /// </param>
    /// <param name="ids">Makes an id for a new thing. Left out, a random one.</param>
    public WhiteboardCoordinator(AppModel model, Action<Action, TimeSpan>? later = null, Func<string>? ids = null)
    {
        this.model = model;
        this.later = later ?? OnATimer;
        Board = new WhiteboardController(ids) { Host = this };
        // What a page's editor asks of the app, a card's asks too. The
        // editor this one has of its own is never shown.
        services = new EditorCoordinator(model, later);
        cards = new CardEditorHost(services) { NoteId = () => shown?.NoteId };
        registration = model.RegisterSaver(Save);
        // A picture on a card whose file had not come from the library
        // folder yet is asked for again when one comes, as on a page.
        arrivals = model.WhenFilesArrive(Board.LookAgainForMissingPictures);
        model.Whiteboards.Add(this);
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
    /// Show a board, or catch up with a save someone else made to the one
    /// already showing.
    /// </summary>
    public void Show(string noteId, bool editable, DocumentChange? change)
    {
        if (shown is { } current && current.NoteId == noteId)
        {
            if (current.Editable != editable)
            {
                Board.IsEditable = editable;
                current = current with { Editable = editable };
                shown = current;
            }
            var isNewer = (change?.Revision ?? 0) > current.Revision;
            if (!isNewer || change?.Origin == CoordinatorId) return;
            // What is being changed here is not dropped for a copy saved
            // elsewhere. It is saved in a moment, and the other then
            // follows this one.
            if (isDirty) return;
            if (model.Document(noteId) is not { } newer) return;
            // The same board, changed elsewhere: the reader stays where
            // they are, and a card being typed in keeps its caret.
            Board.Refresh(newer.Content);
            shown = current with { Revision = newer.Revision };
            return;
        }
        // Another board. What was changed on the one before is saved, and
        // where the reader was on it is kept.
        if (shown is { } before) KeepPlace(before.NoteId, Board.Place);
        Save();
        if (model.Document(noteId) is not { } document) return;
        Board.IsEditable = editable;
        Board.NoteId = noteId;
        Board.Load(document.Content);
        shown = (noteId, editable, document.Revision);
        if (PlaceFor(noteId) is { } place) Board.Restore(place);
    }

    /// <summary>The pane is going away: keep where the reader was, save, and stop being asked to.</summary>
    public void Dispose()
    {
        if (shown is { } current) KeepPlace(current.NoteId, Board.Place);
        Board.EndEditingIfNeeded();
        Save();
        registration.Dispose();
        arrivals.Dispose();
        model.Whiteboards.Remove(this);
        services.Dispose();
    }

    /// <summary>The library changed: a note a link names may have another name.</summary>
    public void LibraryChanged() => Board.RefreshLinks();

    // Saving

    /// <summary>Save now what the board is holding, if anything.</summary>
    public void Save()
    {
        saveNumber++;
        if (!isDirty || shown is not { } current) return;
        isDirty = false;
        // As a page's editor saves: from the revision the board was made
        // from, so that a version from the library folder stored since is
        // kept beside the note first.
        if (model.SaveDocument(current.NoteId, Board.Json, CoordinatorId, current.Revision) is not { } saved)
        {
            // It is still unsaved, and the next change or the next ask
            // tries again, still from the revision it was made from.
            isDirty = true;
            return;
        }
        if (shown is { } now && now.NoteId == current.NoteId) shown = now with { Revision = saved.Revision };
    }

    /// <summary>True while the board holds a change that is not saved yet.</summary>
    internal bool IsDirty => isDirty;

    // What the board asks of the app

    public void WhiteboardDidChange(WhiteboardController board)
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
    /// Before anything is done in this view of the board, every other view
    /// of it hands over what it holds, and this one reads that. One person
    /// works in one view at a time, so no view ever changes a board that
    /// lacks what another has not yet saved: without this, two views
    /// changed within a third of a second of each other would each save a
    /// board without the other's change, and the later would win.
    /// </summary>
    public void WhiteboardWillBeUsed(WhiteboardController board)
    {
        if (shown is not { } current) return;
        var handedOver = false;
        foreach (var other in model.Whiteboards.ToList())
        {
            if (ReferenceEquals(other, this) || other.shown?.NoteId != current.NoteId || !other.isDirty) continue;
            other.Save();
            handedOver = true;
        }
        if (!handedOver || isDirty || model.Document(current.NoteId) is not { } document || document.Revision <= current.Revision) return;
        Board.Refresh(document.Content);
        if (shown is { } now) shown = now with { Revision = document.Revision };
    }

    public void WhiteboardDidFocus(WhiteboardController board) => OnFocus?.Invoke();

    public Note? NoteNamed(WhiteboardController board, string noteId) => model.Library.Note(noteId);

    public void Open(WhiteboardController board, string noteId, bool beside) => OnOpen?.Invoke(noteId, beside);

    public IBlockEditorHost? EditorHost => cards;
}
