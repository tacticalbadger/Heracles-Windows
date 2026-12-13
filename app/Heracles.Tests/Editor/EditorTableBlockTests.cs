using Heracles.Editor;
using static Heracles.Tests.Editor.EditorTestSupport;

namespace Heracles.Tests.Editor;

/// <summary>
/// A table read from a stored document and written back, test for test as
/// the Mac has them (the table tests of its EditorBlockTests.swift), and how
/// wide its columns come out (TableGeometryTests.swift).
/// </summary>
public sealed class EditorTableBlockTests
{
    private static EditorDocument Read(string json) =>
        EditorDocument.FromJson(json, BlockIds.Sequential()) ?? throw new InvalidOperationException("not a document");

    /// <summary>
    /// A table as it is stored: a header row, a width on the first column,
    /// the second column aligned right.
    /// </summary>
    private const string StoredTable =
        """
        {"type":"doc","content":[
          {"type":"table","attrs":{"blockId":"t"},"content":[
            {"type":"tableRow","content":[
              {"type":"tableHeader","attrs":{"colwidth":[180]},"content":[
                {"type":"paragraph","attrs":{"blockId":"a"},"content":[{"type":"text","text":"Item"}]}]},
              {"type":"tableHeader","attrs":{"align":"right"},"content":[{"type":"paragraph","attrs":{"blockId":"b"}}]}]},
            {"type":"tableRow","content":[
              {"type":"tableCell","attrs":{"colwidth":[180]},"content":[
                {"type":"paragraph","attrs":{"blockId":"c"},"content":[{"type":"text","text":"Tent","marks":[{"type":"bold"}]}]}]},
              {"type":"tableCell","attrs":{"align":"right"},"content":[
                {"type":"paragraph","attrs":{"blockId":"d"},"content":[{"type":"text","text":"1"}]}]}]}]}]}
        """;

    [Fact]
    public void AStoredTableIsReadAsRowsOfCells()
    {
        var document = Read(StoredTable);
        Assert.Equal("table#t\n  row#n1\n    head#a Item\n    head#b\n  row#n2\n    cell#c Tent\n    cell#d 1", Outline(document));
        var table = document.Blocks[0];
        Assert.True(table.Table!.SameAs(new TableSettings(headerRow: true, headerColumn: false, [180, null])));
        Assert.Equal([null, CellAlign.Right], table.Children[0].Children.Select(cell => cell.Align));
        Assert.Equal([null, CellAlign.Right], table.Children[1].Children.Select(cell => cell.Align));
        Assert.True(table.Children[1].Children[0].Text.Has(TextMark.Bold, 0, 4));
        Assert.True(table.IsContainer && table.Children[0].IsContainer);
        Assert.True(table.Children[0].Children[0].HasText && !table.Children[0].Children[0].IsContainer);
    }

    [Fact]
    public void ATableIsWrittenBackAsItWasStored()
    {
        Assert.True(SameJson(Read(StoredTable).Json, StoredTable));
    }

    [Fact]
    public void ACellsAttributesAreWrittenOnlyWhenSet()
    {
        var written = Doc(Table("t", ["A", "B"], ["C", ""])).Json;
        Assert.True(SameJson(
            written,
            """
            {"type":"doc","content":[{"type":"table","attrs":{"blockId":"t"},"content":[
              {"type":"tableRow","content":[
                {"type":"tableCell","content":[{"type":"paragraph","attrs":{"blockId":"tr0c0"},"content":[{"type":"text","text":"A"}]}]},
                {"type":"tableCell","content":[{"type":"paragraph","attrs":{"blockId":"tr0c1"},"content":[{"type":"text","text":"B"}]}]}]},
              {"type":"tableRow","content":[
                {"type":"tableCell","content":[{"type":"paragraph","attrs":{"blockId":"tr1c0"},"content":[{"type":"text","text":"C"}]}]},
                {"type":"tableCell","content":[{"type":"paragraph","attrs":{"blockId":"tr1c1"}}]}]}]}]}
            """));
        Assert.DoesNotContain("colspan", written);
        Assert.DoesNotContain("rowspan", written);
        Assert.DoesNotContain("colwidth", written);
    }

    [Fact]
    public void TheHeaderSwitchesDecideWhichCellsAreWrittenAsHeaders()
    {
        var both = Table("t", true, ["A", "B"], ["C", "D"]);
        both.Table!.HeaderColumn = true;
        var rows = JsonValue.Parse(Doc(both).Json)!["content"]!.ArrayValue![0]["content"]!.ArrayValue!;
        var kinds = rows.Select(row => row["content"]!.ArrayValue!.Select(cell => cell["type"]!.StringValue).ToArray()).ToArray();
        Assert.Equal([["tableHeader", "tableHeader"], ["tableHeader", "tableCell"]], kinds);
    }

