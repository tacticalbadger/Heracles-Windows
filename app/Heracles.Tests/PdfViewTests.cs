using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Heracles.Model;
using Heracles.Pdf;
using Heracles.Tests.Editor;
using Heracles.Workspaces;

namespace Heracles.Tests;

/// <summary>Where a PDF's pages lie at a zoom, which is arithmetic.</summary>
public sealed class PdfLayoutTests
{
    private static readonly Size Letter = new(612, 792);

    [Fact]
    public void PagesLieOneUnderAnotherInTheMiddle()
    {
        var layout = new PdfLayout([Letter, Letter, new Size(306, 396)], 0.75, 1000);
        Assert.Equal(3, layout.PageCount);
        // 612 points at three quarters of true size: 612 of the screen's units.
        Assert.Equal(new Rect(194, PdfLayout.Margin, 612, 792), layout.Frame(0));
        Assert.Equal(layout.Frame(0).Bottom + PdfLayout.Gap, layout.Frame(1).Top);
        // A narrower page stands in the middle too.
        Assert.Equal(new Size(306, 396), layout.Frame(2).Size);
        Assert.Equal((1000 - 306) / 2.0, layout.Frame(2).Left);
        Assert.Equal(1000, layout.Extent.Width);
        Assert.Equal(layout.Frame(2).Bottom + PdfLayout.Margin, layout.Extent.Height);
        Assert.True(layout.Frame(3).IsEmpty);
        Assert.True(layout.Frame(-1).IsEmpty);
    }

    [Fact]
    public void PagesWiderThanTheRoomMakeItWider()
    {
        var layout = new PdfLayout([Letter], 2, 600);
        Assert.Equal(1632 + PdfLayout.Margin * 2, layout.Extent.Width);
        Assert.Equal(PdfLayout.Margin, layout.Frame(0).Left);
    }

    [Fact]
    public void TheZoomIsHeldBetweenATenthAndEightTimes()
    {
        Assert.Equal(PdfLayout.Least, new PdfLayout([Letter], 0.0001, 600).Scale);
        Assert.Equal(PdfLayout.Most, new PdfLayout([Letter], 500, 600).Scale);
        Assert.Equal(1, new PdfLayout([Letter], double.NaN, 600).Scale);
    }

    [Fact]
    public void FittedToTheWidthTheWidestPageFillsTheRoom()
    {
        var scale = PdfLayout.FitWidth([Letter, new Size(306, 396)], 848);
        var layout = new PdfLayout([Letter, new Size(306, 396)], scale, 848);
        Assert.Equal(848 - PdfLayout.Margin * 2, layout.Frame(0).Width);
        Assert.Equal(848, layout.Extent.Width);
        // With no pages, or no room, it is true size.
        Assert.Equal(1, PdfLayout.FitWidth([], 800));
        Assert.Equal(1, PdfLayout.FitWidth([Letter], 10));
    }

    [Fact]
    public void AHeightNamesThePageDrawnThere()
    {
        var layout = new PdfLayout([Letter, Letter, Letter], 0.75, 800);
        Assert.Equal(0, layout.PageAt(-50));
        Assert.Equal(0, layout.PageAt(layout.Frame(0).Top + 5));
        Assert.Equal(1, layout.PageAt(layout.Frame(1).Top));
        // Between two pages it is the one above.
        Assert.Equal(1, layout.PageAt(layout.Frame(1).Bottom + 3));
        Assert.Equal(2, layout.PageAt(100_000));
        Assert.Equal(-1, new PdfLayout([], 1, 800).PageAt(10));

        Assert.Equal((0, 1), layout.PagesBetween(0, layout.Frame(1).Top + 10));
        // What begins in the gap under a page begins with the next page.
        Assert.Equal((1, 1), layout.PagesBetween(layout.Frame(0).Bottom + 2, layout.Frame(1).Top + 10));
        Assert.Equal((0, -1), new PdfLayout([], 1, 800).PagesBetween(0, 100));
    }

    [Fact]
    public void APlaceAmongThePagesIsAPlaceOnAPageAndBack()
    {
        var layout = new PdfLayout([Letter, Letter], 1.5, 1400);
        var frame = layout.Frame(1);
        var onPage = layout.OnPage(1, new Point(frame.Left + 200, frame.Top + 100));
        Assert.Equal(100, onPage.X, 3);
        Assert.Equal(50, onPage.Y, 3);
        var shown = layout.Shown(1, new Rect(100, 50, 30, 10));
        Assert.Equal(new Rect(frame.Left + 200, frame.Top + 100, 60, 20), shown);
    }
}

