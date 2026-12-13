using Heracles.Model;
using Heracles.Pdf;

namespace Heracles.Workspaces;

// PDFs in a window: bringing them in, and what is done with the one that
// is open. The Mac's Workspace+PDF.swift.
//
// A PDF is the one kind of file that is not imported in the call that asks
// for it. Reading the text of a thousand pages takes a second or more, and
// copying a large file as long again, so both are done off the thread that
// draws and the note appears when it is whole.
internal sealed partial class Workspace
{
    /// <summary>
    /// Where the reader was in each PDF this window has shown: the page and
    /// the zoom. Kept while the app runs, and not between runs.
    /// </summary>
    public Dictionary<string, PdfPlace> PdfPlaces { get; } = [];

    /// <summary>The imports of PDFs that were started here and may still be running.</summary>
    private readonly List<Task> imports = [];

    /// <summary>
    /// Runs the slow part of an import: off to the side in the app. A test
    /// puts its own in its place, to have it done there and then.
    /// </summary>
    internal Func<Func<(Note? Note, string? Refusal)>, Task<(Note? Note, string? Refusal)>> Offload { get; set; } =
        work => Task.Run(work);

    /// <summary>Find in PDF was chosen. The pane with the keyboard puts it in its Find field.</summary>
    public event Action? PdfFindRequested;

    /// <summary>
    /// Start importing PDFs, and return at once. The foot of the sidebar
    /// names them from this moment.
    /// </summary>
    private void StartImporting(IReadOnlyList<string> files, string? parent, string? beforeId, IReadOnlyList<string> alreadyRefused)
    {
        foreach (var file in files) Model.BeginImporting(Path.GetFileName(file));
        imports.RemoveAll(task => task.IsCompleted);
        imports.Add(BringIn(files, parent, beforeId, alreadyRefused));
    }

    /// <summary>
    /// Import PDFs and show the last one. They go inside
    /// <paramref name="parentId"/>, before <paramref name="beforeId"/> when
    /// one is given and otherwise at the end. With no parent given they go
    /// where a new note would. Ends when every one has come in or been
    /// refused.
    /// </summary>
    public Task<IReadOnlyList<Note>> ImportPdfs(IReadOnlyList<string> files, string? parentId = null, string? beforeId = null)
    {
        var parent = parentId ?? ParentForNewNotes;
        foreach (var file in files) Model.BeginImporting(Path.GetFileName(file));
        return BringIn(files, parent, beforeId, []);
    }

    /// <summary>Ends when no import that <see cref="ImportFiles"/> started is still running.</summary>
    public Task ImportsFinished() => Task.WhenAll(imports.ToArray());

    /// <summary>
    /// Import files already named as coming in, one after another. What
    /// could not come in is said once, at the end, with whatever of the
    /// other kinds of file could not either.
    /// </summary>
    private async Task<IReadOnlyList<Note>> BringIn(
        IReadOnlyList<string> files, string? parent, string? beforeId, IReadOnlyList<string> alreadyRefused)
    {
        var store = Model.Store;
        var imported = new List<Note>();
        var refused = alreadyRefused.ToList();
        foreach (var file in files)
        {
            var (note, refusal) = await Offload(() => ImportPdf(file, parent, store));
            Model.EndImporting(Path.GetFileName(file));
            if (note is null)
            {
                refused.Add($"{Path.GetFileName(file)} ({refusal})");
                continue;
            }
            imported.Add(note);
            // The write was made on another thread, and word of it is
            // still on its way here.
            Model.ReloadLibrary();
            // Each goes before the same neighbour, so they stay in order.
            if (beforeId is not null) Model.Move(note.Id, note.ParentId, beforeId);
        }
        if (imported.Count > 0) Tree = Tree.Open(imported[^1].Id);
        if (refused.Count > 0) Model.LastError = "Could not import " + string.Join("; ", refused);
        return imported;
    }

    /// <summary>
    /// Read one PDF's text and hand it to the core with the file. Called
    /// off the thread that draws. What comes back is the note, or why
    /// there is none, in words to follow the file's name.
    /// </summary>
    internal static (Note? Note, string? Refusal) ImportPdf(string file, string? parent, Store store)
    {
        PdfReading? reading;
        try { reading = PdfReader.Read(file); }
        catch (Exception error) when (error is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
        {
            // The reader of PDFs is a library beside the program. Without
            // it nothing can be read, and saying so is better than ending.
            Log.Info("pdf: the reader could not be loaded: " + error.GetType().Name);
            return (null, "this copy of Heracles cannot read PDFs");
        }
        if (reading is null) return (null, "could not be opened as a PDF");
        try
        {
            return (store.ImportPdf(file, parent, new PdfText([.. reading.Pages], reading.Copyable)), null);
        }
        catch (UniffiException error)
        {
            return (null, error.Message);
        }
    }

    // What is done with the one that is open

    private NoteFile? FileOf(Note note)
    {
        if (note.Kind != NoteKind.Pdf) return null;
        try { return Model.Store.NoteFile(note.Id); }
        catch (UniffiException) { return null; }
    }

    /// <summary>
    /// Whether a page can be made of a note's text: it is a PDF out of the
    /// trash, it has text, and it lets its text be copied.
    /// </summary>
    public bool CanMakePage(Note note) => !note.Trashed && FileOf(note) is { Copyable: true, HasText: true };

    public bool CanMakePageOfActivePdf => ActiveNote is { } note && CanMakePage(note);

    /// <summary>
    /// Whether the open note can be written out as Markdown. A PDF that
    /// forbids copying cannot: that would be its text, copied.
    /// </summary>
    public bool CanExportMarkdown => ActiveNote is { } note && (note.Kind != NoteKind.Pdf || FileOf(note)?.Copyable == true);

    /// <summary>
    /// Make an ordinary page of a PDF's text, right after it, and show it
    /// in the focused pane.
    /// </summary>
    public Note? MakePage(Note note)
    {
        if (note.Kind != NoteKind.Pdf || Model.Attempt(() => Model.Store.PageFromPdf(note.Id)) is not { } page) return null;
        Tree = Tree.Open(page.Id);
        return page;
    }

    public Note? MakePageOfActivePdf() => ActiveNote is { } note ? MakePage(note) : null;

    /// <summary>Copy the open PDF out of the library, as the file it was.</summary>
    public bool ExportActivePdf(string destination) =>
        ActiveNote is { Kind: NoteKind.Pdf } note && Model.Attempt(() => Model.Store.ExportNoteFile(note.Id, destination));

    /// <summary>Put the keyboard in the Find field of the PDF in the focused pane.</summary>
    public void FindInPdf()
    {
        if (ActiveNote?.Kind == NoteKind.Pdf) PdfFindRequested?.Invoke();
    }
}
