using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Heracles.Editor;
using Heracles.Model;
using Heracles.Tests.Editor;
using Heracles.Whiteboard;
using Heracles.Workspaces;

namespace Heracles.Tests.Whiteboard;

/// <summary>
/// A whiteboard in a pane, against a real core in a throwaway folder:
/// loading it, saving it, and what happens when another view of it saves.
/// The Mac's WhiteboardCoordinatorTests.swift and WhiteboardCommandTests.swift.
/// Where those wait a third of a second for a save, these say when the
/// time has passed.
/// </summary>
public sealed class WhiteboardCoordinatorTests
{
    /// <summary>Stands in for the passing of time: what was put off is run when the test says.</summary>
    private sealed class Clock
    {
        public List<(Action Work, TimeSpan After)> Waiting { get; } = [];

        public void Later(Action work, TimeSpan after) => Waiting.Add((work, after));

        public void Run()
        {
            var due = Waiting.ToList();
            Waiting.Clear();
            foreach (var (work, _) in due) work();
        }
    }

    private sealed class Fixture : IDisposable
    {
        private readonly TestLibrary library = new();
        private readonly List<WhiteboardCoordinator> made = [];

        public AppModel Model { get; }

        public Clock Clock { get; } = new();

        public Store Store => library.Store;

        public Note Note { get; }

        public List<string> Copied { get; } = [];

        public Fixture()
        {
            Model = new AppModel(library.Store, action => action());
            Note = Board("Trip board");
        }

        public string Notebook => Model.Library.Notebooks[0].Note.Id;

        public Note Board(string title) => Model.CreateNote(NoteKind.Whiteboard, Notebook, title) ?? throw new InvalidOperationException("no board");

        /// <summary>A view of a board, as a pane has one, 900 by 700.</summary>
        public WhiteboardCoordinator Pane()
        {
            var coordinator = new WhiteboardCoordinator(Model, Clock.Later, Things.Ids("n"));
            // Never the system's clipboard, whatever a test goes on to ask.
            coordinator.Board.Clipboard = new TestClipboard();
            coordinator.Services.CopyText = Copied.Add;
            coordinator.Services.OpenExternally = _ => { };
            Views.Layout(coordinator.Board.Surface, 900, 700);
            made.Add(coordinator);
            return coordinator;
        }

        public void Show(WhiteboardCoordinator coordinator, Note? shown = null, bool editable = true)
        {
            var note = shown ?? Note;
            coordinator.Show(note.Id, editable, Model.DocumentChangeFor(note.Id));
        }

        public long Revision(Note? note = null) => Model.Document((note ?? Note).Id)?.Revision ?? -1;

        public BoardDocument Stored(Note? note = null) =>
            BoardDocument.FromJson(Model.Document((note ?? Note).Id)?.Content ?? "") ?? throw new InvalidOperationException("no board is stored");

        /// <summary>Save a board from somewhere else: another window.</summary>
        public void SaveElsewhere(params BoardItem[] items) =>
            library.Store.SaveDocument(Note.Id, new BoardDocument(items).Json, "another-window");

        public void Dispose()
        {
            foreach (var coordinator in made) coordinator.Dispose();
            Model.Dispose();
            library.Dispose();
        }
    }

    private static void With(Action<Fixture> test) => Sta.Run(() =>
    {
        using var fixture = new Fixture();
        test(fixture);
    });

    private static string[] Ids(BoardDocument board) => [.. board.Items.Select(item => item.Id)];

    private static string Words(BoardDocument board, string id) =>
        board.Item(id)?.Kind is BoardKind.Card card ? BoardDocument.PlainText(card.Blocks) : "";

    private static EditorHarness Typing(WhiteboardCoordinator coordinator) =>
        new(coordinator.Board.EditingCardView?.Editor ?? throw new InvalidOperationException("no card is being typed in"));

    [Fact]
    public void ANewWhiteboardIsABoardWithNothingOnIt() => With(fixture =>
    {
        Assert.Equal(NoteKind.Whiteboard, fixture.Note.Kind);
        Assert.Empty(fixture.Stored().Items);
        var pane = fixture.Pane();
        fixture.Show(pane);
        Assert.Equal(fixture.Note.Id, pane.ShownNoteId);
        Assert.Equal(fixture.Note.Id, pane.Board.NoteId);
        Assert.Empty(pane.Board.Document.Items);
    });