/// <summary>
/// A PDF in a pane: the Mac's PDFPaneTests.swift and PDFBarTests.swift, for
/// the view as it is here, laid out in no window.
/// </summary>
public sealed class PdfViewTests : IDisposable
{
    private readonly TestLibrary library = new();
    private readonly PdfSamples files = new();
    private readonly AppModel model;
    private readonly Workspace workspace;

    public PdfViewTests()
    {
        model = new AppModel(library.Store);
        workspace = new Workspace(model) { Offload = work => Task.FromResult(work()) };
    }

    public void Dispose()
    {
        model.Dispose();
        library.Dispose();
        files.Dispose();
    }

    private Note Imported(string name = "Ferry timetable.pdf", string? password = null, bool allowsCopying = true)
    {
        var (note, refusal) = Workspace.ImportPdf(files.Write(name, password, allowsCopying), null, library.Store);
        Assert.Null(refusal);
        model.ReloadLibrary();
        workspace.Open(note!.Id);
        return note;
    }

    /// <summary>The pane for a note, laid out 800 by 600, drawing and finding there and then.</summary>
    private PdfNoteView Pane(Note note, List<string>? opened = null)
    {
        var pane = new PdfNoteView(model, workspace, workspace.Tree.FocusedLeafId, note) { FindsAtOnce = true };
        pane.Pages.DrawsAtOnce = true;
        if (opened is not null) pane.Pages.OpenAddress = opened.Add;
        Views.Layout(pane, 800, 600);
        return pane;
    }

    private static void Settle(PdfNoteView pane)
    {
        pane.UpdateLayout();
        Views.Pump();
        pane.UpdateLayout();
    }

    [Fact]
    public void ItShowsThePdfsPages() => Sta.Run(() =>
    {
        var pane = Pane(Imported());
        Assert.Equal(3, pane.Pages.PageCount);
        Assert.Equal(0, pane.Pages.PageIndex);
        Assert.False(pane.IsLocked);
        Assert.False(pane.IsMissing);
        // As wide as its pane to begin with.
        Assert.True(pane.Pages.FitsWidth);
        Assert.Equal(new PdfPlace(0, null), pane.Pages.Place);
        Assert.Equal("1", pane.PageBox.Text);
        Assert.Equal("of 3", pane.PageCountLabel.Text);
        var frame = pane.Pages.Layout.Frame(0);
        Assert.True(frame.Width > 600 && frame.Width <= 800, $"the first page is {frame.Width} wide in a pane of 800");
        pane.Close();
    });

    [Fact]
    public void TheThumbnailsAreHiddenUntilAskedFor() => Sta.Run(() =>
    {
        var pane = Pane(Imported());
        Assert.NotEqual(Visibility.Visible, pane.Thumbnails.Visibility);
        var wide = pane.Pages.ActualWidth;
        pane.ThumbnailsShown = true;
        Settle(pane);
        Assert.Equal(Visibility.Visible, pane.Thumbnails.Visibility);
        Assert.Equal(3, pane.Thumbnails.Items.Count);
        Assert.True(pane.Pages.ActualWidth < wide, "the pages give the thumbnails their room");
        // The one for the page being read is the one marked, and choosing another goes there.
        Assert.Equal(0, pane.Thumbnails.SelectedIndex);
        pane.Thumbnails.SelectedIndex = 2;
        Assert.Equal(2, pane.Pages.PageIndex);
        pane.ThumbnailsShown = false;
        Settle(pane);
        Assert.NotEqual(Visibility.Visible, pane.Thumbnails.Visibility);
        pane.Close();
    });

    [Fact]
    public void ATypedPageNumberGoesThere() => Sta.Run(() =>
    {
        var pane = Pane(Imported());
        pane.PageBox.Text = "3";
        Assert.Equal(2, pane.Pages.PageIndex);
        Assert.True(pane.Pages.VerticalOffset > 0);
        pane.PageBox.Text = " 2 ";
        Assert.Equal(1, pane.Pages.PageIndex);
        // The field then says the page, as a number.
        Assert.Equal("2", pane.PageBox.Text);
        Assert.Equal(new PdfPlace(1, null), workspace.PdfPlaces[workspace.ActiveNote!.Id]);
        pane.Close();
    });

