using System.Windows;
using System.Windows.Input;
using Heracles.Editor;
using static Heracles.Tests.Editor.EditorTestSupport;

namespace Heracles.Tests.Editor;

/// <summary>
/// The keys that are different in a cell of a table, test for test as the
/// Mac has them (EditorTableKeyTests.swift), with real text boxes in no
/// window.
/// </summary>
public sealed class EditorTableKeyTests
{
    // A row has no stored id. Loaded, the two rows are n1 and n2, and what
    // is made next starts at n3.
    private const string TableOutline = "table#t\n  row#n1\n    head#tr0c0 A\n    head#tr0c1 B\n  row#n2\n    cell#tr1c0 C\n    cell#tr1c1 D";
    private const string PageOutline = "p#a Above\n" + TableOutline + "\np#z Below";

    /// <summary>A paragraph, a table of two rows of two with a header row, a paragraph.</summary>
    private static EditorHarness Harness() => new(P("a", "Above"), Table("t", true, ["A", "B"], ["C", "D"]), P("z", "Below"));

    private static string? TextOf(EditorHarness harness, string id) => harness.Editor.Document.Block(id)?.Text.String;

    [Fact]
    public void TabGoesToTheNextCellWithItsTextSelected() => Sta.Run(() =>
    {
        var harness = Harness();
        harness.Caret("tr0c0", 0);
        harness.Press(Key.Tab);
        Assert.Equal("tr0c1|0-1", harness.Selection);
        Assert.Equal("tr0c1", harness.Focused?.BlockId);
        harness.Press(Key.Tab);
        Assert.Equal("tr1c0|0-1", harness.Selection);
        // What is typed takes the place of what was selected, as in a spreadsheet.
        harness.Type("x");
        Assert.Equal("x", TextOf(harness, "tr1c0"));
        Assert.Contains("row#n2\n    cell#tr1c0 x", harness.Outline);
    });

    [Fact]
    public void ShiftTabGoesBackAndStopsAtTheFirstCell() => Sta.Run(() =>
    {
        var harness = Harness();
        harness.Caret("tr0c1", 0);
        harness.Press(Key.Tab, ModifierKeys.Shift);
        Assert.Equal("tr0c0|0-1", harness.Selection);
        harness.Press(Key.Tab, ModifierKeys.Shift);
        Assert.Equal("tr0c0|0-1", harness.Selection);
        Assert.Equal(PageOutline, harness.Outline);
    });

    [Fact]
    public void TabInTheLastCellAddsARow() => Sta.Run(() =>
    {
        var harness = Harness();
        harness.Caret("tr1c1", 1);
        harness.Press(Key.Tab);
        Assert.Equal("p#a Above\n" + TableOutline + "\n  row#n3\n    cell#n4\n    cell#n5\np#z Below", harness.Outline);
        Assert.Equal("n4|0", harness.Selection);
        Assert.Equal("n4", harness.Focused?.BlockId);
        // One step to undo, and the caret goes back to where it was.
        harness.Editor.Undo();
        Assert.Equal(PageOutline, harness.Outline);
        Assert.Equal("tr1c1|1", harness.Selection);
    });

    [Fact]
    public void ReturnIsANewLineInTheCell() => Sta.Run(() =>
    {
        var harness = Harness();
        harness.Caret("tr1c0", 1);
        harness.Press(Key.Enter);
        harness.Type("x");
        Assert.Equal("C\nx", TextOf(harness, "tr1c0"));
        Assert.Equal(2, harness.Editor.Document.TableSize("t")?.Rows);
        Assert.Equal("tr1c0|3", harness.Selection);
    });

