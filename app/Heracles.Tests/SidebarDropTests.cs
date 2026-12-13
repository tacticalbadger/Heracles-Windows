using Heracles.Model;
using Heracles.Sidebar;

namespace Heracles.Tests;

/// <summary>
/// Where a note dragged in the sidebar lands. The Mac's rules
/// (<c>SidebarRowsTests</c> there, for <c>SidebarDrop</c>), over the rows as
/// this sidebar lists them.
/// </summary>
public sealed class SidebarDropTests
{
    private static Note Note(
        string id, NoteKind kind = NoteKind.Page, string? parent = null, long at = 0,
        bool favorited = false, bool archived = false, bool trashed = false) =>
        new(
            Id: id, Kind: kind, ParentId: parent, Title: id, Icon: null, Position: at,
            Favorited: favorited, Archived: archived, Trashed: trashed,
            CreatedAt: "2026-01-01T00:00:00.000Z", UpdatedAt: "2026-01-01T00:00:00.000Z");

    // Favorites
    //   trip
    // work (notebook)
    //   plans (section)
    //     trip
    //     budget
    //   chores (to-do list)
    //   issues (the GitHub board)
    //   ideas
    // home (notebook)
    //   garden
    // Archive
    //   old
    // Trash
    //   scrap
    private static readonly Note[] Notes =
    [
        Note("work", NoteKind.Notebook, at: 0),
        Note("plans", NoteKind.Section, parent: "work", at: 0),
        Note("trip", parent: "plans", at: 0, favorited: true),
        Note("budget", parent: "plans", at: 1),
        Note("chores", NoteKind.TodoList, parent: "work", at: 1),
        Note("issues", NoteKind.GithubBoard, parent: "work", at: 2),
        Note("ideas", parent: "work", at: 3),
        Note("home", NoteKind.Notebook, at: 1),
        Note("garden", parent: "home", at: 0),
        Note("old", parent: "work", archived: true),
        Note("scrap", parent: "work", trashed: true),
    ];

    private static readonly Library Sample = new(Notes);

    private static IReadOnlyList<SidebarRow> Rows(params string[] collapsed) => SidebarRows.For(Sample, new HashSet<string>(collapsed));

    private static Note The(string id) => Sample.Note(id)!;

    /// <summary>"parent/before" for where a note lands, "-" where it has none, null where it may not go.</summary>
    private static string? Land(string dragged, string key, DropZone zone, params string[] collapsed)
    {
        var rows = Rows(collapsed);
        var over = rows.ToList().FindIndex(row => row.Key == key);
        Assert.True(over >= 0, $"no row {key}");
        var landing = SidebarDrop.Landing(The(dragged), rows, over, zone, Sample);
        return landing is null ? null : $"{landing.ParentId ?? "-"}/{landing.BeforeId ?? "-"}";
    }

    /// <summary>Where notes that are not in the library yet, files being imported, would land: as <see cref="Land"/> says it.</summary>
    private static string? LandNew(string key, DropZone zone, params string[] collapsed)
    {
        var rows = Rows(collapsed);
        var over = rows.ToList().FindIndex(row => row.Key == key);
        Assert.True(over >= 0, $"no row {key}");
        var landing = SidebarDrop.LandingOfNew(rows, over, zone, Sample);
        return landing is null ? null : $"{landing.ParentId ?? "-"}/{landing.BeforeId ?? "-"}";
    }