    [Fact]
    public void APageNumberThatMakesNoSenseIsClampedOrLeft() => Sta.Run(() =>
    {
        var pane = Pane(Imported());
        pane.Pages.GoToPage("99");
        Assert.Equal(2, pane.Pages.PageIndex);
        pane.Pages.GoToPage("0");
        Assert.Equal(0, pane.Pages.PageIndex);
        pane.Pages.GoToPage("2");
        foreach (var nonsense in (string[])["", "two", "2.5", "1e3", "٢"])
        {
            pane.Pages.GoToPage(nonsense);
            Assert.True(pane.Pages.PageIndex == 1, nonsense);
        }
        // The smallest number there is has nothing one less than it.
        pane.Pages.GoToPage(long.MinValue.ToString());
        Assert.Equal(0, pane.Pages.PageIndex);
        pane.Pages.GoToPage(long.MaxValue.ToString());
        Assert.Equal(2, pane.Pages.PageIndex);
        pane.Pages.GoToPage("-4");
        Assert.Equal(0, pane.Pages.PageIndex);
        pane.Close();
    });

    [Fact]
    public void ZoomingStepsAndFitComesBack() => Sta.Run(() =>
    {
        var pane = Pane(Imported());
        var fitted = pane.Pages.Scale;
        pane.Pages.ZoomIn();
        Assert.True(pane.Pages.Scale > fitted);
        Assert.False(pane.Pages.FitsWidth);
        Assert.Equal(pane.Pages.Scale, pane.Pages.Place.Scale);
        pane.Pages.ZoomOut();
        pane.Pages.ZoomOut();
        Assert.True(pane.Pages.Scale < fitted);
        pane.Pages.FitWidth();
        Assert.True(pane.Pages.FitsWidth);
        Assert.Null(pane.Pages.Place.Scale);
        Assert.Equal(fitted, pane.Pages.Scale, 3);
        for (var turn = 0; turn < 40; turn++) pane.Pages.ZoomIn();
        Assert.Equal(PdfLayout.Most, pane.Pages.Scale);
        for (var turn = 0; turn < 80; turn++) pane.Pages.ZoomOut();
        Assert.Equal(PdfLayout.Least, pane.Pages.Scale);
        pane.Close();
    });

    [Fact]
    public void ZoomingKeepsThePageBeingRead() => Sta.Run(() =>
    {
        var pane = Pane(Imported());
        pane.Pages.GoToPage(2);
        Settle(pane);
        pane.Pages.ZoomIn();
        Settle(pane);
        Assert.Equal(2, pane.Pages.PageIndex);
        pane.Pages.ZoomOut();
        pane.Pages.ZoomOut();
        Settle(pane);
        Assert.Equal(2, pane.Pages.PageIndex);
        pane.Close();
    });

    private static int FindNext(PdfNoteView pane, bool backwards = false)
    {
        pane.Find(backwards);
        return pane.Pages.PageIndex;
    }

    [Fact]
    public void FindGoesToTheNextAndRoundAgain() => Sta.Run(() =>
    {
        var pane = Pane(Imported());
        pane.FindText = "ferry";
        // One on each page, then round to the first.
        Assert.Equal([0, 1, 2, 0], new[] { FindNext(pane), FindNext(pane), FindNext(pane), FindNext(pane) });
        Assert.False(pane.Search.NotFound);
        Assert.Equal(3, pane.Search.Matches.Count);
        // What is marked is the word, where it is.
        var marked = pane.Pages.Canvas.Found!.Value;
        Assert.Equal("ferry", pane.Pages.File!.Text(marked.Page, marked.Start, marked.Count), ignoreCase: true);
        // And back round the other way.
        Assert.Equal(2, FindNext(pane, backwards: true));
        Assert.Equal(1, FindNext(pane, backwards: true));
        pane.Close();
    });

    [Fact]
    public void FindStartsFromWhereTheReaderIs() => Sta.Run(() =>
    {
        var pane = Pane(Imported());
        pane.Pages.GoToPage(1);
        pane.FindText = "FERRY";
        // The first place it is at or after the page being read.
        Assert.Equal(1, FindNext(pane));
        Assert.Equal(2, FindNext(pane));
        Assert.Equal(0, FindNext(pane));
        Assert.False(pane.Search.NotFound);
        pane.Close();
    });

