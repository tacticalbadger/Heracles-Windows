using System.Collections.Immutable;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Heracles.Editor;
using Heracles.Sidebar;
using Heracles.Tests.Editor;
using Heracles.Whiteboard;

namespace Heracles.Tests.Whiteboard;

/// <summary>
/// What the keyboard does on a board, its commands, and what comes onto it
/// from outside: the Mac's WhiteboardKeyTests.swift. No test here touches
/// the system's clipboard: each board has one of the test's own.
/// </summary>
public sealed class WhiteboardKeyTests
{
    private const string Bare = """{"type":"doc"}""";

    private static BoardHarness Board() => new(
        Things.Shape("a", new Rect(0, 0, 100, 100)),
        Things.Shape("b", new Rect(200, 0, 100, 100)),
        MoreThings.Card("card", 400, 300, "Book the ferry", width: 200, color: BoardColor.Yellow),
        Things.Arrow("arrow", BoardEnd.On("a"), BoardEnd.On("b")));

    private static string[] Ids(BoardHarness harness) => [.. harness.Board.Document.Items.Select(item => item.Id)];

    private static string[] Selected(BoardHarness harness) => [.. harness.Board.Selection.Order()];

    [Fact]
    public void TheseTestsNeverLookAtTheSystemsClipboard() => Sta.Run(() =>
    {
        Assert.IsType<TestClipboard>(Board().Board.Clipboard);
        Assert.IsType<SystemBoardClipboard>(new WhiteboardController().Clipboard);
    });

    [Fact]
    public void DeleteRemovesWhatIsSelectedAndBackspaceToo() => Sta.Run(() =>
    {
        var harness = Board();
        harness.Board.Select(["a"]);
        Assert.True(harness.Board.KeyDown(Key.Back));
        Assert.Equal(["b", "card", "arrow"], Ids(harness));
        Assert.Empty(harness.Board.Selection);
        harness.Board.Select(["b"]);
        Assert.True(harness.Board.KeyDown(Key.Delete));
        Assert.Equal(["card", "arrow"], Ids(harness));
        harness.Board.Undo();
        harness.Board.Undo();
        Assert.Equal(4, harness.Board.Document.Items.Length);
        // With nothing selected there is nothing to delete, and no step.
        harness.Board.Select([]);
        var steps = harness.Changes;
        harness.Board.KeyDown(Key.Back);
        Assert.Equal(steps, harness.Changes);
    });

    [Fact]
    public void TheArrowKeysNudgeByOneAndByTenWithShift() => Sta.Run(() =>
    {
        var harness = Board();
        harness.Board.Select(["a"]);
        harness.Board.KeyDown(Key.Right);
        harness.Board.KeyDown(Key.Right);
        harness.Board.KeyDown(Key.Down, ModifierKeys.Shift);
        harness.Board.KeyDown(Key.Left);
        harness.Board.KeyDown(Key.Up);
        Assert.Equal(new Point(1, 9), harness.Frame("a").TopLeft);
        // Presses in a row are one step.
        harness.Board.Undo();
        Assert.Equal(new Point(0, 0), harness.Frame("a").TopLeft);
        // Another thing selected is another run.
        harness.Board.Select(["b"]);
        harness.Board.KeyDown(Key.Right);
        harness.Board.Select(["a"]);
        harness.Board.KeyDown(Key.Right);
        harness.Board.Undo();
        Assert.Equal(201, harness.Frame("b").Left);
        Assert.Equal(0, harness.Frame("a").Left);
        // With nothing selected the keys are not taken.
        harness.Board.Select([]);
        Assert.False(harness.Board.KeyDown(Key.Right));
    });