    [Fact]
    public void UpAndDownKeepTheColumn() => Sta.Run(() =>
    {
        var harness = Harness();
        harness.Caret("tr0c1", 0);
        harness.Press(Key.Down);
        Assert.StartsWith("tr1c1|", harness.Selection);
        harness.Press(Key.Down);
        Assert.StartsWith("z|", harness.Selection);
        harness.Caret("tr1c0", 0);
        harness.Press(Key.Up);
        Assert.StartsWith("tr0c0|", harness.Selection);
        harness.Press(Key.Up);
        Assert.StartsWith("a|", harness.Selection);
    });

    [Fact]
    public void UpAndDownInsideACellOfSeveralLinesAreTheTextBoxsOwn() => Sta.Run(() =>
    {
        var harness = new EditorHarness(Table("t", ["one\ntwo", "B"], ["C", "D"]));
        harness.Caret("tr0c0", 1);
        harness.Press(Key.Down);
        // Still in the cell, on its second line.
        Assert.StartsWith("tr0c0|", harness.Selection);
        harness.Press(Key.Down);
        Assert.StartsWith("tr1c0|", harness.Selection);
    });

    [Fact]
    public void IntoATableFromOutsideLandsInTheColumnUnderTheCaret() => Sta.Run(() =>
    {
        // One line, long enough to end over the table's second column.
        const string Line = "A line of words that is long enough to end past the middle of it";
        var harness = new EditorHarness(P("a", Line), Table("t", ["A", "B"], ["C", "D"]), P("z", Line));
        Assert.True(harness.Frame("a").Height < 40, "the line is one line");
        harness.Caret("a", 0);
        harness.Press(Key.Down);
        Assert.StartsWith("tr0c0|", harness.Selection);
        harness.Caret("a", Line.Length);
        harness.Press(Key.Down);
        Assert.StartsWith("tr0c1|", harness.Selection);
        harness.Caret("z", 0);
        harness.Press(Key.Up);
        Assert.StartsWith("tr1c0|", harness.Selection);
        harness.Caret("z", Line.Length);
        harness.Press(Key.Up);
        Assert.StartsWith("tr1c1|", harness.Selection);
    });

    [Fact]
    public void LeftAndRightAtTheEdgesGoByReadingOrder() => Sta.Run(() =>
    {
        var harness = Harness();
        harness.Caret("tr0c1", 1);
        harness.Press(Key.Right);
        Assert.Equal("tr1c0|0", harness.Selection);
        harness.Caret("tr1c1", 1);
        harness.Press(Key.Right);
        Assert.Equal("z|0", harness.Selection);
        harness.Caret("tr0c0", 0);
        harness.Press(Key.Left);
        Assert.Equal("a|5", harness.Selection);
    });

    [Fact]
    public void BackspaceAtTheStartOfACellDoesNothing() => Sta.Run(() =>
    {
        var harness = Harness();
        harness.Caret("tr1c0", 0);
        harness.Press(Key.Back);
        Assert.Equal(PageOutline, harness.Outline);
        Assert.Equal("tr1c0|0", harness.Selection);
        Assert.False(harness.Editor.CanUndo);
        Assert.Equal(0, harness.Host.Changes);
        // Inside the text it deletes, as anywhere.
        harness.Caret("tr1c0", 1);
        harness.Press(Key.Back);
        Assert.Equal("", TextOf(harness, "tr1c0"));
    });

    [Fact]
    public void BackspaceAfterATableSelectsItAndAgainRemovesIt() => Sta.Run(() =>
    {
        var harness = Harness();
        harness.Caret("z", 0);
        harness.Press(Key.Back);
        Assert.Equal("[t]", harness.Selection);
        Assert.Equal(PageOutline, harness.Outline);
        harness.Press(Key.Back);
        Assert.Equal("p#a Above\np#z Below", harness.Outline);
    });

    [Fact]
    public void EscapeSelectsTheTable() => Sta.Run(() =>
    {
        var harness = Harness();
        harness.Caret("tr1c0", 1);
        harness.Press(Key.Escape);
        Assert.Equal("[t]", harness.Selection);
    });