    [Fact]
    public void ABoardIsShownFromTheLibraryAndOpeningItSavesNothing() => With(fixture =>
    {
        fixture.SaveElsewhere(MoreThings.Card("c", 0, 0, "Book the ferry"), Things.Shape("s", new Rect(400, 0, 100, 100)));
        var before = fixture.Revision();
        var pane = fixture.Pane();
        fixture.Show(pane);
        Assert.Equal(["c", "s"], Ids(pane.Board.Document));
        Assert.True(pane.Board.IsEditable);
        // Looking at a board changes nothing.
        fixture.Clock.Run();
        Assert.Equal(before, fixture.Revision());
        Assert.False(pane.Board.CanUndo);
        Assert.False(pane.IsDirty);
    });

    [Fact]
    public void AChangeIsSavedAfterAPauseWithTheCoordinatorsNameOnIt() => With(fixture =>
    {
        var pane = fixture.Pane();
        fixture.Show(pane);
        var before = fixture.Revision();
        pane.Board.Change(board => board.Add(Things.Shape("s", new Rect(0, 0, 100, 100))));
        // Not at once.
        Assert.Equal(before, fixture.Revision());
        Assert.All(fixture.Clock.Waiting, waiting => Assert.Equal(TimeSpan.FromMilliseconds(300), waiting.After));
        fixture.Clock.Run();
        Assert.Equal(before + 1, fixture.Revision());
        Assert.Equal(["s"], Ids(fixture.Stored()));
        Assert.Equal(pane.CoordinatorId, fixture.Model.DocumentChangeFor(fixture.Note.Id)?.Origin);
        // Several changes close together are one save.
        pane.Board.Change(board => board.Move(["s"], new Vector(10, 0)));
        pane.Board.Change(board => board.Move(["s"], new Vector(10, 0)));
        fixture.Clock.Run();
        fixture.Clock.Run();
        Assert.Equal(before + 2, fixture.Revision());
    });

    [Fact]
    public void WhatIsTypedInACardIsSavedAndFoundBySearch() => With(fixture =>
    {
        fixture.SaveElsewhere(MoreThings.Card("c", 0, 0, "Book the ferry"));
        var pane = fixture.Pane();
        fixture.Show(pane);
        pane.Board.BeginEditing("c");
        Typing(pane).Type(" zzboardword");
        fixture.Clock.Run();
        Assert.Equal([fixture.Note.Id], fixture.Store.SearchNotes("zzboardword", 5).Select(hit => hit.Note.Id));
        // Saving does not take the caret out of the card, and its own save is not read back.
        fixture.Show(pane);
        Assert.Equal("c", pane.Board.EditingCard);
        Assert.NotNull(pane.Board.EditingCardView?.Editor.FocusedText);
    });

    [Fact]
    public void AnotherWindowsSaveIsReadInAndTheHistoryIsDropped() => With(fixture =>
    {
        var pane = fixture.Pane();
        fixture.Show(pane);
        pane.Board.Change(board => board.Add(Things.Shape("mine", new Rect(0, 0, 100, 100))));
        pane.Save();
        Assert.True(pane.Board.CanUndo);
        fixture.SaveElsewhere(Things.Shape("theirs", new Rect(0, 0, 50, 50)));
        fixture.Show(pane);
        Assert.Equal(["theirs"], Ids(pane.Board.Document));
        // A step kept from before would write over the other's work.
        Assert.False(pane.Board.CanUndo);
    });

    [Fact]
    public void ASaveFromElsewhereDoesNotReplaceWhatIsBeingChangedHere() => With(fixture =>
    {
        var pane = fixture.Pane();
        fixture.Show(pane);
        pane.Board.Change(board => board.Add(Things.Shape("mine", new Rect(0, 0, 100, 100))));
        // Before this one has saved, another window does.
        fixture.SaveElsewhere(Things.Shape("theirs", new Rect(0, 0, 50, 50)));
        fixture.Show(pane);
        // What is being changed here is not dropped, and the other then follows this one.
        Assert.Equal(["mine"], Ids(pane.Board.Document));
        pane.Save();
        Assert.Equal(["mine"], Ids(fixture.Stored()));
    });

