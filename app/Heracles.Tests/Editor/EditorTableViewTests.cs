using System.Diagnostics;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Heracles.Editor;
using static Heracles.Tests.Editor.EditorTestSupport;
using Block = Heracles.Editor.Block;

namespace Heracles.Tests.Editor;

/// <summary>
/// A table in the editor's page: the Mac's EditorTableViewTests.swift, for
/// the view as it is here. One view shows the table and works out where
/// every cell is. A cell has a view of its own only while it is in sight,
/// and the text box is in the cell being typed in.
/// </summary>
public sealed class EditorTableViewTests
{
    /// <summary>A paragraph, a table of two rows of two with a header row, a paragraph.</summary>
    private static EditorHarness Harness() => new(P("a", "Above"), Table("t", true, ["A", "B"], ["C", "D"]), P("z", "Below"));

    private static TableBlockView TableView(EditorHarness harness, string id = "t") => harness.View<TableBlockView>(id);

    private static string? TextOf(EditorHarness harness, string id) => harness.Editor.Document.Block(id)?.Text.String;

    /// <summary>Every text box there is under a view.</summary>
    private static List<BlockTextBox> TextBoxes(DependencyObject view)
    {
        var found = new List<BlockTextBox>();
        if (view is BlockTextBox box) found.Add(box);
        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(view); index++)
        {
            found.AddRange(TextBoxes(VisualTreeHelper.GetChild(view, index)));
        }
        return found;
    }

    private static bool Holds(Rect outer, Rect inner) =>
        inner.Left >= outer.Left - 0.5 && inner.Top >= outer.Top - 0.5 && inner.Right <= outer.Right + 0.5 && inner.Bottom <= outer.Bottom + 0.5;

    [Fact]
    public void ATableIsOneViewAndItsRowsHaveNone() => Sta.Run(() =>
    {
        var harness = Harness();
        Assert.IsType<TableBlockView>(harness.Page.BlockViewFor("t"));
        Assert.Null(harness.Page.BlockViewFor("tr0"));
        // A cell in sight has the view every block with text has.
        Assert.IsType<TableCellView>(harness.Page.BlockViewFor("tr0c0"));
        Assert.Equal(4, TableView(harness).CellsShown);
        // No text box anywhere until the caret is put somewhere, and then one.
        Assert.Empty(TextBoxes(harness.Page));
        harness.Caret("tr0c0", 0);
        harness.Caret("tr1c1", 0);
        Assert.Single(TextBoxes(harness.Page));
    });

    [Fact]
    public void TheCaretGoesIntoACellAndTypingReachesTheDocument() => Sta.Run(() =>
    {
        var harness = Harness();
        harness.Caret("tr1c0", 1);
        Assert.Same(harness.Page.TextBoxFor("tr1c0"), harness.Focused);
        Assert.Equal("C", harness.Focused?.Text);
        harness.Type("x");
        Assert.Equal("Cx", TextOf(harness, "tr1c0"));
        Assert.Equal("tr1c0|2", harness.Selection);
        Assert.Equal(1, harness.Host.Changes);
        // The text box lies inside the cell it is for.
        var box = harness.Focused!;
        var onPage = box.TransformToAncestor(harness.Page).TransformBounds(new Rect(box.RenderSize));
        Assert.True(Holds(harness.Frame("tr1c0"), onPage), $"{onPage} in {harness.Frame("tr1c0")}");
        Assert.True(SameJson(
            harness.Editor.Json, Doc(P("a", "Above"), Table("t", true, ["A", "B"], ["Cx", "D"]), P("z", "Below")).Json));
    });

    [Fact]
    public void TheTextBoxGoesFromCellToCellAndWhatWasTypedStays() => Sta.Run(() =>
    {
        var harness = Harness();
        harness.Caret("tr0c0", 1);
        harness.Type("!");
        harness.Caret("tr1c1", 1);
        harness.Type("?");
        Assert.Equal("A!", TextOf(harness, "tr0c0"));
        Assert.Equal("D?", TextOf(harness, "tr1c1"));
        Assert.Equal("A!", harness.Text("tr0c0"));
        // Only the cell with the caret has a text box.
        Assert.Null(harness.Page.TextBoxFor("tr0c0"));
        Assert.NotNull(harness.Page.TextBoxFor("tr1c1"));
        Assert.Single(TextBoxes(harness.Page));
    });

    [Fact]
    public void CellsLieOnThePageInRowsAndColumns() => Sta.Run(() =>
    {
        var harness = Harness();
        var table = harness.Frame("t");
        foreach (var cell in (string[])["tr0c0", "tr0c1", "tr1c0", "tr1c1"])
        {
            Assert.True(Holds(table, harness.Frame(cell)), cell);
            Assert.True(harness.Frame(cell).Width > 40 && harness.Frame(cell).Height > 20, cell);
        }
        Assert.True(harness.Frame("tr0c0").Right <= harness.Frame("tr0c1").Left + 1);
        Assert.True(harness.Frame("tr0c0").Bottom <= harness.Frame("tr1c0").Top + 1);
        Assert.Equal(harness.Frame("tr0c0").Top, harness.Frame("tr0c1").Top);
        Assert.Equal(harness.Frame("tr0c1").Left, harness.Frame("tr1c1").Left);
        // A row has no frame of its own.
        Assert.Null(harness.Page.FrameOf("tr0"));
    });

    [Fact]
    public void ACellsViewIsWhereTheArithmeticSaysTheCellIs() => Sta.Run(() =>
    {
        var harness = Harness();
        foreach (var cell in (string[])["tr0c0", "tr0c1", "tr1c0", "tr1c1"])
        {
            var view = harness.Page.BlockViewFor(cell)!;
            var drawn = view.TransformToAncestor(harness.Page).TransformBounds(new Rect(view.RenderSize));
            Assert.Equal(harness.Frame(cell), drawn);
        }
    });

    [Fact]
    public void ARowIsAsTallAsItsTallestCell() => Sta.Run(() =>
    {
        var harness = new EditorHarness(Table("t", ["A", "B"], ["one\ntwo\nthree", "D"]));
        var heights = TableView(harness).RowHeights;
        Assert.Equal(2, heights.Count);
        Assert.True(heights[1] > heights[0] * 2);
        Assert.Equal(harness.Frame("tr1c0").Height, harness.Frame("tr1c1").Height);
    });

    [Fact]
    public void ARowGrowsAsALineIsTypedIntoIt() => Sta.Run(() =>
    {
        var harness = Harness();
        var before = TableView(harness).RowHeights[1];
        var below = harness.Frame("z").Top;
        harness.Caret("tr1c0", 1);
        harness.Press(Key.Enter);
        harness.Type("more");
        harness.Page.UpdateLayout();
        Assert.True(TableView(harness).RowHeights[1] > before);
        Assert.True(harness.Frame("z").Top > below);
        // The text box grew with its cell.
        var box = harness.Focused!;
        Assert.True(box.RenderSize.Height >= before - EditorTheme.CellPaddingY * 2 + 10);
    });

    [Fact]
    public void ACellIsAsTallDrawnAsItIsBeingTypedIn() => Sta.Run(() =>
    {
        // The page must not move when the caret goes into a cell.
        var marked = Table(
            "t", ["Tent", "A sentence long enough that it has to wrap at this width, twice over, and then some"],
            ["one\ntwo", "Bold words and an emoji 🧭 that wrap onto a second line of the cell"]);
        marked.Children[1].Children[1].Text = marked.Children[1].Children[1].Text.Set(TextMark.Bold, true, 0, 10);
        marked.Table!.Widths = [140, 233];
        var harness = new EditorHarness(marked, P("z", "Below"));
        var drawn = TableView(harness).RowHeights.ToArray();
        var below = harness.Frame("z");
        foreach (var cell in (string[])["tr0c0", "tr0c1", "tr1c0", "tr1c1"])
        {
            harness.Caret(cell, 1);
            harness.Page.UpdateLayout();
            Assert.Equal(drawn, TableView(harness).RowHeights);
            Assert.Equal(below, harness.Frame("z"));
            var box = harness.Focused!;
            var frame = harness.Frame(cell);
            var onPage = box.TransformToAncestor(harness.Page).TransformBounds(new Rect(box.RenderSize));
            Assert.True(onPage.Height <= frame.Height - EditorTheme.CellPaddingY * 2 + 0.5, $"{cell}: {onPage.Height} in {frame.Height}");
        }
    });

    [Fact]
    public void TheColumnsFillTheTextColumnWhenTheySizeThemselves() => Sta.Run(() =>
    {
        var harness = Harness();
        var widths = TableView(harness).ColumnWidths;
        Assert.Equal(2, widths.Count);
        // Whole units: one of two may be one wider.
        Assert.True(Math.Abs(widths[0] - widths[1]) <= 1);
        Assert.True(Math.Abs(widths.Sum() - (harness.Frame("t").Width - EditorTheme.TableControl)) <= 1);
    });

    [Fact]
    public void StoredWidthsAreUsed() => Sta.Run(() =>
    {
        var table = Table("t", ["A", "B"], ["C", "D"]);
        table.Table!.Widths = [100, 200];
        var harness = new EditorHarness(table);
        Assert.Equal([100, 200], TableView(harness).ColumnWidths);
        Assert.True(Math.Abs(harness.Frame("tr0c1").Width - 200) <= 1);
    });

    [Fact]
    public void ABoldMarkWorksInACellAndUndoTakesItBack() => Sta.Run(() =>
    {
        var harness = Harness();
        harness.Editor.Select(EditorSelection.Text("tr0c0", 0, 1));
        harness.Editor.Toggle(TextMark.Bold);
        Assert.True(harness.Editor.Document.Block("tr0c0")!.Text.Has(TextMark.Bold, 0, 1));
        Assert.Equal("tr0c0|0-1", harness.Selection);
        harness.Editor.Undo();
        Assert.False(harness.Editor.Document.Block("tr0c0")!.Text.Has(TextMark.Bold, 0, 1));
    });

    [Fact]
    public void UndoPutsBackACellsTextInTheModelAndInTheView() => Sta.Run(() =>
    {
        var harness = Harness();
        harness.Caret("tr1c0", 1);
        harness.Type("xy");
        Assert.Equal("Cxy", harness.Text("tr1c0"));
        harness.Editor.Undo();
        Assert.Equal("C", TextOf(harness, "tr1c0"));
        Assert.Equal("C", harness.Text("tr1c0"));
        harness.Editor.Redo();
        Assert.Equal("Cxy", harness.Text("tr1c0"));
    });

    /// <summary>The Mac's review, focus 4: the page finds a cell wherever its table is.</summary>
    [Fact]
    public void ATableInsideAnotherBlockIsFoundAtAnyDepth() => Sta.Run(() =>
    {
        static Block Inside() => Table("t", ["A", "B"], ["C", "D"]);
        (string Name, Block Outer)[] nestings =
        [
            ("a column", Columns("o", Column("c1", Inside()), Column("c2", P("x", "X")))),
            ("a toggle", Toggle("o", P("h", "Head"), Inside())),
            ("a callout", Callout("o", Inside())),
            ("a quote", Quote("o", Inside())),
            ("a list item", Bullet("o", "Item", Inside())),
        ];
        foreach (var (name, outer) in nestings)
        {
            var harness = new EditorHarness(outer);
            Assert.IsType<TableBlockView>(harness.Page.BlockViewFor("t"));
            var cell = harness.Frame("tr1c1");
            Assert.True(cell.Width > 20 && Holds(harness.Frame("t"), cell), $"in {name}");
            Assert.True(Holds(new Rect(harness.Page.RenderSize), harness.Frame("t")), $"in {name}");
            Assert.True(harness.Frame("t").Width < 700, $"in {name}: no wider than what holds it");
            harness.Caret("tr1c1", 1);
            harness.Type("!");
            Assert.True(TextOf(harness, "tr1c1") == "D!", $"in {name}");
            Assert.True(harness.Focused?.BlockId == "tr1c1", $"in {name}");
        }
    });

    [Fact]
    public void ATableInAClosedToggleIsHidden() => Sta.Run(() =>
    {
        var harness = new EditorHarness(Toggle("g", false, P("h", "Head"), Table("t", ["A", "B"])), P("z", "Below"));
        Assert.NotEqual(Visibility.Visible, TableView(harness).Visibility);
        Assert.Null(harness.Page.FrameOf("tr0c0"));
        var closed = harness.Frame("z").Top;
        harness.Editor.SetOpen("g", true);
        harness.Page.UpdateLayout();
        Assert.Equal(Visibility.Visible, TableView(harness).Visibility);
        Assert.True(harness.Frame("z").Top > closed);
    });

    [Fact]
    public void ANoteThatCannotBeEditedShowsItsTableAndTypesNothing() => Sta.Run(() =>
    {
        var harness = Harness();
        harness.Editor.IsEditable = false;
        Assert.Equal("A", harness.Text("tr0c0"));
        harness.Caret("tr0c0", 1);
        Assert.True(harness.Focused?.IsReadOnly);
        harness.Type("x");
        Assert.Equal("A", TextOf(harness, "tr0c0"));
    });

    [Fact]
    public void APointOverACellNamesTheCell() => Sta.Run(() =>
    {
        var harness = Harness();
        static Point Middle(Rect frame) => new(frame.Left + frame.Width / 2, frame.Top + frame.Height / 2);
        foreach (var cell in (string[])["tr0c0", "tr0c1", "tr1c0", "tr1c1"])
        {
            var centre = Middle(harness.Frame(cell));
            Assert.Equal(cell, harness.Page.StopAt(centre, nearest: true));
            var table = TableView(harness);
            Assert.Equal(cell, table.CellAt(harness.Page.TranslatePoint(centre, table)));
        }
        Assert.Equal("a", harness.Page.StopAt(Middle(harness.Frame("a")), nearest: true));
    });

    [Fact]
    public void AClickInACellPutsTheCaretThere() => Sta.Run(() =>
    {
        // What a click calls: the page's own, with a point in the cell's text.
        var harness = Harness();
        harness.Editor.ActivateAt("tr1c1", new Point(2, 5));
        Assert.Equal("tr1c1|0", harness.Selection);
        Assert.Equal("tr1c1", harness.Focused?.BlockId);
        harness.Editor.ActivateAt("tr0c0", new Point(400, 5));
        Assert.Equal("tr0c0|1", harness.Selection);
        // Twice selects the word.
        harness.Editor.ActivateAt("tr1c0", new Point(8, 5), clicks: 2);
        Assert.Equal("tr1c0|0-1", harness.Selection);
    });

    [Fact]
    public void ADragFromOutsideOverACellWouldSelectTheTable() => Sta.Run(() =>
    {
        var harness = Harness();
        var frame = harness.Frame("tr1c1");
        var over = harness.Page.StopAt(new Point(frame.Left + frame.Width / 2, frame.Top + frame.Height / 2), nearest: true);
        Assert.Equal(["a", "t"], harness.Editor.Document.BlocksBetween("a", over ?? ""));
        // And the drag itself, by the calls the mouse makes.
        harness.Caret("a", 0);
        harness.Editor.BeginTextDrag("a", 0);
        harness.Editor.ContinueTextDrag(new Point(frame.Left + 10, frame.Top + 10));
        Assert.Equal(["a", "t"], harness.Page.PendingBlocks);
        Assert.True(harness.Editor.EndTextDrag(new Point(frame.Left + 10, frame.Top + 10)));
        Assert.Equal("[a t]", harness.Selection);
    });

    [Fact]
    public void ADragInsideACellSelectsItsText() => Sta.Run(() =>
    {
        var harness = new EditorHarness(Table("t", ["Some words here", "B"]));
        harness.Editor.ActivateAt("tr0c0", new Point(2, 5));
        harness.Editor.BeginTextDrag("tr0c0", 0);
        var frame = harness.Frame("tr0c0");
        harness.Editor.ContinueTextDrag(new Point(frame.Left + 70, frame.Top + frame.Height / 2));
        Assert.Empty(harness.Page.PendingBlocks);
        Assert.StartsWith("tr0c0|0-", harness.Selection);
        Assert.False(harness.Editor.EndTextDrag(new Point(frame.Left + 70, frame.Top + frame.Height / 2)));
    });

    [Fact]
    public void SelectingACellAsABlockSelectsItsTable() => Sta.Run(() =>
    {
        var harness = Harness();
        harness.Editor.Select(EditorSelection.Blocks(["tr0c1"]));
        Assert.Equal("[t]", harness.Selection);
        harness.Editor.SelectBlocks(["tr1c0"], extending: false);
        Assert.Equal("[t]", harness.Selection);
        harness.Editor.DeleteSelectedBlocks();
        Assert.Equal("p#a Above\np#z Below", harness.Outline);
    });

    [Fact]
    public void AClickBesideATableSelectsIt() => Sta.Run(() =>
    {
        var harness = Harness();
        var table = harness.Frame("t");
        harness.Page.ClickAt(new Point(table.Left - 20, table.Top + table.Height / 2), shift: false);
        Assert.Equal("[t]", harness.Selection);
    });

    [Fact]
    public void TheBlockHandleBesideATableIsForTheTable() => Sta.Run(() =>
    {
        var harness = Harness();
        var cell = harness.Frame("tr1c0");
        harness.Page.ShowHandle(new Point(cell.Left + cell.Width / 2, cell.Top + cell.Height / 2));
        Assert.Equal("t", harness.Page.HandleBlock);
        // Its menu has no Turn Into: a table is not turned into anything.
        Assert.Equal(["Duplicate", "Copy Link to Block", "", "Delete"], harness.Editor.BlockMenu("t").Select(item => item.Title));
    });

    [Fact]
    public void WhatIsDroppedOverATableLandsBesideIt() => Sta.Run(() =>
    {
        var harness = Harness();
        var cell = harness.Frame("tr0c0");
        var target = harness.Page.DropTargetAt(new Point(cell.Left + 20, cell.Top + 2), ["z"], allowColumns: false);
        Assert.Equal(DropTarget.Before("t"), target);
        Assert.True(harness.Editor.Move(["z"], target!.Value));
        Assert.Equal("p#a Above\np#z Below\n" + "table#t", harness.Outline[..(harness.Outline.IndexOf("table#t", StringComparison.Ordinal) + 7)]);
    });

    [Fact]
    public void ALinkToACellRevealsIt() => Sta.Run(() =>
    {
        var harness = Harness();
        Assert.True(harness.Editor.Reveal("tr1c1"));
        Assert.True(harness.Editor.Reveal("t"));
        Assert.False(harness.Editor.Reveal("nothing"));
    });

    [Fact]
    public void ATableWiderThanThePageScrollsSidewaysOnly() => Sta.Run(() =>
    {
        var wide = Table("t", Enumerable.Repeat("x", 12).ToArray());
        wide.Table!.Widths = [.. Enumerable.Repeat<double?>(200, 12)];
        var harness = new EditorHarness(P("a", "Above"), wide);
        var table = TableView(harness);
        Assert.True(table.RenderSize.Width <= harness.Frame("a").Width + 1);
        Assert.True(table.Scroll.ExtentWidth >= 2_400);
        Assert.True(table.Scroll.RenderSize.Width <= table.RenderSize.Width);
        Assert.Equal(System.Windows.Controls.ScrollBarVisibility.Disabled, table.Scroll.VerticalScrollBarVisibility);
        Assert.True(table.Scroll.ScrollableWidth > 0);
        // A cell out of sight to the right is brought into sight to be typed in.
        harness.Caret("tr0c11", 1);
        table.Reveal("tr0c11");
        harness.Page.UpdateLayout();
        Assert.True(table.Scroll.HorizontalOffset > 0);
        Assert.Equal("tr0c11", harness.Focused?.BlockId);
    });

    [Fact]
    public void OnlyTheCellsInSightHaveViews() => Sta.Run(() =>
    {
        var rows = Enumerable.Range(0, 400).Select(row => Enumerable.Range(0, 10).Select(column => $"Row {row} cell {column}").ToArray()).ToArray();
        var harness = new EditorHarness(Table("t", rows));
        var table = TableView(harness);
        Assert.Equal(400, table.RowHeights.Count);
        Assert.True(table.CellsShown is > 100 and < 1_500, $"{table.CellsShown} of 4000 cells have views");
        Assert.NotNull(harness.Page.BlockViewFor("tr0c0"));
        Assert.Null(harness.Page.BlockViewFor("tr399c9"));
        // Every cell has its place all the same, and is found by it.
        Assert.True(harness.Frame("tr399c9").Top > harness.Frame("tr398c9").Top);
        // The caret put in a cell out of sight gives it its view.
        harness.Caret("tr399c9", 1);
        Assert.Equal("tr399c9", harness.Focused?.BlockId);
        harness.Type("!");
        Assert.Equal("R!ow 399 cell 9", harness.Editor.Document.Block("tr399c9")?.Text.String);
        // And when the caret has left, the cell out of sight gives it up.
        harness.Caret("tr0c0", 0);
        harness.Page.UpdateLayout();
        Assert.Null(harness.Page.BlockViewFor("tr399c9"));
    });

    [Fact]
    public void TypingInACellDoesNotMeasureTheWholeTableAgain() => Sta.Run(() =>
    {
        var rows = Enumerable.Range(0, 200).Select(row => Enumerable.Range(0, 10).Select(column => $"Row {row} cell {column}").ToArray()).ToArray();
        var harness = new EditorHarness(Table("t", rows));
        var table = TableView(harness);
        harness.Caret("tr100c5", 1);
        harness.Page.UpdateLayout();
        var before = table.HeightsMeasured;
        harness.Type("x");
        harness.Page.UpdateLayout();
        Assert.True(table.HeightsMeasured - before <= 2, $"{table.HeightsMeasured - before} cells were laid out");
        Assert.Equal("Rxow 100 cell 5", harness.Editor.Document.Block("tr100c5")?.Text.String);
    });

    [Fact]
    public void ASheetAtTheLimitOpensAndIsTypedIn()
    {
        // What the core lets a page hold: 10,000 cells, as a thousand rows
        // of ten, in columns that size themselves, which is how a sheet
        // comes in. Printed, to be read; held only to bounds that say
        // something is badly wrong. The Mac's EditorTableLimitTests.
        Sta.Run(() =>
        {
            static string Sheet(int count)
            {
                var rows = Enumerable.Range(0, count).Select(row => Enumerable.Range(0, 10).Select(column => $"Row {row} cell {column}").ToArray()).ToArray();
                return Doc(P("a", "Above"), Table("t", true, rows), P("z", "Below")).Json;
            }

            (string Says, TimeSpan Open, TimeSpan Letter, int Rows) Measure(int count)
            {
                var json = Sheet(count);
                var clock = Stopwatch.StartNew();
                var harness = new EditorHarness();
                harness.Editor.Load(json);
                harness.Layout();
                var open = clock.Elapsed;

                // The first writing builds every cell. After it only what changed is built.
                clock.Restart();
                var written = harness.Editor.Json;
                var first = clock.Elapsed;

                harness.Caret($"tr{count / 2}c5", 1);
                harness.Type("w");
                harness.Page.UpdateLayout();
                clock.Restart();
                harness.Type("abcdefghij");
                var letter = clock.Elapsed / 10;

                clock.Restart();
                written = harness.Editor.Json;
                var save = clock.Elapsed;

                clock.Restart();
                harness.Press(Key.Tab);
                var tab = clock.Elapsed;

                clock.Restart();
                harness.Editor.AddRow("t");
                var addRow = clock.Elapsed;

                var says = $"A table of {count * 10:N0} cells ({written.Length / 1024} KB as stored): {open.TotalMilliseconds:F0} ms to open, "
                    + $"{first.TotalMilliseconds:F0} ms for the editor to write it the first time and {save.TotalMilliseconds:F0} ms after a cell was typed in, "
                    + $"{letter.TotalMilliseconds:F1} ms a letter, {tab.TotalMilliseconds:F1} ms for Tab, {addRow.TotalMilliseconds:F0} ms to add a row.";
                return (says, open, letter, harness.Editor.Document.TableSize("t")?.Rows ?? 0);
            }

            // Once over a small one first: the first time through, the code itself is still being made ready.
            Measure(60);
            var result = Measure(1_000);
            Console.WriteLine(result.Says);
            Assert.True(result.Open < TimeSpan.FromSeconds(10), $"opening took {result.Open}");
            Assert.True(result.Letter < TimeSpan.FromMilliseconds(250), $"a letter took {result.Letter}");
            Assert.Equal(1_001, result.Rows);
        });
    }

    [Fact]
    public void TheTableTellsAutomationWhatItIs() => Sta.Run(() =>
    {
        var harness = Harness();
        var peer = UIElementAutomationPeer.CreatePeerForElement(TableView(harness));
        Assert.Equal("Table:t", peer.GetAutomationId());
        Assert.Equal("Table, 2 rows, 2 columns", peer.GetName());
        // A cell is found as any block with text is, and says what it is.
        var cell = UIElementAutomationPeer.CreatePeerForElement(harness.Page.BlockViewFor("tr0c1")!);
        Assert.Equal("Block:tr0c1", cell.GetAutomationId());
        Assert.Equal("B", cell.GetName());
        Assert.Equal("header cell", cell.GetItemStatus());
        Assert.Equal("cell", UIElementAutomationPeer.CreatePeerForElement(harness.Page.BlockViewFor("tr1c1")!).GetItemStatus());
        // And its value can be set, line breaks and all.
        Assert.True(harness.Editor.ReplaceText("tr1c1", "one\ntwo"));
        Assert.Equal("one\ntwo", TextOf(harness, "tr1c1"));
    });

    [Fact]
    public void ATableIsDrawn() => Sta.Run(() =>
    {
        // Into a picture: the lines and the text of a table are ink.
        var harness = Harness();
        var table = TableView(harness);
        var picture = new RenderTargetBitmap(
            (int)Math.Ceiling(table.RenderSize.Width), (int)Math.Ceiling(table.RenderSize.Height), 96, 96, PixelFormats.Pbgra32);
        picture.Render(table);
        var pixels = new byte[picture.PixelWidth * picture.PixelHeight * 4];
        picture.CopyPixels(pixels, picture.PixelWidth * 4, 0);
        // The header's tint and the lines are faint. The text is not.
        var faint = 0;
        var strong = 0;
        for (var index = 3; index < pixels.Length; index += 4)
        {
            if (pixels[index] > 5) faint++;
            if (pixels[index] > 76) strong++;
        }
        Assert.True(faint > 1_000, $"{faint} pixels drawn");
        Assert.True(strong > 20, $"{strong} pixels of text");
    });
}