    [Fact]
    public void ShiftAndAnArrowOutOfACellSelectsTheTable() => Sta.Run(() =>
    {
        var harness = Harness();
        harness.Caret("tr1c1", 1);
        harness.Press(Key.Down, ModifierKeys.Shift);
        Assert.Equal("[t z]", harness.Selection);
        harness.Caret("tr0c0", 0);
        harness.Press(Key.Up, ModifierKeys.Shift);
        Assert.Equal("[a t]", harness.Selection);
        harness.Caret("tr0c0", 0);
        harness.Press(Key.Down, ModifierKeys.Shift);
        Assert.Equal("[t]", harness.Selection);
    });

    [Fact]
    public void ASlashInACellIsASlash() => Sta.Run(() =>
    {
        var harness = Harness();
        harness.Caret("tr1c0", 1);
        harness.Type(" /");
        Assert.Empty(harness.Editor.SlashCommands);
        Assert.Equal("C /", TextOf(harness, "tr1c0"));
    });

    [Fact]
    public void MarkdownAtTheStartOfACellStaysAsTypedAndMarksAroundWordsWork() => Sta.Run(() =>
    {
        var harness = new EditorHarness(Table("t", ["", ""], ["", ""]));
        harness.Caret("tr0c0", 0);
        harness.Type("# ");
        harness.Caret("tr0c1", 0);
        harness.Type("- ");
        harness.Caret("tr1c0", 0);
        harness.Type("1. ");
        Assert.Equal(
            "table#t\n  row#n1\n    cell#tr0c0 # \n    cell#tr0c1 - \n  row#n2\n    cell#tr1c0 1. \n    cell#tr1c1", harness.Outline);
        harness.Caret("tr1c1", 0);
        harness.Type("**b**");
        Assert.Equal("b", TextOf(harness, "tr1c1"));
        Assert.True(harness.Editor.Document.Block("tr1c1")!.Text.Has(TextMark.Bold, 0, 1));
    });

    [Fact]
    public void TheFormatMenusBlocksDoNothingInACell() => Sta.Run(() =>
    {
        var harness = Harness();
        harness.Caret("tr0c0", 1);
        BlockTarget[] targets =
        [
            BlockTarget.Heading(1), BlockTarget.Bullet, BlockTarget.Quote, BlockTarget.Code, BlockTarget.Divider, BlockTarget.Paragraph,
        ];
        foreach (var target in targets)
        {
            harness.Editor.Apply(new EditorFormat.OfBlock(target));
            Assert.True(harness.Outline == PageOutline, $"{target}");
            Assert.True(harness.Selection == "tr0c0|1", $"{target}");
        }
        Assert.False(harness.Editor.CanUndo);
        // And neither do their keys.
        harness.Press(Key.D1, ModifierKeys.Control | ModifierKeys.Alt);
        Assert.Equal(PageOutline, harness.Outline);
    });

    private static DataObject Board(string format, string value)
    {
        var board = new DataObject();
        board.SetData(format, value);
        return board;
    }

    [Fact]
    public void APasteIntoACellIsText() => Sta.Run(() =>
    {
        var harness = Harness();
        var board = Board(BlockEditorController.ClipboardFormat, Doc(P("x", "one"), Bullet("y", "two")).Json);
        harness.Caret("tr0c0", 1);
        Assert.True(harness.Editor.Paste(board));
        Assert.Equal("Aone\ntwo", TextOf(harness, "tr0c0"));
        Assert.Equal(PageOutline.Replace("head#tr0c0 A", "head#tr0c0 Aone⏎two"), harness.Outline);
        Assert.Equal("tr0c0|8", harness.Selection);
        Assert.Equal("Aone\ntwo", harness.Text("tr0c0"));
    });

    [Fact]
    public void PlainTextOfSeveralLinesPastedIntoACellStaysInTheCell() => Sta.Run(() =>
    {
        var harness = Harness();
        harness.Caret("tr1c1", 1);
        Assert.True(harness.Editor.Paste(Board(DataFormats.UnicodeText, "one\ntwo")));
        Assert.Equal("Done\ntwo", TextOf(harness, "tr1c1"));
        Assert.Equal(2, harness.Editor.Document.TableSize("t")?.Rows);
    });

