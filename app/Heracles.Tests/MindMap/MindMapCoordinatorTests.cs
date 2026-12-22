using System.IO.Compression;
using System.Text;
using System.Windows.Input;
using Heracles.MindMap;
using Heracles.Model;
using Heracles.Tests.Editor;
using Heracles.Tests.Whiteboard;
using Heracles.Workspaces;

namespace Heracles.Tests.MindMap;

/// <summary>
/// A mind map in a pane, against a real core in a throwaway folder:
/// loading it, saving it, what happens when another view of it saves, a
/// map and a page made of each other, what is imported as a map, and a
/// map written out from the window. The Mac's MindMapCoordinatorTests.swift
/// and the window's part of its MindMapCommandTests and MindMapExportTests.
/// Where those wait a third of a second for a save, these say when the
/// time has passed.
/// </summary>
public sealed class MindMapCoordinatorTests
{
    /// <summary>Stands in for the passing of time: what was put off is run when the test says.</summary>
    private sealed class Clock
    {
        public List<Action> Waiting { get; } = [];

        public void Later(Action work, TimeSpan after) => Waiting.Add(work);

        public void Run()
        {
            var due = Waiting.ToList();
            Waiting.Clear();
            foreach (var work in due) work();
        }
    }

    private sealed class Fixture : IDisposable
    {
        private readonly TestLibrary library = new();
        private readonly List<MindMapCoordinator> made = [];
        private int panes;

        public AppModel Model { get; }

        public Clock Clock { get; } = new();

        public Note Note { get; }

        public string Folder => library.Folder;

        public List<(string NoteId, bool Beside)> Opened { get; } = [];

        public Dictionary<string, MapPlaceKept> Places { get; } = [];

        /// <summary>
        /// While true, what the library tells the window of is kept back
        /// until <see cref="Feed"/>: in the app the window hears of a save a
        /// moment after it is made.
        /// </summary>
        public bool HoldsFeed { get; set; }

        private readonly List<Action> held = [];

        public void Feed()
        {
            var due = held.ToList();
            held.Clear();
            foreach (var action in due) action();
        }

        public Fixture()
        {
            Model = new AppModel(library.Store, action =>
            {
                if (HoldsFeed) held.Add(action);
                else action();
            });
            Note = Map("Trip map", MapHarness.Small);
            // Made here and not in a window: no pane is waiting to type in its centre.
            Model.FreshMindMap = null;
        }

        public string Notebook => Model.Library.Notebooks[0].Note.Id;

        public Note Map(string title, string? content = null)
        {
            var note = Model.CreateNote(NoteKind.MindMap, Notebook, title) ?? throw new InvalidOperationException("no map");
            if (content is not null) Assert.True(Model.SaveDocument(note.Id, content, "the-test"));
            return note;
        }

        /// <summary>A view of a map, as a pane has one, 900 by 700.</summary>
        public MindMapCoordinator Pane(Note? shown = null)
        {
            var coordinator = new MindMapCoordinator(Model, Clock.Later, Maps.Counter("p" + ++panes + "n"))
            {
                OnOpen = (noteId, beside) => Opened.Add((noteId, beside)),
                PlaceFor = id => Places.TryGetValue(id, out var place) ? place : null,
                KeepPlace = (id, place) => Places[id] = place,
            };
            // Never the system's clipboard, whatever a test goes on to ask.
            coordinator.Map.Clipboard = new TestClipboard();
            coordinator.Map.ShowPanelBeside = (_, _, _) => () => { };
            coordinator.Services.OpenExternally = _ => { };
            Views.Layout(coordinator.Map.Surface, 900, 700);
            made.Add(coordinator);
            Show(coordinator, shown);
            return coordinator;
        }

        public void Show(MindMapCoordinator coordinator, Note? shown = null, bool editable = true)
        {
            var note = shown ?? Note;
            coordinator.Show(note.Id, editable, Model.DocumentChangeFor(note.Id));
        }

