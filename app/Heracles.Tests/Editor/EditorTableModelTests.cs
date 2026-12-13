using System.Diagnostics;
using Heracles.Editor;
using static Heracles.Tests.Editor.EditorTestSupport;

namespace Heracles.Tests.Editor;

// A table in the editor's model, test for test as the Mac has them
// (EditorTableModelTests.swift): what the edits every block has must not do
// to a table, and the edits a table has of its own.

internal static class TablePages
{
    /// <summary>A paragraph, a table of two rows of two with a header row, a paragraph.</summary>
    public static EditorDocument Page() => Doc(P("a", "Above"), Table("t", true, ["A", "B"], ["C", "D"]), P("z", "Below"));

    public const string TableOutline = "table#t\n  row#tr0\n    head#tr0c0 A\n    head#tr0c1 B\n  row#tr1\n    cell#tr1c0 C\n    cell#tr1c1 D";

    public const string PageOutline = "p#a Above\n" + TableOutline + "\np#z Below";
}

/// <summary>What an edit that every block has must not do to a table.</summary>
public sealed class TableKeptWholeTests
{
    [Fact]
    public void ReturnDoesNotSplitACell()
    {
        var result = Edit(TablePages.Page(), (document, ids) => document.Split("tr0c0", 1, 1, ids));
        Assert.Equal(TablePages.PageOutline, result.Outline);
        Assert.Equal("none", result.Selection);
    }

    [Theory]
    [InlineData("tr0c0")]
    [InlineData("tr0c1")]
    [InlineData("tr1c0")]
    public void BackspaceAtTheStartOfACellDoesNothing(string cell)
    {
        var result = Edit(TablePages.Page(), (document, ids) => document.DeleteBackward(cell, ids));
        Assert.Equal(TablePages.PageOutline, result.Outline);
        Assert.Equal("nil", result.Selection);
    }

    [Theory]
    [InlineData("tr0c0")]
    [InlineData("tr0c1")]
    // Not even from the last cell, with a paragraph right after the table.
    [InlineData("tr1c1")]
    public void ForwardDeleteAtTheEndOfACellDoesNothing(string cell)
    {
        var result = Edit(TablePages.Page(), (document, _) => document.DeleteForward(cell));
        Assert.Equal(TablePages.PageOutline, result.Outline);
        Assert.Equal("nil", result.Selection);
    }

    [Fact]
    public void BackspaceFromTheBlockAfterATableSelectsTheTable()
    {
        var result = Edit(TablePages.Page(), (document, ids) => document.DeleteBackward("z", ids));
        Assert.Equal(TablePages.PageOutline, result.Outline);
        Assert.Equal("[t]", result.Selection);
    }

    [Fact]
    public void BackspaceFromAnEmptyBlockAfterATableRemovesTheBlockAndSelectsTheTable()
    {
        var document = Doc(P("a", "Above"), Table("t", true, ["A", "B"], ["C", "D"]), P("z"));
        var result = Edit(document, (changed, ids) => changed.DeleteBackward("z", ids));
        Assert.Equal("p#a Above\n" + TablePages.TableOutline, result.Outline);
        Assert.Equal("[t]", result.Selection);
    }

    [Fact]
    public void ForwardDeleteFromTheBlockBeforeATableSelectsTheTable()
    {
        var result = Edit(TablePages.Page(), (document, _) => document.DeleteForward("a"));
        Assert.Equal(TablePages.PageOutline, result.Outline);
        Assert.Equal("[t]", result.Selection);
    }

    [Fact]
    public void NoPartOfATableIsTurnedIntoAnotherKindOfBlock()
    {
        BlockTarget[] targets =
        [
            BlockTarget.Paragraph, BlockTarget.Heading(1), BlockTarget.Bullet, BlockTarget.Todo, BlockTarget.Quote, BlockTarget.Callout,
            BlockTarget.Toggle, BlockTarget.ToggleHeading(2), BlockTarget.Code, BlockTarget.Divider, BlockTarget.Table,
        ];
        foreach (var target in targets)
        {
            foreach (var id in (string[])["tr0c0", "tr1", "t"])
            {
                var result = Edit(TablePages.Page(), (document, ids) => document.Turn(id, target, ids));
                Assert.True(TablePages.PageOutline == result.Outline, $"{id} into {target}");
                Assert.True(result.Selection == "none", $"{id} into {target}");
            }
        }
    }

