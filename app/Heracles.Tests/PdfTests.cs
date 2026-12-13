using System.Text;
using System.Windows;
using Heracles.Model;
using Heracles.Pdf;
using Heracles.Workspaces;

namespace Heracles.Tests;

/// <summary>
/// Reading PDFs: the Mac's PDFReadingTests.swift, over this app's reader.
/// The PDFs are made here.
/// </summary>
public sealed class PdfReadingTests : IDisposable
{
    private readonly PdfSamples files = new();

    public void Dispose() => files.Dispose();

    [Fact]
    public void EveryPagesTextIsReadALineToALine()
    {
        var reading = PdfReader.Read(files.Write());
        Assert.NotNull(reading);
        Assert.Equal(PdfSamples.Pages.Select(lines => string.Join("\n", lines)), reading.Pages);
        Assert.True(reading.Copyable);
        Assert.False(reading.Locked);
    }

    [Fact]
    public void AFileThatIsNoPdfIsNotRead()
    {
        var notOne = files.Path_("notes.pdf");
        File.WriteAllText(notOne, "not a PDF at all");
        Assert.Null(PdfReader.Read(notOne));
        Assert.Null(PdfReader.Read(files.Path_("missing.pdf")));
    }

    [Fact]
    public void ALockedPdfGivesNoText()
    {
        var reading = PdfReader.Read(files.Write("Locked.pdf", password: "harbour"));
        Assert.NotNull(reading);
        Assert.True(reading.Locked);
        Assert.Empty(reading.Pages);
        Assert.False(reading.Copyable);
    }

    [Fact]
    public void APdfThatForbidsCopyingIsReadAndSaysSo()
    {
        var reading = PdfReader.Read(files.Write("Statement.pdf", allowsCopying: false));
        Assert.NotNull(reading);
        Assert.False(reading.Locked);
        Assert.False(reading.Copyable);
        Assert.Equal([string.Join("\n", PdfSamples.Pages[0])], reading.Pages);
    }

    [Fact]
    public void TheHandMadeLockIsARealOne()
    {
        // The locked sample is written by hand. With its password it opens
        // and says what the plain one says, so the lock is a lock and not
        // a broken file.
        var path = files.Write("Locked.pdf", password: "harbour");
        Assert.Null(PdfFile.Open(path, null, out var wants));
        Assert.True(wants);
        Assert.Null(PdfFile.Open(path, "wrong", out wants));
        Assert.True(wants);
        using var opened = PdfFile.Open(path, "harbour", out wants);
        Assert.NotNull(opened);
        Assert.Equal(1, opened.PageCount);
        Assert.Equal(string.Join("\n", PdfSamples.Pages[0]), opened.PageText(0));
        Assert.True(opened.AllowsCopying);
    }

    [Fact]
    public void NoMoreTextIsReadThanIsKept()
    {
        var path = files.Write();
        // The first page fills the allowance: the others are not read.
        Assert.Single(PdfReader.Read(path, textLimit: 10)!.Pages);
        // And a page gives no more than a page may.
        var cut = PdfReader.Read(path, pageLimit: 5)!;
        Assert.Equal(["Ferry", "Sunda", "Retur"], cut.Pages);
    }

    [Fact]
    public void TextIsCutToBytesAndNeverInsideALetter()
    {
        Assert.Equal("abc", PdfReader.Cut("abc", 10));
        Assert.Equal("ab", PdfReader.Cut("abc", 2));
        Assert.Equal("", PdfReader.Cut("abc", 0));
        // Two bytes to the letter: one and a half letters is one.
        Assert.Equal("é", PdfReader.Cut("éé", 3));
        // An emoji is four bytes and two units of a string, and is kept whole or not at all.
        var compass = char.ConvertFromUtf32(0x1F9ED);
        Assert.Equal("a", PdfReader.Cut("a" + compass, 4));
        Assert.Equal("a" + compass, PdfReader.Cut("a" + compass + "b", 5));
    }
}

/// <summary>One PDF, open: its pages, its text, and where on a page its words are.</summary>
public sealed class PdfFileTests : IDisposable
{
    private readonly PdfSamples files = new();

    public void Dispose() => files.Dispose();

    [Fact]
    public void ItSaysHowManyPagesItHasAndHowBigTheyAre()
    {
        using var file = PdfFile.Open(files.Write());
        Assert.NotNull(file);
        Assert.Equal(3, file.PageCount);
        Assert.Equal(new Size(612, 792), file.PageSize(0));
        Assert.Equal(default, file.PageSize(7));
        Assert.Equal(default, file.PageSize(-1));
        Assert.Equal("", file.PageText(7));
        Assert.True(file.AllowsCopying);
    }