    [Fact]
    public void NewNotesLandWhereANoteWould()
    {
        // On a row that holds notes: inside it, at the end. Between two rows: at the line.
        Assert.Equal("plans/-", LandNew("note:plans", DropZone.On));
        Assert.Equal("garden/-", LandNew("note:garden", DropZone.On));
        Assert.Equal("home/-", LandNew("notebook:home", DropZone.On));
        Assert.Equal("plans/budget", LandNew("note:budget", DropZone.Above));
        Assert.Equal("plans/budget", LandNew("note:trip", DropZone.Below));
        Assert.Equal("plans/-", LandNew("note:budget", DropZone.Below));
        // Under an open row: inside it, first.
        Assert.Equal("plans/trip", LandNew("note:plans", DropZone.Below));
        // On a to-do list: beside it, after it.
        Assert.Equal("work/issues", LandNew("note:chores", DropZone.On));
        Assert.Equal("work/ideas", LandNew("note:issues", DropZone.Below));
        // Nothing of what a note that is there may not do applies: a new
        // note is under nothing, and is nowhere yet to be let go beside.
        Assert.Equal("plans/trip", LandNew("note:trip", DropZone.Above));
    }

    [Fact]
    public void NewNotesDoNotLandOnAHeadingOrOutsideTheTree()
    {
        var rows = Rows();
        foreach (var row in rows.Where(row => !(row.Key.StartsWith("note:") || row.Key.StartsWith("notebook:"))))
        {
            var over = rows.ToList().IndexOf(row);
            Assert.All(new[] { DropZone.Above, DropZone.On, DropZone.Below }, zone => Assert.Null(SidebarDrop.LandingOfNew(rows, over, zone, Sample)));
        }
        // Favorites, archive and trash each have a row that is not of the tree.
        Assert.Contains(rows, row => row.Key == "favorite:trip");
        Assert.Contains(rows, row => row.Key == "archived:old");
        Assert.Contains(rows, row => row.Key == "trashed:scrap");
        Assert.Null(SidebarDrop.LandingOfNew(rows, -1, DropZone.On, Sample));
        Assert.Null(SidebarDrop.LandingOfNew(rows, rows.Count, DropZone.On, Sample));
    }

    [Fact]
    public void AWhiteboardAndAPdfHoldNoNotes()
    {
        Assert.False(NoteKind.Whiteboard.HoldsNotes());
        Assert.False(NoteKind.Pdf.HoldsNotes());
        Assert.False(NoteKind.TodoList.HoldsNotes());
        Assert.True(NoteKind.Page.HoldsNotes() && NoteKind.Section.HoldsNotes() && NoteKind.Notebook.HoldsNotes());
        // So neither has a middle to be dropped on, and a note let go on one lands beside it.
        Note[] notes = [Note("book", NoteKind.Notebook), Note("board", NoteKind.Whiteboard, parent: "book", at: 0), Note("file", NoteKind.Pdf, parent: "book", at: 1), Note("page", parent: "book", at: 2)];
        var library = new Library(notes);
        var rows = SidebarRows.For(library, new HashSet<string>());
        var over = rows.ToList().FindIndex(row => row.Key == "note:board");
        var landing = SidebarDrop.Landing(library.Note("page")!, rows, over, DropZone.On, library);
        Assert.Equal(("book", "file"), (landing?.ParentId, landing?.BeforeId));
    }

    [Fact]
    public void LetGoBetweenTwoRowsItGoesThere()
    {
        // Above a row: before it, among its own.
        Assert.Equal("plans/budget", Land("ideas", "note:budget", DropZone.Above));
        Assert.Equal("plans/trip", Land("ideas", "note:trip", DropZone.Above));
        // Below a row: before the one after it, or at the end.
        Assert.Equal("plans/budget", Land("ideas", "note:trip", DropZone.Below));
        Assert.Equal("plans/-", Land("ideas", "note:budget", DropZone.Below));
        Assert.Equal("home/-", Land("ideas", "note:garden", DropZone.Below));
    }

    [Fact]
    public void LetGoOnANotebookASectionOrAPageItGoesInsideAtTheEnd()
    {
        Assert.Equal("plans/-", Land("ideas", "note:plans", DropZone.On));
        Assert.Equal("home/-", Land("ideas", "notebook:home", DropZone.On));
        Assert.Equal("garden/-", Land("ideas", "note:garden", DropZone.On));
        // And it is shown on that row, which then opens.
        var rows = Rows();
        var landing = SidebarDrop.Landing(The("ideas"), rows, rows.ToList().FindIndex(row => row.Key == "note:plans"), DropZone.On, Sample);
        Assert.Equal("note:plans", landing!.OnKey);
        Assert.Equal(-1, landing.LineAt);
    }