        public string StoredText(Note? note = null) => Model.Document((note ?? Note).Id)?.Content ?? "";

        public MindMapDocument Stored(Note? note = null) =>
            MindMapDocument.FromJson(StoredText(note)) ?? throw new InvalidOperationException("no map is stored");

        public void Dispose()
        {
            foreach (var coordinator in made.Where(Model.MindMaps.Contains).ToList()) coordinator.Dispose();
            Model.Dispose();
            library.Dispose();
        }
    }

    private static void With(Action<Fixture> test) => Sta.Run(() =>
    {
        using var fixture = new Fixture();
        test(fixture);
    });

    /// <summary>Type into the title with the caret, the way the keyboard does.</summary>
    private static void Type(MindMapCoordinator pane, string text)
    {
        foreach (var typed in text.Select(character => character.ToString()))
        {
            if (pane.Map.Typing is not null) Views.Type(pane.Map.TextBox, typed);
            else pane.Map.TextTyped(typed);
            Views.Pump();
        }
    }

    /// <summary>A child of a topic, titled, with the typing ended.</summary>
    private static void AddChild(MindMapCoordinator pane, string parent, string title)
    {
        pane.Map.Select([parent]);
        Assert.True(pane.Map.KeyDown(Key.Tab, ModifierKeys.None));
        Type(pane, title);
        pane.Map.EndTyping();
    }

    private static string[] Titles(MindMapDocument map) => [.. map.Topics.Keys.Select(map.PlainTitle).Order(StringComparer.Ordinal)];

    // Saving, and other views

    [Fact]
    public void AChangeIsSavedAMomentLaterWithTheCoordinatorsNameOnIt() => With(fixture =>
    {
        var pane = fixture.Pane();
        Assert.Equal(fixture.Note.Id, pane.ShownNoteId);
        Assert.Equal(4, pane.Map.Document.Topics.Count);
        AddChild(pane, "c", "Museum");
        Assert.True(pane.IsDirty);
        Assert.DoesNotContain("Museum", fixture.StoredText());
        fixture.Clock.Run();
        Assert.False(pane.IsDirty);
        Assert.Contains("Museum", fixture.StoredText());
        Assert.Equal(pane.CoordinatorId, fixture.Model.DocumentChangeFor(fixture.Note.Id)?.Origin);
        // Its own save is not read back in: the map is the one it was.
        var before = pane.Map.Document;
        fixture.Show(pane);
        Assert.Same(before, pane.Map.Document);
    });

    [Fact]
    public void AnotherViewsSaveIsReadInAndWhatIsNotYetSavedIsNotDropped() => With(fixture =>
    {
        var first = fixture.Pane();
        var second = fixture.Pane();
        AddChild(first, "c", "Museum");
        fixture.Clock.Run();
        fixture.Show(second);
        Assert.Contains("Museum", Titles(second.Map.Document));

        // A save from another window while this view holds a change of its own.
        AddChild(second, "b", "Tickets");
        Assert.True(second.IsDirty);
        Assert.True(fixture.Model.SaveDocument(fixture.Note.Id, MapHarness.Small, "another-window"));
        fixture.Show(second);
        Assert.Contains("Tickets", Titles(second.Map.Document));
        fixture.Clock.Run();
        Assert.Contains("Tickets", fixture.StoredText());
    });

    [Fact]
    public void TwoViewsChangedWithinAMomentKeepWhatBothDid() => With(fixture =>
    {
        var first = fixture.Pane();
        var second = fixture.Pane();
        AddChild(first, "c", "Museum");
        // Not saved yet, and the other view is worked in: it hands over first.
        Assert.True(first.IsDirty);
        AddChild(second, "b", "Tickets");
        Assert.False(first.IsDirty);
        Assert.Contains("Museum", Titles(second.Map.Document));
        Assert.Contains("Tickets", Titles(second.Map.Document));
        fixture.Clock.Run();
        var stored = Titles(fixture.Stored());
        Assert.Contains("Museum", stored);
        Assert.Contains("Tickets", stored);
        // And the first reads the second's when it is next used.
        first.Map.OthersHandOver();
        Assert.Contains("Tickets", Titles(first.Map.Document));
    });