    [Fact]
    public void TheCardBeingTypedInKeepsItsCaretWhenSomethingElseChanged() => With(fixture =>
    {
        var card = MoreThings.Card("c", 0, 0, "Book the ferry");
        fixture.SaveElsewhere(card);
        var pane = fixture.Pane();
        fixture.Show(pane);
        var place = pane.Board.Place;
        pane.Board.BeginEditing("c");
        var editor = pane.Board.EditingCardView!.Editor;
        editor.Select(EditorSelection.Caret("c-p", 4));
        var typing = editor.FocusedText;
        // Another window adds a shape, and leaves the card as it is.
        fixture.SaveElsewhere(card, Things.Shape("theirs", new Rect(400, 0, 50, 50)));
        fixture.Show(pane);
        Assert.Equal(["c", "theirs"], Ids(pane.Board.Document));
        Assert.Equal("c", pane.Board.EditingCard);
        // The same text box still has the caret, where it was.
        Assert.Same(typing, editor.FocusedText);
        Assert.Equal(EditorSelection.Caret("c-p", 4), editor.Selection);
        // Where the reader was looking is not moved either.
        Assert.Equal(place, pane.Board.Place);
        Assert.NotNull(pane.Board.ViewOf("theirs"));
    });

    [Fact]
    public void LeavingTheBoardSavesWhatWasNotSaved() => With(fixture =>
    {
        var other = fixture.Board("Other");
        var pane = fixture.Pane();
        fixture.Show(pane);
        var before = fixture.Revision();
        pane.Board.Change(board => board.Add(Things.Shape("s", new Rect(0, 0, 100, 100))));
        fixture.Show(pane, other);
        Assert.Equal(other.Id, pane.ShownNoteId);
        Assert.Empty(pane.Board.Document.Items);
        Assert.Equal(before + 1, fixture.Revision());
        // The first board was saved, not the second written over it.
        Assert.Equal(["s"], Ids(fixture.Stored()));
        Assert.Empty(fixture.Stored(other).Items);

        // And when its pane closes.
        pane.Board.Change(board => board.Add(Things.Shape("t", new Rect(0, 0, 100, 100))));
        pane.Dispose();
        Assert.Equal(["t"], Ids(fixture.Stored(other)));
        Assert.DoesNotContain(pane, fixture.Model.Whiteboards);
    });

    [Fact]
    public void ABoardInTheTrashIsShownAndCannotBeChanged() => With(fixture =>
    {
        fixture.SaveElsewhere(Things.Shape("s", new Rect(0, 0, 100, 100)));
        var pane = fixture.Pane();
        fixture.Show(pane, editable: false);
        Assert.Single(pane.Board.Document.Items);
        Assert.False(pane.Board.IsEditable);
        pane.Board.Change(board => board.Remove(["s"], new BoardLayout()));
        Assert.Single(pane.Board.Document.Items);
        // Put back, it can be changed again without being loaded again.
        var document = pane.Board.Document;
        fixture.Show(pane, editable: true);
        Assert.True(pane.Board.IsEditable);
        Assert.Same(document, pane.Board.Document);
    });

    [Fact]
    public void ItsOwnSaveIsNotReadBackIn() => With(fixture =>
    {
        var pane = fixture.Pane();
        fixture.Show(pane);
        pane.Board.Change(board => board.Add(Things.Shape("s", new Rect(0, 0, 100, 100))));
        pane.Save();
        Assert.True(pane.Board.CanUndo);
        fixture.Show(pane);
        // Its own save is not another's: the steps to undo are kept.
        Assert.True(pane.Board.CanUndo);
        Assert.Equal(["s"], Ids(pane.Board.Document));
    });