    [Fact]
    public void ACellIsNotIndented()
    {
        var document = TablePages.Page();
        Assert.False(document.Indent("tr0c1"));
        Assert.False(document.Outdent("tr0c1"));
        Assert.Equal(TablePages.PageOutline, Outline(document));
    }
}

/// <summary>A table is selected, removed, moved and copied whole.</summary>
public sealed class WholeTableTests
{
    [Fact]
    public void RowsAndCellsStandForTheirTable()
    {
        var page = TablePages.Page();
        Assert.Equal(["a", "t", "z"], page.Whole(["a", "tr0c0", "tr1", "t", "z", "a"]));
        Assert.Empty(page.Whole([]));
        Assert.Equal("t", page.TableHolding("tr1c1"));
        Assert.Equal("t", page.TableHolding("tr0"));
        Assert.Equal("t", page.TableHolding("t"));
        Assert.Null(page.TableHolding("a"));
        Assert.Null(page.TableHolding("nothing"));
    }

    [Fact]
    public void ACellKnowsItsPlace()
    {
        var page = TablePages.Page();
        Assert.Equal(new CellPlace("t", 1, 0), page.CellPlaceOf("tr1c0"));
        Assert.Equal(new CellPlace("t", 0, 1), page.CellPlaceOf("tr0c1"));
        Assert.Null(page.CellPlaceOf("t"));
        Assert.Null(page.CellPlaceOf("tr0"));
        Assert.Null(page.CellPlaceOf("a"));
        // Wherever the table is.
        var nested = Doc(Toggle("g", P("h", "Head"), Table("t", ["A", "B"])));
        Assert.Equal(new CellPlace("t", 0, 1), nested.CellPlaceOf("tr0c1"));
    }

    [Fact]
    public void ASelectionThatReachesIntoATableTakesAllOfIt()
    {
        var page = TablePages.Page();
        Assert.Equal(["a", "t"], page.BlocksBetween("a", "tr0c1"));
        Assert.Equal(["t"], page.BlocksBetween("tr0c0", "tr1c1"));
        Assert.Equal(["t", "z"], page.BlocksBetween("tr1c0", "z"));
        Assert.Equal(["t", "z"], page.BlocksBetween("z", "tr0c0"));
        Assert.Equal(["a", "t", "z"], page.BlocksBetween("a", "z"));
        Assert.Equal(["t"], page.BlocksBetween("tr0c1", "tr0c1"));
        Assert.Equal(["a"], page.BlocksBetween("a", "a"));
    }

    [Fact]
    public void RemovingACellRemovesItsTable()
    {
        var result = Edit(TablePages.Page(), (document, ids) => document.Remove(["tr0c0"], ids));
        Assert.Equal("p#a Above\np#z Below", result.Outline);
        Assert.Equal("a|5", result.Selection);
    }

    [Fact]
    public void RemovingATableThatIsAllThereIsLeavesAnEmptyLine()
    {
        var result = Edit(Doc(Table("t", ["A", "B"])), (document, ids) => document.Remove(["t"], ids));
        Assert.Equal("p#n1", result.Outline);
    }

    [Fact]
    public void ARowOrACellIsNeverMoved()
    {
        var document = TablePages.Page();
        var ids = BlockIds.Sequential();
        Assert.False(document.Move(["tr0"], DropTarget.After("z"), ids));
        Assert.False(document.Move(["tr0c0"], DropTarget.Before("a"), ids));
        Assert.False(document.Move(["a", "tr1c1"], DropTarget.After("z"), ids));
        Assert.Equal(TablePages.PageOutline, Outline(document));
    }

    [Fact]
    public void WhatIsPutBesideACellLandsBesideItsTable()
    {
        var document = TablePages.Page();
        var ids = BlockIds.Sequential();
        Assert.True(document.Move(["a"], DropTarget.After("tr0c0"), ids));
        Assert.Equal(TablePages.TableOutline + "\np#a Above\np#z Below", Outline(document));
        Assert.True(document.Move(["z"], DropTarget.Before("tr1"), ids));
        Assert.Equal("p#z Below\n" + TablePages.TableOutline + "\np#a Above", Outline(document));
        Assert.True(document.InsertAfter([P("n", "New")], "tr1c1"));
        Assert.Equal("p#z Below\n" + TablePages.TableOutline + "\np#n New\np#a Above", Outline(document));
        Assert.True(document.InsertBefore([P("m", "More")], "tr0c0"));
        Assert.Equal("p#z Below\np#m More\n" + TablePages.TableOutline + "\np#n New\np#a Above", Outline(document));
    }

