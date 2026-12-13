using System.Globalization;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Heracles.Editor;

/// <summary>
/// The view of a table.
///
/// A table is blocks in the note like any other: rows in it, cells in them,
/// each cell with its text. But a sheet is thousands of cells, and a view
/// for each is more than a page can make when a note is opened. So this one
/// view works out where every cell is by arithmetic, draws the lines and
/// the header's tint itself, and makes a view only for the cells that are
/// in sight. A cell's view is the one every block with text has: static
/// text until the caret comes, and the text box while it is there. The page
/// asks the table for a cell's view and frame wherever it would ask a
/// block's own view.
/// </summary>
internal sealed class TableBlockView : BlockView
{
    private readonly SidewaysScrollViewer scroll;
    private readonly TableGridView grid;
    private readonly Button addRow;
    private readonly Button addColumn;
    private bool isCaretInside;

    public TableBlockView(Block block, BlockEditorController editor)
        : base(block, editor)
    {
        grid = new TableGridView(this);
        scroll = new SidewaysScrollViewer { Content = grid };
        scroll.ScrollChanged += (_, _) => grid.ViewportMoved();
        Hold(scroll);
        // Under the table: adds a row at its end. At its right: adds a
        // column. Both show while the pointer is over the table or the
        // caret is in it.
        addRow = AddButton("Add a row", () => Editor.AddRow(Block.Id));
        addColumn = AddButton("Add a column", () => Editor.AddColumn(Block.Id));
        Hold(addRow);
        Hold(addColumn);
    }

    private static Button AddButton(string says, Action pressed)
    {
        var button = new Button
        {
            Content = Ui.Glyph(((char)0xE710).ToString(), 9),
            Background = EditorTheme.Panel,
            BorderThickness = new Thickness(0),
            Padding = new Thickness(0),
            MinWidth = 0,
            MinHeight = 0,
            HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center,
            Opacity = 0.75,
            Focusable = false,
            Cursor = Cursors.Hand,
            ToolTip = says,
            Visibility = Visibility.Collapsed,
        }.Named(says);
        button.Click += (_, _) => pressed();
        return button;
    }

    protected override System.Windows.Automation.Peers.AutomationPeer OnCreateAutomationPeer() => new LandmarkPeer(this);

    protected override void OnMouseEnter(MouseEventArgs e)
    {
        base.OnMouseEnter(e);
        UpdateControls();
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        UpdateControls();
    }

    /// <summary>The caret went into this table, or out of it.</summary>
    public void CaretMoved(bool inside)
    {
        if (isCaretInside == inside) return;
        isCaretInside = inside;
        UpdateControls();
    }

    /// <summary>Whether the two buttons are showing.</summary>
    public bool ShowsControls => addRow.Visibility == Visibility.Visible;

    // For the tests, which press the buttons and ask where things are.

    internal Button AddRowButton => addRow;

    internal Button AddColumnButton => addColumn;

    internal ScrollViewer Scroll => scroll;

    private void UpdateControls()
    {
        var shown = IsEditable && (IsMouseOver || isCaretInside);
        if (shown == ShowsControls) return;
        addRow.Visibility = addColumn.Visibility = shown ? Visibility.Visible : Visibility.Collapsed;
        InvalidateMeasure();
    }

    /// <summary>The width of each column as it is laid out.</summary>
    public IReadOnlyList<double> ColumnWidths => grid.ColumnWidths;

    public IReadOnlyList<double> RowHeights => grid.RowHeights;

    /// <summary>
    /// How many times a cell's height has been worked out by laying its
    /// text out. Typing in a cell works out that cell's and no other.
    /// </summary>
    public int HeightsMeasured => grid.HeightsMeasured;

    /// <summary>How many cells have a view at this moment: those in sight, and the one being typed in.</summary>
    public int CellsShown => grid.CellsShown;