    [Fact]
    public void ALinkShowsItsNotesNameAndFollowsARename() => With(fixture =>
    {
        var page = fixture.Model.CreateNote(NoteKind.Page, fixture.Notebook, "Trip plan")!;
        fixture.Model.SetIcon(page.Id, char.ConvertFromUtf32(0x1F9ED));
        fixture.SaveElsewhere(Things.Link("link", 0, 0, to: page.Id), Things.Link("gone", 0, 100, to: "no such note"));
        var pane = fixture.Pane();
        fixture.Show(pane);
        var link = Assert.IsType<BoardLinkView>(pane.Board.ViewOf("link"));
        Assert.Equal("Trip plan", link.Title);
        Assert.Equal(char.ConvertFromUtf32(0x1F9ED), link.Note?.Icon);
        Assert.Equal("Missing note", Assert.IsType<BoardLinkView>(pane.Board.ViewOf("gone")).Title);
        fixture.Model.Rename(page.Id, "Trip plan, final");
        pane.LibraryChanged();
        Assert.Equal("Trip plan, final", link.Title);
        // A double-click asks the window to open it.
        var opened = new List<(string Note, bool Beside)>();
        pane.OnOpen = (note, beside) => opened.Add((note, beside));
        pane.Board.PointerDown(new Point(20, 20), clicks: 2);
        Assert.Equal([(page.Id, false)], opened);
    });

    private static byte[] Png(int width = 4, int height = 4)
    {
        var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        var blue = new DrawingVisual();
        using (var context = blue.RenderOpen()) context.DrawRectangle(Brushes.Blue, null, new Rect(0, 0, width, height));
        bitmap.Render(blue);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var written = new MemoryStream();
        encoder.Save(written);
        return written.ToArray();
    }

    [Fact]
    public void APicturePastedInACardIsKeptInTheImageStore() => With(fixture =>
    {
        fixture.SaveElsewhere(MoreThings.Card("c", 0, 0, "Map"));
        var pane = fixture.Pane();
        fixture.Show(pane);
        pane.Board.BeginEditing("c");
        var data = new DataObject();
        data.SetData("PNG", new MemoryStream(Png()));
        Assert.True(pane.Board.EditingCardView!.Editor.Paste(data));
        pane.Save();
        var content = fixture.Model.Document(fixture.Note.Id)!.Content;
        // The card's picture is in the image store, and the store knows the board uses it.
        Assert.Contains("heracles-image://local/", content);
        Assert.Empty(fixture.Store.CollectUnusedImages(0));
    });