    [Fact]
    public void SeveralParagraphsInACellAreOneTextWithLineBreaks()
    {
        var document = Read(
            """
            {"type":"doc","content":[{"type":"table","content":[
              {"type":"tableRow","content":[
                {"type":"tableCell","content":[
                  {"type":"paragraph","attrs":{"blockId":"x"},"content":[{"type":"text","text":"one"}]},
                  {"type":"paragraph","attrs":{"blockId":"y"},"content":[{"type":"text","text":"two"},{"type":"hardBreak"},{"type":"text","text":"three"}]}]},
                {"type":"tableCell"}]}]}]}
            """);
        Assert.Equal("table#n1\n  row#n2\n    cell#x one⏎two⏎three\n    cell#n3", Outline(document));
    }

    [Fact]
    public void ShortRowsArePaddedWhenRead()
    {
        var document = Read(
            """
            {"type":"doc","content":[{"type":"table","attrs":{"blockId":"t"},"content":[
              {"type":"tableRow","content":[{"type":"tableCell","content":[{"type":"paragraph","attrs":{"blockId":"a"}}]}]},
              {"type":"tableRow","content":[
                {"type":"tableCell","content":[{"type":"paragraph","attrs":{"blockId":"b"}}]},
                {"type":"tableCell","content":[{"type":"paragraph","attrs":{"blockId":"c"}}]}]}]}]}
            """);
        Assert.Equal([2, 2], document.Blocks[0].Children.Select(row => row.Children.Count));
        Assert.Equal([null, null], document.Blocks[0].Table!.Widths);
    }

    [Fact]
    public void TheHeaderColumnSwitchIsReadFromEveryRowsFirstCell()
    {
        static string Cell(string type, string id) =>
            $$"""{"type":"{{type}}","content":[{"type":"paragraph","attrs":{"blockId":"{{id}}"} }]}""";

        static string Stored(params string[][] rows)
        {
            var written = rows.Select((types, row) =>
                $$"""{"type":"tableRow","content":[{{string.Join(",", types.Select((type, column) => Cell(type, $"r{row}c{column}")))}}]}""");
            return $$"""{"type":"doc","content":[{"type":"table","attrs":{"blockId":"t"},"content":[{{string.Join(",", written)}}]}]}""";
        }

        static TableSettings Settings(params string[][] rows) => Read(Stored(rows)).Blocks[0].Table!;

        Assert.True(Settings(["tableHeader", "tableCell"], ["tableHeader", "tableCell"]).SameAs(new TableSettings(false, true, [null, null])));
        Assert.True(Settings(["tableHeader", "tableHeader"], ["tableHeader", "tableCell"]).SameAs(new TableSettings(true, true, [null, null])));
        // One row of headers is a header row, not a header column as well.
        Assert.True(Settings(["tableHeader", "tableHeader"]).SameAs(new TableSettings(true, false, [null, null])));
        Assert.True(Settings(["tableCell", "tableHeader"], ["tableCell", "tableCell"]).SameAs(new TableSettings(false, false, [null, null])));
    }

    [Fact]
    public void ATableWithAMergedCellOrABlockInACellIsKeptAsStored()
    {
        const string Merged =
            """
            {"type":"doc","content":[{"type":"table","attrs":{"blockId":"t"},"content":[
              {"type":"tableRow","content":[
                {"type":"tableCell","attrs":{"colspan":2,"rowspan":1},"content":[{"type":"paragraph","attrs":{"blockId":"a"}}]}]},
              {"type":"tableRow","content":[
                {"type":"tableCell","content":[{"type":"paragraph","attrs":{"blockId":"b"}}]},
                {"type":"tableCell","content":[{"type":"paragraph","attrs":{"blockId":"c"}}]}]}]}]}
            """;
        Assert.Equal("unknown#t", Outline(Read(Merged)));
        Assert.True(SameJson(Read(Merged).Json, Merged));

        const string Listed =
            """
            {"type":"doc","content":[{"type":"table","attrs":{"blockId":"t"},"content":[
              {"type":"tableRow","content":[
                {"type":"tableCell","content":[{"type":"bulletList","content":[
                  {"type":"listItem","attrs":{"blockId":"i"},"content":[{"type":"paragraph","attrs":{"blockId":"p"}}]}]}]},
                {"type":"tableCell","content":[{"type":"paragraph","attrs":{"blockId":"c"}}]}]}]}]}
            """;
        Assert.Equal("unknown#t", Outline(Read(Listed)));
        Assert.True(SameJson(Read(Listed).Json, Listed));
    }

    [Fact]
    public void ASpanOfOneIsNoMerge()
    {
        var document = Read(
            """
            {"type":"doc","content":[{"type":"table","attrs":{"blockId":"t"},"content":[
              {"type":"tableRow","content":[
                {"type":"tableCell","attrs":{"colspan":1,"rowspan":1,"colwidth":null},"content":[{"type":"paragraph","attrs":{"blockId":"a"}}]},
                {"type":"tableCell","content":[{"type":"paragraph","attrs":{"blockId":"b"}}]}]}]}]}
            """);
        Assert.Equal("table#t\n  row#n1\n    cell#a\n    cell#b", Outline(document));
        Assert.DoesNotContain("colspan", document.Json);
    }