    public override void Configure(Block block, int ordinal)
    {
        base.Configure(block, ordinal);
        grid.Show(block, IsEditable);
        var columns = block.Children.Count > 0 ? block.Children[0].Children.Count : 0;
        AutomationProperties.SetAutomationId(this, "Table:" + block.Id);
        AutomationProperties.SetName(this, $"Table, {block.Children.Count} rows, {columns} columns");
        AutomationProperties.SetAutomationId(addRow, "TableAddRow:" + block.Id);
        AutomationProperties.SetAutomationId(addColumn, "TableAddColumn:" + block.Id);
        UpdateControls();
    }

    protected override double LayOut(double width)
    {
        // Room is kept at the right and underneath for the buttons that
        // add a column and a row.
        var room = Math.Max(width - EditorTheme.TableControl, 40);
        var size = grid.LayOut(room);
        // The grid is a unit wider than its columns, for its last line. A
        // table wider than the room scrolls sideways, and its bar takes
        // room of its own under it.
        var across = Math.Min(size.Width, room + 1);
        var height = Place(scroll, 0, 0, across);
        var control = EditorTheme.TableControl - 5;
        if (ShowsControls)
        {
            PlaceAt(addRow, new Rect(0, height + 3, across, control));
            PlaceAt(addColumn, new Rect(across + 3, 0, control, size.Height));
        }
        return height + EditorTheme.TableControl;
    }

    public override double FirstLineHeight => grid.RowHeights.Count > 0 ? grid.RowHeights[0] : 22;

    // Cells, for the page

    /// <summary>The view of a cell, while it has one.</summary>
    public TableCellView? CellView(string id) => grid.CellView(id);

    /// <summary>The view of a cell, made if the cell is out of sight. Null when the table has no such cell.</summary>
    public TableCellView? EnsureCell(string id) => grid.EnsureCell(id);

    /// <summary>A cell's frame, in this view's coordinates. Null when the table has no such cell.</summary>
    public Rect? FrameOfCell(string id) =>
        grid.FrameOfCell(id) is { } frame && IsAncestorOf(grid) ? grid.TransformToAncestor(this).TransformBounds(frame) : null;

    /// <summary>The cell nearest a point in this view's coordinates.</summary>
    public string? CellAt(Point point) => grid.CellAt(TranslatePoint(point, grid));

    /// <summary>The column nearest a place across this view.</summary>
    public int ColumnNearest(double x) => grid.ColumnAt(TranslatePoint(new Point(x, 0), grid).X);

    /// <summary>Take in what was just typed into a cell: its column may want another width.</summary>
    public void NoteShown() => grid.InvalidateMeasure();

    /// <summary>Put static text back in every cell, as the table leaves the page.</summary>
    public void GiveUp() => grid.GiveUp();

    /// <summary>The page was scrolled, or laid out: other cells may be in sight now.</summary>
    public void ViewportMoved() => grid.ViewportMoved();

    // The edges of the columns

    /// <summary>
    /// The column whose right edge is within three units of a point in
    /// this view's coordinates: the one a drag there makes wider or
    /// narrower. Null anywhere else, and in a note that cannot be edited.
    /// </summary>
    public int? ColumnEdgeAt(Point point) => IsEditable ? grid.ColumnEdgeAt(TranslatePoint(point, grid).X) : null;

    /// <summary>
    /// Make a column wider or narrower by a distance, from the widths
    /// there were when the drag began. Every column's width is stored as
    /// it then is, so that the table stops sizing itself.
    /// </summary>
    public void ResizeColumn(int index, double by, IReadOnlyList<double> from)
    {
        if (index < 0 || index >= from.Count) return;
        var widths = from.ToArray();
        widths[index] = Math.Max(Math.Round(from[index] + by, MidpointRounding.AwayFromZero), TableGeometry.LeastStored);
        Editor.SetTableWidths(Block.Id, widths);
    }

