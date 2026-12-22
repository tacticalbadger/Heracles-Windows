using System.Diagnostics;
using System.Text.Json;
using Heracles.Editor;
using Heracles.LibraryFolder;
using Heracles.Model;
using Heracles.Notes;
using Heracles.Tests.Editor;

namespace Heracles.Tests.LibraryFolder;

/// <summary>
/// A value shared between a test and the stand-ins it gives a round, which
/// are called off the views' thread.
/// </summary>
internal sealed class Box<T>(T value)
{
    private readonly object gate = new();
    private T stored = value;

    public T Value
    {
        get
        {
            lock (gate) return stored;
        }
        set
        {
            lock (gate) stored = value;
        }
    }

    public void Change(Func<T, T> change)
    {
        lock (gate) stored = change(stored);
    }
}

/// <summary>
/// How a test of the library folder is run: on the views' thread, as the
/// app runs it, with everything it made removed afterwards. A call that
/// waits comes back to that thread, so the test lets the thread turn until
/// the call is over.
/// </summary>
internal static class Folders
{
    public static void Run(Action<TestPlace> test) => Sta.Run(() =>
    {
        using var place = new TestPlace();
        test(place);
    });

    /// <summary>Let the thread turn until the task is over. What it threw is thrown here.</summary>
    public static void Wait(Task task, double seconds = 60)
    {
        // Timed by a stopwatch: this PC's clock steps.
        var waited = Stopwatch.StartNew();
        while (!task.IsCompleted)
        {
            if (waited.Elapsed > TimeSpan.FromSeconds(seconds)) throw new TimeoutException($"still running after {seconds} s");
            Views.Pump();
            Thread.Sleep(1);
        }
        task.GetAwaiter().GetResult();
    }

    public static T Wait<T>(Task<T> task, double seconds = 60)
    {
        Wait((Task)task, seconds);
        return task.Result;
    }

    /// <summary>Let the thread turn until the condition holds. False if it never did.</summary>
    public static bool Until(Func<bool> condition, double seconds = 10)
    {
        var waited = Stopwatch.StartNew();
        while (!condition())
        {
            if (waited.Elapsed > TimeSpan.FromSeconds(seconds)) return false;
            Views.Pump();
            Thread.Sleep(2);
        }
        return true;
    }

    /// <summary>Let the thread turn for a while, whatever happens.</summary>
    public static void Turn(double seconds)
    {
        var waited = Stopwatch.StartNew();
        while (waited.Elapsed < TimeSpan.FromSeconds(seconds))
        {
            Views.Pump();
            Thread.Sleep(2);
        }
    }

    /// <summary>A document of one paragraph, <c>p1</c>.</summary>
    public static string Paragraph(string text) =>
        """{"type":"doc","content":[{"type":"paragraph","attrs":{"blockId":"p1"},"content":[{"type":"text","text":"""
        + JsonSerializer.Serialize(text) + "}]}]}";

    /// <summary>
    /// Type text into a library's first notebook, saved through the model
    /// as its page editor saves it. Returns the notebook's id.
    /// </summary>
    public static string TypeIntoTheFirstNotebook(AppModel model, string text)
    {
        var notebook = model.Store.ListNotes().First(note => note.Kind == NoteKind.Notebook);
        var from = model.Document(notebook.Id)?.Revision ?? 0;
        Assert.NotNull(model.SaveDocument(notebook.Id, Paragraph(text), "test-editor", from));
        return notebook.Id;
    }

    /// <summary>
    /// Make a library file look as if a newer Heracles wrote it: the number
    /// that says which form it has is set to 7, in a copy which then takes
    /// its place whole. The number is four bytes of the file's heading,
    /// which a file with no log beside it keeps with no sum over them.
    /// </summary>
    public static void MakeNewer(string file)
    {
        var bytes = File.ReadAllBytes(file);
        bytes[60] = 0;
        bytes[61] = 0;
        bytes[62] = 0;
        bytes[63] = 7;
        var copy = Path.Combine(Path.GetDirectoryName(file)!, $".newer-{Guid.NewGuid()}");
        File.WriteAllBytes(copy, bytes);
        File.Move(copy, file, overwrite: true);
    }

    public static string LibraryFile(string folder) => Path.Combine(folder, "library.heracles");

    public static bool IsUpToDate(FolderState state) => state is FolderState.UpToDate;
}

/// <summary>How a file stands on the disk: it changes whenever the file is replaced.</summary>
internal sealed record FileStanding(ulong Number, DateTime Modified, long Size)
{
    public static FileStanding Of(string file)
    {
        var info = new FileInfo(file);
        return new FileStanding(FolderFiles.FileNumber(file) ?? 0, info.LastWriteTimeUtc, info.Length);
    }
}

/// <summary>
/// Everything one test makes, under the temporary directory, and removed
/// with it. Every library is closed first: Windows removes no file that is
/// open.
/// </summary>
internal sealed class TestPlace : IDisposable
{
    private readonly List<IDisposable> made = [];

    public string Root { get; } = Path.Combine(Path.GetTempPath(), $"heracles-folder-{Guid.NewGuid()}");

    /// <summary>When every PC's clock starts.</summary>
    public static readonly DateTimeOffset Start = new(2026, 12, 21, 10, 0, 0, TimeSpan.Zero);

    public TestPlace()
    {
        Directory.CreateDirectory(Root);
    }

