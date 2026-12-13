using System.Diagnostics;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Heracles.Editor;
using Heracles.Pdf;
using Heracles.Tests.Editor;
using Heracles.Whiteboard;
using Xunit.Abstractions;

namespace Heracles.Tests.Whiteboard;

/// <summary>
/// A board written out as a PDF and as a picture: the Mac's
/// WhiteboardExportTests.swift. The PDF is read back with the app's own
/// reader of PDFs.
/// </summary>
public sealed class WhiteboardExportTests : IDisposable
{
    private readonly string folder = Path.Combine(Path.GetTempPath(), "heracles-board-export-" + Guid.NewGuid());

    public WhiteboardExportTests() => Directory.CreateDirectory(folder);

    public void Dispose()
    {
        try { Directory.Delete(folder, recursive: true); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    /// <summary>A card, a shape, an arrow between them and a stroke: 600 by 300 in all.</summary>
    private static BoardHarness Board() => new(
        Things.Shape("shape", new Rect(400, 0, 200, 300)),
        MoreThings.Card("card", 0, 0, "Book the ferry at nine"),
        Things.Arrow("arrow", BoardEnd.On("card"), BoardEnd.On("shape")),
        Things.Ink("ink", [new Point(10, 200), new Point(200, 260)]));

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

    private static Color At(BitmapSource picture, int x, int y)
    {
        var pixel = new byte[4];
        new FormatConvertedBitmap(picture, PixelFormats.Bgra32, null, 0).CopyPixels(new Int32Rect(x, y, 1, 1), pixel, 4, 0);
        return Color.FromArgb(pixel[3], pixel[2], pixel[1], pixel[0]);
    }

    [Fact]
    public void ThePdfIsOnePageTheSizeOfTheBoardAndAMargin() => Sta.Run(() =>
    {
        var harness = Board();
        var bounds = harness.Board.Document.Bounds(harness.Board.Layout)!.Value;
        Assert.Equal(new Size(600, 300), bounds.Size);
        using (var pdf = Read(harness.Board.PdfData()))
        {
            Assert.Equal(1, pdf.PageCount);
            var page = pdf.PageSize(0);
            Assert.True(Math.Abs(page.Width - 680) < 1 && Math.Abs(page.Height - 380) < 1, page.ToString());
        }
        // With another margin.
        using var tight = Read(harness.Board.PdfData(margin: 0));
        Assert.True(Math.Abs(tight.PageSize(0).Width - 600) < 1);
    });

    [Fact]
    public void ThePdfsTextIsText() => Sta.Run(() =>
    {
        var harness = Board();
        using var pdf = Read(harness.Board.PdfData());
        // A card's words can be selected and searched in the PDF.
        var text = pdf.PageText(0);
        Assert.Contains("Book the ferry at nine", text);
        Assert.NotEmpty(pdf.Find(0, "ferry"));
    });

    [Fact]
    public void ThePdfHasTheShapesAsTheyLook() => Sta.Run(() =>
    {
        var harness = Board();
        using var pdf = Read(harness.Board.PdfData());
        // Drawn again from the PDF, a pixel to a unit: the page's margin is
        // the paper's colour, and inside the shape is the shape's wash on it.
        var drawn = pdf.Render(0, 1);
        Assert.NotNull(drawn);
        Assert.Equal(680, drawn.PixelWidth);
        var paper = At(drawn, 4, 4);
        var inShape = At(drawn, 40 + 500, 40 + 150);
        Assert.NotEqual(paper, inShape);
        Assert.True(inShape.B > inShape.R, inShape.ToString());
        // The card is a white sheet on the paper.
        Assert.Equal(Colors.White, At(drawn, 40 + 300, 40 + 30));
        // The shape's outline, on its left edge, is its colour.
        var edge = At(drawn, 40 + 401, 40 + 150);
        Assert.True(edge.B > 200 && edge.R < 80, edge.ToString());
    });

    [Fact]
    public void ThePictureIsTwiceTheSizeAndNoMoreThanTheLimit() => Sta.Run(() =>
    {
        var harness = Board();
        var picture = Picture(harness.Board.PngData());
        Assert.Equal(1_360, picture.PixelWidth);
        Assert.Equal(760, picture.PixelHeight);
        // Something was drawn in it: it is not one flat colour.
        Assert.NotEqual(At(picture, 2, 2), At(picture, 2 * (40 + 500), 2 * (40 + 150)));
        // And the paper is the board's, not see-through.
        Assert.Equal(BoardPalette.Paper(dark: false), At(picture, 2, 2));

        // A board ten thousand wide is held to eight thousand pixels.
        var wide = new BoardHarness(Things.Shape("a", new Rect(0, 0, 100, 100)), Things.Shape("b", new Rect(9_820, 0, 100, 100)));
        var held = Picture(wide.Board.PngData());
        Assert.Equal(8_000, held.PixelWidth);
        // Its height in proportion.
        Assert.True(Math.Abs(held.PixelHeight - (int)Math.Round(8_000.0 * 180 / 10_000)) <= 1, held.PixelHeight.ToString());
    });

    [Fact]
    public void WhatIsSelectedIsNotDrawnAsSelected() => Sta.Run(() =>
    {
        var harness = Board();
        var plain = harness.Board.PngData();
        harness.Board.Select(["shape", "card"]);
        var selected = harness.Board.PngData();
        // The outline and handles of a selection are the screen's, not the board's.
        Assert.Equal(plain, selected);
        // And the selection is as it was afterwards.
        Assert.Equal(["card", "shape"], harness.Board.Selection.Order());
        Assert.Equal(Visibility.Visible, harness.Board.Surface.Overlay.Visibility);
    });

    [Fact]
    public void AnEmptyBoardExportsNothing() => Sta.Run(() =>
    {
        var harness = new BoardHarness("""{"type":"doc"}""");
        Assert.Null(harness.Board.PdfData());
        Assert.Null(harness.Board.PngData());
        Assert.False(harness.Board.CanPerform(BoardCommand.ExportPdf) || harness.Board.CanPerform(BoardCommand.ExportPng));
    });

    [Fact]
    public void TheZoomAndThePlaceDoNotChangeWhatIsExported() => Sta.Run(() =>
    {
        var harness = Board();
        var before = harness.Board.PngData();
        harness.Board.ZoomTo(2.5, null);
        harness.Board.Center(new Point(3_000, 3_000));
        Assert.Equal(before, harness.Board.PngData());
        using var pdf = Read(harness.Board.PdfData());
        Assert.True(Math.Abs(pdf.PageSize(0).Width - 680) < 1);
        // And exporting leaves the reader where they were.
        Assert.Equal(2.5, harness.Board.Zoom);
    });

    [Fact]
    public void ACardBeingTypedInIsWrittenOutWithWhatWasTyped() => Sta.Run(() =>
    {
        var harness = Board();
        harness.Board.BeginEditing("card");
        harness.Typing.Type(", sharp");
        harness.Settle();
        using var pdf = Read(harness.Board.PdfData());
        Assert.Contains("Book the ferry at nine, sharp", pdf.PageText(0));
        Assert.Equal("card", harness.Board.EditingCard);
    });

    [Fact]
    public void EveryKindOfThingIsInThePicture() => Sta.Run(() =>
    {
        var harness = new BoardHarness(Things.Example);
        var drawing = harness.Board.Picture();
        // The picture reaches as far as the things do, and no further than their outlines and shadows.
        var bounds = harness.Board.Document.Bounds(harness.Board.Layout)!.Value;
        bounds.Inflate(4, 4);
        Assert.True(bounds.Contains(drawing.Bounds), $"{drawing.Bounds} in {bounds}");
        Assert.True(drawing.Bounds.Width > 600);
        // The link's name and the cards' words are text in the PDF.
        using var pdf = Read(harness.Board.PdfData());
        var text = pdf.PageText(0);
        Assert.Contains("Friday", text);
        Assert.Contains("Ferry 07:40", text);
        Assert.Contains("Trip plan", text);
    });
}

/// <summary>
/// How long a large board takes: 200 cards, 50 arrows between them, and 500
/// strokes of the pen. The Mac's WhiteboardLimitTests.swift.
///
/// A board is saved whole a third of a second after the last change, on
/// the thread that draws, as a page is, so there is a size past which
/// working on one drags. The app does not stop a board growing. The
/// numbers are written out, and the test fails when a board of this size
/// no longer opens, saves and moves in time. Run it built for release to
/// see what the app does:
/// <c>dotnet test app\Heracles.Tests -c Release --filter WhiteboardLimitTests --logger "console;verbosity=detailed"</c>.
/// </summary>
public sealed class WhiteboardLimitTests(ITestOutputHelper output)
{
    private const int Cards = 200;
    private const int Arrows = 50;
    private const int Strokes = 500;

    private static double Fastest(Action work, int times = 5)
    {
        var best = double.MaxValue;
        for (var run = 0; run < times; run++)
        {
            var watch = Stopwatch.StartNew();
            work();
            best = Math.Min(best, watch.Elapsed.TotalMilliseconds);
        }
        return best;
    }

    /// <summary>A card of a heading, a paragraph and three things to tick.</summary>
    private static BoardItem Card(int number)
    {
        static string Text(string words) => $$"""[{"type":"text","text":"{{words}}"}]""";
        var items = Enumerable.Range(1, 3).Select(item =>
            $$"""{"type":"taskItem","attrs":{"blockId":"c{{number}}-t{{item}}","checked":{{(item == 1 ? "true" : "false")}}},"content":[{"type":"paragraph","attrs":{"blockId":"c{{number}}-tp{{item}}"},"content":{{Text($"Thing {item} to do for card {number}")}}}]}""");
        string[] blocks =
        [
            $$"""{"type":"heading","attrs":{"blockId":"c{{number}}-h","level":3},"content":{{Text($"Card {number}")}}}""",
            $$"""{"type":"paragraph","attrs":{"blockId":"c{{number}}-p"},"content":{{Text("The ferry sails at nine from the harbour and is back by dark.")}}}""",
            $$"""{"type":"taskList","content":[{{string.Join(",", items)}}]}""",
        ];
        var frame = new Rect(number % 20 * 360, number / 20 * 320, 320, 0);
        return new BoardItem($"c{number}", new BoardKind.Card(frame, number % 5 == 0 ? BoardColor.Yellow : null, [.. blocks.Select(block => JsonValue.Parse(block)!)]));
    }

    private static BoardDocument BigBoard()
    {
        var items = Enumerable.Range(0, Cards).Select(Card).ToList();
        for (var number = 0; number < Arrows; number++)
        {
            items.Add(new BoardItem($"a{number}", new BoardKind.Arrow(BoardEnd.On($"c{number}"), BoardEnd.On($"c{number + 20}"), BoardHeads.End, BoardColor.Gray)));
        }
        for (var number = 0; number < Strokes; number++)
        {
            double x = number % 25 * 280;
            double y = 3_400 + number / 25 * 60;
            items.Add(Things.Ink($"i{number}", Enumerable.Range(0, 30).Select(step => new Point(x + step * 8, y + step * 7 % 23))));
        }
        return new BoardDocument(items);
    }

    [Fact]
    public void ABoardOfTwoHundredCardsOpensSavesAndMovesInTime() => Sta.Run(() =>
    {
        using var library = new TestLibrary();
        var note = library.Store.CreateNote(new NewNote(Kind: NoteKind.Whiteboard, Title: "Big board"));
        var json = BigBoard().Json;

        var watch = Stopwatch.StartNew();
        var harness = new BoardHarness(json);
        var opening = watch.Elapsed.TotalMilliseconds;
        var board = harness.Board;
        Assert.Equal(Cards + Arrows + Strokes, board.Document.Items.Length);
        Assert.Equal(board.Document.Items.Length, harness.ThingViews.Count);

        // The two halves of a save: the board writes itself, the core keeps it.
        var written = "";
        var writing = Fastest(() => written = board.Json);
        var counter = 0;
        var keeping = Fastest(() =>
        {
            counter++;
            library.Store.SaveDocument(note.Id, written.Replace("\"Card 1\"", $"\"Card 1 {counter}\""), null);
        });

        // What a person does on it: drag a card that an arrow is on, in steps.
        var start = harness.Middle("c5");
        board.PointerDown(start);
        board.PointerDragged(new Point(start.X + 20, start.Y + 20));
        // The mean of forty steps, not the quickest: a step that snaps back
        // to where the last one was changes nothing and takes no time.
        const int Steps = 40;
        watch.Restart();
        for (var step = 1; step <= Steps; step++)
        {
            board.PointerDragged(new Point(start.X + 20 + step * 7, start.Y + 20 + step * 5));
            // What a window does between two moves of the mouse.
            board.Surface.UpdateLayout();
        }
        var dragging = watch.Elapsed.TotalMilliseconds / Steps;
        board.PointerUp(new Point(start.X + 300, start.Y + 220));
        // The card did move, and its view with it.
        Assert.True(harness.Middle("c5").X > start.X + 100);
        Assert.Equal(harness.Frame("c5"), board.ViewOf("c5")?.Frame);
        Assert.True(board.CanUndo);

        // Type in a card.
        board.BeginEditing("c7");
        var typing = Fastest(() =>
        {
            harness.Typing.Type("x");
            board.Surface.UpdateLayout();
        });
        // The letters did land.
        Assert.Contains("xxxxx", harness.Words("c7"));
        board.EndEditingIfNeeded();
        var fitting = Fastest(board.ZoomToFit, 3);
        var selecting = Fastest(
            () =>
            {
                board.Perform(BoardCommand.SelectAll);
                board.Select([]);
            },
            3);

        output.WriteLine(
            $"BOARD LIMIT {Cards} cards, {Arrows} arrows, {Strokes} strokes, {System.Text.Encoding.UTF8.GetByteCount(written) / 1_000} KB: "
            + $"open {opening:0.0} ms, write {writing:0.0} ms, keep {keeping:0.0} ms, a step of a drag {dragging:0.0} ms, "
            + $"type {typing:0.0} ms, fit {fitting:0.0} ms, select all {selecting:0.0} ms");

#if DEBUG
        // Built for testing, everything is several times slower than the app.
        Assert.True(writing + keeping < 400, $"a save: {writing + keeping} ms");
        Assert.True(dragging < 150, $"a step of a drag: {dragging} ms");
        Assert.True(typing < 150, $"a key: {typing} ms");
        Assert.True(opening < 10_000, $"opening: {opening} ms");
#else
        Assert.True(writing + keeping < 50, $"a save of a board of this size: {writing + keeping} ms");
        Assert.True(dragging < 16, $"a card follows the pointer within a frame: {dragging} ms");
        Assert.True(typing < 16, $"a key in a card is answered within a frame: {typing} ms");
        Assert.True(opening < 3_000, $"opening: {opening} ms");
#endif
    });
}