    [Fact]
    public void AWordIsFoundWhereItIsOnThePage()
    {
        using var file = PdfFile.Open(files.Write())!;
        // "ferry" is on every page, once on the first in a capital.
        Assert.Single(file.Find(0, "ferry"));
        Assert.Single(file.Find(1, "FERRY"));
        Assert.Empty(file.Find(0, "sundays"));
        Assert.Empty(file.Find(0, ""));
        Assert.Empty(file.Find(9, "ferry"));

        var found = file.Find(2, "last ferry")[0];
        Assert.Equal("last ferry", file.Text(found.Page, found.Start, found.Count));
        var frames = file.Frames(found.Page, found.Start, found.Count);
        Assert.NotEmpty(frames);
        var page = new Rect(file.PageSize(2));
        Assert.All(frames, frame =>
        {
            Assert.True(page.Contains(frame), $"{frame} is on the page");
            Assert.True(frame.Width > 20 && frame.Height > 6, $"{frame} is the size of words");
        });
        // The third line of the page: below the first two, from the top.
        Assert.True(frames[0].Top > 96 + 22, $"{frames[0]} is under the lines above it");
        // And the letter under the middle of it is one of its own.
        var middle = new Point(frames[0].Left + frames[0].Width / 2, frames[0].Top + frames[0].Height / 2);
        var letter = file.LetterAt(2, middle);
        Assert.InRange(letter, found.Start, found.Start + found.Count - 1);
        // Out in the margin there is none.
        Assert.True(file.LetterAt(2, new Point(600, 780)) < 0);
    }

    [Fact]
    public void APageIsDrawn()
    {
        using var file = PdfFile.Open(files.Write())!;
        var picture = file.Render(0, 2);
        Assert.NotNull(picture);
        Assert.Equal(1224, picture.PixelWidth);
        Assert.Equal(1584, picture.PixelHeight);
        var pixels = new byte[picture.PixelWidth * picture.PixelHeight * 4];
        picture.CopyPixels(pixels, picture.PixelWidth * 4, 0);
        // White paper, and ink where the lines are.
        var ink = 0;
        for (var index = 0; index < pixels.Length; index += 4)
        {
            if (pixels[index] < 100 && pixels[index + 1] < 100 && pixels[index + 2] < 100) ink++;
        }
        Assert.True(ink > 500, $"{ink} dark pixels");
        Assert.Equal(255, pixels[0]);
        Assert.Null(file.Render(12, 2));
        // A picture nothing could hold is not asked of the library.
        Assert.Null(file.Render(0, 400));
    }

    [Fact]
    public void ItIsReadFromSeveralThreadsAtOnce()
    {
        // A page is drawn off to the side while the window asks where a
        // word is: the library is called by one at a time.
        using var file = PdfFile.Open(files.Write())!;
        Parallel.For(0, 24, turn =>
        {
            var page = turn % 3;
            Assert.Equal(string.Join("\n", PdfSamples.Pages[page]), file.PageText(page));
            Assert.NotNull(file.Render(page, 0.5));
            Assert.NotEmpty(file.Find(page, "ferry"));
        });
    }

    [Fact]
    public void APdfWrittenHereHoldsItsShapesAndPictures()
    {
        var path = files.Path_("made.pdf");
        using (var builder = new PdfBuilder())
        {
            builder.BeginPage(300, 200);
            builder.Shape(new System.Windows.Media.RectangleGeometry(new Rect(20, 20, 100, 60)), System.Windows.Media.Colors.Navy, null);
            builder.Text("Words", 20, 150, 12, System.Windows.Media.Colors.Black);
            Assert.True(builder.Save(path));
        }
        using var file = PdfFile.Open(path)!;
        Assert.Equal(new Size(300, 200), file.PageSize(0));
        Assert.Equal("Words", file.PageText(0));
        var picture = file.Render(0, 1)!;
        var pixels = new byte[300 * 200 * 4];
        picture.CopyPixels(pixels, 300 * 4, 0);
        // Inside the rectangle, counted from the top, it is navy. Outside, white.
        var inside = (50 * 300 + 60) * 4;
        Assert.True(pixels[inside] > 100 && pixels[inside + 1] < 40 && pixels[inside + 2] < 40, "navy where the shape is");
        var outside = (120 * 300 + 250) * 4;
        Assert.Equal(255, pixels[outside]);
    }
}

