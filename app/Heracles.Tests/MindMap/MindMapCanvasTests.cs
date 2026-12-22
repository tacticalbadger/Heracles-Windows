using System.Windows;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using Heracles.Editor;
using Heracles.MindMap;
using Heracles.Pdf;
using Heracles.Sidebar;
using Heracles.Tests.Editor;
using Heracles.Whiteboard;

namespace Heracles.Tests.MindMap;

/// <summary>
/// What the mouse does on a map, what a topic is given by the commands,
/// the menu opened with a slash, a topic's note, the outline, a branch
/// alone and Find, the clipboard, what is dropped on a map, and a map
/// written out. The Mac's MindMapPointerTests, MindMapCommandTests,
/// MindMapMenuTests, MindMapNoteSheetTests, MindMapViewsTests,
/// MindMapOutsideTests and MindMapExportTests, the part of each that says
/// what the map does.
/// </summary>
public sealed class MindMapCanvasTests : IDisposable
{
    private readonly string folder = Path.Combine(Path.GetTempPath(), "heracles-map-tests-" + Guid.NewGuid().ToString("N"));

    public MindMapCanvasTests() => Directory.CreateDirectory(folder);

    public void Dispose()
    {
        try { Directory.Delete(folder, recursive: true); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    private static MapHarness Small() => new(MapHarness.Small);

    private static Point Middle(Rect part, Rect frame) => part.Moved(frame.Left, frame.Top).Middle();

    // The mouse

    [Fact]
    public void AClickSelectsShiftAddsAndAClickOnNothingSelectsNothing() => Sta.Run(() =>
    {
        var h = Small();
        h.Click(h.Middle("b"));
        Assert.Equal(Maps.Of("b"), h.Selected);
        h.Click(h.Middle("c"), ModifierKeys.Shift);
        Assert.Equal(Maps.Of("b", "c"), h.Selected.Order(StringComparer.Ordinal).ToArray());
        h.Click(h.Middle("b"), ModifierKeys.Shift);
        Assert.Equal(Maps.Of("c"), h.Selected);
        var bounds = h.Map.Layout.Bounds!.Value;
        h.Click(new Point(bounds.Right + 200, bounds.Bottom + 200));
        Assert.Empty(h.Selected);
    });

    [Fact]
    public void ADoubleClickTypesInATopicAndOnNothingMakesAFloatingTopic() => Sta.Run(() =>
    {
        var h = Small();
        h.DoubleClick(h.Middle("c"));
        Assert.Equal("c", h.Map.Typing);
        h.Key(Key.Escape);

        var bounds = h.Map.Layout.Bounds!.Value;
        h.DoubleClick(new Point(bounds.Right + 200, bounds.Bottom + 120));
        var made = h.Newest;
        Assert.Null(h.Topic(made).Parent);
        Assert.Equal(made, h.Map.Typing);
        h.Type("Ideas");
        h.Key(Key.Escape);
        Assert.Equal("Ideas", h.Title(made));
    });

    [Fact]
    public void ATopicDraggedOntoAnotherBecomesItsChildAndWithAltIsCopied() => Sta.Run(() =>
    {
        var h = Small();
        h.Drag(h.Middle("d"), h.Middle("c"));
        Assert.Equal(Maps.Of("d"), h.Children("c"));
        Assert.Empty(h.Children("b"));
        Assert.Equal(Maps.Of("d"), h.Selected);
        // One step: undone, it is back where it was.
        h.Map.Undo();
        Assert.Equal(Maps.Of("d"), h.Children("b"));

        h.Drag(h.Middle("d"), h.Middle("c"), ModifierKeys.Alt);
        Assert.Equal(Maps.Of("d"), h.Children("b"));
        var copy = Assert.Single(h.Children("c"));
        Assert.Equal("Ferry", h.Title(copy));
    });

    [Fact]
    public void TheCentreIsNeverDraggedAndEscapeLetsGoOfADrag() => Sta.Run(() =>
    {
        var h = Small();
        var before = h.Map.Json;
        h.Drag(h.Middle("a"), h.Middle("c"));
        Assert.Equal(before, h.Map.Json);

        h.Map.PointerDown(h.Middle("d"), ModifierKeys.None, 1);
        h.Map.PointerDragged(h.Middle("c"), ModifierKeys.None);
        Assert.True(h.Map.IsPressing);
        Assert.True(h.Map.CancelPointer());
        h.Map.PointerUp(h.Middle("c"), ModifierKeys.None);
        Assert.Equal(before, h.Map.Json);
        Assert.False(h.Map.CancelPointer());
    });

    [Fact]
    public void ADragOverNothingSelectsWhatItBoxes() => Sta.Run(() =>
    {
        var h = Small();
        var bounds = h.Map.Layout.Bounds!.Value;
        h.Drag(new Point(bounds.Left - 30, bounds.Top - 30), new Point(bounds.Right + 30, bounds.Bottom + 30));
        Assert.Equal(Maps.Of("a", "b", "c", "d"), h.Selected.Order(StringComparer.Ordinal).ToArray());
    });

    [Fact]
    public void SpaceAndADragMoveTheMap() => Sta.Run(() =>
    {
        var h = Small();
        var origin = h.Map.Viewport.Origin;
        h.Map.IsSpaceDown = true;
        h.Drag(new Point(0, 0), new Point(60, 40));
        h.Map.IsSpaceDown = false;
        Assert.NotEqual(origin, h.Map.Viewport.Origin);
        Assert.Empty(h.Selected);
    });

    [Fact]
    public void AClickOnACheckboxTicksItAndOnALinksSignOpensIt() => Sta.Run(() =>
    {
        var h = new MapHarness(Maps.Example);
        var box = h.Map.BoxOf("c")!;
        Assert.NotNull(box.Checkbox);
        h.Click(Middle(box.Checkbox!.Value, h.Frame("c")));
        Assert.Equal(MapCheck.Todo, h.Topic("c").Check);
        h.Click(Middle(h.Map.BoxOf("c")!.Checkbox!.Value, h.Frame("c")));
        Assert.Equal(MapCheck.Done, h.Topic("c").Check);

        Assert.NotNull(box.LinkSign);
        h.Click(Middle(h.Map.BoxOf("c")!.LinkSign!.Value, h.Frame("c")));
        Assert.Equal(("https://example.com/car", false), Assert.Single(h.Opened));
        h.Click(Middle(h.Map.BoxOf("c")!.LinkSign!.Value, h.Frame("c")), ModifierKeys.Control);
        Assert.Equal(("https://example.com/car", true), h.Opened[^1]);
    });

    // What lies between topics

    [Fact]
    public void ARelationshipIsDrawnWithThePointerOrJoinsTwoSelected() => Sta.Run(() =>
    {
        var h = Small();
        h.Map.Select(["b"]);
        h.Map.Perform(MapCommandKind.Relationship);
        Assert.True(h.Map.IsDrawingRelationship);
        h.Drag(h.Middle("b"), h.Middle("c"));
        var drawn = Assert.Single(h.Map.Document.Relations);
        Assert.Equal(("b", "c"), (drawn.From, drawn.To));
        Assert.False(h.Map.IsDrawingRelationship);
        Assert.Equal(Maps.Of(drawn.Id), h.Selected);

        var other = Small();
        other.Map.Select(["c", "d"]);
        other.Map.Perform(MapCommandKind.Relationship);
        var joined = Assert.Single(other.Map.Document.Relations);
        Assert.Equal(Maps.Of("c", "d"), Maps.Of(joined.From, joined.To).Order(StringComparer.Ordinal).ToArray());
        // Deleted as anything selected is.
        other.Map.Select([joined.Id]);
        other.Key(Key.Delete);
        Assert.Empty(other.Map.Document.Relations);
    });

    [Fact]
    public void ABoundaryAndASummaryAreMadeOfWhatIsSelected() => Sta.Run(() =>
    {
        var h = Small();
        h.Map.Select(["b", "c"]);
        Assert.True(h.Map.CanPerform(MapCommandKind.Boundary));
        h.Map.Perform(MapCommandKind.Boundary);
        var boundary = Assert.Single(h.Map.Document.Boundaries);
        Assert.Equal(Maps.Of("b", "c"), boundary.Topics.AsEnumerable().Order(StringComparer.Ordinal).ToArray());
        Assert.Contains(boundary.Id, h.Map.Layout.Boundaries.Keys);

        h.Key(Key.Escape);
        h.Map.Select(["b", "c"]);
        h.Map.Perform(MapCommandKind.Summary);
        var summary = h.Map.Document.Topics.Values.Single(topic => topic.Summary is not null);
        Assert.Equal(Maps.Of("b", "c"), summary.Summary!.Value.AsEnumerable().Order(StringComparer.Ordinal).ToArray());
        Assert.NotEmpty(h.Map.Layout.Braces);
    });

    // What a topic carries

    [Fact]
    public void TheCommandsGiveATopicWhatItCarries() => Sta.Run(() =>
    {
        var h = Small();
        h.Map.Select(["b", "c"]);
        h.Map.Perform(MapCommandKind.Checkbox);
        Assert.Equal(MapCheck.Todo, h.Topic("b").Check);
        Assert.Equal(MapCheck.Todo, h.Topic("c").Check);
        h.Map.Perform(MapCommandKind.Checkbox);
        Assert.Null(h.Topic("b").Check);

        h.Map.Perform(MapCommand.Color(BoardColor.Red));
        Assert.Equal(BoardColor.Red, h.Topic("b").Color);
        Assert.Equal(BoardColor.Red, h.Map.Document.ColorOf("d"));
        h.Map.Perform(MapCommand.Color(null));
        Assert.Null(h.Topic("b").Color);

        h.Map.SetLabels("booked, paid");
        Assert.Equal(Maps.Of("booked", "paid"), h.Topic("b").Labels.AsEnumerable().ToArray());
        Assert.Equal(Maps.Of("booked", "paid"), h.Topic("c").Labels.AsEnumerable().ToArray());

        h.Map.Select(["c"]);
        Assert.True(h.Map.SetLink("example.com/ferry"));
        Assert.Equal("https://example.com/ferry", h.Topic("c").Href);
        Assert.True(h.Map.SetLink(""));
        Assert.Null(h.Topic("c").Href);
        // Nothing that is not a web or mail address, or a note, is kept.
        Assert.Null(MindMapController.TopicLink("javascript:alert(1)"));
        Assert.Null(MindMapController.TopicLink("file:///c:/windows/system32"));
    });

    [Fact]
    public void TheMarkerLabelAndLinkPanelsOpenBesideTheTopic() => Sta.Run(() =>
    {
        var h = Small();
        h.Map.Select(["b"]);
        h.Map.Perform(MapCommandKind.Marker);
        Assert.Single(h.Panels);
        h.Map.ClosePanel();
        h.Map.Perform(MapCommandKind.Label);
        Assert.Equal(2, h.Panels.Count);
        Assert.IsType<MapLabelField>(h.Panels[^1]);
        h.Map.ClosePanel();
        h.Map.Perform(MapCommandKind.Link);
        Assert.IsType<MapLinkField>(h.Panels[^1]);
        h.Map.ClosePanel();
        Assert.Null(h.Map.OpenPanel);
    });

    [Fact]
    public void TheShapeIsTheMapsOrABranchsAndTheLookIsTheMaps() => Sta.Run(() =>
    {
        var h = Small();
        Assert.Equal(MapStructure.Right, h.Map.CurrentShape);
        h.Map.Perform(MapCommand.Shape(MapStructure.Org));
        Assert.Equal(MapStructure.Org, h.Map.Document.StructureOf("a"));
        // Under an org chart the children stand side by side, below.
        Assert.True(h.Frame("b").Top > h.Frame("a").Bottom);

        h.Map.Select(["b"]);
        Assert.Null(h.Map.CurrentShape);
        h.Map.Perform(MapCommand.Shape(MapStructure.Tree));
        Assert.Equal(MapStructure.Tree, h.Topic("b").Structure);
        h.Map.Perform(MapCommand.Shape(null));
        Assert.Null(h.Topic("b").Structure);

        h.Map.Perform(MapCommand.Look(MapLookName.Ink));
        Assert.Equal(MapLookName.Ink, h.Map.Document.Look);
        h.Map.Undo();
        Assert.Equal(MapLookName.Classic, h.Map.Document.Look);
    });

    [Fact]
    public void EveryShapeAndEveryLookLaysOutAndDraws() => Sta.Run(() =>
    {
        var h = new MapHarness(Maps.Example);
        foreach (var shape in MapMenuItem.ShapeOrder)
        {
            h.Map.Select([]);
            h.Map.Perform(MapCommand.Shape(shape));
            foreach (var look in Enum.GetValues<MapLookName>())
            {
                h.Map.Perform(MapCommand.Look(look));
                h.Settle();
                Assert.NotNull(h.Map.PngData(scale: 0.5));
            }
            Assert.True(h.Map.Layout.Frames.ContainsKey("b"), shape.ToString());
        }
    });

    // The menu opened with a slash

    [Fact]
    public void ASlashOnTheCanvasOpensTheMenuWhichIsNarrowedAndChosenFrom() => Sta.Run(() =>
    {
        var h = Small();
        h.Map.Select(["b"]);
        h.Type("/");
        Assert.True(h.Map.IsMenuOpen);
        Assert.Equal(MapMenuItem.All.Count, h.Map.MenuView.Items.Count);
        h.Type("che");
        Assert.Equal("Checkbox", h.Map.MenuView.Items[0].Title);
        Assert.True(h.Key(Key.Enter));
        Assert.False(h.Map.IsMenuOpen);
        Assert.Equal(MapCheck.Todo, h.Topic("b").Check);
        Assert.Equal("Friday", h.Title("b"));

        h.Type("/");
        h.Type("zzz");
        Assert.Empty(h.Map.MenuView.Items);
        Assert.True(h.Key(Key.Escape));
        Assert.False(h.Map.IsMenuOpen);
        Assert.Equal(Maps.Of("b"), h.Selected);
    });

    [Fact]
    public void ASlashInATitleOpensTheMenuAndWhatWasTypedToFindGoes() => Sta.Run(() =>
    {
        var h = Small();
        h.Map.Select(["b"]);
        // Where the editor would open it: at the start, or after a space.
        h.Type("x");
        h.Type("/");
        Assert.False(h.Map.IsMenuOpen);
        h.Type(" /");
        Assert.True(h.Map.IsMenuOpen);
        h.Type("red");
        Assert.Equal("Red", h.Map.MenuView.Items[0].Title);
        h.Key(Key.Enter);
        Assert.False(h.Map.IsMenuOpen);
        Assert.Equal(BoardColor.Red, h.Topic("b").Color);
        Assert.Equal("x/", h.Title("b").TrimEnd());
        Assert.Equal("b", h.Map.Typing);

        // A space after the slash closes it, and the slash stays typed.
        h.Type(" /");
        Assert.True(h.Map.IsMenuOpen);
        h.Type(" ");
        Assert.False(h.Map.IsMenuOpen);
        Assert.EndsWith("/", h.Title("b").TrimEnd());
        Assert.Equal("b", h.Map.Typing);
    });

    [Fact]
    public void TheMenusItemsAreFoundByTheirOtherNames() => Sta.Run(() =>
    {
        var found = MapMenuItem.Matching("todo", MapMenuItem.All);
        Assert.Equal("Checkbox", found[0].Title);
        Assert.Equal(Maps.Of("Label\u2026", "Link\u2026"), MapMenuItem.Matching("l", MapMenuItem.All).Take(2).Select(item => item.Title).ToArray());
        Assert.Equal(7, MapMenuItem.All.Count(item => item.Command.Kind == MapCommandKind.Shape && item.Command.Structure is not null));
    });

    [Fact]
    public void TheRightClickMenuSelectsWhatItIsOnAndOffersWhatCanBeDone() => Sta.Run(() =>
    {
        var h = Small();
        var menu = h.Map.ContextMenuAt(h.Middle("c"));
        Assert.Equal(Maps.Of("c"), h.Selected);
        var titles = menu.Items.OfType<System.Windows.Controls.MenuItem>().Select(item => item.Header as string).ToList();
        Assert.Contains("Add Child", titles);
        Assert.Contains("Checkbox", titles);
        Assert.Contains("Colour", titles);
        Assert.Contains("Delete", titles);

        var bounds = h.Map.Layout.Bounds!.Value;
        var onNothing = h.Map.ContextMenuAt(new Point(bounds.Right + 200, bounds.Bottom + 200));
        var offered = onNothing.Items.OfType<System.Windows.Controls.MenuItem>().Select(item => item.Header as string).ToList();
        Assert.Equal(Maps.Of("Add Floating Topic Here", "Paste", "Look"), offered.ToArray());
    });

    // A topic's note

    [Fact]
    public void ANoteIsTypedWithThePagesEditorAndKeptWhenItCloses() => Sta.Run(() =>
    {
        var h = Small();
        h.Map.Select(["c"]);
        h.Map.Perform(MapCommandKind.Note);
        var sheet = h.Map.NoteSheet;
        Assert.NotNull(sheet);
        Assert.Equal("c", sheet.TopicId);
        h.Settle();
        var note = new EditorHarness(sheet.Editor);
        note.Type("Bring cash");
        h.Settle();
        // It is in the map as it is typed.
        Assert.Contains("Bring cash", h.Map.Json);
        h.Map.CloseNote();
        Assert.Null(h.Map.NoteSheet);
        Assert.False(h.Topic("c").Note.IsEmpty);
        Assert.NotNull(h.Map.BoxOf("c")!.NoteSign);

        // A note opened and left empty leaves nothing behind.
        h.Map.Select(["b"]);
        h.Map.Perform(MapCommandKind.Note);
        Assert.NotNull(h.Map.NoteSheet);
        h.Map.CloseNote();
        Assert.True(h.Topic("b").Note.IsEmpty);
    });

    [Fact]
    public void ANotesSignOpensAndClosesIt() => Sta.Run(() =>
    {
        var h = new MapHarness(Maps.Example);
        var sign = Middle(h.Map.BoxOf("b")!.NoteSign!.Value, h.Frame("b"));
        h.Click(sign);
        Assert.Equal("b", h.Map.NoteSheet?.TopicId);
        h.Click(sign);
        Assert.Null(h.Map.NoteSheet);
    });

    // The outline, a branch alone, and Find

    [Fact]
    public void TheOutlineListsTheSameTopicsAndTabMovesARowIn() => Sta.Run(() =>
    {
        var h = Small();
        h.Map.Perform(MapCommand.Outline(true));
        Assert.True(h.Map.IsOutline);
        Assert.True(h.Map.Layout.IsOutline);
        Assert.False(h.Map.CanPerform(MapCommandKind.ZoomIn));
        // A row under a row, each further in than its parent.
        Assert.True(h.Frame("b").Top > h.Frame("a").Top);
        Assert.True(h.Frame("d").Top > h.Frame("b").Top);
        Assert.True(h.Frame("d").Left > h.Frame("b").Left);

        h.Map.Select(["c"]);
        Assert.True(h.Key(Key.Tab));
        Assert.Equal("b", h.Topic("c").Parent);
        Assert.True(h.Key(Key.Tab, ModifierKeys.Shift));
        Assert.Equal("a", h.Topic("c").Parent);
        h.Key(Key.Up);
        Assert.Equal(Maps.Of("d"), h.Selected);

        h.Map.Perform(MapCommand.Outline(false));
        Assert.False(h.Map.Layout.IsOutline);
        Assert.True(h.Map.CanPerform(MapCommandKind.ZoomIn));
    });

    [Fact]
    public void ABranchIsShownAloneAndTheWholeMapAgain() => Sta.Run(() =>
    {
        var h = Small();
        h.Map.Select(["b"]);
        h.Map.Perform(MapCommandKind.ShowBranchOnly);
        Assert.Equal("b", h.Map.Branch);
        Assert.Equal(Maps.Of("b", "d"), h.Map.Layout.Frames.Keys.Order(StringComparer.Ordinal).ToArray());
        Assert.Equal(Visibility.Visible, h.Map.WholeMapButton.Visibility);
        Assert.False(h.Map.LetsTopicsFloat);
        h.Map.Perform(MapCommandKind.ShowWholeMap);
        Assert.Null(h.Map.Branch);
        Assert.Equal(4, h.Map.Layout.Frames.Count);
    });

    [Fact]
    public void FindMarksWhatMatchesAndGoesFromOneToTheNext() => Sta.Run(() =>
    {
        var h = Small();
        h.Map.Perform(MapCommandKind.Find);
        Assert.True(h.Map.IsFinding);
        h.Map.FindField.Text = "f";
        h.Settle();
        Assert.Equal(Maps.Of("b", "d"), h.Map.Found.Order(StringComparer.Ordinal).ToArray());
        h.Map.FindNext();
        var first = Assert.Single(h.Selected);
        h.Map.FindNext();
        Assert.NotEqual(first, Assert.Single(h.Selected));
        Assert.Equal("2 of 2", h.Map.FoundCount);
        h.Map.FindField.Text = "zebra";
        h.Settle();
        Assert.Empty(h.Map.Found);
        Assert.Equal("No matches", h.Map.FoundCount);
        h.Map.EndFinding();
        Assert.False(h.Map.IsFinding);
    });

    [Fact]
    public void FindLooksInFoldedBranchesAndUnfoldsToShowWhatItFound() => Sta.Run(() =>
    {
        var h = Small();
        h.Map.Change(map => map.SetFolded(["b"], true));
        h.Map.Perform(MapCommandKind.Find);
        h.Map.FindField.Text = "ferry";
        h.Settle();
        Assert.Equal(Maps.Of("d"), h.Map.Found.ToArray());
        h.Map.FindNext();
        Assert.True(h.Map.Layout.Frames.ContainsKey("d"));
        Assert.Equal(Maps.Of("d"), h.Selected);
    });

    // Zoom

    [Fact]
    public void TheZoomCommandsZoomAndFitShowsTheWholeMap() => Sta.Run(() =>
    {
        var h = Small();
        h.Map.Perform(MapCommandKind.ActualSize);
        Assert.Equal(1, h.Map.Zoom, 3);
        h.Map.Perform(MapCommandKind.ZoomIn);
        Assert.Equal(1.25, h.Map.Zoom, 3);
        h.Map.Perform(MapCommandKind.ZoomOut);
        h.Map.Perform(MapCommandKind.ZoomOut);
        Assert.Equal(0.8, h.Map.Zoom, 3);
        h.Map.Perform(MapCommandKind.ZoomToFit);
        var bounds = h.Map.Layout.Bounds!.Value;
        var visible = h.Map.VisibleMap;
        Assert.True(visible.Contains(bounds), $"{visible} holds {bounds}");
    });

    // The clipboard

    [Fact]
    public void CopyPutsTopicsOnTheClipboardThreeWaysAndPasteMakesChildrenOfThem() => Sta.Run(() =>
    {
        var h = Small();
        h.Map.Select(["b"]);
        h.Map.Perform(MapCommandKind.Copy);
        Assert.Equal("Friday\r\n\tFerry", h.Clipboard.Text(DataFormats.UnicodeText));
        Assert.NotNull(h.Clipboard.Text(MindMapController.ClipboardFormat));
        Assert.Contains("Friday", h.Clipboard.Text(BlockEditorController.ClipboardFormat));

        h.Map.Select(["c"]);
        Assert.True(h.Map.CanPerform(MapCommandKind.Paste));
        h.Map.Perform(MapCommandKind.Paste);
        var pasted = Assert.Single(h.Children("c"));
        Assert.Equal("Friday", h.Title(pasted));
        Assert.Equal("Ferry", h.Title(Assert.Single(h.Children(pasted))));
        Assert.Equal(Maps.Of(pasted), h.Selected);
        // One step.
        h.Map.Undo();
        Assert.Empty(h.Children("c"));
    });

    [Fact]
    public void CutTakesTheTopicsAndPasteWithNothingSelectedFloatsThem() => Sta.Run(() =>
    {
        var h = Small();
        h.Map.Select(["b"]);
        h.Map.Perform(MapCommandKind.Cut);
        Assert.False(h.Has("b"));
        Assert.False(h.Has("d"));
        h.Map.Select([]);
        h.Map.Perform(MapCommandKind.Paste);
        var first = Assert.Single(h.Selected);
        Assert.Null(h.Topic(first).Parent);
        Assert.Equal("Friday", h.Title(first));
        // The next paste of the same copy lands a little further on.
        h.Map.Select([]);
        h.Map.Perform(MapCommandKind.Paste);
        var second = Assert.Single(h.Selected);
        Assert.Equal(h.Topic(first).Position!.Value + new Vector(16, 16), h.Topic(second).Position!.Value);
    });

    [Fact]
    public void TextFromElsewhereIsPastedAsTopicsByItsIndents() => Sta.Run(() =>
    {
        var h = Small();
        var data = new DataObject();
        data.SetData(DataFormats.UnicodeText, "Pack\r\n\tSocks\r\n\tMap\r\nGo");
        h.Clipboard.Put(data);
        h.Map.Select(["c"]);
        h.Map.Perform(MapCommandKind.Paste);
        var made = h.Children("c");
        Assert.Equal(Maps.Of("Pack", "Go"), made.Select(h.Title).ToArray());
        Assert.Equal(Maps.Of("Socks", "Map"), h.Children(made[0]).Select(h.Title).ToArray());

        // Blank text makes nothing.
        var blank = new DataObject();
        blank.SetData(DataFormats.UnicodeText, "  \r\n ");
        h.Clipboard.Put(blank);
        var before = h.Map.Json;
        h.Map.Perform(MapCommandKind.Paste);
        Assert.Equal(before, h.Map.Json);
    });

    [Fact]
    public void ALongPasteIsCutToTheLinesThatAreRead() => Sta.Run(() =>
    {
        var text = string.Join("\n", Enumerable.Range(0, MindMapController.LongestPastedText + 50).Select(line => "t" + line));
        var kept = MindMapController.FirstLines(text);
        Assert.Equal(MindMapController.LongestPastedText, kept.Split('\n').Length);
        Assert.Equal("a\r\nb", MindMapController.FirstLines("a\r\nb"));
    });

    [Fact]
    public void DuplicatePutsACopyAfterTheTopicAndLeavesTheClipboardAlone() => Sta.Run(() =>
    {
        var h = Small();
        h.Map.Select(["b"]);
        h.Map.Perform(MapCommandKind.Duplicate);
        var children = h.Children("a");
        Assert.Equal(3, children.Length);
        Assert.Equal("b", children[0]);
        Assert.Equal("c", children[2]);
        Assert.Equal("Friday", h.Title(children[1]));
        Assert.Equal("Ferry", h.Title(Assert.Single(h.Children(children[1]))));
        Assert.Equal(Maps.Of(children[1]), h.Selected);
        Assert.Null(h.Clipboard.Read());
    });

    [Fact]
    public void ATitlesTextIsPastedOnOneLineInItsOwnType() => Sta.Run(() =>
    {
        var h = Small();
        var data = new DataObject();
        data.SetData(DataFormats.UnicodeText, "two\r\nlines");
        h.Clipboard.Put(data);
        h.Map.Select(["b"]);
        h.Key(Key.Enter, ModifierKeys.Control);
        h.Map.TextBox.PasteRequested!();
        h.Settle();
        Assert.Equal("Fridaytwo lines", h.Title("b"));
        Assert.Equal(Maps.Of("b", "c"), h.Children("a"));
    });

    // What is dropped on a map

    [Fact]
    public void ANoteDraggedFromTheSidebarBecomesATopicThatStandsForIt() => Sta.Run(() =>
    {
        var h = Small();
        h.Map.NoteId = "this-map";
        var data = new DataObject();
        data.SetData(SidebarDrop.Format, "note-1");
        Assert.Equal(DragDropEffects.Copy, h.Map.DragEffects(data));
        Assert.Equal(DragDropEffects.Copy, h.Map.DragHovers(data, h.Middle("c")));
        Assert.NotNull(h.Map.Drop);
        Assert.True(h.Map.TakeDrop(data, h.Middle("c")));
        Assert.Null(h.Map.Drop);
        var made = Assert.Single(h.Children("c"));
        Assert.Equal("heracles://note/note-1", h.Topic(made).Href);
        // It shows the note's name, and copies as it.
        Assert.Equal("Trip plan", h.Map.Measurer.ShownName(h.Topic(made))?.Name);

        // A map does not stand for itself.
        var own = new DataObject();
        own.SetData(SidebarDrop.Format, "this-map");
        Assert.Equal(DragDropEffects.None, h.Map.DragEffects(own));
        Assert.False(h.Map.TakeDrop(own, h.Middle("c")));
    });

    [Fact]
    public void APictureFileDroppedOnATopicBecomesItsPicture() => Sta.Run(() =>
    {
        var h = Small();
        var file = Path.Combine(folder, "ferry.png");
        var bitmap = new RenderTargetBitmap(8, 6, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using (var stream = File.Create(file)) encoder.Save(stream);
        var data = new DataObject();
        data.SetData(DataFormats.FileDrop, new[] { file });

        Assert.Equal(DragDropEffects.Copy, h.Map.DragEffects(data));
        Assert.True(h.Map.TakeDrop(data, h.Middle("c")));
        Assert.NotNull(h.Topic("c").Image);
        Assert.Single(h.Pictures.Stored);
        Assert.Equal("image/png", h.Pictures.Stored[0].Mime);

        // On nothing, it is a topic of its own.
        var bounds = h.Map.Layout.Bounds!.Value;
        var count = h.Map.Document.Topics.Count;
        Assert.True(h.Map.TakeDrop(data, new Point(bounds.Right + 300, bounds.Bottom + 200)));
        Assert.Equal(count + 1, h.Map.Document.Topics.Count);
        Assert.NotNull(h.Topic(Assert.Single(h.Selected)).Image);

        // A file that is no picture is not taken.
        var words = Path.Combine(folder, "notes.txt");
        File.WriteAllText(words, "words");
        var other = new DataObject();
        other.SetData(DataFormats.FileDrop, new[] { words });
        Assert.Equal(DragDropEffects.None, h.Map.DragEffects(other));
    });

    // A map written out

    private PdfFile Read(byte[]? data)
    {
        Assert.NotNull(data);
        var path = Path.Combine(folder, Guid.NewGuid() + ".pdf");
        File.WriteAllBytes(path, data);
        return PdfFile.Open(path) ?? throw new InvalidOperationException("what was written is no PDF");
    }

    private static BitmapSource Picture(byte[]? data)
    {
        Assert.NotNull(data);
        return BitmapFrame.Create(new MemoryStream(data), BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
    }

    [Fact]
    public void ThePdfIsOnePageOfTheWholeMapWithItsTitlesAsText() => Sta.Run(() =>
    {
        var h = Small();
        // Whatever the pane shows: a branch alone, as an outline.
        h.Map.Select(["b"]);
        h.Map.Perform(MapCommandKind.ShowBranchOnly);
        h.Map.Perform(MapCommand.Outline(true));
        var shown = h.Map.Layout;
        using var pdf = Read(h.Map.PdfData());
        Assert.Equal(1, pdf.PageCount);
        var text = pdf.PageText(0);
        Assert.Contains("Trip", text);
        Assert.Contains("Saturday", text);
        Assert.Contains("Ferry", text);
        // And the pane is as it was.
        Assert.Same(shown, h.Map.Layout);
        Assert.True(h.Map.IsOutline);
        Assert.Equal("b", h.Map.Branch);

        var whole = h.Map.MakeLayout(null, null).Layout.Bounds!.Value;
        var page = pdf.PageSize(0);
        Assert.True(Math.Abs(page.Width - (whole.Width + 80)) <= 2 && Math.Abs(page.Height - (whole.Height + 80)) <= 2, page.ToString());
    });

    [Fact]
    public void ThePictureIsTwoPixelsToAUnitAndNeverMoreThanTheLimit() => Sta.Run(() =>
    {
        var h = Small();
        var whole = h.Map.Layout.Bounds!.Value;
        var picture = Picture(h.Map.PngData());
        Assert.True(Math.Abs(picture.PixelWidth - (whole.Width + 80) * 2) <= 4, picture.PixelWidth.ToString());
        var small = Picture(h.Map.PngData(limit: 200));
        Assert.True(Math.Max(small.PixelWidth, small.PixelHeight) <= 200);
        // On the canvas's paper: the corner is not transparent.
        var pixel = new byte[4];
        new FormatConvertedBitmap(picture, System.Windows.Media.PixelFormats.Bgra32, null, 0).CopyPixels(new Int32Rect(1, 1, 1, 1), pixel, 4, 0);
        Assert.Equal(255, pixel[3]);
    });

    // What a screen reader, and the checks, are told

    [Fact]
    public void TheSurfaceSaysWhatIsOnTheMapAndEachTopicIsThere() => Sta.Run(() =>
    {
        var h = new MapHarness(Maps.Example);
        h.Map.Select(["b"]);
        var peer = new MapSurfacePeer(h.Map.Surface, h.Map);
        Assert.Equal("Mind map", peer.GetName());
        var status = peer.GetItemStatus();
        Assert.StartsWith("5 topics, 1 boundary, 1 relationship, 1 selected, map, classic", status);
        var topics = peer.GetChildren().OfType<MapTopicPeer>().ToList();
        Assert.Equal(h.Map.Layout.Order.Count, topics.Count);
        var friday = topics.Single(topic => topic.GetAutomationId() == "MapTopic:b");
        Assert.Equal("Friday", friday.GetName());
        Assert.Contains("selected", friday.GetItemStatus());
        Assert.Contains("note", friday.GetItemStatus());
        Assert.Contains("picture", friday.GetItemStatus());
        var car = topics.Single(topic => topic.GetAutomationId() == "MapTopic:c");
        Assert.Contains("done", car.GetItemStatus());
        Assert.Contains("link", car.GetItemStatus());
        ((System.Windows.Automation.Provider.ISelectionItemProvider)car).Select();
        Assert.Equal(Maps.Of("c"), h.Selected);
    });
}
