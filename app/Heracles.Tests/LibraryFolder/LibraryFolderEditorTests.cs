using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Heracles.Boards;
using Heracles.Editor;
using Heracles.LibraryFolder;
using Heracles.MindMap;
using Heracles.Model;
using Heracles.Notes;
using Heracles.Pdf;
using Heracles.Tests.Editor;
using Heracles.Tests.MindMap;
using Heracles.Tests.Whiteboard;
using Heracles.Whiteboard;
using Heracles.Workspaces;
using static Heracles.Tests.LibraryFolder.Folders;

namespace Heracles.Tests.LibraryFolder;

/// <summary>
/// Typing at the moment of a join: an editor's save says what it was made
/// from, a field writes only what the person changed, and pictures and
/// PDFs that come after their note show themselves. Two PCs on one
/// throwaway folder, as in <see cref="LibraryFolderRoundTests"/>. The
/// Mac's LibraryFolderEditorTests.swift.
/// </summary>
public sealed class LibraryFolderEditorTests
{
    private const string FromA = " (from Study PC)";

    /// <summary>Hears the core's change feed, at once, on the thread that made the write.</summary>
    private sealed class ChangesHeard(Action<Change[]> heard) : ChangeObserver
    {
        public void OnChanges(Change[] changes) => heard(changes);
    }

    /// <summary>
    /// Run <paramref name="body"/> once, the first time the store says the
    /// note's document changed: during a join, after the editors handed
    /// over and before any of them is told.
    /// </summary>
    private static ulong OnFirstSave(string noteId, TestPC pc, Action body)
    {
        var done = false;
        return pc.Store.Subscribe(new ChangesHeard(changes =>
        {
            if (done || !changes.OfType<Change.DocumentChanged>().Any(change => change.NoteId == noteId)) return;
            done = true;
            body();
        }));
    }

    /// <summary>The note of this title on a PC, if there is one.</summary>
    private static Note? Titled(string title, TestPC pc) => pc.Store.ListNotes().FirstOrDefault(note => note.Title == title);

    /// <summary>A whiteboard in a pane, laid out with no window. Its saves are made when the test says.</summary>
    private static WhiteboardCoordinator Board(TestPC pc)
    {
        var coordinator = new WhiteboardCoordinator(pc.Model, (_, _) => { }, Things.Ids("n"));
        coordinator.Board.Clipboard = new TestClipboard();
        coordinator.Services.CopyText = _ => { };
        coordinator.Services.OpenExternally = _ => { };
        Views.Layout(coordinator.Board.Surface, 900, 700);
        return coordinator;
    }

    private static string[] Items(TestPC pc, string noteId) =>
        BoardDocument.FromJson(pc.Text(noteId) ?? "")?.Items.Select(item => item.Id).Order(StringComparer.Ordinal).ToArray() ?? [];

    // Windows' own SQLite, for what the tests do to a database behind the app's back.

    [DllImport("winsqlite3.dll", CharSet = CharSet.Unicode)]
    private static extern int sqlite3_open16(string file, out IntPtr database);

    [DllImport("winsqlite3.dll")]
    private static extern int sqlite3_exec(IntPtr database, [MarshalAs(UnmanagedType.LPUTF8Str)] string sql, IntPtr callback, IntPtr argument, IntPtr error);

    [DllImport("winsqlite3.dll")]
    private static extern int sqlite3_close(IntPtr database);

    private static void RunSql(string database, string sql)
    {
        var opened = sqlite3_open16(database, out var connection);
        try
        {
            Assert.Equal(0, opened);
            Assert.Equal(0, sqlite3_exec(connection, sql, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero));
        }
        finally
        {
            sqlite3_close(connection);
        }
    }

    /// <summary>
    /// Make each save to a PC's library of a document that holds
    /// <paramref name="marker"/> fail, until what is returned is called.
    /// Anything else, a join included, is stored as ever.
    /// </summary>
    private static Action RefuseSaves(string marker, TestPC pc)
    {
        var database = Path.Combine(Path.GetDirectoryName(pc.Store.FolderPrivateDir())!, "heracles.db");
        var refusal = $"WHEN NEW.content LIKE '%{marker}%' BEGIN SELECT RAISE(ABORT, 'refused in a test'); END;";
        RunSql(
            database,
            $"CREATE TRIGGER test_refuse_insert BEFORE INSERT ON documents {refusal}"
            + $"CREATE TRIGGER test_refuse_update BEFORE UPDATE ON documents {refusal}");
        return () => RunSql(database, "DROP TRIGGER test_refuse_insert; DROP TRIGGER test_refuse_update;");
    }