/// <summary>Looking for a word in a PDF: what to show, and when.</summary>
public sealed class PdfSearchTests
{
    private static PdfRun On(int page, int start = 0) => new(page, start, 5);

    [Fact]
    public void TheFirstPlaceFromWhereTheReaderIsShowsAsSoonAsItIsFound()
    {
        var search = new PdfSearch();
        search.Begin("ferry", fromPage: 1, goingBackwards: false);
        Assert.True(search.IsFinding);
        // A place before where the reader is: found, and not the one to show.
        Assert.Null(search.Found([On(0)]));
        Assert.Equal(On(1), search.Found([On(1), On(1, 30)]));
        Assert.Equal(1, search.Shown);
        // What is found after that changes nothing of what shows.
        Assert.Null(search.Found([On(2)]));
        Assert.Null(search.Ended());
        Assert.False(search.IsFinding);
        Assert.False(search.NotFound);
        Assert.Equal(4, search.Matches.Count);
    }

    [Fact]
    public void WithNothingFromThereToTheEndItGoesRoundToTheFirst()
    {
        var search = new PdfSearch();
        search.Begin("ferry", fromPage: 2, goingBackwards: false);
        Assert.Null(search.Found([On(0), On(1)]));
        Assert.Equal(On(0), search.Ended());
        Assert.Equal(0, search.Shown);
    }

    [Fact]
    public void GoingBackwardsShowsTheLastPlaceAtOrBeforeTheReader()
    {
        var search = new PdfSearch();
        search.Begin("ferry", fromPage: 1, goingBackwards: true);
        // Nothing shows until every page has been looked through: the last
        // place before the reader is not known until then.
        Assert.Null(search.Found([On(0), On(1), On(2)]));
        Assert.Equal(On(1), search.Ended());

        search.Begin("ferry", fromPage: 0, goingBackwards: true);
        Assert.Null(search.Found([On(1), On(2)]));
        // Nothing at or before the first page: round to the last of all.
        Assert.Equal(On(2), search.Ended());
    }

    [Fact]
    public void AWordThatIsNowhereIsSaid()
    {
        var search = new PdfSearch();
        search.Begin("zebra", 0, false);
        Assert.False(search.NotFound);
        Assert.Null(search.Ended());
        Assert.True(search.NotFound);
        Assert.Null(search.Step(false));
        Assert.True(search.NotFound);
        // Typing clears what the last search said.
        search.Typed();
        Assert.False(search.NotFound);
    }

    [Fact]
    public void AskingAgainStepsThroughWhatWasFoundAndGoesRound()
    {
        var search = new PdfSearch();
        search.Begin("ferry", 0, false);
        search.Found([On(0), On(1), On(2)]);
        search.Ended();
        Assert.Equal(0, search.Shown);
        Assert.Equal(On(1), search.Step(false));
        Assert.Equal(On(2), search.Step(false));
        Assert.Equal(On(0), search.Step(false));
        Assert.Equal(On(2), search.Step(true));
        Assert.Equal(On(1), search.Step(true));
    }

    [Fact]
    public void WhileStillLookingThereIsNowhereToStepPastTheLastFound()
    {
        var search = new PdfSearch();
        search.Begin("ferry", 0, false);
        // Asked again before anything is found: nothing to show, and nothing said.
        Assert.Null(search.Step(false));
        Assert.False(search.NotFound);
        Assert.Equal(On(0), search.Found([On(0)]));
        Assert.Null(search.Step(false));
        Assert.Equal(0, search.Shown);
        search.Found([On(1)]);
        Assert.Equal(On(1), search.Step(false));
    }

    [Fact]
    public void WhatIsToldAfterTheSearchWasForgottenIsNotTaken()
    {
        var search = new PdfSearch();
        search.Begin("ferry", 0, false);
        search.Forget();
        Assert.Null(search.Found([On(0)]));
        Assert.Null(search.Ended());
        Assert.Empty(search.Matches);
        Assert.False(search.NotFound);
        Assert.Null(search.Word);
    }
}

/// <summary>
/// PDFs coming into a window's library, against a real core in a throwaway
/// folder: the Mac's PDFImportTests.swift.
/// </summary>
public sealed class PdfImportTests : IDisposable
{
    private readonly TestLibrary library = new();
    private readonly PdfSamples files = new();
    private readonly AppModel model;
    private readonly Workspace workspace;