    /// <summary>Scroll sideways until a cell is in sight.</summary>
    public void Reveal(string cell)
    {
        if (grid.FrameOfCell(cell) is not { } frame) return;
        if (frame.Left < scroll.HorizontalOffset) scroll.ScrollToHorizontalOffset(frame.Left);
        else if (frame.Right > scroll.HorizontalOffset + scroll.ViewportWidth && scroll.ViewportWidth > 0)
        {
            scroll.ScrollToHorizontalOffset(Math.Min(frame.Left, frame.Right - scroll.ViewportWidth));
        }
    }

    /// <summary>How far the table is scrolled sideways, and how much of it shows: for the grid, and for tests.</summary>
    internal (double Offset, double Width) Sideways => (scroll.HorizontalOffset, scroll.ViewportWidth);

    protected override HitTestResult HitTestCore(PointHitTestParameters parameters) => WholeView(parameters);

    /// <summary>A click on the table that is not on a cell selects the table.</summary>
    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e) => SelectOnClick(e);
}

/// <summary>
/// A scroll view that scrolls sideways only. The wheel is the page's, and is
/// left to travel on to it: a scroll view inside another otherwise swallows
/// it. With Shift held it moves a table that is wider than its room.
/// </summary>
internal sealed class SidewaysScrollViewer : ScrollViewer
{
    public SidewaysScrollViewer()
    {
        HorizontalScrollBarVisibility = ScrollBarVisibility.Auto;
        VerticalScrollBarVisibility = ScrollBarVisibility.Disabled;
        Focusable = false;
        Background = Brushes.Transparent;
        Padding = new Thickness(0);
    }

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        if ((Keyboard.Modifiers & ModifierKeys.Shift) == 0 || ScrollableWidth <= 0) return;
        ScrollToHorizontalOffset(HorizontalOffset - e.Delta);
        e.Handled = true;
    }
}

/// <summary>
/// One cell of a table, while it is in sight: its text, and the text box
/// in the text's place while the caret is in it.
/// </summary>
internal sealed class TableCellView(Block block, BlockEditorController editor) : TextHoldingView(block, editor)
{
    protected override string? Placeholder => null;

    public override double FirstLineHeight => EditorTheme.LineHeight(Block);

    protected override double LayOut(double width)
    {
        var room = Math.Max(width - EditorTheme.CellPaddingX * 2, 10);
        return PlaceText(EditorTheme.CellPaddingX, EditorTheme.CellPaddingY, room) + EditorTheme.CellPaddingY * 2;
    }

    /// <summary>All of the cell answers to the mouse, not only where its text is.</summary>
    protected override HitTestResult HitTestCore(PointHitTestParameters parameters) => WholeView(parameters);

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e) => PressedBesideText(e);
}

/// <summary>The cells of a table: where each is, the views of those in sight, the lines between them.</summary>
internal sealed class TableGridView : FrameworkElement
{
    /// <summary>A cell as it was last measured.</summary>
    private sealed class Known(Block block)
    {
        public Block Block { get; set; } = block;

        /// <summary>The text and the look the measures below were made for.</summary>
        public RichText? Text { get; set; }

        public bool IsHeader { get; set; }

        /// <summary>The width its longest line needs.</summary>
        public double Natural { get; set; }

        /// <summary>True for plain text on one line, which is as tall as a line of its font however wide its room.</summary>
        public bool IsPlainLine { get; set; }

        /// <summary>The width its height was worked out for, or less than nothing when it has not been.</summary>
        public double MeasuredWidth { get; set; } = -1;

        public double Height { get; set; }
    }

    /// <summary>How far beyond what can be seen cells are given views, so that a scroll shows text and not blanks.</summary>
    private const double Beyond = 400;

    private readonly TableBlockView table;
    private readonly VisualCollection visuals;
    private readonly Dictionary<string, TableCellView> shown = [];
    private readonly HashSet<string> wanted = [];
    private readonly TextBlock scratch = new()
    {
        TextWrapping = TextWrapping.Wrap,
        LineStackingStrategy = LineStackingStrategy.BlockLineHeight,
        Padding = new Thickness(EditorTheme.TextPadding, 0, EditorTheme.TextPadding, 0),
    };

