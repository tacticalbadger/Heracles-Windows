namespace Heracles.Editor;

/// <summary>
/// Something done to the table the caret is in, or for
/// <see cref="InsertTable"/>, a table made where the caret is.
/// </summary>
internal enum TableCommand
{
    InsertTable,
    RowAbove,
    RowBelow,
    ColumnLeft,
    ColumnRight,
    MoveRowUp,
    MoveRowDown,
    MoveColumnLeft,
    MoveColumnRight,
    DeleteRow,
    DeleteColumn,
    HeaderRow,
    HeaderColumn,
    AlignLeft,
    AlignCenter,
    AlignRight,
    ResetWidths,
    ConvertToText,
    DeleteTable,
}

/// <summary>One line of the table menu: a command, a submenu, or a line between entries.</summary>
internal sealed record TableMenuEntry(string Title = "", TableCommand? Command = null, IReadOnlyList<TableMenuEntry>? Inside = null)
{
    public bool IsLine => Command is null && Inside is null;

    public static TableMenuEntry Line { get; } = new();
}

/// <summary>
/// What the menu bar needs to know of the table the caret is in, to tick
/// its items. There is none when the caret is not in a table.
/// </summary>
internal sealed record TableContext(bool HeaderRow, bool HeaderColumn, CellAlign? Align);

// Tables: the menu, what can be done to the table the caret is in, and
// doing it. The Mac's BlockEditorController+Tables.swift. The menu bar here
// asks what is ticked and what can be chosen as its menu opens, so nothing
// is told to the host when the caret goes into a table or out of one.
internal sealed partial class BlockEditorController
{
    // The menu

    /// <summary>
    /// The table menu, once: in the menu bar under Format, and, without its
    /// first two lines, in the menu a right-click brings up in a cell.
    /// </summary>
    internal static IReadOnlyList<TableMenuEntry> TableMenu { get; } =
    [
        new("Insert Table", TableCommand.InsertTable),
        TableMenuEntry.Line,
        new("Insert Row Above", TableCommand.RowAbove),
        new("Insert Row Below", TableCommand.RowBelow),
        new("Insert Column Left", TableCommand.ColumnLeft),
        new("Insert Column Right", TableCommand.ColumnRight),
        TableMenuEntry.Line,
        new("Move Row Up", TableCommand.MoveRowUp),
        new("Move Row Down", TableCommand.MoveRowDown),
        new("Move Column Left", TableCommand.MoveColumnLeft),
        new("Move Column Right", TableCommand.MoveColumnRight),
        TableMenuEntry.Line,
        new("Delete Row", TableCommand.DeleteRow),
        new("Delete Column", TableCommand.DeleteColumn),
        TableMenuEntry.Line,
        new("Header Row", TableCommand.HeaderRow),
        new("Header Column", TableCommand.HeaderColumn),
        new("Align Column", Inside:
        [
            new("Left", TableCommand.AlignLeft),
            new("Centre", TableCommand.AlignCenter),
            new("Right", TableCommand.AlignRight),
        ]),
        new("Reset Column Widths", TableCommand.ResetWidths),
        TableMenuEntry.Line,
        new("Convert to Text", TableCommand.ConvertToText),
        new("Delete Table", TableCommand.DeleteTable),
    ];

    // What can be done, and what is on

    /// <summary>The cell the caret is in, and where that is.</summary>
    private (string Id, int Start, int End, CellPlace Place)? CaretCell =>
        Selection is EditorSelection.InText(var id, var start, var end) && Document.CellPlaceOf(id) is { } place
            ? (id, start, end, place)
            : null;

    internal bool CanPerform(TableCommand command)
    {
        if (!IsEditable) return false;
        if (command == TableCommand.InsertTable)
        {
            // Where there is a line to put it on, and not in a table.
            return Selection is EditorSelection.InText(var id, _, _)
                && Document.Block(id) is { HasText: true, Kind: not BlockKind.TableCell };
        }
        if (CaretCell is not { } cell || Document.TableSize(cell.Place.Table) is not { } size) return false;
        return command switch
        {
            TableCommand.MoveRowUp => cell.Place.Row > 0,
            TableCommand.MoveRowDown => cell.Place.Row < size.Rows - 1,
            TableCommand.MoveColumnLeft => cell.Place.Column > 0,
            TableCommand.MoveColumnRight => cell.Place.Column < size.Columns - 1,
            TableCommand.ResetWidths => Document.Block(cell.Place.Table)?.Table?.Widths.Any(width => width is not null) ?? false,
            _ => true,
        };
    }