    [Fact]
    public void TheFirstSearchBackwardsGoesToTheOneBefore() => Sta.Run(() =>
    {
        var pane = Pane(Imported());
        pane.Pages.GoToPage(1);
        pane.FindText = "ferry";
        // The last place it is at or before the page being read.
        Assert.Equal(1, FindNext(pane, backwards: true));
        Assert.Equal(0, FindNext(pane, backwards: true));
        Assert.Equal(2, FindNext(pane, backwards: true));
        pane.Close();
    });

    [Fact]
    public void AWordThatIsNowhereTurnsTheFieldRed() => Sta.Run(() =>
    {
        var pane = Pane(Imported());
        pane.Pages.GoToPage(1);
        pane.FindText = "zebra";
        pane.Find();
        Assert.True(pane.Search.NotFound);
        Assert.Same(Brushes.Red, pane.FindBox.Foreground);
        // And the reader stays where they were.
        Assert.Equal(1, pane.Pages.PageIndex);
        pane.Find();
        Assert.True(pane.Search.NotFound && !pane.Search.IsFinding);
        // Typing again clears it.
        pane.FindText = "zebr";
        Assert.False(pane.Search.NotFound);
        Assert.NotSame(Brushes.Red, pane.FindBox.Foreground);
        pane.Close();
    });

    [Fact]
    public void FindWithNothingTypedDoesNothing() => Sta.Run(() =>
    {
        var pane = Pane(Imported());
        pane.Pages.GoToPage(1);
        foreach (var nothing in (string[])["", "   "])
        {
            pane.FindText = nothing;
            pane.Find();
            Assert.False(pane.Search.NotFound);
            Assert.False(pane.Search.IsFinding);
            Assert.Equal(1, pane.Pages.PageIndex);
        }
        pane.Close();
    });

    [Fact]
    public void ANewWordIsLookedForInPlaceOfTheOld() => Sta.Run(() =>
    {
        var pane = Pane(Imported());
        pane.FindText = "ferry";
        pane.Find();
        pane.FindText = "sundays";
        pane.Find();
        var marked = pane.Pages.Canvas.Found!.Value;
        Assert.Equal("Sundays", pane.Pages.File!.Text(marked.Page, marked.Start, marked.Count));
        Assert.Equal(1, pane.Pages.PageIndex);
        pane.FindText = "zebra";
        pane.Find();
        Assert.True(pane.Search.NotFound);
        // Nothing is left marked of the word before.
        Assert.Null(pane.Pages.Canvas.Found);
        pane.Close();
    });

    [Fact]
    public void ALockedPdfIsShownLockedAndTheBarWaits() => Sta.Run(() =>
    {
        var pane = Pane(Imported("Locked.pdf", password: "harbour"));
        Assert.True(pane.IsLocked);
        Assert.False(pane.IsMissing);
        Assert.Equal(0, pane.Pages.PageCount);
        Assert.False(pane.PageBox.IsEnabled);
        Assert.False(pane.FindBox.IsEnabled);
        Assert.False(pane.MakePageButton.IsEnabled);
        pane.Pages.GoToPage("2");
        pane.Find();
        Assert.Equal(0, pane.Pages.PageIndex);
        Assert.False(pane.Search.NotFound);

        Assert.False(pane.Unlock("not it"));
        Assert.True(pane.IsLocked);
        Assert.True(pane.Unlock("harbour"));
        Assert.False(pane.IsLocked);
        Assert.Equal(1, pane.Pages.PageCount);
        Assert.True(pane.FindBox.IsEnabled);
        // Read here, and still not in the library: what is behind the lock stays behind it.
        Assert.False(library.Store.NoteFile(workspace.ActiveNote!.Id)!.HasText);
        Assert.False(pane.MakePageButton.IsEnabled);
        Assert.Empty(model.Search("midday"));
        pane.FindText = "midday";
        pane.Find();
        Assert.False(pane.Search.NotFound);
        pane.Close();
    });