    /// <summary>The ids of the cells, row by row.</summary>
    private List<List<string>> rows = [];

    /// <summary>
    /// What is known of each cell, row by row as the ids are: gone through
    /// at every layout, which with a sheet is ten thousand cells, so by
    /// place and not by name.
    /// </summary>
    private List<Known[]> grid = [];
    private Dictionary<string, Known> cells = [];
    private Dictionary<string, (int Row, int Column)> places = [];
    private TableSettings settings = new();
    private double[] columnWidths = [];
    private double[] rowHeights = [];

    /// <summary>Where each column and each row starts, and where the last ends.</summary>
    private double[] columnEdges = [0];
    private double[] rowEdges = [0];
    private double available = EditorTheme.ContentWidth;
    private (int FirstRow, int LastRow, int FirstColumn, int LastColumn) inSight = (0, -1, 0, -1);
    private bool isEditable = true;
    private int? draggedEdge;
    private double[] dragWidths = [];
    private double dragOrigin;
    private bool dragBegan;

    public TableGridView(TableBlockView table)
    {
        this.table = table;
        visuals = new VisualCollection(this);
    }

    public IReadOnlyList<double> ColumnWidths => columnWidths;

    public IReadOnlyList<double> RowHeights => rowHeights;

    public int HeightsMeasured { get; private set; }

    public int CellsShown => shown.Count;

    protected override int VisualChildrenCount => visuals.Count;

    protected override Visual GetVisualChild(int index) => visuals[index];

    // What is shown

    public void Show(Block block, bool editable)
    {
        isEditable = editable;
        settings = block.Table ?? new TableSettings();
        rows = block.Children.Select(row => row.Children.Select(cell => cell.Id).ToList()).ToList();
        var kept = new Dictionary<string, Known>();
        var found = new Dictionary<string, (int, int)>();
        var byPlace = new List<Known[]>(block.Children.Count);
        for (var row = 0; row < block.Children.Count; row++)
        {
            var inRow = block.Children[row].Children;
            var knownRow = new Known[inRow.Count];
            for (var column = 0; column < inRow.Count; column++)
            {
                var cell = inRow[column];
                // A cell that has not changed keeps what was worked out for it.
                if (cells.TryGetValue(cell.Id, out var known)) known.Block = cell;
                else known = new Known(cell);
                kept[cell.Id] = known;
                found[cell.Id] = (row, column);
                knownRow[column] = known;
            }
            byPlace.Add(knownRow);
        }
        cells = kept;
        places = found;
        grid = byPlace;

        foreach (var (id, view) in shown.ToList())
        {
            if (cells.TryGetValue(id, out var known))
            {
                view.Configure(known.Block, 0);
            }
            else
            {
                // Its cell is gone: an undo, a row removed, the note saved
                // elsewhere without it.
                Discard(id, view);
            }
        }
        wanted.IntersectWith(cells.Keys);
        InvalidateMeasure();
        InvalidateVisual();
    }

    private void Discard(string id, TableCellView view)
    {
        view.Deactivate();
        visuals.Remove(view);
        shown.Remove(id);
    }

    public void GiveUp()
    {
        foreach (var (id, view) in shown.ToList()) Discard(id, view);
        wanted.Clear();
    }

    // Measuring a cell's text

    private double NaturalOf(Block cell, out bool isPlainLine)
    {
        isPlainLine = false;
        var text = cell.Text;
        if (text.IsEmpty) return 0;
        var words = text.String;
        var spans = text.Spans;
        var isPlain = spans.Count == 1 && spans[0].Atom is null && spans[0].Style == TextStyle.Plain
            && !Heracles.Emojis.EmojiCatalog.System.MayHold(words);
        if (!isPlain)
        {
            // Marks, a link or an emoji: measured as it is drawn.
            EditorTheme.Fill(scratch, cell);
            scratch.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            return Math.Ceiling(Math.Max(scratch.DesiredSize.Width - EditorTheme.TextPadding * 2, 0));
        }
        var font = EditorTheme.FontFor(cell);
        var typeface = new Typeface(font.Family, FontStyles.Normal, font.Weight, FontStretches.Normal);
        var widest = 0.0;
        var lines = words.Split('\n');
        foreach (var line in lines)
        {
            if (line.Length == 0) continue;
            var formatted = new FormattedText(
                line, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, typeface, font.Size, Brushes.Black,
                VisualTreeHelper.GetDpi(this).PixelsPerDip);
            widest = Math.Max(widest, formatted.WidthIncludingTrailingWhitespace);
        }
        isPlainLine = lines.Length == 1;
        return Math.Ceiling(widest);
    }