    [Fact]
    public void UnderAnOpenRowItGoesInsideFirst()
    {
        Assert.Equal("plans/trip", Land("ideas", "note:plans", DropZone.Below));
        Assert.Equal("work/plans", Land("garden", "notebook:work", DropZone.Below));
        // A row that is folded shows nothing under it: after it, among its own.
        Assert.Equal("work/chores", Land("garden", "note:plans", DropZone.Below, "plans"));
    }

    [Fact]
    public void NothingGoesInsideAToDoListOrTheGitHubBoard()
    {
        // They show a board, not what is under them: a note lands beside one, after it.
        Assert.Equal("work/issues", Land("garden", "note:chores", DropZone.On));
        Assert.Equal("work/issues", Land("garden", "note:chores", DropZone.Below));
        Assert.Equal("work/chores", Land("garden", "note:chores", DropZone.Above));
        Assert.Equal("work/ideas", Land("garden", "note:issues", DropZone.On));
        // They have no middle to be dropped on.
        Assert.Equal(DropZone.Above, SidebarDrop.ZoneAt(10, 30, holdsNotes: false));
        Assert.Equal(DropZone.Below, SidebarDrop.ZoneAt(20, 30, holdsNotes: false));
        Assert.Equal(DropZone.Above, SidebarDrop.ZoneAt(5, 30, holdsNotes: true));
        Assert.Equal(DropZone.On, SidebarDrop.ZoneAt(15, 30, holdsNotes: true));
        Assert.Equal(DropZone.Below, SidebarDrop.ZoneAt(27, 30, holdsNotes: true));
        // But they are picked up and moved like any other note.
        Assert.Equal("home/garden", Land("chores", "note:garden", DropZone.Above));
        Assert.Equal("home/-", Land("issues", "notebook:home", DropZone.On));
    }

    [Fact]
    public void NothingGoesInsideItselfOrInsideWhatIsUnderIt()
    {
        Assert.Null(Land("plans", "note:plans", DropZone.On));
        Assert.Null(Land("plans", "note:trip", DropZone.On));
        Assert.Null(Land("plans", "note:trip", DropZone.Above));
        Assert.Null(Land("plans", "note:budget", DropZone.Below));
        // Beside itself it may be let go: it stays where it is.
        Assert.Equal("work/chores", Land("plans", "note:plans", DropZone.Above));
        Assert.Equal("plans/budget", Land("trip", "note:trip", DropZone.Above));
        Assert.Equal("plans/budget", Land("trip", "note:trip", DropZone.Below));
        Assert.Equal("plans/-", Land("budget", "note:budget", DropZone.Below));
    }

    [Fact]
    public void ANoteLetGoAboveANotebooksHeadingGoesToTheEndOfTheOneAbove()
    {
        Assert.Equal("work/-", Land("garden", "notebook:home", DropZone.Above));
        // Above the first notebook there is none: into that one.
        Assert.Equal("work/-", Land("garden", "notebook:work", DropZone.Above));
    }

    [Fact]
    public void ANotebookMovesAmongTheNotebooksAndNowhereElse()
    {
        // Above another's heading: before it. Anywhere else in it: after it.
        Assert.Equal("-/work", Land("home", "notebook:work", DropZone.Above));
        Assert.Equal("-/-", Land("work", "notebook:home", DropZone.On));
        Assert.Equal("-/-", Land("work", "note:garden", DropZone.Below));
        Assert.Equal("-/-", Land("work", "notebook:home", DropZone.Below));
        // Held over itself, or over anything in itself, it stays.
        Assert.Null(Land("work", "notebook:work", DropZone.On));
        Assert.Null(Land("work", "note:trip", DropZone.Above));
        Assert.Null(Land("home", "note:garden", DropZone.On));
        // After the notebook before it is where it already is.
        Assert.Equal("-/-", Land("home", "note:ideas", DropZone.Below));
        Assert.Equal("-/home", Land("work", "notebook:home", DropZone.Above));
    }