    internal bool IsOn(TableCommand command)
    {
        if (TableContext is not { } context) return false;
        return command switch
        {
            TableCommand.HeaderRow => context.HeaderRow,
            TableCommand.HeaderColumn => context.HeaderColumn,
            // Left is what a cell is when it says nothing.
            TableCommand.AlignLeft => (context.Align ?? CellAlign.Left) == CellAlign.Left,
            TableCommand.AlignCenter => context.Align == CellAlign.Center,
            TableCommand.AlignRight => context.Align == CellAlign.Right,
            _ => false,
        };
    }

    /// <summary>What the menus tick: the switches of the table the caret is in.</summary>
    internal TableContext? TableContext
    {
        get
        {
            if (CaretCell is not { } cell || Document.Block(cell.Place.Table)?.Table is not { } settings) return null;
            return new TableContext(settings.HeaderRow, settings.HeaderColumn, Document.Block(cell.Id)?.Align);
        }
    }

    /// <summary>
    /// The table menu as entries of a menu the editor offers, for the cell
    /// the caret is in: without Insert Table and the line under it, since a
    /// table does not go in a table.
    /// </summary>
    internal IReadOnlyList<BlockMenuItem> TableContextMenu()
    {
        List<BlockMenuItem> Build(IEnumerable<TableMenuEntry> entries) => [.. entries.Select(entry =>
            entry.IsLine ? BlockMenuItem.Line
            : entry.Command is { } command
                ? new BlockMenuItem(entry.Title, () => Perform(command)) { IsEnabled = CanPerform(command), IsTicked = IsOn(command) }
                : new BlockMenuItem(entry.Title, Inside: Build(entry.Inside ?? [])))];

        return Build(TableMenu.Skip(2));
    }

    // Doing it

    internal void Perform(TableCommand command)
    {
        if (!CanPerform(command)) return;
        if (command == TableCommand.InsertTable)
        {
            if (Selection is EditorSelection.InText(var at, _, _)) MakeTable(at, clearing: null);
            return;
        }
        if (CaretCell is not { } cell || Document.TableSize(cell.Place.Table) is not { } size) return;
        var (table, row, column) = (cell.Place.Table, cell.Place.Row, cell.Place.Column);
        Edit((document, ids) =>
        {
            switch (command)
            {
                case TableCommand.RowAbove:
                    document.InsertRow(table, row, ids);
                    break;
                case TableCommand.RowBelow:
                    document.InsertRow(table, row + 1, ids);
                    break;
                case TableCommand.ColumnLeft:
                    document.InsertColumn(table, column, ids);
                    break;
                case TableCommand.ColumnRight:
                    document.InsertColumn(table, column + 1, ids);
                    break;
                case TableCommand.MoveRowUp:
                    document.MoveRow(table, row, row - 1);
                    break;
                case TableCommand.MoveRowDown:
                    document.MoveRow(table, row, row + 1);
                    break;
                case TableCommand.MoveColumnLeft:
                    document.MoveColumn(table, column, column - 1);
                    break;
                case TableCommand.MoveColumnRight:
                    document.MoveColumn(table, column, column + 1);
                    break;
                // The only row or column gone, there is no table.
                case TableCommand.DeleteRow when size.Rows == 1:
                case TableCommand.DeleteColumn when size.Columns == 1:
                case TableCommand.DeleteTable:
                    return document.Remove([table], ids);
                case TableCommand.DeleteRow:
                    document.RemoveRow(table, row, ids);
                    break;
                case TableCommand.DeleteColumn:
                    document.RemoveColumn(table, column, ids);
                    break;
                case TableCommand.HeaderRow:
                    document.SetHeaderRow(!(document.Block(table)?.Table?.HeaderRow ?? false), table);
                    break;
                case TableCommand.HeaderColumn:
                    document.SetHeaderColumn(!(document.Block(table)?.Table?.HeaderColumn ?? false), table);
                    break;
                case TableCommand.AlignLeft:
                    document.AlignColumn(column, null, table);
                    break;
                case TableCommand.AlignCenter:
                    document.AlignColumn(column, CellAlign.Center, table);
                    break;
                case TableCommand.AlignRight:
                    document.AlignColumn(column, CellAlign.Right, table);
                    break;
                case TableCommand.ResetWidths:
                    document.SetColumnWidths([], table);
                    break;
                case TableCommand.ConvertToText:
                    return document.ConvertToText(table, ids);
                default:
                    return null;
            }
            // The caret stays in its cell. Its row or its column gone, it
            // goes to the cell that took the place.
            if (document.CellPlaceOf(cell.Id) is not null) return EditorSelection.Text(cell.Id, cell.Start, cell.End);
            if (document.TableSize(table) is not { } left
                || document.Cell(table, Math.Min(row, left.Rows - 1), Math.Min(column, left.Columns - 1)) is not { } next)
            {
                return null;
            }
            return EditorSelection.Caret(next.Id, 0);
        });
    }