    /// <summary>
    /// The height a cell's text needs at a width. Plain text on one line,
    /// which is most of a sheet, is as tall as a line of its font and needs
    /// no laying out. Anything else is laid out, as the static text that
    /// will draw it is.
    /// </summary>
    private double HeightOf(Known known, double width)
    {
        var line = EditorTheme.LineHeight(known.Block);
        if (known.Block.Text.IsEmpty || (known.IsPlainLine && known.Natural <= width)) return line;
        HeightsMeasured++;
        EditorTheme.Fill(scratch, known.Block);
        scratch.Measure(new Size(width + EditorTheme.TextPadding * 2, double.PositiveInfinity));
        return Math.Max(Math.Ceiling(scratch.DesiredSize.Height), line);
    }

    // Layout

    /// <summary>
    /// Work out the columns' widths and the rows' heights for the room
    /// there is. Only a cell whose text or whose column's width changed is
    /// measured. Returns the size that takes.
    /// </summary>
    public Size LayOut(double room)
    {
        if (Math.Abs(room - available) > 0.01)
        {
            available = room;
            InvalidateMeasure();
        }
        return Work();
    }

    private Size Work()
    {
        var columns = 0;
        foreach (var row in grid) columns = Math.Max(columns, row.Length);
        var natural = new double[columns];
        foreach (var row in grid)
        {
            for (var column = 0; column < row.Length; column++)
            {
                var known = row[column];
                var cell = known.Block;
                if (!ReferenceEquals(known.Text, cell.Text) || known.IsHeader != cell.IsHeader)
                {
                    known.Natural = NaturalOf(cell, out var isPlainLine);
                    known.IsPlainLine = isPlainLine;
                    known.Text = cell.Text;
                    known.IsHeader = cell.IsHeader;
                    known.MeasuredWidth = -1;
                }
                natural[column] = Math.Max(natural[column], known.Natural + EditorTheme.CellPaddingX * 2 + 1);
            }
        }
        var widths = TableGeometry.ColumnWidths(settings.Widths, natural, available);

        var heights = new double[grid.Count];
        for (var index = 0; index < grid.Count; index++)
        {
            var row = grid[index];
            var tallest = 0.0;
            for (var column = 0; column < row.Length; column++)
            {
                var known = row[column];
                var room = Math.Max(widths[column] - EditorTheme.CellPaddingX * 2, 10);
                if (known.MeasuredWidth != room)
                {
                    known.Height = HeightOf(known, room);
                    known.MeasuredWidth = room;
                }
                tallest = Math.Max(tallest, known.Height);
            }
            heights[index] = tallest + EditorTheme.CellPaddingY * 2;
        }

        if (!widths.SequenceEqual(columnWidths) || !heights.SequenceEqual(rowHeights)) InvalidateVisual();
        columnWidths = widths;
        rowHeights = heights;
        columnEdges = Edges(widths);
        rowEdges = Edges(heights);
        // One more, for the last line across and the last line down.
        return new Size(columnEdges[^1] + 1, rowEdges[^1] + 1);
    }

    private static double[] Edges(double[] sizes)
    {
        var edges = new double[sizes.Length + 1];
        for (var index = 0; index < sizes.Length; index++) edges[index + 1] = edges[index] + sizes[index];
        return edges;
    }

