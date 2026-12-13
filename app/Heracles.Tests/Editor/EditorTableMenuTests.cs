using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using Heracles.Editor;
using static Heracles.Tests.Editor.EditorTestSupport;

namespace Heracles.Tests.Editor;

/// <summary>
/// Making a table, and changing one from its menus, its two buttons and the
/// edges of its columns: the Mac's EditorTableMenuTests.swift.
/// </summary>
public sealed class EditorTableMenuTests
{
    /// <summary>
    /// A paragraph, a table of three rows of three with a header row, a
    /// paragraph. The caret is in the middle cell.
    /// </summary>
    private static EditorHarness Harness()
    {
        var harness = new EditorHarness(
            P("a", "Above"), Table("t", true, ["A", "B", "C"], ["D", "E", "F"], ["G", "H", "I"]), P("z", "Below"));
        harness.Caret("tr1c1", 1);
        return harness;
    }

    private static TableBlockView TableView(EditorHarness harness, string id = "t") => harness.View<TableBlockView>(id);

    /// <summary>Each row of the table as its cells' text, a header cell in brackets.</summary>
    private static string[] Rows(EditorHarness harness, string id = "t") =>
        [.. (harness.Editor.Document.Block(id)?.Children ?? []).Select(row =>
            string.Join("|", row.Children.Select(cell => cell.IsHeader ? $"[{cell.Text.String}]" : cell.Text.String)))];

    private static List<double?> Widths(EditorHarness harness, string id = "t") => harness.Editor.Document.Block(id)!.Table!.Widths;

    private static readonly string[] Untouched = ["[A]|[B]|[C]", "D|E|F", "G|H|I"];

    // Making one

    [Fact]
    public void SlashTableMakesThreeByThreeWithAHeaderAndEqualStoredWidths() => Sta.Run(() =>
    {
        var harness = new EditorHarness(P("a", "Above"), P("e"));
        var room = harness.Frame("e").Width;
        harness.Caret("e", 0);
        harness.Type("/table");
        Assert.Equal(["Table"], harness.Editor.SlashCommands.Select(command => command.Title));
        harness.Press(Key.Enter);

        Assert.Equal(
            "p#a Above\ntable#n1\n  row#n2\n    head#n3\n    head#n4\n    head#n5\n  row#n6\n    cell#n7\n    cell#n8\n    cell#n9\n  row#n10\n    cell#n11\n    cell#n12\n    cell#n13",
            harness.Outline);
        Assert.Equal("n3|0", harness.Selection);
        Assert.Equal("n3", harness.Focused?.BlockId);
        var widths = Widths(harness, "n1").OfType<double>().ToList();
        // Three equal widths, stored, so nothing moves as it is typed in.
        Assert.Equal(3, widths.Count);
        Assert.Single(widths.Distinct());
        Assert.True(Math.Abs(widths.Sum() - (room - EditorTheme.TableControl)) <= 3, $"{widths.Sum()} of {room}");
        // One step to undo, which gives back the line and what was typed in it.
        harness.Editor.Undo();
        Assert.Equal("p#a Above\np#e /table", harness.Outline);
    });

    [Fact]
    public void SlashTableOnALineWithTextPutsTheTableBelow() => Sta.Run(() =>
    {
        var harness = new EditorHarness(P("a", "Above"));
        harness.Caret("a", 5);
        harness.Type(" /table");
        harness.Press(Key.Enter);
        Assert.StartsWith("p#a Above \ntable#n1\n  row#n2\n    head#n3", harness.Outline);
        Assert.Equal("n3|0", harness.Selection);
    });

    [Fact]
    public void TheSlashMenuFindsATableByItsOtherNames() => Sta.Run(() =>
    {
        foreach (var name in (string[])["grid", "rows", "columns", "spreadsheet"])
        {
            Assert.Contains("Table", SlashCommand.Matching(name).Select(command => command.Title));
        }
    });

    [Fact]
    public void InsertTableFromTheMenuBar() => Sta.Run(() =>
    {
        var harness = new EditorHarness(P("a", "Above"), P("e"));
        harness.Caret("e", 0);
        Assert.True(harness.Editor.CanPerform(TableCommand.InsertTable));
        harness.Editor.Apply(new EditorFormat.OfTable(TableCommand.InsertTable));
        Assert.Equal([BlockKind.Paragraph, BlockKind.Table], harness.Editor.Document.Blocks.Select(block => block.Kind));
        Assert.All(harness.Editor.Document.Blocks[1].Table!.Widths, width => Assert.NotNull(width));
        Assert.Equal(0, harness.Editor.Document.CellPlaceOf(harness.Focused?.BlockId ?? "")?.Row);
    });