    [Fact]
    public void ALetterChoosesItsTool() => Sta.Run(() =>
    {
        var harness = Board();
        (Key Key, BoardTool Tool)[] tools =
        [
            (Key.C, BoardTool.Card), (Key.S, BoardTool.Sticky), (Key.R, BoardTool.Shape(BoardShape.Rectangle)),
            (Key.O, BoardTool.Shape(BoardShape.Ellipse)), (Key.D, BoardTool.Shape(BoardShape.Diamond)), (Key.A, BoardTool.Arrow),
            (Key.P, BoardTool.Pen), (Key.V, BoardTool.Select),
        ];
        foreach (var (key, tool) in tools)
        {
            Assert.True(harness.Board.KeyDown(key));
            Assert.Equal(tool, harness.Board.Tool);
        }
        // The letter on each tool's button is the key that chooses it.
        Assert.All(BoardTool.All, tool => Assert.Contains(tools, entry => entry.Tool == tool && entry.Key.ToString() == tool.Key));
        // With Control held a letter is a command's, not a tool's.
        Assert.False(harness.Board.KeyDown(Key.P, ModifierKeys.Control));
        Assert.Equal(BoardTool.Select, harness.Board.Tool);
        // Escape puts the tool down, and with no tool in hand lets go of what is selected.
        harness.Board.Tool = BoardTool.Pen;
        harness.Board.Select(["a"]);
        harness.Board.KeyDown(Key.Escape);
        Assert.Equal(BoardTool.Select, harness.Board.Tool);
        Assert.Equal(["a"], Selected(harness));
        harness.Board.KeyDown(Key.Escape);
        Assert.Empty(harness.Board.Selection);
        // A board that cannot be changed has no tools.
        harness.Board.IsEditable = false;
        harness.Board.KeyDown(Key.P);
        Assert.Equal(BoardTool.Select, harness.Board.Tool);
    });

    [Fact]
    public void TheBracketsBringToFrontAndSendToBack() => Sta.Run(() =>
    {
        var harness = Board();
        harness.Board.Select(["a"]);
        harness.Board.KeyDown(Key.OemCloseBrackets);
        Assert.Equal("a", harness.Board.Document.Items[^1].Id);
        harness.Board.KeyDown(Key.OemOpenBrackets);
        Assert.Equal("a", harness.Board.Document.Items[0].Id);
        Assert.Same(harness.Board.ViewOf("a"), harness.ThingViews[0]);
    });

    [Fact]
    public void TheKeysOfTheMenusAreTheBoardsWhileItHasTheKeyboard() => Sta.Run(() =>
    {
        var harness = Board();
        Assert.True(harness.Board.KeyDown(Key.A, ModifierKeys.Control));
        Assert.Equal(4, harness.Board.Selection.Count);
        harness.Board.Select(["a", "b"]);
        Assert.True(harness.Board.KeyDown(Key.G, ModifierKeys.Control));
        Assert.NotNull(harness.Board.Document.Item("a")?.Group);
        Assert.True(harness.Board.KeyDown(Key.G, ModifierKeys.Control | ModifierKeys.Shift));
        Assert.Null(harness.Board.Document.Item("a")?.Group);
        harness.Board.Select(["a"]);
        Assert.True(harness.Board.KeyDown(Key.D, ModifierKeys.Control));
        Assert.Equal(5, harness.Board.Document.Items.Length);
        Assert.True(harness.Board.KeyDown(Key.Z, ModifierKeys.Control));
        Assert.Equal(4, harness.Board.Document.Items.Length);
        Assert.True(harness.Board.KeyDown(Key.Y, ModifierKeys.Control));
        Assert.Equal(5, harness.Board.Document.Items.Length);
        harness.Board.KeyDown(Key.Z, ModifierKeys.Control);
        Assert.True(harness.Board.KeyDown(Key.Z, ModifierKeys.Control | ModifierKeys.Shift));
        Assert.Equal(5, harness.Board.Document.Items.Length);
        // A key that is nobody's here goes on to the window.
        Assert.False(harness.Board.KeyDown(Key.N, ModifierKeys.Control));
        Assert.False(harness.Board.KeyDown(Key.F5));
    });

    private static List<Rect> ShapesAmong(BoardHarness harness, IEnumerable<string> ids)
    {
        var wanted = ids.ToHashSet();
        return [.. harness.Board.Document.Items.Where(item => wanted.Contains(item.Id)).Select(item => item.Kind).OfType<BoardKind.Shape>().Select(shape => shape.Frame)];
    }