    [Fact]
    public void AFileThatIsGoneIsSaid() => Sta.Run(() =>
    {
        var note = Imported();
        File.Delete(library.Store.NoteFile(note.Id)!.Path!);
        var pane = Pane(note);
        Assert.True(pane.IsMissing);
        Assert.False(pane.IsLocked);
        Assert.Equal(0, pane.Pages.PageCount);
        Assert.False(pane.PageBox.IsEnabled);
        pane.Pages.ZoomIn();
        pane.Find();
        Assert.False(pane.Search.NotFound);
        pane.Close();
    });

    [Fact]
    public void OnlyWebAndMailLinksAreOpened() => Sta.Run(() =>
    {
        var opened = new List<string>();
        var pane = Pane(Imported(), opened);
        string[] addresses =
        [
            "https://example.com/ferries", "http://example.com", "mailto:harbour@example.com", "file:///C:/Windows/System32/calc.exe",
            "javascript:alert(1)", "heracles://note/abc", "ms-settings:privacy", "not an address",
        ];
        foreach (var address in addresses) pane.Pages.Follow(new PdfLink(address, null));
        Assert.Equal(["https://example.com/ferries", "http://example.com", "mailto:harbour@example.com"], opened);
        // A link to a page of the PDF goes there, and one that leads nowhere does nothing.
        pane.Pages.Follow(new PdfLink(null, 2));
        Assert.Equal(2, pane.Pages.PageIndex);
        pane.Pages.Follow(new PdfLink(null, null));
        Assert.Equal(2, pane.Pages.PageIndex);
        pane.Close();
    });

    [Fact]
    public void ThePlaceIsKeptAndPutBack() => Sta.Run(() =>
    {
        var note = Imported();
        var pane = Pane(note);
        pane.Pages.ZoomIn();
        pane.Pages.GoToPage(2);
        var place = pane.Pages.Place;
        Assert.Equal(2, place.PageIndex);
        Assert.NotNull(place.Scale);
        // Whoever keeps the place was told.
        Assert.Equal(place, workspace.PdfPlaces[note.Id]);
        pane.Close();

        // Another pane on the same PDF, later, opens where the reader was.
        var other = Pane(note);
        Assert.Equal(2, other.Pages.PageIndex);
        Assert.Equal(place.Scale, other.Pages.Scale);
        Assert.False(other.Pages.FitsWidth);
        Assert.Equal("3", other.PageBox.Text);
        other.Close();

        workspace.PdfPlaces.Clear();
        var fresh = Pane(note);
        Assert.Equal(0, fresh.Pages.PageIndex);
        Assert.True(fresh.Pages.FitsWidth);
        fresh.Close();
    });

    [Fact]
    public void WordsAreSelectedByDraggingAndCopiedOnlyWhereThePdfAllows() => Sta.Run(() =>
    {
        var pane = Pane(Imported());
        var pages = pane.Pages;
        var file = pages.File!;
        var first = file.Find(0, "Morning")[0];
        var last = file.Find(0, "12:15")[0];
        static Point Middle(Rect frame) => new(frame.Left + frame.Width / 2, frame.Top + frame.Height / 2);
        var from = pages.Layout.Shown(0, file.Frames(0, first.Start, 1)[0]);
        var to = pages.Layout.Shown(0, file.Frames(0, last.Start + last.Count - 1, 1)[0]);
        pages.Canvas.Press(Middle(from));
        pages.Canvas.Drag(Middle(to));
        pages.Canvas.Release();
        Assert.Equal("Morning 07:40\r\nMidday 12:15", pages.Canvas.SelectedText);
        Assert.True(pages.Canvas.CanCopy);
        // A click elsewhere lets it go.
        pages.Canvas.Press(new Point(5, 5));
        pages.Canvas.Release();
        Assert.Equal("", pages.Canvas.SelectedText);
        // Twice on a word selects the word.
        pages.Canvas.Press(Middle(from), clicks: 2);
        pages.Canvas.Release();
        Assert.Equal("Morning", pages.Canvas.SelectedText);
        pages.Canvas.SelectAll();
        Assert.StartsWith("Ferry timetable", pages.Canvas.SelectedText);
        Assert.EndsWith("waits for nobody", pages.Canvas.SelectedText);
        pane.Close();

        // A PDF that forbids copying is read here and not copied from here.
        var guarded = Pane(Imported("Statement.pdf", allowsCopying: false));
        guarded.Pages.Canvas.SelectAll();
        Assert.Contains("Midday", guarded.Pages.Canvas.SelectedText);
        Assert.False(guarded.Pages.Canvas.CanCopy);
        guarded.Close();
    });