    /// <summary>
    /// A small picture of its own: no other test has its bytes, so none has
    /// put it in the editor's cache of pictures.
    /// </summary>
    private static byte[] PictureData()
    {
        var pixels = new byte[4 * 4 * 4];
        Random.Shared.NextBytes(pixels);
        for (var at = 3; at < pixels.Length; at += 4) pixels[at] = 0xFF;
        var picture = BitmapSource.Create(4, 4, 96, 96, PixelFormats.Bgra32, null, pixels, 16);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(picture));
        using var stream = new MemoryStream();
        encoder.Save(stream);
        return stream.ToArray();
    }

    /// <summary>An image block of one picture, <c>i1</c>.</summary>
    private static string ImageBlock(string url) =>
        """{"type":"image","attrs":{"blockId":"i1","src":"SRC","alt":"The bean rows","title":null}}""".Replace("SRC", url);

    /// <summary>
    /// Take the folder's pictures out of it, so that a note reaches the
    /// other PC before its picture does. Returns where they were put.
    /// </summary>
    private static string HoldBack(string folder, string kind, TestPlace place)
    {
        var away = Path.Combine(place.Root, $"{kind} on their way-{Guid.NewGuid()}");
        Directory.Move(Path.Combine(folder, kind), away);
        return away;
    }

    // A save says what it was made from

    [Fact]
    public void APageBeingTypedInKeepsItsTextAndTheOtherPCsIsKeptBesideIt() => Run(place =>
    {
        var (a, b, _) = place.TwoPCs();
        var page = a.Page("Garden plan", "Beans by the fence");
        Wait(a.Sync.Round());
        Wait(b.Sync.Round());
        using var coordinator = b.Editor(page.Id);
        a.Store.SaveDocument(page.Id, Paragraph("Beans by the shed"), null);
        Wait(a.Sync.Round());

        var heard = OnFirstSave(page.Id, b, () => TestPC.Type(coordinator, " and peas"));
        Wait(b.Sync.Round());
        b.Store.Unsubscribe(heard);
        // The view is drawn again, as the pane would after the change.
        coordinator.Show(page.Id, editable: true, b.Model.DocumentChangeFor(page.Id));
        // The save a moment after the typing.
        coordinator.Save();

        Assert.Contains("Beans by the fence and peas", b.Text(page.Id));
        var copy = Titled("Garden plan" + FromA, b);
        Assert.NotNull(copy);
        Assert.Contains("Beans by the shed", b.Text(copy.Id));

        Wait(b.Sync.Round());
        Wait(a.Sync.Round());
        var onA = a.Titles();
        Assert.Contains("Garden plan", onA);
        Assert.Contains("Garden plan" + FromA, onA);
        Assert.Contains("Beans by the fence and peas", a.Text(page.Id));
    });

    [Fact]
    public void AWhiteboardBeingChangedKeepsItsChangeAndTheOtherPCsIsKeptBesideIt() => Run(place =>
    {
        var (a, b, _) = place.TwoPCs();
        var start = new BoardDocument([Things.Shape("s", new Rect(0, 0, 100, 100))]);
        var note = a.Store.CreateNote(new NewNote(Kind: NoteKind.Whiteboard, Title: "Trip board", Content: start.Json));
        Wait(a.Sync.Round());
        Wait(b.Sync.Round());
        using var coordinator = Board(b);
        coordinator.Show(note.Id, editable: true, change: null);
        a.Store.SaveDocument(note.Id, start.Add(Things.Shape("a", new Rect(200, 0, 100, 100))).Json, null);
        Wait(a.Sync.Round());

        var heard = OnFirstSave(note.Id, b, () => coordinator.Board.Change(board => board.Add(Things.Shape("b", new Rect(0, 200, 100, 100)))));
        Wait(b.Sync.Round());
        b.Store.Unsubscribe(heard);
        coordinator.Show(note.Id, editable: true, b.Model.DocumentChangeFor(note.Id));
        coordinator.Save();

        Assert.Equal(["b", "s"], Items(b, note.Id));
        var copy = Titled("Trip board" + FromA, b);
        Assert.NotNull(copy);
        Assert.Equal(["a", "s"], Items(b, copy.Id));

        Wait(b.Sync.Round());
        Wait(a.Sync.Round());
        Assert.Contains("Trip board" + FromA, a.Titles());
    });

    [Fact]
    public void AnEditorThatHoldsNothingSimplyShowsTheOtherPCsText() => Run(place =>
    {
        var (a, b, _) = place.TwoPCs();
        var page = a.Page("Garden plan", "Beans by the fence");
        Wait(a.Sync.Round());
        Wait(b.Sync.Round());
        using var coordinator = b.Editor(page.Id);
        a.Store.SaveDocument(page.Id, Paragraph("Beans by the shed"), null);
        Wait(a.Sync.Round());

        Wait(b.Sync.Round());
        coordinator.Show(page.Id, editable: true, b.Model.DocumentChangeFor(page.Id));

        Assert.Contains("Beans by the shed", coordinator.Editor.Json);
        // Whatever the editor would save has been saved.
        coordinator.Save();
        Assert.Contains("Beans by the shed", b.Text(page.Id));
        Assert.Null(Titled("Garden plan" + FromA, b));
    });

    [Fact]
    public void TwoWindowsOnOnePCBehaveAsBefore() => Run(place =>
    {
        var pc = place.PC(new Device("pc-a", "Study PC"), null);
        var page = pc.Page("Garden plan", "Beans by the fence");
        using var coordinator = pc.Editor(page.Id);
        var before = pc.Store.ListNotes().Length;

        TestPC.Type(coordinator, " and peas");
        pc.Store.SaveDocument(page.Id, Paragraph("Beans by the shed"), "another-window");
        coordinator.Show(page.Id, editable: true, pc.Model.DocumentChangeFor(page.Id));
        coordinator.Save();

        // Between two windows of one PC the later save wins, and no copy is made.
        Assert.Contains("Beans by the fence and peas", pc.Text(page.Id));
        Assert.Equal(before, pc.Store.ListNotes().Length);
    });

    // A save that fails

    [Fact]
    public void APageWhoseSaveFailedStillKeepsTheOtherPCsVersion() => Run(place =>
    {
        var (a, b, _) = place.TwoPCs();
        var page = a.Page("Garden plan", "Beans by the fence");
        Wait(a.Sync.Round());
        Wait(b.Sync.Round());
        using var coordinator = b.Editor(page.Id);
        a.Store.SaveDocument(page.Id, Paragraph("Beans by the shed"), null);
        Wait(a.Sync.Round());
        var allow = RefuseSaves("and peas", b);

        var heard = OnFirstSave(page.Id, b, () => TestPC.Type(coordinator, " and peas"));
        Wait(b.Sync.Round());
        b.Store.Unsubscribe(heard);
        coordinator.Show(page.Id, editable: true, b.Model.DocumentChangeFor(page.Id));
        coordinator.Save();
        Assert.NotNull(b.Model.LastError);
        Assert.DoesNotContain("and peas", b.Text(page.Id));

        allow();
        coordinator.Save();

        Assert.Contains("Beans by the fence and peas", b.Text(page.Id));
        var copy = Titled("Garden plan" + FromA, b);
        Assert.NotNull(copy);
        Assert.Contains("Beans by the shed", b.Text(copy.Id));
    });

    [Fact]
    public void AWhiteboardWhoseSaveFailedStillKeepsTheOtherPCsVersion() => Run(place =>
    {
        var (a, b, _) = place.TwoPCs();
        var start = new BoardDocument([Things.Shape("s", new Rect(0, 0, 100, 100))]);
        var note = a.Store.CreateNote(new NewNote(Kind: NoteKind.Whiteboard, Title: "Trip board", Content: start.Json));
        Wait(a.Sync.Round());
        Wait(b.Sync.Round());
        using var coordinator = Board(b);
        coordinator.Show(note.Id, editable: true, change: null);
        a.Store.SaveDocument(note.Id, start.Add(Things.Shape("a", new Rect(200, 0, 100, 100))).Json, null);
        Wait(a.Sync.Round());
        var allow = RefuseSaves("zzrefused", b);

        var heard = OnFirstSave(
            note.Id, b, () => coordinator.Board.Change(board => board.Add(Things.Shape("zzrefused", new Rect(0, 200, 100, 100)))));
        Wait(b.Sync.Round());
        b.Store.Unsubscribe(heard);
        coordinator.Show(note.Id, editable: true, b.Model.DocumentChangeFor(note.Id));
        coordinator.Save();
        Assert.NotNull(b.Model.LastError);
        Assert.True(coordinator.IsDirty, "what was not saved is still to be saved");

        allow();
        coordinator.Save();

        Assert.Equal(["s", "zzrefused"], Items(b, note.Id));
        var copy = Titled("Trip board" + FromA, b);
        Assert.NotNull(copy);
        Assert.Equal(["a", "s"], Items(b, copy.Id));
    });

    // A field writes only what the person changed

    [Fact]
    public void ATitleFieldWithTheCaretRestingInItDoesNotUndoARename() => Run(place =>
    {
        var (a, b, _) = place.TwoPCs();
        var page = a.Page("Garden plan");
        Wait(a.Sync.Round());
        Wait(b.Sync.Round());
        // B's caret rests in the page's title, untouched.
        var title = new FieldText(b.Model.Library.Note(page.Id)!.Title);
        title.Focus();
        a.Model.Rename(page.Id, "Vegetable garden");
        Wait(a.Sync.Round());

        Wait(b.Sync.Round());
        if (b.Model.Library.Note(page.Id)?.Title is { } stored) title.Stored(stored);
        Assert.Equal("Vegetable garden", title.Shown);
        if (title.Blur() is { } written) b.Model.Rename(page.Id, written);

        Wait(b.Sync.Round());
        Wait(a.Sync.Round());
        Assert.Equal("Vegetable garden", b.Model.Library.Note(page.Id)?.Title);
        Assert.Equal("Vegetable garden", a.Model.Library.Note(page.Id)?.Title);
    });

    [Fact]
    public void ANotesTitleInItsPaneWithTheCaretRestingInItDoesNotUndoARename() => Run(place =>
    {
        // The same, through the pane's own title box: the keyboard is in
        // it, nothing is typed, the other PC renames the note, and the
        // keyboard then leaves.
        var (a, b, _) = place.TwoPCs();
        var page = a.Page("Garden plan");
        Wait(a.Sync.Round());
        Wait(b.Sync.Round());
        var workspace = new Workspace(b.Model);
        workspace.Open(page.Id);
        var view = new NoteDetailView(b.Model, workspace, workspace.Tree.FocusedLeafId, b.Model.Library.Note(page.Id)!);
        try
        {
            var box = Assert.IsType<System.Windows.Controls.TextBox>(FindTitle(view));
            KeyboardArrives(box);
            a.Model.Rename(page.Id, "Vegetable garden");
            Wait(a.Sync.Round());

            Wait(b.Sync.Round());
            view.Update(b.Model.Library.Note(page.Id)!);
            Assert.Equal("Vegetable garden", box.Text);
            KeyboardLeaves(box);

            Assert.Equal("Vegetable garden", b.Model.Library.Note(page.Id)?.Title);
            Assert.Equal("Vegetable garden", box.Text);
        }
        finally
        {
            view.Close();
        }
    });

    /// <summary>
    /// Tell a box the keyboard has come to it, as Windows would. No window
    /// is made and nothing takes the real keyboard from whoever is at the PC.
    /// </summary>
    private static void KeyboardArrives(UIElement box) => box.RaiseEvent(
        new System.Windows.Input.KeyboardFocusChangedEventArgs(System.Windows.Input.Keyboard.PrimaryDevice, 0, null, box)
        {
            RoutedEvent = System.Windows.Input.Keyboard.GotKeyboardFocusEvent,
        });

    private static void KeyboardLeaves(UIElement box) => box.RaiseEvent(
        new System.Windows.Input.KeyboardFocusChangedEventArgs(System.Windows.Input.Keyboard.PrimaryDevice, 0, box, null)
        {
            RoutedEvent = System.Windows.Input.Keyboard.LostKeyboardFocusEvent,
        });

    private static DependencyObject? FindTitle(DependencyObject root)
    {
        foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
        {
            if (child is System.Windows.Controls.TextBox box
                && System.Windows.Automation.AutomationProperties.GetAutomationId(box).StartsWith("NoteTitle:", StringComparison.Ordinal))
            {
                return box;
            }
            if (FindTitle(child) is { } found) return found;
        }
        return null;
    }

    [Fact]
    public void ATasksNotesFieldLikewise() => Run(place =>
    {
        var (a, b, _) = place.TwoPCs();
        var list = a.Model.CreateNote(NoteKind.TodoList, null, "Garden jobs")!;
        var column = a.Model.Columns(list.Id)[0];
        a.Model.AddCard(list.Id, column.Id, "Water the beans");
        var task = a.Model.Tasks(list.Id)[0];
        a.Model.UpdateTask(task.Id, new TaskPatch(Description: "Every evening"));
        Wait(a.Sync.Round());
        Wait(b.Sync.Round());
        string? Notes(TestPC pc) => pc.Model.Tasks(list.Id).FirstOrDefault(found => found.Id == task.Id)?.Description;
        // The task's window on B, as it keeps the notes: nothing is typed in them.
        var detail = new TaskDetail(b.Model, list.Id, task.Id, (_, _) => { });
        Assert.True(detail.Reload());
        Assert.Equal("Every evening", detail.Notes);
        a.Model.UpdateTask(task.Id, new TaskPatch(Description: "Every morning, before the sun"));
        Wait(a.Sync.Round());

        Wait(b.Sync.Round());
        Assert.True(detail.Reload());
        Assert.Equal("Every morning, before the sun", detail.Notes);
        // The window moves on, or closes: what it would save has been saved.
        detail.Close();

        Wait(b.Sync.Round());
        Wait(a.Sync.Round());
        Assert.Equal("Every morning, before the sun", Notes(b));
        Assert.Equal("Every morning, before the sun", Notes(a));
    });

    [Fact]
    public void NotesTypedBackToWhatTheyWereDoNotUndoAChangeFromElsewhere() => Run(place =>
    {
        var pc = place.PC(new Device("pc-a", "Study PC"), null);
        var list = pc.Model.CreateNote(NoteKind.TodoList, null, "Garden jobs")!;
        pc.Model.AddCard(list.Id, pc.Model.Columns(list.Id)[0].Id, "Water the beans");
        var task = pc.Model.Tasks(list.Id)[0];
        pc.Model.UpdateTask(task.Id, new TaskPatch(Description: "Every evening"));
        var saves = new List<Action>();
        var detail = new TaskDetail(pc.Model, list.Id, task.Id, (work, _) => saves.Add(work));
        Assert.True(detail.Reload());

        // A letter typed and taken back, while another window changes the notes.
        detail.TypeNotes("Every evenings");
        pc.Model.UpdateTask(task.Id, new TaskPatch(Description: "Every morning"));
        detail.TypeNotes("Every evening");
        foreach (var save in saves.ToList()) save();
        detail.Close();

        Assert.Equal("Every morning", pc.Model.Tasks(list.Id)[0].Description);

        // And what is really typed is written, as ever.
        Assert.True(detail.Reload());
        detail.TypeNotes("Every morning, early");
        detail.Close();
        Assert.Equal("Every morning, early", pc.Model.Tasks(list.Id)[0].Description);
    });

    [Fact]
    public void RenameInTheSidebarWithNothingChangedDoesNothing() => Run(place =>
    {
        var (a, b, _) = place.TwoPCs();
        var page = a.Page("Garden plan");
        Wait(a.Sync.Round());
        Wait(b.Sync.Round());
        // The dialog opens on B with the title it has.
        var dialog = new FieldText(b.Model.Library.Note(page.Id)!.Title);
        dialog.Focus();
        a.Model.Rename(page.Id, "Vegetable garden");
        Wait(a.Sync.Round());
        Wait(b.Sync.Round());

        // Rename, with the text as the dialog opened with it.
        dialog.Type("Garden plan");
        if (dialog.Blur() is { } written) b.Model.Rename(page.Id, written);

        Wait(b.Sync.Round());
        Wait(a.Sync.Round());
        Assert.Equal("Vegetable garden", b.Model.Library.Note(page.Id)?.Title);
        Assert.Equal("Vegetable garden", a.Model.Library.Note(page.Id)?.Title);
    });

    [Fact]
    public void AStoredBoxWithTheKeyboardRestingInItHandsNothingOver()
    {
        Sta.Run(() =>
        {
            var handed = new List<string>();
            var box = new StoredBox("Column name", "TestBox", handed.Add);
            box.Begin("Doing");
            KeyboardArrives(box.Box);
            // Renamed elsewhere: untouched, it follows, even with the keyboard in it.
            box.ShowStored("In hand");
            Assert.Equal("In hand", box.Box.Text);
            KeyboardLeaves(box.Box);
            Assert.Empty(handed);

            // Text put in it with no keyboard, as a check sets a value, is handed over at once.
            box.Box.Text = "Done";
            Assert.Equal(["Done"], handed);
            // And the view going hands over nothing more.
            box.Commit();
            Assert.Equal(["Done"], handed);
        });
    }

    // Pictures and PDFs that come after their note

    [Fact]
    public void APictureThatArrivesLaterShowsWithoutTheNoteBeingReopened() => Run(place =>
    {
        var (a, b, folder) = place.TwoPCs();
        var picture = a.Store.StoreImage(PictureData(), "image/png");
        var content = """{"type":"doc","content":[BLOCK]}""".Replace("BLOCK", ImageBlock(picture.Url));
        var page = a.Store.CreateNote(new NewNote(Kind: NoteKind.Page, Title: "Garden plan", Content: content));
        Wait(a.Sync.Round());
        // The note reaches B before its picture does.
        var away = HoldBack(folder, "images", place);
        Wait(b.Sync.Round());
        Assert.NotNull(b.Model.Library.Note(page.Id));

        using var coordinator = b.Editor(page.Id);
        var view = Assert.IsType<ImageBlockView>(coordinator.Editor.Page.BlockViewFor("i1"));
        Assert.False(view.HasPicture);
        var before = coordinator.Editor.Json;

        Directory.Move(away, Path.Combine(folder, "images"));
        Wait(b.Sync.Round());

        Assert.True(Until(() => view.HasPicture));
        Assert.Same(view, coordinator.Editor.Page.BlockViewFor("i1"));
        Assert.Equal(before, coordinator.Editor.Json);
    });

    [Fact]
    public void APictureOnAWhiteboardThatArrivesLaterShowsWithoutTheBoardBeingReopened() => Run(place =>
    {
        var (a, b, folder) = place.TwoPCs();
        var picture = a.Store.StoreImage(PictureData(), "image/png");
        var block = JsonValue.Parse(ImageBlock(picture.Url))!;
        var card = new BoardItem("c", new BoardKind.Card(new Rect(0, 0, 320, 0), null, [block]));
        var note = a.Store.CreateNote(new NewNote(Kind: NoteKind.Whiteboard, Title: "Trip board", Content: new BoardDocument([card]).Json));
        Wait(a.Sync.Round());
        var away = HoldBack(folder, "images", place);
        Wait(b.Sync.Round());

        using var coordinator = Board(b);
        coordinator.Show(note.Id, editable: true, change: null);
        var cardView = Assert.IsType<WhiteboardCardView>(coordinator.Board.ViewOf("c"));
        var view = Assert.IsType<ImageBlockView>(cardView.Editor.Page.BlockViewFor("i1"));
        Assert.False(view.HasPicture);

        Directory.Move(away, Path.Combine(folder, "images"));
        Wait(b.Sync.Round());

        Assert.True(Until(() => view.HasPicture));
        Assert.Same(cardView, coordinator.Board.ViewOf("c"));
    });

    [Fact]
    public void APdfWhoseFileHasNotArrivedSaysSoAndThenShowsIt() => Run(place =>
    {
        var (a, b, folder) = place.TwoPCs();
        using var files = new PdfSamples();
        var (pdf, refusal) = Workspace.ImportPdf(files.Write(), null, a.Store);
        Assert.Null(refusal);
        Wait(a.Sync.Round());
        var away = HoldBack(folder, "files", place);
        Wait(b.Sync.Round());
        var note = b.Model.Library.Note(pdf!.Id);
        Assert.NotNull(note);

        var workspace = new Workspace(b.Model) { Offload = work => Task.FromResult(work()) };
        workspace.Open(note.Id);
        var pane = new PdfNoteView(b.Model, workspace, workspace.Tree.FocusedLeafId, note) { FindsAtOnce = true };
        pane.Pages.DrawsAtOnce = true;
        Views.Layout(pane, 800, 600);
        try
        {
            Assert.True(pane.IsMissing);
            Assert.True(pane.IsAwaited);
            Assert.Equal("This PDF hasn't arrived from the folder yet.", pane.MissingSays);

            Directory.Move(away, Path.Combine(folder, "files"));
            Wait(b.Sync.Round());

            Assert.True(Until(() => !pane.IsMissing));
            Assert.False(pane.IsAwaited);
            Assert.Equal(3, pane.Pages.PageCount);
        }
        finally
        {
            pane.Close();
        }
    });

    [Fact]
    public void APdfWhoseFileIsMissingWithNoFolderSaysWhatItSaidBefore() => Run(place =>
    {
        var pc = place.PC(new Device("pc-a", "Study PC"), null);
        using var files = new PdfSamples();
        var (pdf, refusal) = Workspace.ImportPdf(files.Write(), null, pc.Store);
        Assert.Null(refusal);
        pc.Model.ReloadLibrary();
        File.Delete(pc.Store.NoteFile(pdf!.Id)!.Path!);

        var workspace = new Workspace(pc.Model) { Offload = work => Task.FromResult(work()) };
        workspace.Open(pdf.Id);
        var pane = new PdfNoteView(pc.Model, workspace, workspace.Tree.FocusedLeafId, pc.Model.Library.Note(pdf.Id)!);
        try
        {
            Assert.True(pane.IsMissing);
            Assert.False(pane.IsAwaited);
            Assert.Equal("This PDF's file is missing from the library.", pane.MissingSays);
        }
        finally
        {
            pane.Close();
        }
    });
    // A mind map, as a page and a whiteboard above

    /// <summary>A mind map in a pane, laid out with no window. Its saves are made when the test says.</summary>
    private static MindMapCoordinator Map(TestPC pc)
    {
        var coordinator = new MindMapCoordinator(pc.Model, (_, _) => { }, Maps.Counter("n"));
        coordinator.Map.Clipboard = new TestClipboard();
        coordinator.Map.ShowPanelBeside = (_, _, _) => () => { };
        coordinator.Services.OpenExternally = _ => { };
        Views.Layout(coordinator.Map.Surface, 900, 700);
        return coordinator;
    }

    private static MindMapDocument? StoredMap(TestPC pc, string noteId) => MindMapDocument.FromJson(pc.Text(noteId) ?? "");

    /// <summary>
    /// The same PC, whose next join comes just after <paramref name="body"/>:
    /// after the editors handed over, and before the join stores anything.
    /// A map reads the library's latest revision before each change, so a
    /// change made once the join has stored the other PC's version would be
    /// made on top of it. Made here, what the map holds is older than what
    /// the join stores.
    /// </summary>
    private static TestPC BeforeTheNextJoin(TestPC pc, Action body)
    {
        var real = FolderCore.Real(pc.Store);
        var armed = true;
        return pc.With(real with
        {
            Join = (path, device) =>
            {
                if (armed)
                {
                    armed = false;
                    body();
                }
                return real.Join(path, device);
            },
        });
    }

    /// <summary>The small map, with the topic <c>c</c> made red: what the other PC saves.</summary>
    private static string TheirMap()
    {
        var theirs = MindMapDocument.FromJson(MapHarness.Small)!;
        theirs.Update(["c"], topic => topic with { Color = BoardColor.Red });
        return theirs.Json;
    }

    [Fact]
    public void AMindMapBeingChangedKeepsItsChangeAndTheOtherPCsIsKeptBesideIt() => Run(place =>
    {
        var (a, b0, _) = place.TwoPCs();
        var note = a.Store.CreateNote(new NewNote(Kind: NoteKind.MindMap, Title: "Trip map", Content: MapHarness.Small));
        Wait(a.Sync.Round());
        Wait(b0.Sync.Round());
        using var coordinator = Map(b0);
        coordinator.Show(note.Id, editable: true, change: null);
        a.Store.SaveDocument(note.Id, TheirMap(), null);
        Wait(a.Sync.Round());

        var b = BeforeTheNextJoin(b0, () => coordinator.Map.Change(map => map.Update(["b"], topic => topic with { Color = BoardColor.Green })));
        Wait(b.Sync.Round());
        coordinator.Show(note.Id, editable: true, b.Model.DocumentChangeFor(note.Id));
        coordinator.Save();

        Assert.Equal(BoardColor.Green, StoredMap(b, note.Id)?.Topics["b"].Color);
        Assert.NotEqual(BoardColor.Red, StoredMap(b, note.Id)?.Topics["c"].Color);
        var copy = Titled("Trip map" + FromA, b);
        Assert.NotNull(copy);
        Assert.Equal(BoardColor.Red, StoredMap(b, copy.Id)?.Topics["c"].Color);
        Assert.NotEqual(BoardColor.Green, StoredMap(b, copy.Id)?.Topics["b"].Color);

        Wait(b.Sync.Round());
        Wait(a.Sync.Round());
        Assert.Contains("Trip map" + FromA, a.Titles());
    });

    [Fact]
    public void AMindMapWhoseSaveFailedStillKeepsTheOtherPCsVersion() => Run(place =>
    {
        var (a, b0, _) = place.TwoPCs();
        var note = a.Store.CreateNote(new NewNote(Kind: NoteKind.MindMap, Title: "Trip map", Content: MapHarness.Small));
        Wait(a.Sync.Round());
        Wait(b0.Sync.Round());
        using var coordinator = Map(b0);
        coordinator.Show(note.Id, editable: true, change: null);
        a.Store.SaveDocument(note.Id, TheirMap(), null);
        Wait(a.Sync.Round());
        var allow = RefuseSaves("green", b0);

        var b = BeforeTheNextJoin(b0, () => coordinator.Map.Change(map => map.Update(["b"], topic => topic with { Color = BoardColor.Green })));
        Wait(b.Sync.Round());
        coordinator.Show(note.Id, editable: true, b.Model.DocumentChangeFor(note.Id));
        coordinator.Save();
        Assert.NotNull(b.Model.LastError);
        Assert.True(coordinator.IsDirty, "what was not saved is still to be saved");

        allow();
        coordinator.Save();

        Assert.Equal(BoardColor.Green, StoredMap(b, note.Id)?.Topics["b"].Color);
        var copy = Titled("Trip map" + FromA, b);
        Assert.NotNull(copy);
        Assert.Equal(BoardColor.Red, StoredMap(b, copy.Id)?.Topics["c"].Color);
    });

    [Fact]
    public void APictureInAMindMapThatArrivesLaterShowsWithoutTheMapBeingReopened() => Run(place =>
    {
        var (a, b, folder) = place.TwoPCs();
        var picture = a.Store.StoreImage(PictureData(), "image/png");
        var content =
            """{"type": "doc", "content": [{"type": "mindTopic", "attrs": {"id": "c"}}, {"type": "mindTopic", "attrs": {"id": "p", "parent": "c"}, "content": [{"type": "image", "attrs": {"src": "SRC", "alt": null, "title": null}}]}]}"""
                .Replace("SRC", picture.Url);
        var note = a.Store.CreateNote(new NewNote(Kind: NoteKind.MindMap, Title: "Trip map", Content: content));
        Wait(a.Sync.Round());
        var away = HoldBack(folder, "images", place);
        Wait(b.Sync.Round());

        using var coordinator = Map(b);
        coordinator.Show(note.Id, editable: true, change: null);
        var topic = coordinator.Map.Document.Topics["p"];
        Assert.Null(coordinator.Map.PictureOf(topic));

        Directory.Move(away, Path.Combine(folder, "images"));
        Wait(b.Sync.Round());

        Assert.True(Until(() => coordinator.Map.PictureOf(topic) is not null));
        Assert.False(coordinator.Map.CanUndo, "the map was not changed");
    });
}