    [Fact]
    public void CopyAndPastePutACopySixteenDownAndRight() => Sta.Run(() =>
    {
        var harness = Board();
        harness.Board.Select(["a", "b", "arrow", "card"]);
        harness.Board.Perform(BoardCommand.Copy);
        Assert.NotNull(harness.Clipboard.Text(WhiteboardController.ClipboardFormat));
        // Elsewhere it pastes as the cards' text, and in a page as the blocks they hold.
        Assert.Equal("Book the ferry", harness.Clipboard.Text(DataFormats.UnicodeText));
        Assert.Contains("Book the ferry", harness.Clipboard.Text(BlockEditorController.ClipboardFormat));
        // Copying changes nothing.
        Assert.Equal(4, harness.Board.Document.Items.Length);

        harness.Board.Perform(BoardCommand.Paste);
        Assert.Equal(8, harness.Board.Document.Items.Length);
        // What was pasted is what is selected.
        var pasted = harness.Board.Selection;
        Assert.Equal(4, pasted.Count);
        Assert.Empty(pasted.Intersect(["a", "b", "arrow", "card"]));
        Assert.Equal([new Rect(16, 16, 100, 100), new Rect(216, 16, 100, 100)], ShapesAmong(harness, pasted));
        // The copies' arrow joins the copies.
        var arrow = harness.Board.Document.Items.Where(item => pasted.Contains(item.Id)).Select(item => item.Kind).OfType<BoardKind.Arrow>().Single();
        Assert.True(pasted.Contains(arrow.From.Item!) && pasted.Contains(arrow.To.Item!));
        // Pasted again, the next copy is further on, not on top of the first.
        harness.Board.Perform(BoardCommand.Paste);
        Assert.Equal(new Point(32, 32), ShapesAmong(harness, harness.Board.Selection)[0].TopLeft);
        harness.Board.Undo();
        harness.Board.Undo();
        Assert.Equal(4, harness.Board.Document.Items.Length);
    });

    [Fact]
    public void CutRemovesAndPasteElsewherePutsItInTheMiddleOfWhatIsVisible() => Sta.Run(() =>
    {
        var harness = Board();
        harness.Board.Select(["a"]);
        harness.Board.Perform(BoardCommand.Cut);
        Assert.Null(harness.Board.Document.Item("a"));
        Assert.Equal(new BoardKind.Arrow(BoardEnd.At(100, 50), BoardEnd.On("b"), BoardHeads.End, BoardColor.Gray), harness.Kind("arrow"));

        var other = new BoardHarness(Bare);
        other.Board.Clipboard = harness.Clipboard;
        Assert.True(other.Board.CanPerform(BoardCommand.Paste));
        other.Board.Perform(BoardCommand.Paste);
        var only = Assert.Single(other.Board.Document.Items);
        var middle = other.Middle(only.Id);
        var visible = other.Visible;
        Assert.True(Math.Abs(middle.X - (visible.X + visible.Width / 2)) < 1 && Math.Abs(middle.Y - (visible.Y + visible.Height / 2)) < 1);
    });

    [Fact]
    public void DuplicateIsACopyWithoutTheClipboard() => Sta.Run(() =>
    {
        var harness = Board();
        harness.Clipboard.Put(new DataObject(DataFormats.UnicodeText, "mine"));
        harness.Board.Select(["a"]);
        harness.Board.Perform(BoardCommand.Duplicate);
        Assert.Equal(5, harness.Board.Document.Items.Length);
        Assert.Equal(new Point(16, 16), harness.Frame(harness.Board.Selection.Single()).TopLeft);
        // The clipboard is left as it was.
        Assert.Equal("mine", harness.Clipboard.Text(DataFormats.UnicodeText));
    });

    [Fact]
    public void GroupAndUngroupAndSelectAll() => Sta.Run(() =>
    {
        var harness = Board();
        harness.Board.Perform(BoardCommand.SelectAll);
        Assert.Equal(["a", "arrow", "b", "card"], Selected(harness));
        harness.Board.Select(["a", "b"]);
        harness.Board.Perform(BoardCommand.Group);
        Assert.NotNull(harness.Board.Document.Item("a")?.Group);
        Assert.Equal(harness.Board.Document.Item("a")?.Group, harness.Board.Document.Item("b")?.Group);
        harness.Board.Select(["a"]);
        Assert.Equal(["a", "b"], Selected(harness));
        harness.Board.Perform(BoardCommand.Ungroup);
        Assert.Null(harness.Board.Document.Item("b")?.Group);
        // What was a group is still selected.
        Assert.Equal(["a", "b"], Selected(harness));
    });