    [Fact]
    public void ATableMovesWhole()
    {
        var document = TablePages.Page();
        var ids = BlockIds.Sequential();
        Assert.True(document.Move(["t"], DropTarget.After("z"), ids));
        Assert.Equal("p#a Above\np#z Below\n" + TablePages.TableOutline, Outline(document));
        // Not into itself.
        Assert.False(document.Move(["t"], DropTarget.After("tr0c0"), ids));
    }

    [Fact]
    public void ATableIsDuplicatedWholeAndARowOrACellIsNot()
    {
        var document = TablePages.Page();
        var ids = BlockIds.Sequential();
        Assert.Null(document.Duplicate("tr0", ids));
        Assert.Null(document.Duplicate("tr0c0", ids));
        Assert.Equal("n1", document.Duplicate("t", ids));
        const string Copy = "table#n1\n  row#n2\n    head#n3 A\n    head#n4 B\n  row#n5\n    cell#n6 C\n    cell#n7 D";
        Assert.Equal("p#a Above\n" + TablePages.TableOutline + "\n" + Copy + "\np#z Below", Outline(document));
        Assert.True(document.Block("n1")!.Table!.SameAs(document.Block("t")!.Table!));
        // And the copy has settings of its own, not the original's.
        Assert.NotSame(document.Block("t")!.Table, document.Block("n1")!.Table);
    }
}

public sealed class TablePasteTests
{
    [Fact]
    public void APasteIntoACellIsItsText()
    {
        var result = Edit(TablePages.Page(), (document, ids) =>
            document.Paste([P("x1", "x"), Bullet("y1", "y", P("y2", "under"))], EditorSelection.Caret("tr0c0", 1), ids));
        Assert.Equal(TablePages.PageOutline.Replace("head#tr0c0 A", "head#tr0c0 Ax⏎y⏎under"), result.Outline);
        Assert.Equal("tr0c0|10", result.Selection);
    }

    [Fact]
    public void APasteOverSelectedTextInACellReplacesIt()
    {
        var result = Edit(TablePages.Page(), (document, ids) => document.Paste([P("x1", "new")], EditorSelection.Text("tr1c0", 0, 1), ids));
        Assert.Equal(TablePages.PageOutline.Replace("cell#tr1c0 C", "cell#tr1c0 new"), result.Outline);
        Assert.Equal("tr1c0|3", result.Selection);
    }

    [Fact]
    public void APastedTableGivesACellItsCellsText()
    {
        var pasted = Table("u", ["1", "2"], ["3", "4"]);
        var result = Edit(TablePages.Page(), (document, ids) => document.Paste([pasted], EditorSelection.Caret("tr1c1", 1), ids));
        Assert.Equal(TablePages.PageOutline.Replace("cell#tr1c1 D", "cell#tr1c1 D1\t2⏎3\t4"), result.Outline);
    }

    [Fact]
    public void MarksSurviveAPasteIntoACell()
    {
        var bold = P("x1", "bold");
        bold.Text = bold.Text.Set(TextMark.Bold, true, 0, 4);
        var document = TablePages.Page();
        document.Paste([bold, P("x2", "plain")], EditorSelection.Caret("tr0c0", 1), BlockIds.Sequential());
        Assert.Equal("[A][b:bold][\nplain]", Shape(document.Block("tr0c0")!.Text));
    }

    [Fact]
    public void APictureOrARulePastedIntoACellChangesNothing()
    {
        var result = Edit(TablePages.Page(), (document, ids) => document.Paste([Image("i"), Divider("d")], EditorSelection.Caret("tr0c0", 1), ids));
        Assert.Equal(TablePages.PageOutline, result.Outline);
    }

    [Theory]
    [InlineData("t")]
    [InlineData("tr0c0")]
    public void APasteOverASelectedTableTakesItsPlace(string selected)
    {
        var result = Edit(TablePages.Page(), (document, ids) => document.Paste([P("x1", "x")], EditorSelection.Blocks([selected]), ids));
        Assert.Equal("p#a Above\np#n1 x\np#z Below", result.Outline);
    }

