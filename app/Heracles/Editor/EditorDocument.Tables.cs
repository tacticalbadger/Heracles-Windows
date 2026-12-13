namespace Heracles.Editor;

/// <summary>Where a cell is in its table.</summary>
internal readonly record struct CellPlace(string Table, int Row, int Column);

/// <summary>A step from one cell of a table to another.</summary>
internal enum CellStep
{
    // In reading order: along the row, then to the start of the next.
    Next,
    Previous,

    // In the same column.
    Up,
    Down,
}

/// <summary>
/// What a table is asked, and what is done to one. A table is a block that
/// holds rows, a row holds cells, and a cell has its text on it. The edits
/// every block has are taught, in <c>EditorDocument.Editing.cs</c>, the
/// rules that keep that shape. The edits a table has of its own are here.
///
/// Translated from the Mac's <c>EditorDocument+Tables.swift</c>.
/// </summary>
internal sealed partial class EditorDocument
{
    // Asking

    /// <summary>The table a block is, or is a row or a cell of.</summary>
    public string? TableHolding(string id)
    {
        if (PathTo(id) is not { } path) return null;
        // Tables do not nest, so the first one on the way down is it.
        for (var length = 1; length <= path.Length; length++)
        {
            var ancestor = At(path.AsSpan(0, length));
            if (ancestor.Kind == BlockKind.Table) return ancestor.Id;
        }
        return null;
    }

    /// <summary>
    /// Where a cell is in its table. Null for anything that is not a cell
    /// of a table.
    /// </summary>
    public CellPlace? CellPlaceOf(string id)
    {
        if (PathTo(id) is not { Length: >= 3 } path || At(path).Kind != BlockKind.TableCell) return null;
        var row = At(path.AsSpan(..^1));
        var table = At(path.AsSpan(..^2));
        if (row.Kind != BlockKind.TableRow || table.Kind != BlockKind.Table) return null;
        return new CellPlace(table.Id, path[^2], path[^1]);
    }

    /// <summary>
    /// The same blocks with every row and cell replaced by its table: a
    /// table is selected, removed and moved whole. Order is kept, and no
    /// block is named twice.
    /// </summary>
    public List<string> Whole(IEnumerable<string> ids)
    {
        var asked = ids.ToList();
        if (asked.Count == 0) return [];
        // Every row and cell there is, by the table it belongs to, found
        // in one walk however many blocks are asked about.
        var tables = new Dictionary<string, string>();

        void Walk(List<Block> blocks)
        {
            foreach (var block in blocks)
            {
                if (block.Kind == BlockKind.Table)
                {
                    foreach (var row in block.Children)
                    {
                        tables[row.Id] = block.Id;
                        foreach (var cell in row.Children) tables[cell.Id] = block.Id;
                    }
                }
                else if (block.Children.Count > 0)
                {
                    Walk(block.Children);
                }
            }
        }

        Walk(Blocks);
        var seen = new HashSet<string>();
        return asked.Select(id => tables.GetValueOrDefault(id, id)).Where(seen.Add).ToList();
    }

    /// <summary>
    /// The block to put something beside, given a block: for a row or a
    /// cell, its table. Nothing is ever put among the rows of a table.
    /// </summary>
    internal string Outside(string id) =>
        Block(id)?.Kind is BlockKind.TableRow or BlockKind.TableCell ? TableHolding(id) ?? id : id;

    /// <summary>
    /// The caret's stops in or under some blocks, in order down the page,
    /// found in one walk of the note.
    /// </summary>
    public List<string> StopsInside(IEnumerable<string> ids)
    {
        var wanted = ids.ToHashSet();
        var found = new List<string>();
        if (wanted.Count == 0) return found;

        void Walk(IReadOnlyList<Block> blocks, bool isInside)
        {
            foreach (var block in blocks)
            {
                var inside = isInside || wanted.Contains(block.Id);
                if (inside && !block.IsContainer) found.Add(block.Id);
                // What is folded away in a closed toggle is no stop.
                var shown = Shown(block);
                if (shown.Count > 0) Walk(shown, inside);
            }
        }

        Walk(Blocks, false);
        return found;
    }