    [Fact]
    public void ACommandThatHasNothingToActOnCannotBePerformed() => Sta.Run(() =>
    {
        var harness = Board();
        BoardCommand[] needing =
        [
            BoardCommand.Delete, BoardCommand.Duplicate, BoardCommand.Copy, BoardCommand.Cut, BoardCommand.Group, BoardCommand.Ungroup,
            BoardCommand.BringToFront, BoardCommand.SendToBack, BoardCommand.Paste, BoardCommand.Undo, BoardCommand.Redo,
        ];
        Assert.All(needing, command => Assert.False(harness.Board.CanPerform(command), command.Kind.ToString()));
        Assert.True(harness.Board.CanPerform(BoardCommand.SelectAll) && harness.Board.CanPerform(BoardCommand.ZoomIn)
            && harness.Board.CanPerform(BoardCommand.Tool(BoardTool.Pen)));
        harness.Board.Select(["a"]);
        BoardCommand[] forOne =
        [
            BoardCommand.Delete, BoardCommand.Duplicate, BoardCommand.Copy, BoardCommand.Cut, BoardCommand.BringToFront, BoardCommand.SendToBack,
            BoardCommand.Color(BoardColor.Red),
        ];
        Assert.All(forOne, command => Assert.True(harness.Board.CanPerform(command), command.Kind.ToString()));
        // One thing is no group.
        Assert.False(harness.Board.CanPerform(BoardCommand.Group));
        harness.Board.Select(["a", "b"]);
        Assert.True(harness.Board.CanPerform(BoardCommand.Group) && !harness.Board.CanPerform(BoardCommand.Ungroup));
        harness.Board.Perform(BoardCommand.Group);
        // One group is grouped already.
        Assert.True(!harness.Board.CanPerform(BoardCommand.Group) && harness.Board.CanPerform(BoardCommand.Ungroup));
        Assert.True(harness.Board.CanPerform(BoardCommand.Undo));
        harness.Board.Perform(BoardCommand.Copy);
        Assert.True(harness.Board.CanPerform(BoardCommand.Paste));
        // Arrowheads are for arrows.
        Assert.False(harness.Board.CanPerform(BoardCommand.Heads(BoardHeads.Both)));
        harness.Board.Select(["arrow"]);
        Assert.True(harness.Board.CanPerform(BoardCommand.Heads(BoardHeads.Both)));
        harness.Board.Select(["a", "b"]);
        // A board that cannot be changed can be copied from, and nothing else.
        harness.Board.IsEditable = false;
        Assert.True(harness.Board.CanPerform(BoardCommand.Copy) && harness.Board.CanPerform(BoardCommand.SelectAll)
            && harness.Board.CanPerform(BoardCommand.ZoomToFit));
        BoardCommand[] changing =
        [
            BoardCommand.Delete, BoardCommand.Duplicate, BoardCommand.Cut, BoardCommand.Paste, BoardCommand.Ungroup, BoardCommand.BringToFront,
            BoardCommand.Color(BoardColor.Red), BoardCommand.Tool(BoardTool.Pen), BoardCommand.Undo,
        ];
        Assert.All(changing, command => Assert.False(harness.Board.CanPerform(command), command.Kind.ToString()));
        harness.Board.Perform(BoardCommand.Delete);
        Assert.Equal(4, harness.Board.Document.Items.Length);
        // An empty board has nothing to select, and nothing to export.
        var empty = new BoardHarness(Bare).Board;
        Assert.False(empty.CanPerform(BoardCommand.SelectAll));
        Assert.False(empty.CanPerform(BoardCommand.ExportPdf) || empty.CanPerform(BoardCommand.ExportPng));
        Assert.True(harness.Board.CanPerform(BoardCommand.ExportPdf) && harness.Board.CanPerform(BoardCommand.ExportPng));
    });