    [Fact]
    public void ATablePastedInAParagraphGoesBelowIt()
    {
        var pasted = Table("u", ["1", "2"]);
        var result = Edit(Doc(P("a", "Above")), (document, ids) => document.Paste([pasted], EditorSelection.Caret("a", 5), ids));
        Assert.Equal("p#a Above\ntable#n1\n  row#n2\n    cell#n3 1\n    cell#n4 2", result.Outline);
        Assert.Equal("n4|1", result.Selection);
    }
}

/// <summary>After any edit a table is whole again.</summary>
public sealed class TableMadeWholeTests
{
    private static string Normalized(EditorDocument document)
    {
        document.Normalize(BlockIds.Sequential());
        return Outline(document);
    }

    [Fact]
    public void AShortRowIsPaddedWithNewCells()
    {
        var ragged = Doc(Table("t", ["A", "B", "C"], ["D"]));
        Assert.Equal(
            "table#t\n  row#tr0\n    cell#tr0c0 A\n    cell#tr0c1 B\n    cell#tr0c2 C\n  row#tr1\n    cell#tr1c0 D\n    cell#n1\n    cell#n2",
            Normalized(ragged));
    }

    [Fact]
    public void ATableWithNoRowsOrNoCellsGoes()
    {
        Assert.Equal("p#a Above", Normalized(Doc(P("a", "Above"), new Block("t", BlockKind.Table))));
        Block RowsOfNothing() => new("t", BlockKind.Table, children: [new Block("r", BlockKind.TableRow)]);
        Assert.Equal("p#a Above", Normalized(Doc(P("a", "Above"), RowsOfNothing())));
        Assert.Equal("p#n1", Normalized(Doc(RowsOfNothing())));
    }

    [Fact]
    public void ARowOutsideATableAndACellOutsideARowBecomeParagraphsOfTheirText()
    {
        Block[] cells =
        [
            new("c1", BlockKind.TableCell, new RichText("x")), new("c2", BlockKind.TableCell),
            new("c3", BlockKind.TableCell, new RichText("y")),
        ];
        Assert.Equal("p#c1 x\np#c3 y", Normalized(Doc(new Block("r", BlockKind.TableRow, children: cells))));
        Assert.Equal(
            "p#a Above\np#c lone", Normalized(Doc(P("a", "Above"), new Block("c", BlockKind.TableCell, new RichText("lone")))));
    }

    [Fact]
    public void WhatIsInATableThatIsNotARowComesOutAfterIt()
    {
        var broken = Table("t", ["A", "B"]);
        broken.Children.Insert(0, P("s", "Stray"));
        broken.Children[1].Children.Add(P("s2", "In a row"));
        Assert.Equal("table#t\n  row#tr0\n    cell#tr0c0 A\n    cell#tr0c1 B\np#s Stray\np#s2 In a row", Normalized(Doc(broken)));
    }

    [Fact]
    public void ACellHoldsNothing()
    {
        var broken = Table("t", ["A", "B"]);
        broken.Children[0].Children[0].Children = [P("x", "inside")];
        Assert.Equal("table#t\n  row#tr0\n    cell#tr0c0 A\n    cell#tr0c1 B\np#x inside", Normalized(Doc(broken)));
    }

    [Fact]
    public void TheHeaderSwitchesReachTheCells()
    {
        var document = Doc(Table("t", ["A", "B"], ["C", "D"]));
        document.Update("t", table => table.Table!.HeaderRow = true);
        Assert.Equal(TablePages.TableOutline, Normalized(document));
        document.Update("t", table =>
        {
            table.Table!.HeaderRow = false;
            table.Table!.HeaderColumn = true;
        });
        Assert.Equal(
            "table#t\n  row#tr0\n    head#tr0c0 A\n    cell#tr0c1 B\n  row#tr1\n    head#tr1c0 C\n    cell#tr1c1 D", Normalized(document));
    }

    [Fact]
    public void ATableStaysWhereItIsInsideOtherBlocks()
    {
        var nested = Doc(
            Callout("k", Table("t", ["A", "B"])),
            Columns("row", Column("c1", Table("u", ["1", "2"])), Column("c2", P("x", "X"))));
        Assert.Equal(
            "callout#k\n  table#t\n    row#tr0\n      cell#tr0c0 A\n      cell#tr0c1 B\ncolumns#row\n  column#c1\n    table#u\n      row#ur0\n        cell#ur0c0 1\n        cell#ur0c1 2\n  column#c2\n    p#x X",
            Normalized(nested));
    }
}