    // Text

    /// <summary>
    /// A table as tab-separated lines, which is what a spreadsheet takes as
    /// cells. A line break or a tab inside a cell would be read as the next
    /// row or cell, so each becomes a space.
    /// </summary>
    public static string TabSeparated(Block table) =>
        string.Join("\n", table.Children.Select(row =>
            string.Join("\t", row.Children.Select(cell => cell.Text.String.Replace('\n', ' ').Replace('\t', ' ')))));

    /// <summary>
    /// A table as the lines of a Markdown table. Markdown has no table
    /// without a header, so the first row is written as one.
    /// </summary>
    internal static List<string> MarkdownLines(Block table)
    {
        static string Line(IEnumerable<string> cells) => "| " + string.Join(" | ", cells) + " |";

        var lines = new List<string>();
        for (var index = 0; index < table.Children.Count; index++)
        {
            var row = table.Children[index];
            lines.Add(Line(row.Children.Select(cell =>
            {
                var text = cell.Text.String.Replace("|", "\\|").Replace("\n", "<br>");
                return text.Length == 0 ? " " : text;
            })));
            if (index == 0)
            {
                lines.Add(Line(row.Children.Select(cell => cell.Align switch
                {
                    CellAlign.Left => ":---",
                    CellAlign.Center => ":---:",
                    CellAlign.Right => "---:",
                    _ => "---",
                })));
            }
        }
        return lines;
    }

    /// <summary>
    /// Blocks as one run of text, for pasting into a cell, which holds
    /// nothing else. Each block is a line, and a table's rows are lines
    /// with a tab between their cells. What has no text gives nothing.
    /// </summary>
    internal static RichText RunOfText(IEnumerable<Block> blocks)
    {
        var lines = new List<RichText>();

        void Walk(IEnumerable<Block> level)
        {
            foreach (var block in level)
            {
                if (block.Kind == BlockKind.Table)
                {
                    foreach (var row in block.Children)
                    {
                        var line = new RichText();
                        for (var index = 0; index < row.Children.Count; index++)
                        {
                            if (index > 0) line += new RichText("\t");
                            line += row.Children[index].Text;
                        }
                        lines.Add(line);
                    }
                    continue;
                }
                if (block.HasText) lines.Add(block.Kind == BlockKind.Code ? new RichText(block.Text.String) : block.Text);
                Walk(block.Children);
            }
        }

        Walk(blocks);
        var run = new RichText();
        for (var index = 0; index < lines.Count; index++)
        {
            if (index > 0) run += new RichText("\n");
            run += lines[index];
        }
        return run;
    }

    // Making

    /// <summary>
    /// A table of empty cells: its first row a header row, and columns that
    /// size themselves.
    /// </summary>
    public static Block NewTable(int rows, int columns, BlockIds ids)
    {
        var table = new Block(ids.Make(), BlockKind.Table)
        {
            Table = new TableSettings(headerRow: true, headerColumn: false, Enumerable.Repeat<double?>(null, columns)),
        };
        for (var row = 0; row < Math.Max(rows, 1); row++)
        {
            var made = new Block(ids.Make(), BlockKind.TableRow);
            for (var column = 0; column < Math.Max(columns, 1); column++) made.Children.Add(new Block(ids.Make(), BlockKind.TableCell));
            table.Children.Add(made);
        }
        RefreshTable(table);
        return table;
    }

    // Rows, columns and cells

    /// <summary>The table <paramref name="id"/> names, or null when it names none.</summary>
    private Block? TableNamed(string id) => Block(id) is { Kind: BlockKind.Table } table ? table : null;

    public (int Rows, int Columns)? TableSize(string table) =>
        TableNamed(table) is { } found ? (found.Children.Count, found.Children.Count > 0 ? found.Children[0].Children.Count : 0) : null;

    public Block? Cell(string table, int row, int column)
    {
        if (TableNamed(table) is not { } found || row < 0 || row >= found.Children.Count) return null;
        var cells = found.Children[row].Children;
        return column >= 0 && column < cells.Count ? cells[column] : null;
    }