    /// <summary>
    /// Make a table at a block: in its place when it is an empty line, and
    /// otherwise below it. <paramref name="clearing"/> is what was typed to
    /// ask for it.
    ///
    /// Its columns are given equal widths that fill the room the block
    /// had, and those are stored, so that nothing moves as it is typed in.
    /// </summary>
    internal void MakeTable(string id, (int Start, int End)? clearing)
    {
        if (Document.Block(id) is not { HasText: true, Kind: not BlockKind.TableCell }) return;
        var room = Page.FrameOf(id)?.Width;
        Edit((document, ids) =>
        {
            if (clearing is { } typed) document.Update(id, block => block.Text = block.Text.Replace(typed.Start, typed.End, new RichText()));
            var chosen = document.Turn(id, BlockTarget.Table, ids);
            if (chosen is not EditorSelection.InText(var first, _, _) || document.CellPlaceOf(first) is not { } place) return null;
            if (room is { } wide)
            {
                var each = Math.Floor((wide - EditorTheme.TableControl) / 3);
                if (each >= TableGeometry.Minimum) document.SetColumnWidths([each, each, each], place.Table);
            }
            return chosen;
        });
    }

    /// <summary>
    /// Add a row at the end of a table, or a column, from its buttons. The
    /// caret stays where it is.
    /// </summary>
    internal void AddRow(string table) => Edit((document, ids) =>
    {
        if (document.TableSize(table) is { } size) document.InsertRow(table, size.Rows, ids);
        return null;
    });

    internal void AddColumn(string table) => Edit((document, ids) =>
    {
        if (document.TableSize(table) is { } size) document.InsertColumn(table, size.Columns, ids);
        return null;
    });

    /// <summary>
    /// Set the widths of a table's columns, during a drag of an edge. The
    /// drag as a whole is one step to undo, begun with
    /// <see cref="BeginUndoGroup"/>.
    /// </summary>
    internal void SetTableWidths(string table, IReadOnlyList<double> widths) => Edit(
        (document, _) =>
        {
            document.SetColumnWidths(widths.Select(width => (double?)width), table);
            return null;
        },
        undoable: false);

    // Keys in a table

    /// <summary>
    /// The keys that are different in a cell of a table. Null for a key
    /// that is the same there as anywhere.
    /// </summary>
    private bool? CellKey(BlockTextBox box, CellPlace place, System.Windows.Input.Key key, System.Windows.Input.ModifierKeys modifiers)
    {
        var id = box.BlockId;
        var plain = modifiers == System.Windows.Input.ModifierKeys.None;
        var shift = modifiers == System.Windows.Input.ModifierKeys.Shift;
        var control = modifiers == System.Windows.Input.ModifierKeys.Control;

        // Go to a cell with all its text selected, so that what is typed
        // next takes its place, as in a spreadsheet.
        void Enter(Block cell) => Select(EditorSelection.Text(cell.Id, 0, cell.Text.Length));

        switch (key)
        {
            case System.Windows.Input.Key.Enter when plain || shift || control:
                // A cell is not split in two. Return is a new line in it.
                if (IsEditable) TypeInto(box, "\n");
                return true;
            case System.Windows.Input.Key.Tab when plain:
                if (Document.CellFrom(id, CellStep.Next) is { } next)
                {
                    Enter(next);
                }
                else
                {
                    // Past the last cell is a new row.
                    Edit((document, ids) =>
                    {
                        if (document.TableSize(place.Table) is not { } size || !document.InsertRow(place.Table, size.Rows, ids)
                            || document.Cell(place.Table, size.Rows, 0) is not { } first)
                        {
                            return null;
                        }
                        return EditorSelection.Caret(first.Id, 0);
                    });
                }
                return true;
            case System.Windows.Input.Key.Tab when shift:
                if (Document.CellFrom(id, CellStep.Previous) is { } previous) Enter(previous);
                return true;
            case System.Windows.Input.Key.Up or System.Windows.Input.Key.Down when plain:
            {
                var up = key == System.Windows.Input.Key.Up;
                // Inside a cell of several lines the arrow is the text box's.
                if (!(up ? box.CaretIsOnFirstLine : box.CaretIsOnLastLine)) return false;
                var x = CaretX(box);
                if (Document.CellFrom(id, up ? CellStep.Up : CellStep.Down) is { } cell)
                {
                    // The same column: the cell above or below.
                    MoveCaretTo(cell, x, up, enteringTable: false);
                    return true;
                }
                // From the top or the bottom row: out of the table.
                if (Document.TableSize(place.Table) is not { } size) return true;
                var corner = up ? Document.Cell(place.Table, 0, 0) : Document.Cell(place.Table, size.Rows - 1, size.Columns - 1);
                if (corner is null || (up ? Document.StopBefore(corner.Id) : Document.StopAfter(corner.Id)) is not { } stop) return true;
                MoveCaretTo(stop, x, up, enteringTable: true);
                return true;
            }
            default:
                return null;
        }
    }
}