    // Commands

    public static TheoryData<int, string[]> Commands => new()
    {
        { (int)TableCommand.RowAbove, ["[A]|[B]|[C]", "||", "D|E|F", "G|H|I"] },
        { (int)TableCommand.RowBelow, ["[A]|[B]|[C]", "D|E|F", "||", "G|H|I"] },
        { (int)TableCommand.ColumnLeft, ["[A]|[]|[B]|[C]", "D||E|F", "G||H|I"] },
        { (int)TableCommand.ColumnRight, ["[A]|[B]|[]|[C]", "D|E||F", "G|H||I"] },
        { (int)TableCommand.MoveRowUp, ["[D]|[E]|[F]", "A|B|C", "G|H|I"] },
        { (int)TableCommand.MoveRowDown, ["[A]|[B]|[C]", "G|H|I", "D|E|F"] },
        { (int)TableCommand.MoveColumnLeft, ["[B]|[A]|[C]", "E|D|F", "H|G|I"] },
        { (int)TableCommand.MoveColumnRight, ["[A]|[C]|[B]", "D|F|E", "G|I|H"] },
        { (int)TableCommand.DeleteRow, ["[A]|[B]|[C]", "G|H|I"] },
        { (int)TableCommand.DeleteColumn, ["[A]|[C]", "D|F", "G|I"] },
        { (int)TableCommand.HeaderRow, ["A|B|C", "D|E|F", "G|H|I"] },
        { (int)TableCommand.HeaderColumn, ["[A]|[B]|[C]", "[D]|E|F", "[G]|H|I"] },
    };

    [Theory]
    [MemberData(nameof(Commands))]
    public void EveryCommandDoesWhatItSays(int which, string[] expected) => Sta.Run(() =>
    {
        var command = (TableCommand)which;
        var harness = Harness();
        Assert.True(harness.Editor.CanPerform(command));
        harness.Editor.Perform(command);
        Assert.Equal(expected, Rows(harness));
        // One step to undo.
        harness.Editor.Undo();
        Assert.Equal(Untouched, Rows(harness));
    });

    [Fact]
    public void AColumnIsAlignedFromTheMenu() => Sta.Run(() =>
    {
        var harness = Harness();
        harness.Editor.Perform(TableCommand.AlignRight);
        Assert.All(harness.Editor.Document.Block("t")!.Children, row => Assert.Equal(CellAlign.Right, row.Children[1].Align));
        Assert.True(harness.Editor.IsOn(TableCommand.AlignRight) && !harness.Editor.IsOn(TableCommand.AlignLeft));
        // The text of the cells says so too, drawn and being typed in.
        Assert.Equal(TextAlignment.Right, EditorTheme.Alignment(harness.Editor.Document.Block("tr0c1")!));
        // Left is what a cell is when it says nothing.
        harness.Editor.Perform(TableCommand.AlignLeft);
        Assert.All(harness.Editor.Document.Block("t")!.Children, row => Assert.False(row.Children[1].Attrs.ContainsKey("align")));
        Assert.True(harness.Editor.IsOn(TableCommand.AlignLeft) && !harness.Editor.IsOn(TableCommand.AlignRight));
    });

    [Fact]
    public void ConvertToTextAndDeleteTable() => Sta.Run(() =>
    {
        var converted = Harness();
        converted.Editor.Perform(TableCommand.ConvertToText);
        Assert.Equal(
            "p#a Above\np#tr0c0 A\np#tr0c1 B\np#tr0c2 C\np#tr1c0 D\np#tr1c1 E\np#tr1c2 F\np#tr2c0 G\np#tr2c1 H\np#tr2c2 I\np#z Below",
            converted.Outline);
        Assert.Equal("tr0c0|0", converted.Selection);

        var deleted = Harness();
        deleted.Editor.Perform(TableCommand.DeleteTable);
        Assert.Equal("p#a Above\np#z Below", deleted.Outline);
        Assert.Equal("a|5", deleted.Selection);
        deleted.Editor.Undo();
        Assert.Equal(
            [BlockKind.Paragraph, BlockKind.Table, BlockKind.Paragraph], deleted.Editor.Document.Blocks.Select(block => block.Kind));
    });