    [Fact]
    public void ATitleBeingTypedIsSavedWithoutTheCaretLeavingAndAnEmptyNewTopicIsNot() => With(fixture =>
    {
        var pane = fixture.Pane();
        pane.Map.Select(["c"]);
        pane.Map.KeyDown(Key.Tab, ModifierKeys.None);
        var made = pane.Map.Typing;
        Assert.NotNull(made);
        fixture.Clock.Run();
        // Just made, with nothing typed: not stored.
        Assert.Equal(4, fixture.Stored().Topics.Count);
        Type(pane, "Mus");
        fixture.Clock.Run();
        Assert.Contains("Mus", Titles(fixture.Stored()));
        Assert.Equal(made, pane.Map.Typing);
        Type(pane, "eum");
        // Closing the pane saves what was being typed.
        pane.Dispose();
        Assert.Contains("Museum", Titles(fixture.Stored()));
        Assert.DoesNotContain(pane, fixture.Model.MindMaps);
    });

    [Fact]
    public void ASaveOfItsOwnHeardOfLateIsNotReadBackOverATopicJustMade() => With(fixture =>
    {
        var pane = fixture.Pane();
        fixture.HoldsFeed = true;
        pane.Map.Select(["c"]);
        pane.Map.KeyDown(Key.Tab, ModifierKeys.None);
        var made = pane.Map.Typing;
        Assert.NotNull(made);
        // The save leaves the empty topic out, and the window hears of it late.
        fixture.Clock.Run();
        fixture.Feed();
        fixture.Show(pane);
        pane.Map.OthersHandOver();
        Assert.Equal(made, pane.Map.Typing);
        Assert.True(pane.Map.Document.Topics.ContainsKey(made));
        Type(pane, "Museum");
        fixture.Clock.Run();
        fixture.Feed();
        pane.Map.OthersHandOver();
        Assert.Equal("Museum", pane.Map.Document.PlainTitle(made));
        Assert.Contains("Museum", Titles(fixture.Stored()));
    });

    [Fact]
    public void QuittingSavesWhatWasBeingTyped() => With(fixture =>
    {
        var pane = fixture.Pane();
        pane.Map.Select(["b"]);
        Type(pane, "Thursday");
        fixture.Model.SaveEverything();
        Assert.Contains("Thursday", Titles(fixture.Stored()));
        Assert.Equal("b", pane.Map.Typing);
    });

    [Fact]
    public void TrashingTheNoteEndsTheTypingAndKeepsWhatWasTyped() => With(fixture =>
    {
        var pane = fixture.Pane();
        pane.Map.Select(["b"]);
        Type(pane, "Thursday");
        fixture.Show(pane, editable: false);
        Assert.Null(pane.Map.Typing);
        Assert.False(pane.Map.IsEditable);
        Assert.Contains("Thursday", Titles(fixture.Stored()));
    });

    [Fact]
    public void ThePlaceAndTheViewAreKeptWhenAnotherMapIsShown() => With(fixture =>
    {
        var other = fixture.Map("Other map", MapHarness.Doc(MapHarness.T("z", null, "Other")));
        var pane = fixture.Pane();
        pane.Map.Select(["b"]);
        pane.Map.Perform(MapCommandKind.ShowBranchOnly);
        pane.Map.Perform(MapCommand.Outline(true));
        fixture.Show(pane, other);
        Assert.False(pane.Map.IsOutline);
        Assert.Null(pane.Map.Branch);
        Assert.True(fixture.Places[fixture.Note.Id].IsOutline);
        fixture.Show(pane);
        Assert.True(pane.Map.IsOutline);
        Assert.Equal("b", pane.Map.Branch);
    });