    [Fact]
    public void ThePointerSaysWhatItIsOver() => Sta.Run(() =>
    {
        var pane = Pane(Imported());
        var pages = pane.Pages;
        var word = pages.File!.Find(0, "Ferry")[0];
        var frame = pages.Layout.Shown(0, pages.File.Frames(0, word.Start, word.Count)[0]);
        Assert.Same(System.Windows.Input.Cursors.IBeam, pages.Canvas.CursorAt(new Point(frame.Left + 4, frame.Top + frame.Height / 2)));
        Assert.Same(System.Windows.Input.Cursors.Arrow, pages.Canvas.CursorAt(new Point(2, 2)));
        pane.Close();
    });

    [Fact]
    public void ThePagesAreDrawn() => Sta.Run(() =>
    {
        var pane = Pane(Imported());
        pane.FindText = "timetable";
        pane.Find();
        Settle(pane);
        var picture = new RenderTargetBitmap(800, 600, 96, 96, PixelFormats.Pbgra32);
        picture.Render(pane);
        var pixels = new byte[800 * 600 * 4];
        picture.CopyPixels(pixels, 800 * 4, 0);
        var paper = 0;
        var ink = 0;
        var marked = 0;
        for (var index = 0; index < pixels.Length; index += 4)
        {
            var (blue, green, red) = (pixels[index], pixels[index + 1], pixels[index + 2]);
            if (blue > 245 && green > 245 && red > 245) paper++;
            else if (blue < 90 && green < 90 && red < 90 && pixels[index + 3] > 200) ink++;
            // The word that was found, washed in gold: red and green, and little blue.
            else if (red > 200 && green > 180 && blue < 170) marked++;
        }
        Assert.True(paper > 150_000, $"{paper} pixels of paper");
        Assert.True(ink > 300, $"{ink} pixels of ink");
        Assert.True(marked > 100, $"{marked} pixels marked");
        pane.Close();
    });

    [Fact]
    public void TheBarMakesAPageOfThePdfsText() => Sta.Run(() =>
    {
        var note = Imported();
        var pane = Pane(note);
        Assert.True(pane.MakePageButton.IsEnabled);
        pane.MakePageButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        var made = workspace.ActiveNote!;
        Assert.Equal("Ferry timetable (text)", made.Title);
        Assert.Equal(NoteKind.Page, made.Kind);
        // In the trash it is shown, and no page is made of it.
        model.Trash(note.Id);
        pane.Update(model.Library.Note(note.Id)!);
        Assert.False(pane.MakePageButton.IsEnabled);
        Assert.Equal(3, pane.Pages.PageCount);
        pane.Close();

        var guarded = Pane(Imported("Statement.pdf", allowsCopying: false));
        Assert.False(guarded.MakePageButton.IsEnabled);
        guarded.Close();
    });

    [Fact]
    public void FindInPdfPutsTheKeyboardInThePaneThatHasIt() => Sta.Run(() =>
    {
        var pane = Pane(Imported());
        // With no window the keyboard goes nowhere, but the pane must not mind being asked.
        workspace.FindInPdf();
        pane.Close();
        // And once it is closed it is not asked again.
        workspace.FindInPdf();
    });

    [Fact]
    public void AWordIsFoundOnAPageFarDownALongPdf()
    {
        // Six hundred pages, with one word on the three hundredth and nowhere else.
        var path = files.Path_("long.pdf");
        Assert.True(PdfBuilder.WriteSample(path, Enumerable.Range(1, 600).Select(page => (string[])[$"Page {page}", page == 300 ? "the harbourmaster" : "nothing here"])));
        Sta.Run(() =>
        {
            var (note, refusal) = Workspace.ImportPdf(path, null, library.Store);
            Assert.Null(refusal);
            model.ReloadLibrary();
            workspace.Open(note!.Id);
            var pane = Pane(note);
            Assert.Equal(600, pane.Pages.PageCount);
            pane.FindText = "harbourmaster";
            pane.Find();
            Assert.Equal(299, pane.Pages.PageIndex);
            Assert.False(pane.Search.NotFound);
            Assert.Equal("300", pane.PageBox.Text);
            pane.Close();
        });
    }
}