    public PdfImportTests()
    {
        model = new AppModel(library.Store);
        // What the app does off to the side is done here and now.
        workspace = new Workspace(model) { Offload = work => Task.FromResult(work()) };
    }

    public void Dispose()
    {
        model.Dispose();
        library.Dispose();
        files.Dispose();
    }

    private Note Notebook => model.Library.Notebooks[0].Note;

    /// <summary>The titles of a note's children, in order.</summary>
    private string[] Children(string parentId) =>
        [.. library.Store.ListNotes().Where(note => note.ParentId == parentId).OrderBy(note => note.Position).Select(note => note.Title)];

    private async Task<Note> Imported(string name = "Ferry timetable.pdf", string? password = null, bool allowsCopying = true)
    {
        var imported = await workspace.ImportPdfs([files.Write(name, password, allowsCopying)]);
        return Assert.Single(imported);
    }

    [Fact]
    public async Task APdfIsImportedAsANoteOfItsOwnKindAndOpened()
    {
        var note = await Imported();
        Assert.Equal("Ferry timetable", note.Title);
        Assert.Equal(NoteKind.Pdf, note.Kind);
        Assert.Equal(Notebook.Id, note.ParentId);
        Assert.Equal(note.Id, workspace.Tree.ActiveNoteId);
        // The window's copy of the library has it already.
        Assert.Equal(NoteKind.Pdf, model.Library.Note(note.Id)?.Kind);
        Assert.Null(model.LastError);
        Assert.Empty(model.Importing);
        var file = library.Store.NoteFile(note.Id);
        Assert.NotNull(file);
        Assert.True(file.Copyable && file.HasText);
    }

    [Fact]
    public async Task TheFileIsKeptWholeAndComesBackOutAsItWas()
    {
        var source = files.Write();
        var note = Assert.Single(await workspace.ImportPdfs([source]));
        var kept = library.Store.NoteFile(note.Id)!;
        Assert.Equal(File.ReadAllBytes(source), File.ReadAllBytes(kept.Path!));

        var copy = files.Path_("copy.pdf");
        Assert.True(workspace.ExportActivePdf(copy));
        Assert.Equal(File.ReadAllBytes(source), File.ReadAllBytes(copy));

        // A page is not a PDF to export.
        Assert.NotNull(workspace.CreateNote(NoteKind.Page));
        Assert.False(workspace.ExportActivePdf(files.Path_("page.pdf")));
        Assert.False(File.Exists(files.Path_("page.pdf")));
    }

    [Fact]
    public async Task SearchFindsItByItsWords()
    {
        var note = await Imported();
        Assert.Equal([note.Id], model.Search("midday").Select(hit => hit.Note.Id));
        Assert.Equal([NoteKind.Pdf], workspace.SwitcherResults("sundays").Select(found => found.Kind));
    }

    [Fact]
    public async Task ImportFilesTakesPdfsToo()
    {
        Assert.Contains("pdf", Transfer.ImportExtensions);
        Assert.True(Transfer.IsPdf("Tides.PDF") && Transfer.IsImportable("Tides.PDF"));
        var returned = workspace.ImportFiles([files.Write("Tides.PDF")]);
        // A PDF comes in off to the side, after the call returns.
        Assert.Empty(returned);
        await workspace.ImportsFinished();
        Assert.Equal(["Tides"], Children(Notebook.Id));
        Assert.Equal(NoteKind.Pdf, model.Library.Note(workspace.Tree.ActiveNoteId!)?.Kind);
    }

    [Fact]
    public async Task APdfAndACsvDroppedTogetherBothLandAndTheOnesThatCannotAreNamed()
    {
        var section = model.CreateNote(NoteKind.Section, Notebook.Id, "Papers")!;
        foreach (var title in (string[])["Alpha", "Beta"]) Assert.NotNull(model.CreateNote(NoteKind.Page, section.Id, title));
        var beta = library.Store.ListNotes().Single(note => note.Title == "Beta");
        var good = files.Write("good.pdf");
        var kit = files.Path_("kit.csv");
        File.WriteAllText(kit, "Item,Qty\nLantern,2\n");
        var bad = files.Path_("bad.pdf");
        File.WriteAllText(bad, "not a PDF at all");
        var missing = files.Path_("missing.csv");

        workspace.ImportFiles([good, kit, bad, missing], section.Id, beta.Id);
        await workspace.ImportsFinished();

        Assert.Equal(["Alpha", "kit", "good", "Beta"], Children(section.Id));
        Assert.StartsWith("Could not import ", model.LastError);
        Assert.Contains("bad.pdf (could not be opened as a PDF)", model.LastError);
        Assert.Contains("missing.csv (", model.LastError);
        // The last to arrive is the one shown.
        Assert.Equal("good", model.Library.Note(workspace.Tree.ActiveNoteId!)?.Title);
    }