    [Fact]
    public void ColourSetsTheSelectionAndWhatIsMadeNext() => Sta.Run(() =>
    {
        var harness = Board();
        harness.Board.Select(["card"]);
        harness.Board.Perform(BoardCommand.Color(BoardColor.Pink));
        Assert.Equal(BoardColor.Pink, harness.Kind("card")?.CardColor);
        Assert.Equal(BoardColor.Pink, harness.Board.StickyColor);
        // What a shape is made in is another colour.
        Assert.Equal(BoardColor.Gray, harness.Board.Color);
        harness.Board.Select(["a", "arrow"]);
        harness.Board.Perform(BoardCommand.Color(BoardColor.Teal));
        Assert.Equal(BoardColor.Teal, harness.Board.Color);
        Assert.Equal(new BoardKind.Shape(new Rect(0, 0, 100, 100), BoardShape.Rectangle, BoardColor.Teal), harness.Kind("a"));
        // No colour is for cards.
        harness.Board.Select(["card", "a"]);
        harness.Board.Perform(BoardCommand.Color(null));
        Assert.Null(harness.Kind("card")?.CardColor);
        Assert.Equal(BoardColor.Pink, harness.Board.StickyColor);
        Assert.Equal(BoardColor.Teal, harness.Board.Color);
        harness.Board.Undo();
        Assert.Equal(BoardColor.Pink, harness.Kind("card")?.CardColor);
        // With nothing selected a colour is for what the tool in hand makes next.
        harness.Board.Select([]);
        var steps = harness.Changes;
        harness.Board.Perform(BoardCommand.Color(BoardColor.Green));
        Assert.Equal(BoardColor.Green, harness.Board.Color);
        harness.Board.Tool = BoardTool.Sticky;
        harness.Board.Perform(BoardCommand.Color(BoardColor.Orange));
        Assert.Equal(BoardColor.Orange, harness.Board.StickyColor);
        Assert.Equal(BoardColor.Green, harness.Board.Color);
        Assert.Equal(steps, harness.Changes);
    });

    [Fact]
    public void ArrowheadsAreSetOnTheArrowsSelected() => Sta.Run(() =>
    {
        var harness = Board();
        harness.Board.Select(["arrow", "a"]);
        harness.Board.Perform(BoardCommand.Heads(BoardHeads.Both));
        Assert.Equal(BoardHeads.Both, Assert.IsType<BoardKind.Arrow>(harness.Kind("arrow")).Heads);
        Assert.Equal(BoardHeads.Both, harness.View<BoardArrowView>("arrow").Heads);
        harness.Board.Perform(BoardCommand.Heads(BoardHeads.None));
        Assert.Equal(BoardHeads.None, Assert.IsType<BoardKind.Arrow>(harness.Kind("arrow")).Heads);
        harness.Board.Undo();
        Assert.Equal(BoardHeads.Both, Assert.IsType<BoardKind.Arrow>(harness.Kind("arrow")).Heads);
    });

    [Fact]
    public void TheEditMenusCommandsReachTheBoard() => Sta.Run(() =>
    {
        var harness = Board();
        var surface = harness.Board.Surface;
        bool Offered(RoutedUICommand command) => command.CanExecute(null, surface);

        Assert.False(Offered(ApplicationCommands.Copy) || Offered(ApplicationCommands.Paste) || Offered(ApplicationCommands.Delete));
        Assert.True(Offered(ApplicationCommands.SelectAll));
        ApplicationCommands.SelectAll.Execute(null, surface);
        Assert.Equal(4, harness.Board.Selection.Count);
        Assert.True(Offered(ApplicationCommands.Copy) && Offered(ApplicationCommands.Cut));
        ApplicationCommands.Copy.Execute(null, surface);
        Assert.True(Offered(ApplicationCommands.Paste));
        ApplicationCommands.Delete.Execute(null, surface);
        Assert.Empty(harness.Board.Document.Items);
        Assert.True(Offered(ApplicationCommands.Undo) && !Offered(ApplicationCommands.Redo));
        ApplicationCommands.Undo.Execute(null, surface);
        Assert.Equal(4, harness.Board.Document.Items.Length);
        ApplicationCommands.Paste.Execute(null, surface);
        Assert.Equal(8, harness.Board.Document.Items.Length);
        // While a card is typed in they are that card's text's, and the board leaves them alone.
        harness.Board.Select(["card"]);
        harness.Board.BeginEditing("card");
        ApplicationCommands.Delete.Execute(null, surface);
        Assert.NotNull(harness.Board.Document.Item("card"));
    });