    [Fact]
    public void ANewMapTakesItsCentresFirstTitleAsItsNameAndANamedOneKeepsIts() => With(fixture =>
    {
        var fresh = fixture.Model.CreateNote(NoteKind.MindMap, fixture.Notebook) ?? throw new InvalidOperationException("no map");
        Assert.Equal(MindMapCoordinator.DefaultTitle, fresh.Title);
        Assert.Equal(fresh.Id, fixture.Model.FreshMindMap);
        var pane = fixture.Pane(fresh);
        pane.Map.TypeInFreshCentre();
        Type(pane, "Summer plan");
        pane.Map.EndTyping();
        fixture.Clock.Run();
        Assert.Equal("Summer plan", fixture.Model.Library.Note(fresh.Id)?.Title);

        var named = fixture.Pane();
        named.Map.Select(["a"]);
        Type(named, "Journey");
        named.Map.EndTyping();
        fixture.Clock.Run();
        Assert.Equal("Trip map", fixture.Model.Library.Note(fixture.Note.Id)?.Title);
    });

    [Fact]
    public void ALinkToANoteOpensItAndWithControlBesideIt() => With(fixture =>
    {
        var pane = fixture.Pane();
        var externally = new List<string>();
        pane.Services.OpenExternally = externally.Add;
        pane.MindMapOpen(pane.Map, "heracles://note/abc", beside: true);
        pane.MindMapOpen(pane.Map, "https://example.com/", beside: false);
        pane.MindMapOpen(pane.Map, "file:///c:/windows/notepad.exe", beside: false);
        Assert.Equal([("abc", true)], fixture.Opened);
        Assert.Equal(["https://example.com/"], externally);
    });

    [Fact]
    public void ATopicThatStandsForANoteShowsItsNameAndFollowsARename() => With(fixture =>
    {
        var page = fixture.Model.CreateNote(NoteKind.Page, fixture.Notebook, "Packing list") ?? throw new InvalidOperationException("no page");
        var map = fixture.Map("Links", MapHarness.Doc(
            MapHarness.T("a", null, "Trip"),
            Maps.Q("{'type': 'mindTopic', 'attrs': {'id': 'n', 'parent': 'a', 'href': 'heracles://note/" + page.Id + "'}}")));
        var pane = fixture.Pane(map);
        Assert.Equal("Packing list", pane.Map.Measurer.ShownName(pane.Map.Document.Topics["n"])?.Name);
        fixture.Model.Rename(page.Id, "What to pack");
        pane.LibraryChanged();
        Assert.Equal("What to pack", pane.Map.Measurer.ShownName(pane.Map.Document.Topics["n"])?.Name);
    });

    [Fact]
    public void TheCoreConvertsWhatIsPastedAndCopied() => With(fixture =>
    {
        var pane = fixture.Pane();
        var topics = MindMapDocument.FromJson(pane.MindMapTopicsOfText(pane.Map, "One\n\tTwo") ?? "");
        Assert.NotNull(topics);
        Assert.Equal(Maps.Of("One", "Two"), topics.DescendantsOf(topics.RootId).Select(topics.PlainTitle).ToArray());
        var blocks = pane.MindMapBlocksOfTopics(pane.Map, pane.Map.Json);
        Assert.Contains("Saturday", blocks);
        Assert.NotNull(pane.MindMapTopicsOfBlocks(pane.Map, blocks!));
    });

    // The window: a map and a page made of each other, imports and exports

    private sealed class Window : IDisposable
    {
        public Fixture Fixture { get; } = new();

        public Workspace Workspace { get; }

        public MindMapNoteView? View { get; private set; }

        public Window()
        {
            Workspace = new Workspace(Fixture.Model);
        }

        /// <summary>Open a map in the pane with the keyboard, as the window does.</summary>
        public MindMapNoteView Open(Note note)
        {
            View?.Close();
            Workspace.Open(note.Id);
            View = new MindMapNoteView(Fixture.Model, Workspace, Workspace.Tree.FocusedLeafId, note);
            View.Map.Clipboard = new TestClipboard();
            Views.Layout(View, 900, 700);
            return View;
        }