    /// <summary>
    /// The cell one step from another: the next and the one before in
    /// reading order, or the one above or below in the same column. Null at
    /// the table's edge.
    /// </summary>
    public Block? CellFrom(string id, CellStep step)
    {
        if (CellPlaceOf(id) is not { } place || TableSize(place.Table) is not { } size) return null;
        var (row, column) = (place.Row, place.Column);
        switch (step)
        {
            case CellStep.Next:
                column++;
                if (column == size.Columns) (row, column) = (row + 1, 0);
                break;
            case CellStep.Previous:
                column--;
                if (column < 0) (row, column) = (row - 1, size.Columns - 1);
                break;
            case CellStep.Up:
                row--;
                break;
            default:
                row++;
                break;
        }
        return Cell(place.Table, row, column);
    }

    /// <summary>
    /// Add a row of empty cells at a place, or at the end when the place is
    /// past it. Each cell is aligned as its column is.
    /// </summary>
    public bool InsertRow(string table, int index, BlockIds ids)
    {
        if (TableNamed(table) is not { } found) return false;
        var rows = found.Children;
        var at = Math.Clamp(index, 0, rows.Count);
        // The row above says how the columns are aligned, or at the top,
        // the row that was first.
        var like = rows.Count == 0 ? null : rows[Math.Max(at - 1, 0)];
        var row = new Block(ids.Make(), BlockKind.TableRow);
        var columns = rows.Count > 0 ? rows[0].Children.Count : 1;
        for (var column = 0; column < columns; column++)
        {
            var cell = new Block(ids.Make(), BlockKind.TableCell);
            if (like is not null && column < like.Children.Count) cell.Align = like.Children[column].Align;
            row.Children.Add(cell);
        }
        rows.Insert(at, row);
        RefreshTables();
        return true;
    }

    /// <summary>
    /// Add a column of empty cells at a place, or at the end. It takes the
    /// width of the column before it, when that has one.
    /// </summary>
    public bool InsertColumn(string table, int index, BlockIds ids)
    {
        if (TableNamed(table) is not { } found) return false;
        var rows = found.Children;
        var settings = found.Table ??= new TableSettings();
        var columns = rows.Count > 0 ? rows[0].Children.Count : 0;
        var at = Math.Clamp(index, 0, columns);
        foreach (var row in rows) row.Children.Insert(Math.Min(at, row.Children.Count), new Block(ids.Make(), BlockKind.TableCell));
        var widths = settings.Widths;
        while (widths.Count < columns) widths.Add(null);
        var neighbour = widths.Count == 0 ? null : widths[Math.Max(at - 1, 0)];
        widths.Insert(Math.Min(at, widths.Count), neighbour);
        RefreshTables();
        return true;
    }

    /// <summary>Remove a row. Removing the only one removes the table.</summary>
    public bool RemoveRow(string table, int index, BlockIds ids)
    {
        if (TableNamed(table) is not { } found || index < 0 || index >= found.Children.Count) return false;
        found.Children.RemoveAt(index);
        Normalize(ids);
        return true;
    }

    /// <summary>
    /// Remove a column, and its width with it. Removing the only one
    /// removes the table.
    /// </summary>
    public bool RemoveColumn(string table, int index, BlockIds ids)
    {
        if (TableNamed(table) is not { } found || found.Children.Count == 0) return false;
        if (index < 0 || index >= found.Children[0].Children.Count) return false;
        foreach (var row in found.Children)
        {
            if (index < row.Children.Count) row.Children.RemoveAt(index);
        }
        if (found.Table is { } settings && index < settings.Widths.Count) settings.Widths.RemoveAt(index);
        Normalize(ids);
        return true;
    }