    protected override Size MeasureOverride(Size constraint)
    {
        var size = Work();
        Realize();
        foreach (var (id, view) in shown)
        {
            var (_, column) = places[id];
            view.Measure(new Size(columnWidths[column], double.PositiveInfinity));
        }
        return size;
    }

    protected override Size ArrangeOverride(Size final)
    {
        foreach (var (id, view) in shown)
        {
            if (FrameOfCell(id) is { } frame) view.Arrange(frame);
        }
        return final;
    }

    // Which cells have views

    /// <summary>The rows and columns that can be seen, and a little beyond.</summary>
    private (int FirstRow, int LastRow, int FirstColumn, int LastColumn) Seen()
    {
        if (rows.Count == 0 || columnWidths.Length == 0) return (0, -1, 0, -1);
        var editor = table.Editor;
        // In a card on a whiteboard nothing scrolls the page, and what can
        // be seen of it is the board's to say: every cell has its view.
        if (editor.Setting == EditorSetting.Card) return (0, rows.Count - 1, 0, columnWidths.Length - 1);
        var page = editor.Page;
        var top = 0.0;
        if (page.IsAncestorOf(this)) top = TransformToAncestor(page).Transform(new Point(0, 0)).Y;
        // With no window nothing says how much can be seen: a screen's worth.
        var from = editor.ScrollView.VerticalOffset - top;
        var height = Math.Max(editor.VisibleHeight, 900);
        var firstRow = TableGeometry.IndexAt(from - Beyond, rowEdges);
        var lastRow = TableGeometry.IndexAt(from + height + Beyond, rowEdges);
        var (offset, width) = table.Sideways;
        var firstColumn = 0;
        var lastColumn = columnWidths.Length - 1;
        if (width > 0)
        {
            firstColumn = TableGeometry.IndexAt(offset - Beyond, columnEdges);
            lastColumn = TableGeometry.IndexAt(offset + width + Beyond, columnEdges);
        }
        return (firstRow, lastRow, firstColumn, lastColumn);
    }

    /// <summary>What can be seen may have changed: a scroll, or the page laid out anew.</summary>
    public void ViewportMoved()
    {
        if (Seen() != inSight) InvalidateMeasure();
    }

    /// <summary>
    /// Give a view to every cell in sight, and take it from those that are
    /// not. The cell being typed in keeps its view wherever it is.
    /// </summary>
    private void Realize()
    {
        inSight = Seen();
        // A cell asked for by name is kept only while it has the caret.
        wanted.RemoveWhere(id => !shown.TryGetValue(id, out var asked) || asked.TextBox is null);
        var keep = new HashSet<string>();
        for (var row = inSight.FirstRow; row <= inSight.LastRow && row < rows.Count; row++)
        {
            var ids = rows[row];
            for (var column = inSight.FirstColumn; column <= inSight.LastColumn && column < ids.Count; column++) keep.Add(ids[column]);
        }
        foreach (var (id, view) in shown.ToList())
        {
            if (keep.Contains(id)) continue;
            if (view.TextBox is not null || wanted.Contains(id))
            {
                keep.Add(id);
                continue;
            }
            Discard(id, view);
        }
        foreach (var id in keep)
        {
            if (!shown.ContainsKey(id)) Make(id);
        }
    }

    private TableCellView Make(string id)
    {
        var view = new TableCellView(cells[id].Block, table.Editor);
        view.Configure(cells[id].Block, 0);
        visuals.Add(view);
        shown[id] = view;
        return view;
    }

    public TableCellView? CellView(string id) => shown.GetValueOrDefault(id);

    public TableCellView? EnsureCell(string id)
    {
        if (!cells.ContainsKey(id)) return null;
        if (shown.TryGetValue(id, out var view)) return view;
        wanted.Add(id);
        view = Make(id);
        InvalidateMeasure();
        return view;
    }

    // Where things are