        public void Dispose()
        {
            View?.Close();
            Fixture.Dispose();
        }
    }

    private static void InWindow(Action<Window> test) => Sta.Run(() =>
    {
        using var window = new Window();
        test(window);
    });

    [Fact]
    public void AMapJustMadeOpensWithTheCaretInItsCentreAndTheBarFollowsTheMap() => InWindow(window =>
    {
        var note = window.Workspace.CreateNote(NoteKind.MindMap) ?? throw new InvalidOperationException("no map");
        var view = window.Open(note);
        Assert.Same(view.Map, window.Workspace.FocusedMap);
        Assert.Equal(view.Map.Document.RootId, view.Map.Typing);
        Assert.Null(window.Fixture.Model.FreshMindMap);
        view.Map.EndTyping();

        // With nothing selected there is nothing to add a child to.
        view.Map.Select([]);
        view.Bar.Refresh();
        Assert.False(view.Bar.ButtonFor(MapCommandKind.Checkbox)!.IsEnabled);
        view.Map.Select([view.Map.Document.RootId]);
        Assert.True(view.Bar.ButtonFor(MapCommandKind.AddChild)!.IsEnabled);
        Assert.Equal("100%", view.Bar.ZoomLabel.Text);
        view.Map.Perform(MapCommandKind.Find);
        Assert.Equal(System.Windows.Visibility.Visible, view.Bar.FindRow.Visibility);
        view.Map.EndFinding();
        Assert.Equal(System.Windows.Visibility.Collapsed, view.Bar.FindRow.Visibility);
        Assert.Equal(7, view.Bar.ShapeMenu().Items.OfType<System.Windows.Controls.MenuItem>().Count(item => item.IsCheckable) - 1);
        Assert.Equal(5, view.Bar.LookMenu().Items.Count);
    });

    [Fact]
    public void TheMapTheChecksAreSeededWithOpensInAPaneWithItsPicture() => InWindow(window =>
    {
        var model = window.Fixture.Model;
        var bitmap = new System.Windows.Media.Imaging.RenderTargetBitmap(40, 30, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
        var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder();
        encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bitmap));
        using var stream = new MemoryStream();
        encoder.Save(stream);
        var picture = model.Store.StoreImage(stream.ToArray(), "image/png").Url;
        var page = model.CreateNote(NoteKind.Page, window.Fixture.Notebook, "Trip")!;
        var seed = typeof(Heracles.Support.E2eSeed).GetMethod("MindMap", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!;
        var content = (string)seed.Invoke(null, [page.Id, picture])!;
        var note = window.Fixture.Map("Harbour map", content);
        var view = window.Open(note);
        Views.Pump();
        Assert.Equal(10, view.Map.Document.Topics.Count);
        Assert.Equal(10, view.Map.Layout.Frames.Count);
        Assert.Equal("Trip", view.Map.Measurer.ShownName(view.Map.Document.Topics["seed-walk"])?.Name);
        Assert.NotNull(view.Map.PictureOf(view.Map.Document.Topics["seed-picture"]));
        Assert.NotNull(view.Map.PngData());
        Assert.NotNull(view.Map.PdfData());
    });