public sealed class TableCaretTests
{
    [Fact]
    public void TheCaretStopsAtCellsInReadingOrder()
    {
        var page = TablePages.Page();
        Assert.Equal(["a", "tr0c0", "tr0c1", "tr1c0", "tr1c1", "z"], page.Stops.Select(stop => stop.Id));
        Assert.Equal("tr1c0", page.StopAfter("tr0c1")?.Id);
        Assert.Equal("a", page.StopBefore("tr0c0")?.Id);
    }

    [Fact]
    public void ATableInAClosedToggleIsNotAStop()
    {
        var folded = Doc(Toggle("g", false, P("h", "Head"), Table("t", ["A", "B"])), P("z", "Below"));
        Assert.Equal(["h", "z"], folded.Stops.Select(stop => stop.Id));
    }

    [Fact]
    public void StopsInsideAnswersAsItAlwaysDid()
    {
        (EditorDocument Document, string[] Ids)[] samples =
        [
            (TablePages.Page(), ["t"]), (TablePages.Page(), ["a", "z"]), (TablePages.Page(), ["tr0"]), (TablePages.Page(), []),
            (TablePages.Page(), ["nothing"]),
            (Doc(Bullet("b", "B", P("c", "C"), Bullet("d", "D")), P("e", "E")), ["b"]),
            (Doc(Toggle("g", false, P("h", "Head"), P("i", "Hidden")), Quote("q", P("j", "J"))), ["g", "q"]),
            (Doc(Columns("row", Column("c1", P("x", "X")), Column("c2", P("y", "Y"), Image("i")))), ["c2"]),
        ];
        foreach (var (document, ids) in samples)
        {
            var asBefore = document.Stops.Select(stop => stop.Id).Where(stop => ids.Any(id => document.IsBlock(stop, inside: id)));
            Assert.Equal(asBefore, document.StopsInside(ids));
        }
    }

    [Fact]
    public void StopsInsideIsOneWalkOfTheNote()
    {
        // What it replaced looked the whole note over once for every stop.
        var many = new EditorDocument(Enumerable.Range(0, 20_000).Select(index => P($"p{index}", "x")));
        var ids = many.Blocks.Select(block => block.Id).ToList();
        var clock = Stopwatch.StartNew();
        var found = many.StopsInside(ids);
        clock.Stop();
        Assert.Equal(20_000, found.Count);
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(1), $"took {clock.Elapsed}");
    }
}

public sealed class TableTextTests
{
    [Fact]
    public void ATableAsMarkdown()
    {
        var page = TablePages.Page();
        Assert.Equal("| A | B |\n| --- | --- |\n| C | D |", page.PlainText(["t"]));
        Assert.Equal("Above\n| A | B |\n| --- | --- |\n| C | D |", page.PlainText(["a", "t"]));
    }

    [Fact]
    public void AlignmentPipesAndLineBreaksAreWrittenAsMarkdownHasThem()
    {
        var aligned = Table("t", ["a|b", "one\ntwo", ""], ["1", "2", "3"]);
        aligned.Children[0].Children[0].Align = CellAlign.Left;
        aligned.Children[0].Children[1].Align = CellAlign.Center;
        aligned.Children[0].Children[2].Align = CellAlign.Right;
        Assert.Equal("| a\\|b | one<br>two |   |\n| :--- | :---: | ---: |\n| 1 | 2 | 3 |", Doc(aligned).PlainText(["t"]));
    }

    [Fact]
    public void ATableAsTabSeparatedText()
    {
        Assert.Equal("A\tB\nC\tD", EditorDocument.TabSeparated(TablePages.Page().Block("t")!));
        var awkward = Table("t", ["one\ntwo", "tab\there"]);
        Assert.Equal("one two\ttab here", EditorDocument.TabSeparated(awkward));
    }
}

public sealed class NewTableTests
{
    private const string Made =
        "table#n1\n  row#n2\n    head#n3\n    head#n4\n    head#n5\n  row#n6\n    cell#n7\n    cell#n8\n    cell#n9\n  row#n10\n    cell#n11\n    cell#n12\n    cell#n13";

    [Fact]
    public void ANewTableIsThreeByThreeWithAHeaderRowAndColumnsThatSizeThemselves()
    {
        var table = EditorDocument.NewTable(3, 3, BlockIds.Sequential());
        Assert.Equal(Made, Outline(new EditorDocument([table])));
        Assert.True(table.Table!.SameAs(new TableSettings(headerRow: true, headerColumn: false, [null, null, null])));
    }