    [Fact]
    public void TheCaretStaysInItsCellOrGoesToTheOneThatTookItsPlace() => Sta.Run(() =>
    {
        // Adding and moving leave the caret in the cell it was in.
        TableCommand[] staying =
        [
            TableCommand.RowAbove, TableCommand.RowBelow, TableCommand.ColumnLeft, TableCommand.ColumnRight, TableCommand.MoveRowUp,
            TableCommand.MoveColumnRight, TableCommand.HeaderColumn, TableCommand.AlignCenter,
        ];
        foreach (var command in staying)
        {
            var harness = Harness();
            harness.Editor.Perform(command);
            Assert.True(harness.Selection == "tr1c1|1", $"{command}: {harness.Selection}");
            Assert.True(harness.Focused?.BlockId == "tr1c1", $"{command}");
        }
        // Its row or its column gone, it is in the one that took the place.
        var row = Harness();
        row.Editor.Perform(TableCommand.DeleteRow);
        Assert.Equal("tr2c1|0", row.Selection);
        var column = Harness();
        column.Editor.Perform(TableCommand.DeleteColumn);
        Assert.Equal("tr1c2|0", column.Selection);
        // The last row gone, in the one before it.
        var last = Harness();
        last.Caret("tr2c2", 0);
        last.Editor.Perform(TableCommand.DeleteRow);
        Assert.Equal("tr1c2|0", last.Selection);
    });

    [Fact]
    public void RemovingTheOnlyRowRemovesTheTableAndTheCaretLandsOutside() => Sta.Run(() =>
    {
        var harness = new EditorHarness(P("a", "Above"), Table("t", ["A", "B"]));
        harness.Caret("tr0c0", 0);
        harness.Editor.Perform(TableCommand.DeleteRow);
        Assert.Equal("p#a Above", harness.Outline);
        Assert.Equal("a|5", harness.Selection);
        Assert.Equal("a", harness.Focused?.BlockId);
    });

    [Fact]
    public void CommandsAreOnlyForACell() => Sta.Run(() =>
    {
        var harness = Harness();
        TableCommand[] inATable =
        [
            TableCommand.RowAbove, TableCommand.RowBelow, TableCommand.ColumnLeft, TableCommand.ColumnRight, TableCommand.DeleteRow,
            TableCommand.DeleteColumn, TableCommand.HeaderRow, TableCommand.HeaderColumn, TableCommand.AlignCenter,
            TableCommand.ConvertToText, TableCommand.DeleteTable,
        ];
        Assert.All(inATable, command => Assert.True(harness.Editor.CanPerform(command)));
        // A table does not go in a table, and no width is stored.
        Assert.False(harness.Editor.CanPerform(TableCommand.InsertTable));
        Assert.False(harness.Editor.CanPerform(TableCommand.ResetWidths));

        harness.Caret("a", 0);
        Assert.All(inATable, command => Assert.False(harness.Editor.CanPerform(command)));
        Assert.True(harness.Editor.CanPerform(TableCommand.InsertTable));
        var before = harness.Outline;
        foreach (var command in inATable) harness.Editor.Perform(command);
        Assert.Equal(before, harness.Outline);

        harness.Editor.IsEditable = false;
        Assert.False(harness.Editor.CanPerform(TableCommand.InsertTable));
    });

    [Fact]
    public void MovingStopsAtTheTablesEdges() => Sta.Run(() =>
    {
        var harness = Harness();
        harness.Caret("tr0c0", 0);
        Assert.False(harness.Editor.CanPerform(TableCommand.MoveRowUp) || harness.Editor.CanPerform(TableCommand.MoveColumnLeft));
        Assert.True(harness.Editor.CanPerform(TableCommand.MoveRowDown) && harness.Editor.CanPerform(TableCommand.MoveColumnRight));
        harness.Caret("tr2c2", 0);
        Assert.False(harness.Editor.CanPerform(TableCommand.MoveRowDown) || harness.Editor.CanPerform(TableCommand.MoveColumnRight));
        var before = harness.Outline;
        harness.Editor.Perform(TableCommand.MoveRowDown);
        Assert.Equal(before, harness.Outline);
    });

    [Fact]
    public void TheHeaderItemsSayWhetherTheyAreOn() => Sta.Run(() =>
    {
        var harness = Harness();
        Assert.True(harness.Editor.IsOn(TableCommand.HeaderRow) && !harness.Editor.IsOn(TableCommand.HeaderColumn));
        harness.Editor.Perform(TableCommand.HeaderRow);
        harness.Editor.Perform(TableCommand.HeaderColumn);
        Assert.True(!harness.Editor.IsOn(TableCommand.HeaderRow) && harness.Editor.IsOn(TableCommand.HeaderColumn));
        Assert.False(harness.Editor.IsOn(TableCommand.RowAbove));
    });