    [Fact]
    public void FavoritesArchiveAndTrashTakeNoDrops()
    {
        Assert.Null(Land("ideas", SidebarRows.Favorites, DropZone.On));
        Assert.Null(Land("ideas", "favorite:trip", DropZone.Above));
        Assert.Null(Land("ideas", SidebarRows.Archive, DropZone.On));
        Assert.Null(Land("ideas", "archived:old", DropZone.Below));
        Assert.Null(Land("ideas", SidebarRows.Trash, DropZone.Above));
        Assert.Null(Land("ideas", "trashed:scrap", DropZone.On));
        Assert.Null(Land("work", "archived:old", DropZone.On));
    }

    [Fact]
    public void WhatIsArchivedOrInTheTrashIsNotDraggedOut()
    {
        Assert.Null(Land("old", "note:plans", DropZone.On));
        Assert.Null(Land("scrap", "notebook:home", DropZone.On));
        // Nor picked up in the first place, and a heading that is no notebook is not either.
        var rows = Rows();
        SidebarRow Row(string key) => rows.First(row => row.Key == key);
        Assert.Null(SidebarDrop.Dragged(Row("archived:old")));
        Assert.Null(SidebarDrop.Dragged(Row("trashed:scrap")));
        Assert.Null(SidebarDrop.Dragged(Row(SidebarRows.Favorites)));
        // A row under Favorites moves the note itself; a notebook goes by its heading.
        Assert.Equal("trip", SidebarDrop.Dragged(Row("favorite:trip"))?.Id);
        Assert.Equal("trip", SidebarDrop.Dragged(Row("note:trip"))?.Id);
        Assert.Equal("work", SidebarDrop.Dragged(Row("notebook:work"))?.Id);
    }

    [Fact]
    public void TheLineIsDrawnWhereTheNoteWillBe()
    {
        var rows = Rows();
        int At(string key) => rows.ToList().FindIndex(row => row.Key == key);
        SidebarLanding Landing(string dragged, string key, DropZone zone) => SidebarDrop.Landing(The(dragged), rows, At(key), zone, Sample)!;

        // Above a row: over that row, at its depth.
        var above = Landing("ideas", "note:budget", DropZone.Above);
        Assert.Equal((At("note:budget"), 2), (above.LineAt, above.LineDepth));
        Assert.Null(above.OnKey);
        // After a row with rows under it: past all of them.
        var after = Landing("garden", "note:plans", DropZone.Above);
        Assert.Equal(At("note:plans"), after.LineAt);
        var afterOpen = SidebarDrop.Landing(The("garden"), Rows("plans"), Rows("plans").ToList().FindIndex(row => row.Key == "note:plans"), DropZone.Below, Sample)!;
        Assert.Equal(Rows("plans").ToList().FindIndex(row => row.Key == "note:chores"), afterOpen.LineAt);
        // A notebook's line is at the heading it goes before, or after the last notebook's rows.
        var notebook = Landing("home", "notebook:work", DropZone.Above);
        Assert.Equal((At("notebook:work"), 0), (notebook.LineAt, notebook.LineDepth));
        var last = Landing("work", "notebook:home", DropZone.On);
        Assert.Equal(At(SidebarRows.Archive), last.LineAt);
    }

    [Fact]
    public void ARowOutsideTheListTakesNothing()
    {
        Assert.Null(SidebarDrop.Landing(The("ideas"), Rows(), -1, DropZone.On, Sample));
        Assert.Null(SidebarDrop.Landing(The("ideas"), Rows(), 999, DropZone.On, Sample));
    }
}