    // What comes from outside the board

    private sealed class Folder : IDisposable
    {
        public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "heracles-board-drop-" + Guid.NewGuid());

        public Folder() => Directory.CreateDirectory(Path);

        public string Picture(string name)
        {
            var bitmap = new RenderTargetBitmap(4, 4, 96, 96, PixelFormats.Pbgra32);
            var blue = new DrawingVisual();
            using (var context = blue.RenderOpen()) context.DrawRectangle(Brushes.Blue, null, new Rect(0, 0, 4, 4));
            bitmap.Render(blue);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            var file = System.IO.Path.Combine(Path, name);
            using (var stream = File.Create(file)) encoder.Save(stream);
            return file;
        }

        public string Words(string name)
        {
            var file = System.IO.Path.Combine(Path, name);
            File.WriteAllText(file, "not a picture");
            return file;
        }

        public void Dispose()
        {
            try { Directory.Delete(Path, recursive: true); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    private static ImmutableArray<JsonValue> Blocks(BoardHarness harness, string id) =>
        harness.Kind(id) is BoardKind.Card card ? card.Blocks : [];

    [Fact]
    public void ANoteDroppedOnABoardBecomesALinkWhereItWasLetGo() => Sta.Run(() =>
    {
        var harness = new BoardHarness(Bare);
        harness.Board.NoteId = "this-board";
        Assert.True(harness.Board.DropNote("note-1", new Point(500, 300)));
        var link = harness.Board.Document.Items[0];
        var kind = Assert.IsType<BoardKind.Link>(link.Kind);
        Assert.Equal("note-1", kind.NoteId);
        Assert.Equal(260, kind.Width);
        Assert.Equal(new Point(500, 300), harness.Middle(link.Id));
        Assert.Equal([link.Id], Selected(harness));
        Assert.Equal("Trip plan", harness.View<BoardLinkView>(link.Id).Title);
        // One step.
        harness.Board.Undo();
        Assert.Empty(harness.Board.Document.Items);

        // A board is not linked to from itself, and a board in the trash takes nothing.
        Assert.False(harness.Board.DropNote("this-board", default));
        harness.Board.IsEditable = false;
        Assert.False(harness.Board.DropNote("note-1", default));
        Assert.Empty(harness.Board.Document.Items);
    });

    [Fact]
    public void APictureFileDroppedBecomesACardHoldingThePicture() => Sta.Run(() =>
    {
        using var folder = new Folder();
        var map = folder.Picture("Map of the bay.png");
        var words = folder.Words("notes.txt");

        var harness = new BoardHarness(Bare);
        Assert.True(harness.Board.DropPictures([map, words], new Point(100, 200)));
        var card = Assert.Single(harness.Board.Document.Items);
        Assert.Equal(new Point(100, 200), harness.Frame(card.Id).TopLeft);
        var held = Assert.Single(Blocks(harness, card.Id));
        Assert.Equal("image", held["type"]?.StringValue);
        // Kept by the app, not left as a file's path.
        Assert.Equal("heracles-image://local/image1", held["attrs"]?["src"]?.StringValue);
        Assert.Equal("Map of the bay", held["attrs"]?["alt"]?.StringValue);
        Assert.Single(harness.Cards.Stored);
        Assert.Equal([card.Id], Selected(harness));
        // Nothing that is a picture: nothing is taken.
        Assert.False(harness.Board.DropPictures([words], default));
        Assert.Single(harness.Board.Document.Items);
    });

    [Fact]
    public void TheSurfaceTakesDragsOfNotesAndOfPictureFiles() => Sta.Run(() =>
    {
        using var folder = new Folder();
        var harness = new BoardHarness(Bare);
        var surface = harness.Board.Surface;
        Assert.True(surface.AllowDrop);

        DragEventArgs Over(RoutedEvent what, IDataObject data, Point onBoard)
        {
            var args = BoardHarness.DragArgs(what, data, surface, harness.OnScreen(onBoard));
            surface.RaiseEvent(args);
            return args;
        }

        // A note from the sidebar, carried under the sidebar's own name.
        var note = new DataObject(SidebarDrop.Format, "note-1");
        Assert.Equal(DragDropEffects.Copy, Over(DragDrop.DragEnterEvent, note, new Point(300, 200)).Effects);
        Assert.Equal(DragDropEffects.Copy, Over(DragDrop.DragOverEvent, note, new Point(300, 200)).Effects);
        Assert.Equal(DragDropEffects.Copy, Over(DragDrop.DropEvent, note, new Point(300, 200)).Effects);
        Assert.Single(harness.Board.Document.Items);
        Assert.Equal(300, harness.Middle(harness.Board.Document.Items[0].Id).X, 1);
        // The board said it was about to be worked on: a drop changes a board that may not have the keyboard.
        Assert.True(harness.Uses >= 1);

        var picture = new DataObject(DataFormats.FileDrop, new[] { folder.Picture("Bay.png") });
        Assert.Equal(DragDropEffects.Copy, Over(DragDrop.DragEnterEvent, picture, new Point(0, 0)).Effects);
        Assert.Equal(DragDropEffects.Copy, Over(DragDrop.DropEvent, picture, new Point(0, 0)).Effects);
        Assert.Equal(2, harness.Board.Document.Items.Length);

        // A file that is no picture, and text, are not taken.
        var file = new DataObject(DataFormats.FileDrop, new[] { folder.Words("notes.txt") });
        Assert.Equal(DragDropEffects.None, Over(DragDrop.DragEnterEvent, file, new Point(0, 0)).Effects);
        Assert.Equal(DragDropEffects.None, Over(DragDrop.DropEvent, file, new Point(0, 0)).Effects);
        var text = new DataObject(DataFormats.UnicodeText, "just words");
        Assert.Equal(DragDropEffects.None, Over(DragDrop.DragEnterEvent, text, new Point(0, 0)).Effects);
        Assert.Equal(2, harness.Board.Document.Items.Length);
    });

    [Fact]
    public void ACardThatIsNotBeingTypedInLeavesThePointerToTheSurface() => Sta.Run(() =>
    {
        var harness = new BoardHarness(MoreThings.Card("card", 0, 0, "Friday"));
        var card = harness.Card("card");
        // Or a picture dropped over it would be refused by its page and go nowhere.
        Assert.False(card.IsHitTestVisible);
        harness.Board.BeginEditing("card");
        // While it is typed in, a picture dropped on it goes into it.
        Assert.True(card.IsHitTestVisible);
        Assert.True(card.Editor.Page.AllowDrop);
        harness.Board.EndEditingIfNeeded();
        Assert.False(card.IsHitTestVisible);
    });

    [Fact]
    public void TextPastedFromElsewhereBecomesACard() => Sta.Run(() =>
    {
        var harness = new BoardHarness(Bare);
        harness.Clipboard.Put(new DataObject(DataFormats.UnicodeText, "Book the ferry\r\n\r\nWater the plants\r\n"));
        Assert.True(harness.Board.CanPerform(BoardCommand.Paste));
        harness.Board.Perform(BoardCommand.Paste);

        var card = Assert.Single(harness.Board.Document.Items);
        Assert.True(card.Kind.IsCard);
        // A paragraph for each line that has words.
        Assert.Equal("Book the ferry\nWater the plants", harness.Words(card.Id));
        Assert.Equal([card.Id], Selected(harness));
        var frame = harness.Frame(card.Id);
        Assert.Equal(320, frame.Width);
        // In the middle of what is in view.
        Assert.True(Math.Abs(frame.X + frame.Width / 2 - (harness.Visible.X + harness.Visible.Width / 2)) < 1);
        Assert.Equal(["Book the ferry", "Water the plants"], harness.Card(card.Id).Editor.Document.Blocks.Select(block => block.Text.String));
        harness.Board.Undo();
        Assert.Empty(harness.Board.Document.Items);
    });

    [Fact]
    public void RichTextPastedIsConvertedByTheCore() => Sta.Run(() =>
    {
        var harness = new BoardHarness(Bare);
        harness.Cards.Converted = """{"type":"doc","content":[{"type":"heading","attrs":{"level":2},"content":[{"type":"text","text":"Converted"}]}]}""";
        var data = new DataObject();
        data.SetData(DataFormats.Html, "<h2 onclick=\"x()\">Raw</h2>");
        data.SetData(DataFormats.UnicodeText, "Raw");
        harness.Clipboard.Put(data);
        harness.Board.Perform(BoardCommand.Paste);
        // The app converts it, by the rules it has for a page.
        Assert.Equal(["<h2 onclick=\"x()\">Raw</h2>"], harness.Cards.Html);
        var card = Assert.Single(harness.Board.Document.Items);
        Assert.Equal("Converted", harness.Words(card.Id));
        Assert.Equal("heading", Blocks(harness, card.Id)[0]["type"]?.StringValue);
    });

    [Fact]
    public void BlocksCopiedInAPageArePastedAsTheBlocksTheyAre() => Sta.Run(() =>
    {
        var harness = new BoardHarness(Bare);
        var data = new DataObject();
        data.SetData(BlockEditorController.ClipboardFormat, """{"type":"doc","content":[{"type":"heading","attrs":{"level":1},"content":[{"type":"text","text":"From a page"}]}]}""");
        data.SetData(DataFormats.UnicodeText, "From a page");
        harness.Clipboard.Put(data);
        harness.Board.Perform(BoardCommand.Paste);
        var card = Assert.Single(harness.Board.Document.Items);
        Assert.Equal("heading", Blocks(harness, card.Id)[0]["type"]?.StringValue);
        Assert.Empty(harness.Cards.Html);
    });

    [Fact]
    public void APicturePastedBecomesACardHoldingIt() => Sta.Run(() =>
    {
        var harness = new BoardHarness(Bare);
        var data = new DataObject();
        data.SetData("PNG", new MemoryStream([0x89, 0x50, 0x4E, 0x47]));
        harness.Clipboard.Put(data);
        // A screenshot on the clipboard is something a board takes.
        Assert.True(harness.Board.CanPerform(BoardCommand.Paste));
        harness.Board.Perform(BoardCommand.Paste);
        var card = Assert.Single(harness.Board.Document.Items);
        Assert.Equal("image", Blocks(harness, card.Id)[0]["type"]?.StringValue);
        Assert.Single(harness.Cards.Stored);
    });

    [Fact]
    public void PasteIsOfferedForWhatABoardTakes() => Sta.Run(() =>
    {
        var harness = new BoardHarness(Bare);
        Assert.False(harness.Board.CanPerform(BoardCommand.Paste));
        const string Shape = """{"type":"doc","content":[{"type":"boardShape","attrs":{"id":"s","x":0,"y":0,"width":50,"height":50,"shape":"rectangle","color":"blue"}}]}""";
        (string Format, object Held)[] taken =
        [
            (DataFormats.UnicodeText, "words"), (DataFormats.Html, "<p>words</p>"), ("PNG", new MemoryStream([0x89, 0x50, 0x4E, 0x47])),
            (WhiteboardController.ClipboardFormat, Shape),
        ];
        foreach (var (format, held) in taken)
        {
            harness.Clipboard.Put(new DataObject(format, held));
            Assert.True(harness.Board.CanPerform(BoardCommand.Paste), format);
            Assert.True(ApplicationCommands.Paste.CanExecute(null, harness.Board.Surface), format);
        }
        harness.Clipboard.Put(new DataObject("com.example.unknown", new byte[] { 1, 2, 3 }));
        Assert.False(harness.Board.CanPerform(BoardCommand.Paste));
        harness.Clipboard.Put(null);
        Assert.False(harness.Board.CanPerform(BoardCommand.Paste));
        // Words that are only spaces make no card.
        harness.Clipboard.Put(new DataObject(DataFormats.UnicodeText, "  \r\n "));
        harness.Board.Perform(BoardCommand.Paste);
        Assert.Empty(harness.Board.Document.Items);
    });
}