    // Menus

    /// <summary>
    /// The titles of a menu's entries, a line as a dash, and those of a
    /// submenu after its own in brackets.
    /// </summary>
    private static string[] Titles(IEnumerable<BlockMenuItem> items) =>
        [.. items.Select(item => item.Title.Length == 0 ? "-"
            : item.Inside is null ? item.Title
            : $"{item.Title} [{string.Join(", ", item.Inside.Select(inner => inner.Title))}]")];

    [Fact]
    public void ARightClickInACellOffersTheTableMenu() => Sta.Run(() =>
    {
        var harness = Harness();
        var table = harness.Editor.TextMenu().Single(item => item.Title == "Table").Inside!;
        Assert.Equal(
            [
                "Insert Row Above", "Insert Row Below", "Insert Column Left", "Insert Column Right", "-", "Move Row Up", "Move Row Down",
                "Move Column Left", "Move Column Right", "-", "Delete Row", "Delete Column", "-", "Header Row", "Header Column",
                "Align Column [Left, Centre, Right]", "Reset Column Widths", "-", "Convert to Text", "Delete Table",
            ],
            Titles(table));
        BlockMenuItem Named(string title) => table.Single(item => item.Title == title);
        // Ticked when on, and greyed out when there is nothing for it to do.
        Assert.True(Named("Header Row").IsTicked);
        Assert.False(Named("Header Column").IsTicked);
        Assert.False(Named("Reset Column Widths").IsEnabled);
        Assert.True(Named("Move Row Up").IsEnabled);
        Assert.True(Named("Align Column").Inside!.Single(item => item.Title == "Left").IsTicked);

        // Choosing one does it.
        Named("Delete Row").Run!();
        Assert.Equal(["[A]|[B]|[C]", "G|H|I"], Rows(harness));
    });

    [Fact]
    public void TheMenuAtATablesEdgeGreysOutWhatWouldGoOffIt() => Sta.Run(() =>
    {
        var harness = Harness();
        harness.Caret("tr0c0", 0);
        var table = harness.Editor.TextMenu().Single(item => item.Title == "Table").Inside!;
        Assert.False(table.Single(item => item.Title == "Move Row Up").IsEnabled);
        Assert.False(table.Single(item => item.Title == "Move Column Left").IsEnabled);
        Assert.True(table.Single(item => item.Title == "Move Row Down").IsEnabled);
    });

    [Fact]
    public void ARightClickOutsideATableOffersNoTableMenu() => Sta.Run(() =>
    {
        var harness = Harness();
        harness.Caret("a", 0);
        Assert.DoesNotContain("Table", harness.Editor.TextMenu().Select(item => item.Title));
    });

    [Fact]
    public void TheMenuBarsListIsTheSameWithInsertTableFirst()
    {
        static IEnumerable<string> Flat(IEnumerable<TableMenuEntry> entries) => entries.Select(entry =>
            entry.IsLine ? "-"
            : entry.Inside is null ? entry.Title
            : $"{entry.Title} [{string.Join(", ", entry.Inside.Select(inner => inner.Title))}]");

        var menu = BlockEditorController.TableMenu;
        Assert.Equal(["Insert Table", "-", "Insert Row Above"], Flat(menu).Take(3));
        Assert.Equal("Delete Table", Flat(menu).Last());
        // Every command is in the menu once.
        var commands = menu.SelectMany(entry => (entry.Inside ?? []).Select(inner => inner.Command).Prepend(entry.Command))
            .OfType<TableCommand>().ToList();
        Assert.Equal(19, commands.Count);
        Assert.Equal(Enum.GetValues<TableCommand>().Order(), commands.Order());
    }

    [Fact]
    public void TheTableContextFollowsTheCaret() => Sta.Run(() =>
    {
        var harness = new EditorHarness(P("a", "Above"), Table("t", true, ["A", "B"], ["C", "D"]), P("z", "Below"));
        harness.Caret("a", 0);
        Assert.Null(harness.Editor.TableContext);
        harness.Caret("tr1c1", 0);
        Assert.Equal(new TableContext(true, false, null), harness.Editor.TableContext);
        harness.Editor.Perform(TableCommand.AlignRight);
        Assert.Equal(new TableContext(true, false, CellAlign.Right), harness.Editor.TableContext);
        harness.Caret("z", 0);
        Assert.Null(harness.Editor.TableContext);
        harness.Editor.Select(EditorSelection.Blocks(["t"]));
        Assert.Null(harness.Editor.TableContext);
    });