    public void Dispose()
    {
        // The rounds first, then the models, then the libraries they read.
        foreach (var thing in Enumerable.Reverse(made)) thing.Dispose();
        try { Directory.Delete(Root, recursive: true); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    public T Keep<T>(T thing) where T : IDisposable
    {
        made.Add(thing);
        return thing;
    }

    /// <summary>A new folder of that name.</summary>
    public string Folder(string name)
    {
        var path = Path.Combine(Root, name);
        Directory.CreateDirectory(path);
        return path;
    }

    /// <summary>A path of its own for a file, not yet made.</summary>
    public string File(string name) => Path.Combine(Root, $"{name}-{Guid.NewGuid()}.heracles");

    /// <summary>A library in a data folder of its own.</summary>
    public Store Library(string name) => Keep(new Store(Path.Combine(Root, $"data-{name}-{Guid.NewGuid()}")));

    /// <summary>
    /// A PC: its library in a data folder of its own, and a round on
    /// <paramref name="folder"/> whose clock and Recycle Bin are stand-ins.
    /// </summary>
    public TestPC PC(Device device, string? folder)
    {
        var store = Library(device.Hardware);
        var model = Keep(new AppModel(store));
        var clock = new Box<DateTimeOffset>(Start);
        var trashed = new Box<List<string>>([]);
        var outside = new FolderOutside(
            () => clock.Value,
            path =>
            {
                trashed.Change(list => [.. list, path]);
                System.IO.File.Delete(path);
            });
        var sync = Keep(new LibraryFolderSync(model, () => device, folder, outside: outside));
        model.LibraryFolder = sync;
        return new TestPC(model, sync, trashed, device, clock, outside, this);
    }

    /// <summary>A library file of another library, made on a third PC, holding a page of that title.</summary>
    public (string File, string Id) AnotherLibrary(string pageTitle)
    {
        var device = new Device("pc-c", "Loft PC");
        var store = Library("pc-c");
        store.CreateNote(new NewNote(Kind: NoteKind.Page, Title: pageTitle));
        var id = store.FolderBegin(device);
        var file = File("loft");
        store.FolderWriteFile(file, device);
        return (file, id);
    }

    /// <summary>
    /// The titles a library file holds, as a new library that takes it
    /// would list them. The file is copied first: nothing opens the folder's.
    /// </summary>
    public List<string> Titles(string file)
    {
        var copy = File("reading");
        System.IO.File.Copy(file, copy);
        var store = Library("reader");
        store.FolderAddTo(copy, new Device("pc-d", "Reader"));
        return store.ListNotes().Select(note => note.Title).Order(StringComparer.Ordinal).ToList();
    }

    /// <summary>What a library file was found to be, from a copy of it.</summary>
    public LibraryFile Inspect(string file)
    {
        var copy = File("inspecting");
        System.IO.File.Copy(file, copy);
        return CoreApi.FolderInspect(copy);
    }

    /// <summary>
    /// Two PCs on one throwaway folder, whose libraries were joined to one
    /// id through the core: A began it and wrote its file, and B added its
    /// notes to that. B holds A's notebook beside its own.
    /// </summary>
    public (TestPC A, TestPC B, string Folder) TwoPCs()
    {
        var folder = Folder("Library");
        var a = PC(new Device("pc-a", "Study PC"), folder);
        var b = PC(new Device("pc-b", "Kitchen PC"), folder);
        a.Store.FolderBegin(a.Device);
        var file = File("joining");
        a.Store.FolderWriteFile(file, a.Device);
        b.Store.FolderAddTo(file, b.Device);
        return (a, b, folder);
    }
}

/// <summary>One PC in a test.</summary>
internal sealed record TestPC(
    AppModel Model, LibraryFolderSync Sync, Box<List<string>> Trashed, Device Device, Box<DateTimeOffset> Clock,
    FolderOutside Outside, TestPlace Place)
{
    public Store Store => Model.Store;

    /// <summary>The same PC, with a round that makes the core's calls through <paramref name="core"/>.</summary>
    public TestPC With(FolderCore core)
    {
        var device = Device;
        var sync = Place.Keep(new LibraryFolderSync(Model, () => device, Sync.Folder, outside: Outside, core: core));
        Model.LibraryFolder = sync;
        return this with { Sync = sync };
    }

    /// <summary>A page in the first notebook.</summary>
    public Note Page(string title, string text = "") =>
        Store.CreateNote(new NewNote(Kind: NoteKind.Page, Title: title, Content: Folders.Paragraph(text)));

    /// <summary>The text of a note's document, as it is stored.</summary>
    public string? Text(string noteId) => Store.GetDocument(noteId)?.Content;

    /// <summary>Every note's title, in order.</summary>
    public List<string> Titles() => Store.ListNotes().Select(note => note.Title).Order(StringComparer.Ordinal).ToList();

    /// <summary>An editor showing a note, laid out with no window.</summary>
    public EditorCoordinator Editor(string noteId)
    {
        var coordinator = new EditorCoordinator(Model, (_, _) => { });
        Views.Layout(coordinator.Editor.ScrollView);
        coordinator.Show(noteId, editable: true, change: null);
        return coordinator;
    }

    /// <summary>Type at the end of the editor's text, without a save.</summary>
    public static void Type(EditorCoordinator coordinator, string text)
    {
        var last = coordinator.Editor.Document.Stops[^1];
        coordinator.Editor.Select(EditorSelection.Caret(last.Id, last.Text.Length));
        coordinator.Editor.InsertText(text);
    }
}