    [Fact]
    public void AnAttributeThisEditorDoesNotKnowSurvivesOnATableARowAndACell()
    {
        const string Stored =
            """
            {"type":"doc","content":[{"type":"table","attrs":{"blockId":"t","caption":"Prices"},"content":[
              {"type":"tableRow","attrs":{"height":40},"content":[
                {"type":"tableCell","attrs":{"background":"#fee"},"content":[{"type":"paragraph","attrs":{"blockId":"a"}}]},
                {"type":"tableCell","content":[{"type":"paragraph","attrs":{"blockId":"b"}}]}]}]}]}
            """;
        Assert.True(SameJson(Read(Stored).Json, Stored));
    }

    [Fact]
    public void ACopyOfATableHasNewIdsThroughout()
    {
        var copy = EditorDocument.Fresh([Table("t", ["A", "B"])], BlockIds.Sequential())[0];
        Assert.Equal("table#n1\n  row#n2\n    cell#n3 A\n    cell#n4 B", Outline(new EditorDocument([copy])));
    }

    [Fact]
    public void ACopyOfABlockSharesNothingOfItsTable()
    {
        // What a C# translation can get wrong that Swift cannot: the copy's
        // settings must be its own.
        var table = Table("t", true, ["A", "B"]);
        var copy = table.Clone();
        Assert.True(copy.SameAs(table));
        copy.Table!.Widths[0] = 120;
        Assert.Null(table.Table!.Widths[0]);
        Assert.False(copy.SameAs(table));
        copy = table.Clone();
        copy.Children[0].Children[0].IsHeader = false;
        Assert.False(copy.SameAs(table));
    }
}

/// <summary>How wide a table's columns are, which is arithmetic.</summary>
public sealed class TableGeometryTests
{
    private static double[] Widths(double?[] stored, double[] natural, double available) =>
        TableGeometry.ColumnWidths(stored, natural, available);

    [Fact]
    public void ColumnsThatSizeThemselvesShareTheRoom()
    {
        Assert.Equal([200, 200, 200], Widths([null, null, null], [10, 10, 10], 600));
    }

    [Fact]
    public void ALongColumnTakesMoreInProportion()
    {
        Assert.Equal([200, 600], Widths([null, null], [100, 300], 800));
    }

    [Fact]
    public void NaturalWidthsAreHeldBetween80And320()
    {
        Assert.Equal([80, 320], Widths([null, null], [10, 1000], 400));
    }

    [Fact]
    public void ATableTooWideForTheRoomKeepsItsWidths()
    {
        var ten = Widths(new double?[10], Enumerable.Repeat(200.0, 10).ToArray(), 600);
        Assert.Equal(Enumerable.Repeat(200.0, 10), ten);
    }

    [Fact]
    public void StoredWidthsAreKeptAndTheRestShareWhatIsLeft()
    {
        Assert.Equal([150, 225, 225], Widths([150, null, null], [0, 50, 50], 600));
    }

    [Fact]
    public void WhenEveryWidthIsStoredNothingIsShared()
    {
        Assert.Equal([100, 100], Widths([100, 100], [500, 500], 600));
    }

    [Fact]
    public void AStoredWidthIsNeverUnder40()
    {
        Assert.Equal([40, 40, 40], Widths([5, 0, -30], [0, 0, 0], 600));
    }

    [Fact]
    public void TheWidthsAreWholeUnitsThatAddUpToTheRoomWhenShared()
    {
        var shared = Widths([null, null, null], [10, 10, 10], 601);
        Assert.Equal(601, shared.Sum());
        Assert.All(shared, width => Assert.Equal(Math.Round(width), width));
        var uneven = Widths([null, null, null], [90, 170, 311], 700.6);
        Assert.Equal(700, uneven.Sum());
        Assert.All(uneven, width => Assert.Equal(Math.Round(width), width));
    }

    [Fact]
    public void ATableWithNoColumnsHasNoWidths()
    {
        Assert.Empty(Widths([], [], 600));
    }

    [Fact]
    public void TheNaturalWidthsDecideHowManyColumnsThereAre()
    {
        // A width stored for a column that is not there is not a column.
        Assert.Equal([100, 100], Widths([100, 100, 100], [10, 10], 600));
        Assert.Equal([100, 500], Widths([100], [10, 10], 600));
    }

    [Fact]
    public void APlaceIsInTheRowOrColumnThatStartsAtOrBeforeIt()
    {
        double[] edges = [0, 100, 250, 400];
        Assert.Equal(0, TableGeometry.IndexAt(-5, edges));
        Assert.Equal(0, TableGeometry.IndexAt(0, edges));
        Assert.Equal(0, TableGeometry.IndexAt(99.5, edges));
        Assert.Equal(1, TableGeometry.IndexAt(100, edges));
        Assert.Equal(2, TableGeometry.IndexAt(399, edges));
        // Past the last edge is still in the last.
        Assert.Equal(2, TableGeometry.IndexAt(4000, edges));
        Assert.Equal(0, TableGeometry.IndexAt(10, [0]));
    }
}