    [Fact]
    public void ACsvFileComesInAsAPageWithATable()
    {
        var kit = files.Path_("kit.csv");
        File.WriteAllText(kit, "Item,Qty\nLantern,2\nTent,1\n");
        var page = Assert.Single(workspace.ImportFiles([kit]));
        Assert.Equal(NoteKind.Page, page.Kind);
        Assert.Equal("kit", page.Title);
        var document = Heracles.Editor.EditorDocument.FromJson(model.Document(page.Id)!.Content, Heracles.Editor.BlockIds.Sequential())!;
        var table = Assert.Single(document.Blocks);
        Assert.Equal(Heracles.Editor.BlockKind.Table, table.Kind);
        Assert.Equal((3, 2), document.TableSize(table.Id));
        // Its first row is a header row, by the guess every such file gets.
        Assert.True(table.Table!.HeaderRow);
        Assert.Equal("Lantern", table.Children[1].Children[0].Text.String);
    }

    [Fact]
    public async Task ALockedPdfIsKeptWithoutText()
    {
        var note = await Imported("Locked.pdf", password: "harbour");
        Assert.Equal(NoteKind.Pdf, note.Kind);
        var file = library.Store.NoteFile(note.Id)!;
        Assert.False(file.HasText);
        // The file is kept all the same.
        Assert.NotNull(file.Path);
        Assert.Empty(model.Search("midday"));
        Assert.Null(model.LastError);
    }

    [Fact]
    public async Task APdfThatForbidsCopyingIsFoundByItsWordsAndSaysSo()
    {
        var note = await Imported("Statement.pdf", allowsCopying: false);
        var file = library.Store.NoteFile(note.Id)!;
        Assert.True(!file.Copyable && file.HasText);
        Assert.Single(model.Search("midday"));
    }

    [Fact]
    public async Task WhileAPdfComesInTheSidebarSaysSo()
    {
        var ellipsis = ((char)0x2026).ToString();
        Assert.Null(AppModel.ImportingLabel([]));
        Assert.Equal("Importing a.pdf" + ellipsis, AppModel.ImportingLabel(["a.pdf"]));
        Assert.Equal("Importing 3 PDFs" + ellipsis, AppModel.ImportingLabel(["a.pdf", "b.pdf", "c.pdf"]));

        // Named from the moment it is asked for, and not once it is in.
        var waiting = new TaskCompletionSource<(Note?, string?)>();
        Func<(Note?, string?)>? held = null;
        workspace.Offload = work =>
        {
            held = work;
            return waiting.Task;
        };
        workspace.ImportFiles([files.Write("Tides.pdf")]);
        Assert.Equal(["Tides.pdf"], model.Importing);
        waiting.SetResult(held!());
        await workspace.ImportsFinished();
        Assert.Empty(model.Importing);
    }

    [Fact]
    public async Task ANewNoteGoesBesideAPdfNotInsideIt()
    {
        var pdf = await Imported();
        Assert.Equal(pdf.Id, workspace.Tree.ActiveNoteId);
        var page = workspace.CreateNote(NoteKind.Page)!;
        Assert.Equal(pdf.ParentId, page.ParentId);
    }

    [Fact]
    public async Task ALinkToAPdfOpensIt()
    {
        var pdf = await Imported();
        Assert.NotNull(workspace.CreateNote(NoteKind.Page));
        Assert.NotEqual(pdf.Id, workspace.Tree.ActiveNoteId);
        workspace.Follow(new AppLink(pdf.Id, null));
        Assert.Equal(pdf.Id, workspace.Tree.ActiveNoteId);
    }

    // Its commands