    [Fact]
    public void OnAnEmptyLineATableTakesItsPlace()
    {
        var result = Edit(Doc(P("a", "Above"), P("e")), (document, ids) => document.Turn("e", BlockTarget.Table, ids));
        Assert.Equal("p#a Above\n" + Made, result.Outline);
        Assert.Equal("n3|0", result.Selection);
    }

    [Fact]
    public void OnALineWithTextATableGoesBelow()
    {
        var result = Edit(Doc(P("a", "Above"), P("z", "Below")), (document, ids) => document.Turn("a", BlockTarget.Table, ids));
        Assert.Equal("p#a Above\n" + Made + "\np#z Below", result.Outline);
        Assert.Equal("n3|0", result.Selection);
    }

    [Fact]
    public void InAListItemATableGoesAfterTheItem()
    {
        var result = Edit(Doc(Bullet("b", "Item")), (document, ids) => document.Turn("b", BlockTarget.Table, ids));
        Assert.Equal("bullet#b Item\n" + Made, result.Outline);
    }
}

/// <summary>
/// What is done to a table: rows and columns added, removed and moved, its
/// headers, its alignment, its widths.
/// </summary>
public sealed class TableEditTests
{
    /// <summary>Each row of a table as its cells' text, a header cell in brackets.</summary>
    private static string[] Rows(EditorDocument document, string id = "t") =>
        [.. (document.Block(id)?.Children ?? []).Select(row =>
            string.Join("|", row.Children.Select(cell => cell.IsHeader ? $"[{cell.Text.String}]" : cell.Text.String)))];

    private static EditorDocument Made(params string[][] rows) => Doc(P("a", "Above"), Table("t", true, rows), P("z", "Below"));

    private static List<double?> Widths(EditorDocument document) => document.Block("t")!.Table!.Widths;

    [Fact]
    public void ATableSaysHowBigItIsAndWhichCellIsWhere()
    {
        var document = Made(["A", "B", "C"], ["D", "E", "F"]);
        Assert.Equal((2, 3), document.TableSize("t"));
        Assert.Null(document.TableSize("a"));
        Assert.Equal("tr1c2", document.Cell("t", 1, 2)?.Id);
        Assert.Null(document.Cell("t", 2, 0));
        Assert.Null(document.Cell("t", 0, -1));
        Assert.Null(document.Cell("a", 0, 0));
    }

    [Fact]
    public void ARowIsAddedAtAPlaceAndTakesItsColumnsAlignment()
    {
        var document = Made(["A", "B"], ["C", "D"]);
        document.AlignColumn(1, CellAlign.Right, "t");
        var ids = BlockIds.Sequential();
        Assert.True(document.InsertRow("t", 1, ids));
        Assert.Equal(["[A]|[B]", "|", "C|D"], Rows(document));
        Assert.Equal("n2", document.Cell("t", 1, 0)?.Id);
        Assert.Equal(CellAlign.Right, document.Cell("t", 1, 1)?.Align);
        Assert.Null(document.Cell("t", 1, 0)?.Align);

        // At the top, the new row is the header row: the switch is about the place.
        Assert.True(document.InsertRow("t", 0, ids));
        Assert.Equal(["[]|[]", "A|B", "|", "C|D"], Rows(document));
        Assert.Equal(CellAlign.Right, document.Cell("t", 0, 1)?.Align);
    }

    [Fact]
    public void APlacePastTheEndAddsAtTheEnd()
    {
        var document = Made(["A", "B"]);
        var ids = BlockIds.Sequential();
        Assert.True(document.InsertRow("t", 99, ids));
        Assert.True(document.InsertColumn("t", 99, ids));
        Assert.Equal(["[A]|[B]|[]", "||"], Rows(document));
        Assert.False(document.InsertRow("a", 0, ids));
    }

    [Fact]
    public void AColumnIsAddedAtAPlaceAndTakesAWidthWhenItsNeighbourHasOne()
    {
        var document = Made(["A", "B"], ["C", "D"]);
        var ids = BlockIds.Sequential();
        Assert.True(document.InsertColumn("t", 1, ids));
        Assert.Equal(["[A]|[]|[B]", "C||D"], Rows(document));
        Assert.Equal([null, null, null], Widths(document));

        document.SetColumnWidths([100, 150, 200], "t");
        Assert.True(document.InsertColumn("t", 1, ids));
        Assert.Equal([100, 100, 150, 200], Widths(document));
        Assert.True(document.InsertColumn("t", 0, ids));
        Assert.Equal([100, 100, 100, 150, 200], Widths(document));
        Assert.Equal(["[]|[A]|[]|[]|[B]", "|C|||D"], Rows(document));
    }