    // The two buttons, and the edges

    private static void Click(System.Windows.Controls.Button button) => button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));

    [Fact]
    public void TheTwoButtonsAddARowAndAColumn() => Sta.Run(() =>
    {
        var harness = Harness();
        var table = TableView(harness);
        // Shown while the caret is in the table.
        Assert.True(table.ShowsControls);
        Click(table.AddRowButton);
        Assert.Equal(["[A]|[B]|[C]", "D|E|F", "G|H|I", "||"], Rows(harness));
        Click(table.AddColumnButton);
        Assert.Equal(["[A]|[B]|[C]|[]", "D|E|F|", "G|H|I|", "|||"], Rows(harness));
        // The caret stays where it was.
        Assert.Equal("tr1c1|1", harness.Selection);
        // Under the table and at its right, clear of the cells.
        harness.Layout();
        var cells = table.Scroll.TransformToAncestor(table).TransformBounds(new Rect(table.Scroll.RenderSize));
        var row = table.AddRowButton.TransformToAncestor(table).TransformBounds(new Rect(table.AddRowButton.RenderSize));
        var column = table.AddColumnButton.TransformToAncestor(table).TransformBounds(new Rect(table.AddColumnButton.RenderSize));
        Assert.True(row.Top >= cells.Bottom, $"{row} under {cells}");
        Assert.True(column.Left >= cells.Right, $"{column} beside {cells}");

        harness.Caret("a", 0);
        // Hidden once the caret has left.
        Assert.False(table.ShowsControls);
        harness.Caret("tr0c0", 0);
        Assert.True(table.ShowsControls);
        harness.Editor.IsEditable = false;
        // And in a note that cannot be edited.
        Assert.False(TableView(harness).ShowsControls);
    });

    [Fact]
    public void DraggingAnEdgeStoresEveryColumnsWidth() => Sta.Run(() =>
    {
        var harness = Harness();
        var table = TableView(harness);
        var start = table.ColumnWidths.ToArray();
        Assert.Equal([null, null, null], Widths(harness));
        harness.Editor.BeginUndoGroup();
        table.ResizeColumn(0, 20, start);
        table.ResizeColumn(0, 40, start);
        Assert.Equal([start[0] + 40, start[1], start[2]], Widths(harness));
        harness.Layout();
        Assert.Equal([start[0] + 40, start[1], start[2]], table.ColumnWidths);
        // The whole drag is one step to undo.
        harness.Editor.Undo();
        Assert.Equal([null, null, null], Widths(harness));
    });

    [Fact]
    public void AColumnIsNeverDraggedNarrowerThanItCanBe() => Sta.Run(() =>
    {
        var harness = Harness();
        var table = TableView(harness);
        table.ResizeColumn(1, -5_000, table.ColumnWidths.ToArray());
        Assert.Equal(TableGeometry.LeastStored, Widths(harness)[1]);
    });

    [Fact]
    public void AnEdgeIsFoundWithinThreeUnitsOfIt() => Sta.Run(() =>
    {
        var harness = Harness();
        var table = TableView(harness);
        var first = table.FrameOfCell("tr1c0")!.Value;
        var middle = first.Top + first.Height / 2;
        Assert.Equal(0, table.ColumnEdgeAt(new Point(first.Right + 2, middle)));
        Assert.Equal(0, table.ColumnEdgeAt(new Point(first.Right - 3, middle)));
        Assert.Null(table.ColumnEdgeAt(new Point(first.Right - 8, middle)));
        // The table's own left edge moves nothing.
        Assert.Null(table.ColumnEdgeAt(new Point(first.Left, middle)));
        var last = table.FrameOfCell("tr1c2")!.Value;
        Assert.Equal(2, table.ColumnEdgeAt(new Point(last.Right, middle)));
        harness.Editor.IsEditable = false;
        Assert.Null(TableView(harness).ColumnEdgeAt(new Point(first.Right, middle)));
    });

    [Fact]
    public void ResetColumnWidthsClearsThem() => Sta.Run(() =>
    {
        var harness = Harness();
        var table = TableView(harness);
        table.ResizeColumn(0, 40, table.ColumnWidths.ToArray());
        Assert.True(harness.Editor.CanPerform(TableCommand.ResetWidths));
        harness.Editor.Perform(TableCommand.ResetWidths);
        Assert.Equal([null, null, null], Widths(harness));
    });
}