    [Fact]
    public void AMindMapIsMadeOfAPageAndAPageOfAMindMap() => InWindow(window =>
    {
        var model = window.Fixture.Model;
        var page = model.CreateNote(NoteKind.Page, window.Fixture.Notebook, "Plan") ?? throw new InvalidOperationException("no page");
        const string content = """
            {"type":"doc","content":[
              {"type":"heading","attrs":{"level":1},"content":[{"type":"text","text":"Friday"}]},
              {"type":"bulletList","content":[
                {"type":"listItem","content":[{"type":"paragraph","content":[{"type":"text","text":"Ferry"}]}]},
                {"type":"listItem","content":[{"type":"paragraph","content":[{"type":"text","text":"Hotel"}]}]}]},
              {"type":"heading","attrs":{"level":1},"content":[{"type":"text","text":"Saturday"}]}]}
            """;
        Assert.True(model.SaveDocument(page.Id, content, "the-test"));
        window.Workspace.Open(page.Id);
        Assert.True(Workspace.CanMakeMindMap(window.Workspace.ActiveNote));
        Assert.False(Workspace.CanMakePageOfMindMap(window.Workspace.ActiveNote));

        var map = window.Workspace.MakeMindMapOfActivePage();
        Assert.NotNull(map);
        Assert.Equal(NoteKind.MindMap, map.Kind);
        Assert.Equal(map.Id, window.Workspace.ActiveNote?.Id);
        var made = window.Fixture.Stored(map);
        var titles = Titles(made);
        Assert.Contains("Friday", titles);
        Assert.Contains("Ferry", titles);
        Assert.Contains("Hotel", titles);
        Assert.Contains("Saturday", titles);
        // The page is still there, unchanged.
        Assert.Equal(NoteKind.Page, model.Library.Note(page.Id)?.Kind);

        // And back: what is being typed on the map is in the page.
        var view = window.Open(map);
        view.Map.EndTyping();
        var friday = made.Topics.Keys.First(id => made.PlainTitle(id) == "Friday");
        view.Map.Select([friday]);
        view.Map.KeyDown(Key.Tab, ModifierKeys.None);
        foreach (var typed in "Museum") Views.Type(view.Map.TextBox, typed.ToString());
        Assert.True(Workspace.CanMakePageOfMindMap(window.Workspace.ActiveNote));
        var again = window.Workspace.MakePageOfActiveMindMap();
        Assert.NotNull(again);
        Assert.Equal(NoteKind.Page, again.Kind);
        var text = window.Fixture.StoredText(again);
        Assert.Contains("Museum", text);
        Assert.Contains("Hotel", text);
        Assert.Equal(again.Id, window.Workspace.ActiveNote?.Id);
    });

    [Fact]
    public void AMapIsWrittenOutAsAPdfAPictureOpmlAndMarkdown() => InWindow(window =>
    {
        var view = window.Open(window.Fixture.Note);
        Assert.True(window.Workspace.CanPerform(MapCommandKind.ExportPdf));
        // What is being typed is in what is written.
        view.Map.Select(["c"]);
        view.Map.KeyDown(Key.Tab, ModifierKeys.None);
        foreach (var typed in "Museum") Views.Type(view.Map.TextBox, typed.ToString());

        var folder = window.Fixture.Folder;
        var opml = Path.Combine(folder, "map.opml");
        Assert.True(window.Workspace.ExportActiveMindMap(MapExport.Opml, opml));
        var outline = File.ReadAllText(opml);
        Assert.Contains("<opml", outline);
        Assert.Contains("Museum", outline);
        Assert.Contains("Ferry", outline);

        var pdf = Path.Combine(folder, "map.pdf");
        Assert.True(window.Workspace.ExportActiveMindMap(MapExport.Pdf, pdf));
        Assert.Equal("%PDF", Encoding.ASCII.GetString(File.ReadAllBytes(pdf), 0, 4));
        var png = Path.Combine(folder, "map.png");
        Assert.True(window.Workspace.ExportActiveMindMap(MapExport.Png, png));
        Assert.Equal(0x89, File.ReadAllBytes(png)[0]);

        var markdown = Path.Combine(folder, "map.md");
        Assert.True(window.Workspace.ExportActiveNote(markdown));
        var written = File.ReadAllText(markdown);
        Assert.Contains("Friday", written);
        Assert.Contains("Museum", written);

        // A file that cannot be written is said, and nothing is thrown.
        Assert.False(window.Workspace.ExportActiveMindMap(MapExport.Png, Path.Combine(folder, "no-such-folder", "map.png")));
        Assert.NotNull(window.Fixture.Model.LastError);
        // With a page in the pane there is no map to write out.
        var page = window.Fixture.Model.CreateNote(NoteKind.Page, window.Fixture.Notebook, "Plan")!;
        window.Workspace.Open(page.Id);
        Assert.Null(window.Workspace.FocusedMap);
        Assert.False(window.Workspace.ExportActiveMindMap(MapExport.Pdf, pdf));
    });