    [Fact]
    public void RemovingARowOrAColumn()
    {
        var document = Made(["A", "B", "C"], ["D", "E", "F"], ["G", "H", "I"]);
        document.SetColumnWidths([100, 150, 200], "t");
        var ids = BlockIds.Sequential();
        Assert.True(document.RemoveRow("t", 1, ids));
        Assert.True(document.RemoveColumn("t", 0, ids));
        Assert.Equal(["[B]|[C]", "H|I"], Rows(document));
        Assert.Equal([150, 200], Widths(document));
        // The first row gone, the next is the header row.
        Assert.True(document.RemoveRow("t", 0, ids));
        Assert.Equal(["[H]|[I]"], Rows(document));
        Assert.False(document.RemoveRow("t", 5, ids));
    }

    [Fact]
    public void RemovingTheLastRowOrColumnRemovesTheTable()
    {
        var ids = BlockIds.Sequential();
        var oneRow = Made(["A", "B"]);
        Assert.True(oneRow.RemoveRow("t", 0, ids));
        Assert.Equal("p#a Above\np#z Below", Outline(oneRow));

        var oneColumn = Made(["A"], ["B"]);
        Assert.True(oneColumn.RemoveColumn("t", 0, ids));
        Assert.Equal("p#a Above\np#z Below", Outline(oneColumn));

        var alone = Doc(Table("t", ["A"]));
        Assert.True(alone.RemoveRow("t", 0, ids));
        Assert.Equal("p#n1", Outline(alone));
    }

    [Fact]
    public void RowsAndColumnsMove()
    {
        var document = Made(["A", "B", "C"], ["D", "E", "F"], ["G", "H", "I"]);
        document.SetColumnWidths([100, null, 200], "t");
        Assert.True(document.MoveRow("t", 0, 2));
        // The header switch stays with the place, not with the row.
        Assert.Equal(["[D]|[E]|[F]", "G|H|I", "A|B|C"], Rows(document));
        Assert.True(document.MoveColumn("t", 2, 0));
        Assert.Equal(["[F]|[D]|[E]", "I|G|H", "C|A|B"], Rows(document));
        Assert.Equal([200, 100, null], Widths(document));
    }

    [Fact]
    public void AMoveToWhereItIsOrOffTheTableChangesNothing()
    {
        var document = Made(["A", "B"], ["C", "D"]);
        var before = document.Clone();
        Assert.False(document.MoveRow("t", 1, 1));
        Assert.False(document.MoveRow("t", 1, 2));
        Assert.False(document.MoveColumn("t", 0, -1));
        Assert.False(document.MoveColumn("z", 0, 1));
        Assert.True(document.SameAs(before));
    }

    [Fact]
    public void TheHeaderSwitches()
    {
        var document = Made(["A", "B"], ["C", "D"]);
        document.SetHeaderRow(false, "t");
        Assert.Equal(["A|B", "C|D"], Rows(document));
        document.SetHeaderColumn(true, "t");
        Assert.Equal(["[A]|B", "[C]|D"], Rows(document));
        document.SetHeaderRow(true, "t");
        Assert.Equal(["[A]|[B]", "[C]|D"], Rows(document));
        Assert.True(document.Block("t")!.Table!.SameAs(new TableSettings(headerRow: true, headerColumn: true, [null, null])));
    }

    [Fact]
    public void AColumnIsAligned()
    {
        var document = Made(["A", "B"], ["C", "D"]);
        document.AlignColumn(1, CellAlign.Center, "t");
        Assert.Equal(
            [[null, CellAlign.Center], [null, CellAlign.Center]],
            document.Block("t")!.Children.Select(row => row.Children.Select(cell => cell.Align).ToArray()).ToArray());
        document.AlignColumn(1, null, "t");
        Assert.All(document.Block("t")!.Children.SelectMany(row => row.Children), cell => Assert.False(cell.Attrs.ContainsKey("align")));
        // A column that is not there changes nothing.
        var before = document.Clone();
        document.AlignColumn(7, CellAlign.Right, "t");
        Assert.True(document.SameAs(before));
    }