    [Fact]
    public void ATablePastedFromASpreadsheetArrivesAsATable() => Sta.Run(() =>
    {
        var harness = new EditorHarness(P("a", "Above"), P("e"));
        harness.Host.Converted = Doc(Table("u", true, ["Item", "Qty"], ["Tent", "1"])).Json;
        var board = Board(DataFormats.Html, "<table><tr><th>Item</th><th>Qty</th></tr><tr><td>Tent</td><td>1</td></tr></table>");
        harness.Caret("e", 0);
        Assert.True(harness.Editor.Paste(board));
        Assert.Equal(
            "p#a Above\ntable#n1\n  row#n2\n    head#n3 Item\n    head#n4 Qty\n  row#n5\n    cell#n6 Tent\n    cell#n7 1", harness.Outline);
        Assert.IsType<TableBlockView>(harness.Page.BlockViewFor("n1"));
    });

    [Fact]
    public void ATableCopiedAloneIsTabSeparatedTextAndWithOtherBlocksIsMarkdown() => Sta.Run(() =>
    {
        var harness = Harness();
        harness.Editor.Select(EditorSelection.Blocks(["t"]));
        var alone = harness.Editor.CopySelection();
        // For other apps, lines that end as Windows ends them.
        Assert.Equal("A\tB\r\nC\tD", alone?.GetData(DataFormats.UnicodeText));
        Assert.Contains("tableHeader", alone?.GetData(BlockEditorController.ClipboardFormat) as string);

        harness.Editor.Select(EditorSelection.Blocks(["a", "t"]));
        var both = harness.Editor.CopySelection();
        Assert.Equal("Above\r\n| A | B |\r\n| --- | --- |\r\n| C | D |", both?.GetData(DataFormats.UnicodeText));
    });

    [Fact]
    public void APictureIsNotPastedIntoACellAndNothingIsKeptOfIt() => Sta.Run(() =>
    {
        // The Mac greys Paste out for a picture in a cell. Here Paste is
        // never greyed for what the clipboard holds, so the paste itself
        // must leave the picture alone: it would be kept and shown nowhere.
        var harness = Harness();
        var picture = new DataObject();
        picture.SetData("PNG", new MemoryStream([0x89, 0x50, 0x4E, 0x47]));
        harness.Caret("tr0c0", 1);
        Assert.False(harness.Editor.CanPaste(picture));
        Assert.False(harness.Editor.Paste(picture));
        Assert.Empty(harness.Host.Stored);
        Assert.Equal(PageOutline, harness.Outline);
        // In a paragraph it is a picture, as it always was.
        harness.Caret("a", 5);
        Assert.True(harness.Editor.CanPaste(picture));
        Assert.True(harness.Editor.Paste(picture));
        Assert.Single(harness.Host.Stored);
    });

    [Fact]
    public void WhatCanBePastedDependsOnWhereTheCaretIs() => Sta.Run(() =>
    {
        var harness = new EditorHarness(P("a", "Above"), Code("c", "let x"), Table("t", ["A", "B"]));
        var text = Board(DataFormats.UnicodeText, "words");
        var picture = new DataObject();
        picture.SetData("PNG", new MemoryStream([0x89, 0x50, 0x4E, 0x47]));
        var nothing = new DataObject();

        harness.Caret("a", 0);
        Assert.True(harness.Editor.CanPaste(text));
        Assert.True(harness.Editor.CanPaste(picture));
        Assert.False(harness.Editor.CanPaste(picture, plainOnly: true));
        Assert.False(harness.Editor.CanPaste(nothing));
        // Code takes text and nothing else.
        harness.Caret("c", 0);
        Assert.True(harness.Editor.CanPaste(text));
        Assert.False(harness.Editor.CanPaste(picture));
        // A cell holds text and nothing else.
        harness.Caret("tr0c0", 0);
        Assert.True(harness.Editor.CanPaste(text));
        Assert.False(harness.Editor.CanPaste(picture));
        // Whole blocks selected take whatever there is.
        harness.Editor.Select(EditorSelection.Blocks(["a"]));
        Assert.True(harness.Editor.CanPaste(picture));
        harness.Editor.IsEditable = false;
        Assert.False(harness.Editor.CanPaste(text));
    });