    [Fact]
    public void DuplicatingAMapCopiesWhatIsBeingTyped() => InWindow(window =>
    {
        var view = window.Open(window.Fixture.Note);
        view.Map.Select(["b"]);
        foreach (var typed in "Thursday") Type(view.Coordinator, typed.ToString());
        window.Workspace.DuplicateActive();
        var copy = window.Workspace.ActiveNote;
        Assert.NotNull(copy);
        Assert.NotEqual(window.Fixture.Note.Id, copy.Id);
        Assert.Equal(NoteKind.MindMap, copy.Kind);
        Assert.Contains("Thursday", Titles(window.Fixture.Stored(copy)));
    });

    [Fact]
    public void OpmlFreeMindAndXMindFilesComeInAsMindMaps() => InWindow(window =>
    {
        var folder = window.Fixture.Folder;
        Assert.Contains("xmind", Transfer.ImportExtensions);
        Assert.Contains("mm", Transfer.ImportExtensions);
        Assert.Contains("opml", Transfer.ImportExtensions);

        var opml = Path.Combine(folder, "Trip.opml");
        File.WriteAllText(opml, """
            <?xml version="1.0" encoding="UTF-8"?>
            <opml version="2.0"><head><title>Trip</title></head><body>
              <outline text="Friday"><outline text="Ferry"/></outline>
              <outline text="Saturday"/>
            </body></opml>
            """);
        var freemind = Path.Combine(folder, "Journey.mm");
        File.WriteAllText(freemind, """
            <map version="1.0.1"><node TEXT="Journey"><node TEXT="North"><node TEXT="Lakes"/></node><node TEXT="South"/></node></map>
            """);
        var xmind = Path.Combine(folder, "Sheets.xmind");
        using (var zip = ZipFile.Open(xmind, ZipArchiveMode.Create))
        {
            using var entry = new StreamWriter(zip.CreateEntry("content.json").Open(), new UTF8Encoding(false));
            entry.Write("""
                [{"id":"s1","class":"sheet","title":"First sheet","rootTopic":{"id":"r1","class":"topic","title":"Alpha",
                   "children":{"attached":[{"id":"c1","title":"One"},{"id":"c2","title":"Two"}]}}},
                 {"id":"s2","class":"sheet","title":"Second sheet","rootTopic":{"id":"r2","class":"topic","title":"Beta",
                   "children":{"attached":[{"id":"c3","title":"Three"}]}}}]
                """);
        }

        var imported = window.Workspace.ImportFiles([opml, freemind, xmind]);
        Assert.Null(window.Fixture.Model.LastError);
        Assert.Equal(3, imported.Count);
        Assert.Equal(NoteKind.MindMap, imported[0].Kind);
        Assert.Equal(Maps.Of("Ferry", "Friday", "Saturday", "Trip"), Titles(window.Fixture.Stored(imported[0])));
        Assert.Equal(NoteKind.MindMap, imported[1].Kind);
        Assert.Equal(Maps.Of("Journey", "Lakes", "North", "South"), Titles(window.Fixture.Stored(imported[1])));
        // A file of several sheets is a section, with a map for each sheet.
        Assert.Equal(NoteKind.Section, imported[2].Kind);
        var sheets = window.Fixture.Model.Store.ListNotes().Where(note => note.ParentId == imported[2].Id).ToList();
        Assert.Equal(2, sheets.Count);
        Assert.All(sheets, sheet => Assert.Equal(NoteKind.MindMap, sheet.Kind));
        var all = sheets.SelectMany(sheet => Titles(window.Fixture.Stored(sheet))).ToList();
        Assert.Contains("Alpha", all);
        Assert.Contains("Three", all);
    });
}