    [Fact]
    public void ACardsPictureIsInTheBoardWrittenOut() => With(fixture =>
    {
        // A card that holds a picture from the image store, and nothing else.
        var picture = fixture.Store.StoreImage(Png(200, 120), "image/png").Url;
        var block = JsonValue.Parse($$"""{"type":"image","attrs":{"src":"{{picture}}","alt":"Blue","title":null} }""")!;
        fixture.SaveElsewhere(new BoardItem("c", new BoardKind.Card(new Rect(0, 0, 320, 0), null, [block])));
        var pane = fixture.Pane();
        fixture.Show(pane);
        pane.Board.Surface.UpdateLayout();
        Views.Pump();
        pane.Board.Surface.UpdateLayout();
        var frame = pane.Board.Document.FrameOf("c", pane.Board.Layout)!.Value;
        // The picture has been read and laid out: the card is as tall as it, and its margins.
        Assert.True(frame.Height > 120, frame.ToString());

        static Color At(BitmapSource picture, int x, int y)
        {
            var pixel = new byte[4];
            new FormatConvertedBitmap(picture, PixelFormats.Bgra32, null, 0).CopyPixels(new Int32Rect(x, y, 1, 1), pixel, 4, 0);
            return Color.FromArgb(pixel[3], pixel[2], pixel[1], pixel[0]);
        }

        // In the picture of the board, at a pixel to a unit: blue where the card's picture is.
        var png = pane.Board.PngData(margin: 0, scale: 1);
        Assert.NotNull(png);
        var drawn = BitmapFrame.Create(new MemoryStream(png), BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
        var middle = At(drawn, 60, 60);
        Assert.True(middle.B > 200 && middle.R < 60, middle.ToString());

        // And in the PDF, drawn again from it by the library that wrote it.
        var pdf = pane.Board.PdfData(margin: 0);
        Assert.NotNull(pdf);
        var path = Path.Combine(Path.GetTempPath(), $"heracles-board-picture-{Guid.NewGuid()}.pdf");
        File.WriteAllBytes(path, pdf);
        try
        {
            using var read = Heracles.Pdf.PdfFile.Open(path);
            Assert.NotNull(read);
            var page = read.Render(0, 1);
            Assert.NotNull(page);
            var there = At(page, 60, 60);
            Assert.True(there.B > 200 && there.R < 60, there.ToString());
        }
        finally
        {
            try { File.Delete(path); }
            catch (IOException) { }
        }
    });

    [Fact]
    public void ALinkToACardsBlockNamesTheBoard() => With(fixture =>
    {
        fixture.SaveElsewhere(MoreThings.Card("c", 0, 0, "Map"));
        var pane = fixture.Pane();
        fixture.Show(pane);
        var card = Assert.IsType<WhiteboardCardView>(pane.Board.ViewOf("c"));
        card.CopyLinkToBlock(card.Editor, "c-p");
        Assert.Equal([new AppLink(fixture.Note.Id, "c-p").Url], fixture.Copied);
    });

    [Fact]
    public void TheAppWaitsForABoardWhenItQuits() => With(fixture =>
    {
        var pane = fixture.Pane();
        fixture.Show(pane);
        var before = fixture.Revision();
        pane.Board.Change(board => board.Add(Things.Shape("s", new Rect(0, 0, 100, 100))));
        fixture.Model.SaveEverything();
        Assert.Equal(before + 1, fixture.Revision());
        Assert.Equal(["s"], Ids(fixture.Stored()));
    });

    [Fact]
    public void WhereTheReaderWasIsKeptForEachBoardAndPutBack() => With(fixture =>
    {
        var other = fixture.Board("Other");
        var places = new Dictionary<string, BoardPlace>();
        var pane = fixture.Pane();
        pane.PlaceFor = id => places.TryGetValue(id, out var kept) ? kept : null;
        pane.KeepPlace = (id, place) => places[id] = place;
        fixture.SaveElsewhere(MoreThings.Card("c", 2_000, 2_000, "Far"));
        fixture.Show(pane);
        pane.Board.ZoomTo(2, null);
        pane.Board.Center(new Point(100, 100));
        var place = pane.Board.Place;
        Assert.Equal(2, place.Zoom);
        fixture.Show(pane, other);
        // Kept when the pane goes to another board.
        Assert.Equal(place, places[fixture.Note.Id]);
        fixture.Show(pane);
        Assert.Equal(2, pane.Board.Zoom);
        Assert.True(Things.Close(place.Origin, pane.Board.Origin));
        // And when the pane goes away.
        pane.Board.Center(new Point(-500, 40));
        var last = pane.Board.Place;
        pane.Dispose();
        Assert.Equal(last, places[fixture.Note.Id]);
    });

    // Found by a second reader

    [Fact]
    public void TwoViewsOfABoardChangedCloseTogetherKeepWhatBothDid() => With(fixture =>
    {
        fixture.SaveElsewhere(MoreThings.Card("c", 0, 0, "Book the ferry"), Things.Shape("s", new Rect(400, 0, 100, 100)));
        // The same board in two panes of one window, as Split Right puts it.
        var here = fixture.Pane();
        var other = fixture.Pane();
        fixture.Show(here);
        fixture.Show(other);
        // Typed in a card here, and not yet saved.
        here.Board.BeginEditing("c");
        Typing(here).Type(" at nine");
        Assert.Equal("Book the ferry", Words(fixture.Stored(), "c"));
        // At once the other pane is clicked in, which gives it the
        // keyboard. Before anything is done there, this one hands over
        // what it holds and the other reads it.
        other.Board.CanvasDidFocus();
        Assert.Equal("Book the ferry at nine", Words(fixture.Stored(), "c"));
        Assert.Equal("Book the ferry at nine", Words(other.Board.Document, "c"));
        // Something is moved there, and saved.
        other.Board.Change(board => board.Move(["s"], new Vector(0, 300)));
        other.Save();
        fixture.Show(here);
        var kept = fixture.Stored();
        // What was typed is still there, with what was moved.
        Assert.Equal("Book the ferry at nine", Words(kept, "c"));
        Assert.Equal(300, kept.FrameOf("s", new BoardLayout())?.Top);
        Assert.Equal("Book the ferry at nine", Words(here.Board.Document, "c"));
        Assert.Equal(300, here.Board.Document.FrameOf("s", here.Board.Layout)?.Top);
    });

    [Fact]
    public void ABoardWhoseWindowComesToTheFrontReadsWhatAnotherWindowHolds() => With(fixture =>
    {
        fixture.SaveElsewhere(MoreThings.Card("c", 0, 0, "Book the ferry"), Things.Shape("s", new Rect(400, 0, 100, 100)));
        var here = fixture.Pane();
        var other = fixture.Pane();
        fixture.Show(here);
        fixture.Show(other);
        here.Board.BeginEditing("c");
        Typing(here).Type(" at nine");
        // The other window is clicked in. Its board may have had that
        // window's keyboard all along: what it hears is that the window is
        // now the one in front.
        other.Board.WindowBecameActive();
        Assert.Equal("Book the ferry at nine", Words(fixture.Stored(), "c"));
        Assert.Equal("Book the ferry at nine", Words(other.Board.Document, "c"));
        // A view of another board says nothing to this one.
        var elsewhere = fixture.Pane();
        fixture.Show(elsewhere, fixture.Board("Other"));
        Typing(here).Type("!");
        elsewhere.Board.WindowBecameActive();
        Assert.Equal("Book the ferry at nine", Words(fixture.Stored(), "c"));
    });

    [Fact]
    public void ADropOnABoardThatDoesNotHaveTheKeyboardReadsWhatAnotherViewHolds() => With(fixture =>
    {
        fixture.SaveElsewhere(Things.Shape("s", new Rect(400, 0, 100, 100)));
        var page = fixture.Model.CreateNote(NoteKind.Page, fixture.Notebook, "Trip plan")!;
        var here = fixture.Pane();
        var other = fixture.Pane();
        fixture.Show(here);
        fixture.Show(other);
        here.Board.Change(board => board.Move(["s"], new Vector(0, 300)));
        // A note is let go on the other view, which never had the keyboard.
        Assert.True(other.Board.TakeDrop(new DataObject(Heracles.Sidebar.SidebarDrop.Format, page.Id), new Point(0, 0)));
        other.Save();
        var kept = fixture.Stored();
        Assert.Equal(2, kept.Items.Length);
        Assert.Equal(300, kept.FrameOf("s", new BoardLayout())?.Top);
    });

    [Fact]
    public void AChangeMadeAMomentBeforeThePaneClosesIsInTheLibrary() => With(fixture =>
    {
        fixture.SaveElsewhere(Things.Shape("t", new Rect(0, 0, 100, 100)));
        var lone = fixture.Pane();
        fixture.Show(lone);
        lone.Board.Change(board => board.Move(["t"], new Vector(0, 777)));
        // Its pane is closed at once.
        lone.Dispose();
        Assert.Equal(777, fixture.Stored().FrameOf("t", new BoardLayout())?.Top);
        // And the save that was put off finds nothing left to do.
        var revision = fixture.Revision();
        fixture.Clock.Run();
        Assert.Equal(revision, fixture.Revision());
    });

    // The menu bar's way to a whiteboard: the window knows the board in the
    // pane with the keyboard, what can be done to it, and passes commands on.

    private static void InWindow(Action<Fixture, Workspace, WhiteboardCoordinator> test) => With(fixture =>
    {
        var workspace = new Workspace(fixture.Model);
        test(fixture, workspace, fixture.Pane());
    });

    /// <summary>Make a whiteboard, open it in the focused pane, and show it as its pane would.</summary>
    private static Note OpenBoard(Workspace workspace, WhiteboardCoordinator pane)
    {
        var note = workspace.CreateNote(NoteKind.Whiteboard) ?? throw new InvalidOperationException("no board");
        pane.Show(note.Id, editable: true, change: null);
        workspace.Register(pane.Board, workspace.Tree.FocusedLeafId);
        return note;
    }

    [Fact]
    public void TheWindowKnowsTheBoardWithTheKeyboardAndWhatCanBeDoneToIt() => InWindow((_, workspace, pane) =>
    {
        // With nothing open, and with a page open: a page is no board.
        Assert.Null(workspace.FocusedBoard);
        Assert.NotNull(workspace.CreateNote(NoteKind.Page));
        Assert.Null(workspace.FocusedBoard);
        Assert.False(workspace.CanPerform(BoardCommand.ZoomIn));

        OpenBoard(workspace, pane);
        Assert.Same(pane.Board, workspace.FocusedBoard);
        Assert.Equal(BoardTool.Select, workspace.FocusedBoard?.Tool);
        Assert.Equal(1, workspace.FocusedBoard?.Zoom);
        Assert.True(workspace.CanPerform(BoardCommand.ZoomIn) && workspace.CanPerform(BoardCommand.Tool(BoardTool.Pen)));
        Assert.False(workspace.CanPerform(BoardCommand.Delete) || workspace.CanPerform(BoardCommand.SelectAll)
            || workspace.CanPerform(BoardCommand.Duplicate));

        pane.Board.Change(board => board.Add(Things.Shape("s", new Rect(0, 0, 100, 100))));
        pane.Board.Select(["s"]);
        BoardCommand[] now =
        [
            BoardCommand.Delete, BoardCommand.Duplicate, BoardCommand.SelectAll, BoardCommand.BringToFront, BoardCommand.Undo,
            BoardCommand.Color(BoardColor.Red), BoardCommand.Color(null), BoardCommand.ExportPdf, BoardCommand.ExportPng,
        ];
        Assert.All(now, command => Assert.True(workspace.CanPerform(command), command.Kind.ToString()));
        Assert.False(workspace.CanPerform(BoardCommand.Group));

        // Another note in the pane, and there is no board with the keyboard.
        Assert.NotNull(workspace.CreateNote(NoteKind.Page));
        Assert.Null(workspace.FocusedBoard);
    });

    [Fact]
    public void ABoardInAnotherPaneIsNotTheOneWithTheKeyboard() => InWindow((_, workspace, pane) =>
    {
        var note = OpenBoard(workspace, pane);
        var boardLeaf = workspace.Tree.FocusedLeafId;
        workspace.SplitFocused(SplitTarget.Right);
        Assert.NotEqual(boardLeaf, workspace.Tree.FocusedLeafId);
        Assert.NotNull(workspace.CreateNote(NoteKind.Page));
        // The pane with the keyboard shows a page.
        Assert.Null(workspace.FocusedBoard);
        workspace.Tree = workspace.Tree.Focus(boardLeaf);
        Assert.Equal(note.Id, workspace.Tree.ActiveNoteId);
        Assert.Same(pane.Board, workspace.FocusedBoard);
    });

    [Fact]
    public void ACommandSentReachesTheBoardInTheFocusedPane() => InWindow((_, workspace, pane) =>
    {
        OpenBoard(workspace, pane);
        workspace.Perform(BoardCommand.Tool(BoardTool.Pen));
        Assert.Equal(BoardTool.Pen, pane.Board.Tool);
        pane.Board.Change(board => board.Add(Things.Shape("s", new Rect(0, 0, 100, 100))));
        pane.Board.Select(["s"]);
        workspace.Perform(BoardCommand.Duplicate);
        Assert.Equal(2, pane.Board.Document.Items.Length);
        workspace.Perform(BoardCommand.ZoomIn);
        Assert.Equal(1.25, pane.Board.Zoom);
        workspace.Perform(BoardCommand.Color(BoardColor.Pink));
        Assert.Equal(BoardColor.Pink, pane.Board.Color);
    });

    [Fact]
    public void ACommandSentWithNoBoardOpenDoesNothing() => InWindow((_, workspace, pane) =>
    {
        OpenBoard(workspace, pane);
        pane.Board.Change(board => board.Add(Things.Shape("s", new Rect(0, 0, 100, 100))));
        pane.Board.Select(["s"]);
        Assert.NotNull(workspace.CreateNote(NoteKind.Page));
        workspace.Perform(BoardCommand.Delete);
        workspace.Perform(BoardCommand.Tool(BoardTool.Pen));
        Assert.Single(pane.Board.Document.Items);
        Assert.Equal(BoardTool.Select, pane.Board.Tool);
    });

    [Fact]
    public void DuplicateWithNothingSelectedOnABoardCopiesNothing() => InWindow((fixture, workspace, pane) =>
    {
        OpenBoard(workspace, pane);
        // With nothing selected the board's Duplicate cannot be chosen, and the key does nothing.
        Assert.False(workspace.CanPerform(BoardCommand.Duplicate));
        var notes = fixture.Model.Library.Notebooks[0].Children.Count;
        workspace.Perform(BoardCommand.Duplicate);
        // The whole board is not copied by a slip.
        Assert.Equal(notes, fixture.Model.Library.Notebooks[0].Children.Count);
    });

    [Fact]
    public void TheMenuNamesEveryToolAndColour() => Sta.Run(() =>
    {
        Assert.Equal(["Select", "Card", "Sticky Note", "Rectangle", "Ellipse", "Diamond", "Arrow", "Pen"], BoardTool.All.Select(tool => tool.Title));
        Assert.Equal(
            ["select", "card", "sticky", "shape.rectangle", "shape.ellipse", "shape.diamond", "arrow", "pen"], BoardTool.All.Select(tool => tool.Name));
        Assert.Equal(["V", "C", "S", "R", "O", "D", "A", "P"], BoardTool.All.Select(tool => tool.Key));
        Assert.Equal(
            ["Grey", "Red", "Orange", "Yellow", "Green", "Teal", "Blue", "Purple", "Pink"], BoardPalette.All.Select(BoardPalette.Title));
    });

    [Fact]
    public void ABoardThatHasGoneIsForgotten() => InWindow((_, workspace, pane) =>
    {
        OpenBoard(workspace, pane);
        var leaf = workspace.Tree.FocusedLeafId;
        // Another board's saying it is gone changes nothing.
        workspace.Unregister(new WhiteboardController(), leaf);
        Assert.Same(pane.Board, workspace.FocusedBoard);
        workspace.Unregister(pane.Board, leaf);
        Assert.Null(workspace.FocusedBoard);
    });

    [Fact]
    public void TheBoardWithTheKeyboardIsWrittenOutAsAPictureAndAsAPdf() => InWindow((fixture, workspace, pane) =>
    {
        var folder = Path.Combine(Path.GetTempPath(), "heracles-board-export-" + Guid.NewGuid());
        Directory.CreateDirectory(folder);
        try
        {
            // With no board open, and with nothing on the board, nothing is written.
            Assert.False(workspace.ExportActiveWhiteboard(BoardExport.Png, Path.Combine(folder, "none.png")));
            OpenBoard(workspace, pane);
            Assert.False(workspace.ExportActiveWhiteboard(BoardExport.Png, Path.Combine(folder, "empty.png")));
            Assert.Empty(Directory.GetFiles(folder));

            pane.Board.Change(board => board.Add(Things.Shape("s", new Rect(0, 0, 100, 100))));
            var picture = Path.Combine(folder, "board.png");
            var pdf = Path.Combine(folder, "board.pdf");
            Assert.True(workspace.ExportActiveWhiteboard(BoardExport.Png, picture));
            Assert.True(workspace.ExportActiveWhiteboard(BoardExport.Pdf, pdf));
            Assert.Equal([0x89, (byte)'P', (byte)'N', (byte)'G'], File.ReadAllBytes(picture).Take(4));
            Assert.Equal("%PDF", System.Text.Encoding.ASCII.GetString(File.ReadAllBytes(pdf), 0, 4));
        }
        finally
        {
            try { Directory.Delete(folder, recursive: true); }
            catch (IOException) { }
        }
    });
}