    /// <summary>
    /// Move a row to another place among the rows. False, with nothing
    /// changed, when it is there already or either place is off the table.
    /// The header row is whichever row is first afterwards.
    /// </summary>
    public bool MoveRow(string table, int from, int to)
    {
        if (TableNamed(table) is not { } found) return false;
        var rows = found.Children;
        if (from == to || from < 0 || from >= rows.Count || to < 0 || to >= rows.Count) return false;
        var row = rows[from];
        rows.RemoveAt(from);
        rows.Insert(to, row);
        RefreshTables();
        return true;
    }

    /// <summary>Move a column, and its width with it, to another place.</summary>
    public bool MoveColumn(string table, int from, int to)
    {
        if (TableNamed(table) is not { } found || found.Children.Count == 0) return false;
        var columns = found.Children[0].Children.Count;
        if (from == to || from < 0 || from >= columns || to < 0 || to >= columns) return false;
        foreach (var row in found.Children)
        {
            if (from >= row.Children.Count) continue;
            var cell = row.Children[from];
            row.Children.RemoveAt(from);
            row.Children.Insert(Math.Min(to, row.Children.Count), cell);
        }
        var widths = (found.Table ??= new TableSettings()).Widths;
        while (widths.Count < columns) widths.Add(null);
        var width = widths[from];
        widths.RemoveAt(from);
        widths.Insert(to, width);
        RefreshTables();
        return true;
    }

    public void SetHeaderRow(bool on, string table)
    {
        if (TableNamed(table) is { } found) (found.Table ??= new TableSettings()).HeaderRow = on;
        RefreshTables();
    }

    public void SetHeaderColumn(bool on, string table)
    {
        if (TableNamed(table) is { } found) (found.Table ??= new TableSettings()).HeaderColumn = on;
        RefreshTables();
    }

    /// <summary>Align every cell of a column, or with null let them say nothing.</summary>
    public void AlignColumn(int column, CellAlign? align, string table)
    {
        if (TableNamed(table) is not { } found || found.Children.Count == 0) return;
        if (column < 0 || column >= found.Children[0].Children.Count) return;
        foreach (var row in found.Children)
        {
            if (column < row.Children.Count) row.Children[column].Align = align;
        }
    }

    /// <summary>
    /// Give the columns their widths, in points. One that is null, or not
    /// given, sizes itself.
    /// </summary>
    public void SetColumnWidths(IEnumerable<double?> widths, string table)
    {
        if (TableNamed(table) is { } found) (found.Table ??= new TableSettings()).Widths = widths.ToList();
        RefreshTables();
    }

    /// <summary>
    /// Put a table's text where the table was: a paragraph for each cell
    /// that has any, row by row. A cell's paragraph keeps the cell's id, so
    /// a link to the cell still finds its words.
    /// </summary>
    public EditorSelection? ConvertToText(string table, BlockIds ids)
    {
        if (TableNamed(table) is not { } found || PathTo(table) is not { } path) return null;
        var paragraphs = found.Children.SelectMany(row => row.Children).Where(cell => !cell.Text.IsEmpty)
            .Select(cell => new Block(cell.Id, BlockKind.Paragraph, cell.Text)).ToList();
        if (paragraphs.Count == 0) paragraphs.Add(new Block(ids.Make(), BlockKind.Paragraph));
        var first = paragraphs[0].Id;
        var (siblings, index) = Siblings(path);
        siblings.RemoveAt(index);
        siblings.InsertRange(index, paragraphs);
        Normalize(ids);
        return EditorSelection.Caret(first, 0);
    }

    // Keeping it whole

    /// <summary>Give every row of every table as many cells as its longest row has.</summary>
    internal void PadTables(BlockIds ids)
    {
        void Pad(List<Block> blocks)
        {
            foreach (var block in blocks)
            {
                if (block.Kind == BlockKind.Table)
                {
                    var columns = block.Children.Count == 0 ? 0 : block.Children.Max(row => row.Children.Count);
                    foreach (var row in block.Children)
                    {
                        while (row.Children.Count < columns) row.Children.Add(new Block(ids.Make(), BlockKind.TableCell));
                    }
                }
                else if (block.Children.Count > 0)
                {
                    Pad(block.Children);
                }
            }
        }

        Pad(Blocks);
    }
}