    /// <summary>A cell's frame, in this view's coordinates.</summary>
    public Rect? FrameOfCell(string id)
    {
        if (!places.TryGetValue(id, out var place)) return null;
        if (place.Column >= columnWidths.Length || place.Row >= rowHeights.Length) return null;
        return new Rect(columnEdges[place.Column], rowEdges[place.Row], columnWidths[place.Column], rowHeights[place.Row]);
    }

    public int ColumnAt(double x) => TableGeometry.IndexAt(x, columnEdges);

    /// <summary>The column whose right edge is within three units of a place across.</summary>
    public int? ColumnEdgeAt(double x)
    {
        for (var index = 1; index < columnEdges.Length; index++)
        {
            if (Math.Abs(columnEdges[index] - x) <= 3) return index - 1;
        }
        return null;
    }

    /// <summary>The cell nearest a point in this view's coordinates.</summary>
    public string? CellAt(Point point)
    {
        var row = TableGeometry.IndexAt(point.Y, rowEdges);
        if (row < 0 || row >= rows.Count) return null;
        var column = TableGeometry.IndexAt(point.X, columnEdges);
        return column >= 0 && column < rows[row].Count ? rows[row][column] : null;
    }

    // Drawing

    protected override void OnRender(DrawingContext drawing)
    {
        if (rows.Count == 0 || columnWidths.Length == 0) return;
        var across = columnEdges[^1];
        var down = rowEdges[^1];
        // The whole grid takes the mouse, between its cells' views too.
        drawing.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, across + 1, down + 1));
        if (settings.HeaderRow) drawing.DrawRectangle(EditorTheme.Header, null, new Rect(0, 0, across, rowHeights[0]));
        if (settings.HeaderColumn)
        {
            // Under the header row the corner has its tint already.
            var top = settings.HeaderRow ? rowHeights[0] : 0;
            drawing.DrawRectangle(EditorTheme.Header, null, new Rect(0, top, columnWidths[0], down - top));
        }
        var rule = Ui.Hairline;
        foreach (var edge in rowEdges) drawing.DrawRectangle(rule, null, new Rect(0, edge, across + 1, 1));
        foreach (var edge in columnEdges) drawing.DrawRectangle(rule, null, new Rect(edge, 0, 1, down + 1));
    }

    // The mouse on the edge of a column

    /// <summary>The mouse is over the grid with no button down: on a column's edge it shows what a drag there does.</summary>
    private void Hover(double x)
    {
        var onEdge = isEditable && ColumnEdgeAt(x) is not null;
        if (onEdge == ForceCursor) return;
        ForceCursor = onEdge;
        if (onEdge) Cursor = Cursors.SizeWE;
        else ClearValue(CursorProperty);
    }

    protected override void OnPreviewMouseMove(MouseEventArgs e)
    {
        base.OnPreviewMouseMove(e);
        if (draggedEdge is not { } column)
        {
            if (e.LeftButton == MouseButtonState.Released) Hover(e.GetPosition(this).X);
            return;
        }
        // The whole drag is one step to undo, begun when it first moves:
        // a click on an edge changes nothing and leaves no step.
        if (!dragBegan)
        {
            dragBegan = true;
            table.Editor.BeginUndoGroup();
        }
        table.ResizeColumn(column, e.GetPosition(table).X - dragOrigin, dragWidths);
        e.Handled = true;
    }

    protected override void OnPreviewMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnPreviewMouseLeftButtonDown(e);
        if (!isEditable || ColumnEdgeAt(e.GetPosition(this).X) is not { } column) return;
        draggedEdge = column;
        dragBegan = false;
        dragWidths = [.. columnWidths];
        dragOrigin = e.GetPosition(table).X;
        // A drag source must capture the mouse on button-down.
        CaptureMouse();
        e.Handled = true;
    }

    protected override void OnPreviewMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnPreviewMouseLeftButtonUp(e);
        if (draggedEdge is null) return;
        draggedEdge = null;
        ReleaseMouseCapture();
        e.Handled = true;
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        if (draggedEdge is null) Hover(double.NegativeInfinity);
    }
}