    [Fact]
    public async Task APageIsMadeOfTheOpenPdfAndOpened()
    {
        var pdf = await Imported();
        Assert.NotNull(model.CreateNote(NoteKind.Page, Notebook.Id, "After"));
        var made = workspace.MakePageOfActivePdf();
        Assert.NotNull(made);
        Assert.Equal("Ferry timetable (text)", made.Title);
        Assert.Equal(NoteKind.Page, made.Kind);
        Assert.Equal(made.Id, workspace.Tree.ActiveNoteId);
        Assert.Equal(["Ferry timetable", "Ferry timetable (text)", "After"], Children(Notebook.Id));
        Assert.Contains("Midday 12:15", model.Document(made.Id)!.Content);
        // The PDF is as it was.
        Assert.Equal(NoteKind.Pdf, model.Library.Note(pdf.Id)?.Kind);
        Assert.Null(model.LastError);
    }

    [Fact]
    public async Task TheCommandIsOnlyThereForAPdfWithTextThatMayBeCopied()
    {
        // With nothing open.
        Assert.False(workspace.CanMakePageOfActivePdf);
        var page = workspace.CreateNote(NoteKind.Page)!;
        Assert.Equal(page.Id, workspace.Tree.ActiveNoteId);
        // A page is no PDF.
        Assert.False(workspace.CanMakePageOfActivePdf);
        Assert.Null(workspace.MakePageOfActivePdf());

        var pdf = await Imported();
        Assert.True(workspace.CanMakePageOfActivePdf);
        await Imported("Locked.pdf", password: "harbour");
        // A locked PDF has no text.
        Assert.False(workspace.CanMakePageOfActivePdf);
        await Imported("Statement.pdf", allowsCopying: false);
        // And one that forbids copying is not copied.
        Assert.False(workspace.CanMakePageOfActivePdf);

        workspace.Open(pdf.Id);
        Assert.True(workspace.CanMakePageOfActivePdf);
        model.Trash(pdf.Id);
        Assert.True(workspace.ActiveNote?.Trashed);
        // Nor is one in the trash.
        Assert.False(workspace.CanMakePageOfActivePdf);
    }

    [Fact]
    public async Task APdfThatForbidsCopyingIsNotExportedAsMarkdown()
    {
        // With nothing open.
        Assert.False(workspace.CanExportMarkdown);
        Assert.NotNull(workspace.CreateNote(NoteKind.Page));
        Assert.True(workspace.CanExportMarkdown);
        await Imported();
        // Its text may be copied, so it may be written out.
        Assert.True(workspace.CanExportMarkdown);
        await Imported("Statement.pdf", allowsCopying: false);
        Assert.False(workspace.CanExportMarkdown);
        Assert.False(workspace.ExportActiveNote(files.Path_("Statement.md")));
        Assert.Equal("this PDF does not allow its text to be copied", model.LastError);
    }

    [Fact]
    public async Task FindInPdfAsksThePaneWithTheKeyboard()
    {
        var asked = 0;
        workspace.PdfFindRequested += () => asked++;
        workspace.FindInPdf();
        // Nothing to find in with no PDF open.
        Assert.Equal(0, asked);
        await Imported();
        workspace.FindInPdf();
        Assert.Equal(1, asked);
    }

    [Fact]
    public async Task ThePlaceInAPdfIsForgottenWhenItsNoteIsGone()
    {
        var pdf = await Imported();
        workspace.PdfPlaces[pdf.Id] = new PdfPlace(2, 1.5);
        workspace.LibraryChanged();
        // Kept while the note is there.
        Assert.Equal(new PdfPlace(2, 1.5), workspace.PdfPlaces[pdf.Id]);
        model.Delete(pdf.Id);
        workspace.LibraryChanged();
        Assert.Empty(workspace.PdfPlaces);
        // And the pane lets go of it.
        Assert.Null(workspace.Tree.ActiveNoteId);
    }

    [Fact]
    public async Task TheFileLeavesTheLibraryWithTheLastNoteThatShowsIt()
    {
        var pdf = await Imported();
        var kept = library.Store.NoteFile(pdf.Id)!.Path!;
        var copy = model.Duplicate(pdf.Id)!;
        Assert.Equal(NoteKind.Pdf, copy.Kind);
        model.Delete(pdf.Id);
        // A duplicate shows the same file, which stays while it does.
        Assert.True(File.Exists(kept));
        model.Delete(copy.Id);
        Assert.False(File.Exists(kept));
    }

    [Fact]
    public async Task APdfImportedIntoAParentThatIsGoneIsNamedAndNothingIsKept()
    {
        var imported = await workspace.ImportPdfs([files.Write()], "no such note");
        Assert.Empty(imported);
        Assert.Contains("Ferry timetable.pdf (", model.LastError);
        Assert.Empty(model.Importing);
    }
}