    [Fact]
    public void WidthsAreSetAndCleared()
    {
        var document = Made(["A", "B"], ["C", "D"]);
        document.SetColumnWidths([120.5, 80], "t");
        Assert.Equal([120.5, 80], Widths(document));
        // As many as there are columns, whatever is given.
        document.SetColumnWidths([200], "t");
        Assert.Equal([200, null], Widths(document));
        document.SetColumnWidths([], "t");
        Assert.Equal([null, null], Widths(document));
    }

    [Fact]
    public void ATableBecomesText()
    {
        var document = Made(["A", ""], ["C", "D"]);
        document.Update("tr1c1", cell => cell.Text = cell.Text.Set(TextMark.Bold, true, 0, 1));
        var selection = document.ConvertToText("t", BlockIds.Sequential());
        // Each cell that has any text is a paragraph, and keeps its id, so
        // a link to the cell still lands on its words.
        Assert.Equal("p#a Above\np#tr0c0 A\np#tr1c0 C\np#tr1c1 D\np#z Below", Outline(document));
        Assert.Equal("tr0c0|0", Shape(selection!));
        Assert.True(document.Block("tr1c1")!.Text.Has(TextMark.Bold, 0, 1));
        Assert.False(document.Block("tr0c0")!.IsHeader);
    }

    [Fact]
    public void ATableOfEmptyCellsBecomesOneEmptyLine()
    {
        var document = Doc(Table("t", ["", ""], ["", ""]));
        var ids = BlockIds.Sequential();
        var selection = document.ConvertToText("t", ids);
        Assert.Equal("p#n1", Outline(document));
        Assert.Equal("n1|0", Shape(selection!));
        Assert.Null(document.ConvertToText("n1", ids));
    }

    [Fact]
    public void FromCellToCell()
    {
        var document = Made(["A", "B"], ["C", "D"]);
        Assert.Equal("tr0c1", document.CellFrom("tr0c0", CellStep.Next)?.Id);
        Assert.Equal("tr1c0", document.CellFrom("tr0c1", CellStep.Next)?.Id);
        Assert.Null(document.CellFrom("tr1c1", CellStep.Next));
        Assert.Equal("tr0c1", document.CellFrom("tr1c0", CellStep.Previous)?.Id);
        Assert.Null(document.CellFrom("tr0c0", CellStep.Previous));
        Assert.Equal("tr1c1", document.CellFrom("tr0c1", CellStep.Down)?.Id);
        Assert.Null(document.CellFrom("tr1c1", CellStep.Down));
        Assert.Equal("tr0c0", document.CellFrom("tr1c0", CellStep.Up)?.Id);
        Assert.Null(document.CellFrom("tr0c0", CellStep.Up));
        Assert.Null(document.CellFrom("a", CellStep.Next));
    }
}

/// <summary>
/// Found by the Mac's final review: removing a block looked the whole note
/// over twice for every place the caret can stop, which with a sheet in the
/// note is thousands of times thousands.
/// </summary>
public sealed class BigTableTests
{
    [Theory]
    [InlineData("z")]
    [InlineData("a")]
    public void RemovingABlockBesideABigTableTakesNoTime(string id)
    {
        var cells = Enumerable.Range(0, 600).Select(row => Enumerable.Range(0, 10).Select(column => $"r{row}c{column}").ToArray()).ToArray();
        var document = Doc(P("a", "Above"), Table("t", cells), P("z", "Below"));
        var clock = Stopwatch.StartNew();
        var selection = document.Remove([id], BlockIds.Sequential());
        clock.Stop();
        Assert.True(clock.Elapsed < TimeSpan.FromMilliseconds(300), $"removing {id} took {clock.Elapsed}");
        Assert.Equal(2, document.Blocks.Count);
        Assert.Equal(600, document.Block("t")?.Children.Count);
        Assert.NotEqual(EditorSelection.None, selection);
    }

    [Fact]
    public void RemovingIsWhatItWasWhereTheCaretLands()
    {
        // The same answers as before, by the quicker road.
        var document = Doc(
            P("a", "Above"), Table("t", ["A", "B"]), Toggle("g", false, P("h", "Head"), P("i", "Hidden")), P("z", "Below"));
        var ids = BlockIds.Sequential();
        Assert.Equal("tr0c1|1", Shape(document.Remove(["g"], ids)));
        Assert.Equal("a|5", Shape(document.Remove(["t"], ids)));
        Assert.Equal("z|0", Shape(document.Remove(["a"], ids)));
    }
}