    /// <summary>The Mac's review, focus 2: an undo takes away the cell the caret is in.</summary>
    [Fact]
    public void UndoWhileTheCaretIsInACellThatGoes() => Sta.Run(() =>
    {
        var harness = Harness();
        harness.Caret("tr1c1", 1);
        harness.Press(Key.Tab);
        harness.Type("x");
        Assert.Equal("x", TextOf(harness, "n4"));
        harness.Editor.Undo();
        Assert.Equal("", TextOf(harness, "n4"));
        harness.Editor.Undo();
        Assert.Equal(PageOutline, harness.Outline);
        // The keyboard is somewhere real, and what is typed lands there.
        Assert.Equal("tr1c1|1", harness.Selection);
        Assert.Equal("tr1c1", harness.Focused?.BlockId);
        harness.Type("y");
        Assert.Equal(PageOutline.Replace("cell#tr1c1 D", "cell#tr1c1 Dy"), harness.Outline);
    });

    [Fact]
    public void RedoBringsTheRowAndTheCaretBack() => Sta.Run(() =>
    {
        var harness = Harness();
        harness.Caret("tr1c1", 1);
        harness.Press(Key.Tab);
        harness.Editor.Undo();
        harness.Editor.Redo();
        Assert.Equal(3, harness.Editor.Document.TableSize("t")?.Rows);
        Assert.Equal("n4|0", harness.Selection);
        harness.Type("z");
        Assert.Equal("z", TextOf(harness, "n4"));
    });

    [Fact]
    public void ATableThatGoesWhileItIsTypedInDoesNotKeepTheKeyboard() => Sta.Run(() =>
    {
        // The same note, saved elsewhere without its table.
        var harness = Harness();
        harness.Caret("tr1c1", 1);
        var cellBox = harness.Focused;
        Assert.Equal("tr1c1", cellBox?.BlockId);
        harness.Editor.Load(Doc(P("a", "Above"), P("z", "Below")).Json);
        Assert.Equal("p#a Above\np#z Below", harness.Outline);
        // A text box over a cell that is gone is not typed in.
        Assert.NotSame(cellBox, harness.Focused);
        // And if a key reaches it all the same, it changes nothing.
        Views.Type(cellBox!, "x");
        Assert.Equal("p#a Above\np#z Below", harness.Outline);
        Assert.Equal(0, harness.Host.Changes);
    });

    [Fact]
    public void APlainLineIsAsTallAsALineThatIsLaidOut() => Sta.Run(() =>
    {
        // Plain text on one line is given its font's line height without
        // being laid out. A letter in bold is laid out.
        IReadOnlyList<double> Heights(Block table) => new EditorHarness(table).View<TableBlockView>("t").RowHeights;

        var marked = Table("t", ["Tent"], ["Tent"]);
        marked.Children[1].Children[0].Text = marked.Children[1].Children[0].Text.Set(TextMark.Bold, true, 0, 2);
        var heights = Heights(marked);
        Assert.Equal(heights[0], heights[1]);

        var plainHeader = Heights(Table("t", true, ["Tent"]));
        var markedHeader = Table("t", true, ["Tent"]);
        markedHeader.Children[0].Children[0].Text = markedHeader.Children[0].Children[0].Text.Set(TextMark.Italic, true, 0, 2);
        Assert.Equal(plainHeader, Heights(markedHeader));
    });
}
