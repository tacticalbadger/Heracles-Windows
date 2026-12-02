using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace Heracles.Editor;

/// <summary>
/// The page of an open note: the views of its blocks, stacked, and what
/// floats over them (the selection of whole blocks, the block handle, the
/// drop line and the slash menu). It is what the editor's scroll view
/// scrolls. What the mouse does on it is in BlockEditorView.Mouse.cs.
/// </summary>
internal sealed partial class BlockEditorView : HandLaidView
{
    private readonly BlockEditorController editor;
    private readonly SelectionOverlay overlay = new();
    private readonly List<TextHoldingView> live = [];
    private List<BlockView> rootViews = [];
    private Dictionary<string, BlockView> views = [];
    private IReadOnlyList<string> selectedBlocks = [];
    private IReadOnlyList<string> pendingBlocks = [];
    private DispatcherTimer? flashTimer;
    private Rect slashFrame;

    /// <summary>The list of blocks that opens when a slash is typed.</summary>
    public SlashMenuView SlashMenu { get; } = new() { Visibility = Visibility.Collapsed };

    public BlockEditorView(BlockEditorController editor)
    {
        this.editor = editor;
        Focusable = true;
        FocusVisualStyle = null;
        SlashMenu.Choose = editor.ChooseSlashCommand;
        SlashMenu.IsVisibleChanged += (_, _) => InvalidateMeasure();
        Hold(overlay);
        InitializeMouse();
        Hold(SlashMenu);

        // The Edit menu's commands, while whole blocks are selected and the
        // page itself has the keyboard.
        bool BlocksSelected() => editor.Selection is EditorSelection.OfBlocks;
        CommandBindings.Add(new CommandBinding(
            ApplicationCommands.Copy, (_, _) => editor.CopyToClipboard(cut: false), (_, e) => e.CanExecute = BlocksSelected()));
        CommandBindings.Add(new CommandBinding(
            ApplicationCommands.Cut, (_, _) => editor.CopyToClipboard(cut: true),
            (_, e) => e.CanExecute = editor.IsEditable && BlocksSelected()));
        CommandBindings.Add(new CommandBinding(
            ApplicationCommands.Paste, (_, _) => editor.PasteFromClipboard(), (_, e) => e.CanExecute = editor.IsEditable));
        CommandBindings.Add(new CommandBinding(ApplicationCommands.SelectAll, (_, _) => editor.SelectAllBlocks()));
        CommandBindings.Add(new CommandBinding(
            ApplicationCommands.Delete, (_, _) => editor.DeleteSelectedBlocks(),
            (_, e) => e.CanExecute = editor.IsEditable && BlocksSelected()));
    }

    // Keys while whole blocks are selected

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        // Only the page's own keys: one that a text box let pass is not a
        // command to the blocks.
        if (e.Handled || !ReferenceEquals(e.OriginalSource, this)) return;
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (editor.HandleBlockKey(key, Keyboard.Modifiers)) e.Handled = true;
    }

    public IReadOnlyList<BlockView> RootViews => rootViews;

    protected override System.Windows.Automation.Peers.AutomationPeer OnCreateAutomationPeer() => new EditorPagePeer(this);

    /// <summary>Whole blocks that are selected.</summary>
    public IReadOnlyList<string> SelectedBlocks
    {
        get => selectedBlocks;
        set
        {
            if (selectedBlocks.SequenceEqual(value)) return;
            selectedBlocks = [.. value];
            RefreshOverlay();
        }
    }

    /// <summary>Blocks a drag in progress would select.</summary>
    public IReadOnlyList<string> PendingBlocks
    {
        get => pendingBlocks;
        set
        {
            if (pendingBlocks.SequenceEqual(value)) return;
            pendingBlocks = [.. value];
            RefreshOverlay();
        }
    }

    // Blocks to views

    /// <summary>
    /// Make the views match the document. A block keeps its view from one
    /// edit to the next, wherever it moves, so the text box being typed in
    /// is never thrown away under the user.
    /// </summary>
    public void Reconcile(EditorDocument document)
    {
        var old = new Dictionary<string, BlockView>(views);
        var current = new Dictionary<string, BlockView>();

        List<BlockView> Build(List<Block> blocks, HandLaidView container)
        {
            var built = new List<BlockView>(blocks.Count);
            var number = 0;
            for (var index = 0; index < blocks.Count; index++)
            {
                var block = blocks[index];
                if (block.Kind == BlockKind.Numbered)
                {
                    var continues = index > 0 && blocks[index - 1].Kind == BlockKind.Numbered && !block.StartsList;
                    number = continues ? number + 1 : block.ListAttrs.GetValueOrDefault("start")?.IntValue ?? 1;
                }
                BlockView view;
                if (old.TryGetValue(block.Id, out var existing) && existing.GetType() == BlockView.ViewClass(block.Kind))
                {
                    old.Remove(block.Id);
                    view = existing;
                }
                else
                {
                    view = BlockView.Make(block, editor);
                }
                view.Visibility = Visibility.Visible;
                view.Configure(block, number);
                container.Hold(view);
                view.SetChildViews(Build(block.Children, view));
                built.Add(view);
                current[block.Id] = view;
            }
            return built;
        }

        rootViews = Build(document.Blocks, this);
        foreach (var stale in old.Values)
        {
            (stale as TextHoldingView)?.Deactivate();
            (VisualTreeHelper.GetParent(stale) as HandLaidView)?.Release(stale);
        }
        live.RemoveAll(view => !ReferenceEquals(current.GetValueOrDefault(view.Block.Id), view));
        views = current;
        // What floats stays above the blocks.
        Raise(overlay);
        RaiseFloating();
        Raise(SlashMenu);
        InvalidateMeasure();
    }

    public BlockView? BlockViewFor(string id) => views.GetValueOrDefault(id);

    /// <summary>The text box of a block, if it is the one that has it.</summary>
    public BlockTextBox? TextBoxFor(string id) => views.GetValueOrDefault(id)?.TextBox;

    /// <summary>Give a block the text box, so the caret can be put in it. Null for a block with no text, or none.</summary>
    public BlockTextBox? EnsureTextBox(string id)
    {
        if (views.GetValueOrDefault(id) is not TextHoldingView view || !view.Block.HasText) return null;
        if (!live.Contains(view)) live.Add(view);
        return view.Activate();
    }

    /// <summary>Put static text back wherever a text box is, except in one block.</summary>
    public void GiveUpTextBoxes(string? except = null)
    {
        for (var index = live.Count - 1; index >= 0; index--)
        {
            if (live[index].Block.Id == except) continue;
            var view = live[index];
            live.RemoveAt(index);
            view.Deactivate();
        }
    }

    // Frames

    /// <summary>A block's frame on the page. Null for a block that is not there, or is folded away.</summary>
    public Rect? FrameOf(string id) => views.GetValueOrDefault(id) is { } view ? FrameOf(view) : null;

    internal Rect? FrameOf(BlockView view)
    {
        // Whether it is shown is read from the views themselves: without a
        // window nothing counts as visible to WPF.
        DependencyObject? at = view;
        while (at is not null && !ReferenceEquals(at, this))
        {
            if (at is UIElement { Visibility: not Visibility.Visible }) return null;
            at = VisualTreeHelper.GetParent(at);
        }
        if (at is null) return null;
        return view.TransformToAncestor(this).TransformBounds(new Rect(view.RenderSize));
    }

    // Layout

    /// <summary>
    /// The text column: as wide as the page allows, up to a comfortable
    /// reading width, and centred.
    /// </summary>
    private static (double X, double Width) Column(double pageWidth)
    {
        var width = Math.Max(Math.Min(EditorTheme.ContentWidth, pageWidth - EditorTheme.Gutter * 2), 120);
        return (Math.Round(Math.Max((pageWidth - width) / 2, EditorTheme.Gutter)), Math.Round(width));
    }

    protected override double LayOut(double width)
    {
        var column = Column(width);
        var y = EditorTheme.TopPadding;
        for (var index = 0; index < rootViews.Count; index++)
        {
            var view = rootViews[index];
            y += index == 0 ? 0 : EditorTheme.BlockSpacing + view.TopMargin;
            y += Place(view, column.X, y, column.Width);
        }
        // Never shorter than the window, so a click anywhere below the
        // text lands on the page.
        var height = Math.Max(y + EditorTheme.BottomPadding, editor.VisibleHeight);
        PlaceAt(overlay, new Rect(0, 0, width, height));
        PlaceFloating();
        if (SlashMenu.Visibility == Visibility.Visible) PlaceAt(SlashMenu, slashFrame);
        return height;
    }

    // The slash menu

    /// <summary>
    /// Put the slash menu under a place in a block's text, or above it when
    /// there is no room below.
    /// </summary>
    public void PlaceSlashMenu(BlockTextBox box, int offset)
    {
        if (!box.IsDescendantOf(this)) return;
        var anchor = box.PointerAt(offset).GetCharacterRect(System.Windows.Documents.LogicalDirection.Forward);
        if (anchor.IsEmpty) anchor = new Rect(0, 0, 0, 20);
        var corner = box.TranslatePoint(anchor.TopLeft, this);
        var size = SlashMenu.FittingSize;
        var x = Math.Min(corner.X, Math.Max(RenderSize.Width - size.Width - 8, 0));
        var y = corner.Y + anchor.Height + 6;
        var top = editor.ScrollView.VerticalOffset;
        var bottom = editor.VisibleHeight > 0 ? top + editor.VisibleHeight : double.PositiveInfinity;
        if (y + size.Height > bottom && corner.Y - size.Height - 6 >= top) y = corner.Y - size.Height - 6;
        var frame = new Rect(new Point(x, y), size);
        if (frame == slashFrame) return;
        slashFrame = frame;
        InvalidateMeasure();
    }

    protected override void DidLayOut()
    {
        RefreshOverlay();
        editor.PageDidLayout();
    }

    /// <summary>The page answers to the mouse everywhere, not only where a block is.</summary>
    protected override HitTestResult HitTestCore(PointHitTestParameters parameters) =>
        new PointHitTestResult(this, parameters.HitPoint);

    // Finding the block at a point

    /// <summary>
    /// The block whose row a point is in. A point beside a block, in the
    /// margin, counts as in its row. A quote, callout or toggle is found as
    /// a whole from the margin beside it, and the blocks inside it from
    /// within. <paramref name="nearest"/> settles for the closest block
    /// where a column is shorter than its row.
    /// </summary>
    public BlockView? BlockViewAt(Point point, ISet<string>? excluding = null, bool nearest = false)
    {
        var slack = EditorTheme.BlockSpacing / 2;

        bool Excluded(BlockView view) => excluding?.Contains(view.Block.Id) == true;

        BlockView? Search(IReadOnlyList<BlockView> candidates)
        {
            foreach (var view in candidates)
            {
                if (Excluded(view) || FrameOf(view) is not { } frame) continue;
                if (point.Y < frame.Top - slack || point.Y >= frame.Bottom + slack) continue;
                if (view is ColumnsBlockView)
                {
                    var columns = view.ChildViews;
                    var column = columns.LastOrDefault(candidate =>
                        FrameOf(candidate) is { } inner && point.X >= inner.Left - EditorTheme.ColumnGap) ?? columns.FirstOrDefault();
                    if (column is null) return null;
                    if (Search(column.ChildViews) is { } inside) return inside;
                    return nearest ? column.ChildViews.LastOrDefault(candidate => !Excluded(candidate)) : null;
                }
                var isBox = view.Block.Kind is BlockKind.Quote or BlockKind.Callout or BlockKind.Toggle;
                if (isBox && point.X < frame.Left) return view;
                return Search(view.ChildViews) ?? view;
            }
            return null;
        }

        return Search(rootViews);
    }

    /// <summary>Where a block dropped at a point would land.</summary>
    public DropTarget? DropTargetAt(Point point, IReadOnlyList<string> moving, bool allowColumns = true)
    {
        var document = editor.Document;
        // A block is never dropped on itself or inside itself.
        var excluded = EditorDocument.Within(moving.Select(document.Block).OfType<Block>()).Select(block => block.Id).ToHashSet();
        var view = BlockViewAt(point, excluded, nearest: true);
        if (view is null)
        {
            // Above the first block or below the last.
            var candidates = rootViews.Where(candidate => !excluded.Contains(candidate.Block.Id)).ToList();
            if (candidates.Count == 0) return null;
            view = point.Y < (FrameOf(candidates[0])?.Top ?? 0) ? candidates[0] : candidates[^1];
        }
        if (FrameOf(view) is not { } frame) return null;
        var id = view.Block.Id;

        // The right-hand end of a block makes a column beside it.
        var path = document.PathTo(id) ?? [];
        var inColumn = path.Length > 1 && document.At(path.AsSpan(..^1)).Kind == BlockKind.Column;
        if (allowColumns && (path.Length == 1 || inColumn) && point.X > frame.Right - Math.Min(90, frame.Width * 0.25))
        {
            return DropTarget.RightOf(id);
        }
        // The top half of a block's own row is before it, and the bottom
        // half after it. Under a list item's own line is the head of the
        // blocks inside the item.
        var ownRow = view.OwnRowHeight;
        if (point.Y < frame.Top + ownRow / 2) return DropTarget.Before(id);
        if (view.Block.IsListItem && point.Y < frame.Top + ownRow + EditorTheme.BlockSpacing
            && view.ChildViews.FirstOrDefault(child => child.Visibility == Visibility.Visible && !excluded.Contains(child.Block.Id)) is { } first)
        {
            return DropTarget.Before(first.Block.Id);
        }
        return DropTarget.After(id);
    }

    // Selection and flash

    private void RefreshOverlay()
    {
        overlay.Rects = [.. selectedBlocks.Concat(pendingBlocks).Select(FrameOf).OfType<Rect>().Select(Around)];
    }

    private static Rect Around(Rect frame) => Rect.Inflate(frame, 6, 2);

    /// <summary>Mark a block for a moment, after a link brought the reader to it.</summary>
    public void Flash(string id)
    {
        if (FrameOf(id) is not { } frame) return;
        overlay.Flash = Around(frame);
        flashTimer?.Stop();
        flashTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.2) };
        flashTimer.Tick += (_, _) =>
        {
            flashTimer?.Stop();
            flashTimer = null;
            overlay.Flash = null;
        };
        flashTimer.Start();
    }
}

/// <summary>A command in the slash menu.</summary>
/// <param name="Glyph">A letter or two that stands for the block, drawn beside its name.</param>
/// <param name="OtherNames">
/// Other words people look for this block by. Each is one lowercase word: a
/// space typed after the slash closes the menu.
/// </param>
internal sealed record SlashCommand(string Title, string Detail, string Glyph, BlockTarget Target, params string[] OtherNames)
{
    public static IReadOnlyList<SlashCommand> All { get; } =
    [
        new("Text", "Plain paragraph", "¶", BlockTarget.Paragraph, "paragraph", "plain"),
        new("Heading 1", "Big section heading", "H1", BlockTarget.Heading(1), "header", "title", "h1"),
        new("Heading 2", "Medium section heading", "H2", BlockTarget.Heading(2), "header", "title", "h2"),
        new("Heading 3", "Smaller section heading", "H3", BlockTarget.Heading(3), "header", "title", "h3"),
        new("Heading 4", "Small heading", "H4", BlockTarget.Heading(4), "header", "title", "h4"),
        new("Bullet list", "A list with bullets", "•", BlockTarget.Bullet, "unordered", "ul", "dots"),
        new("Numbered list", "A list with numbers", "1.", BlockTarget.Numbered, "ordered", "ol"),
        new("Task list", "Things to tick off", "[ ]", BlockTarget.Todo, "todo", "checkbox", "checklist"),
        new("Quote", "Set a passage apart", "”", BlockTarget.Quote, "blockquote", "citation"),
        new("Callout", "A panel with an icon", "!", BlockTarget.Callout, "note", "info", "tip", "warning", "panel"),
        new("Toggle", "Blocks you can fold away", ">", BlockTarget.Toggle, "collapsible", "collapse", "fold", "expand", "details"),
        new("Toggle heading 1", "Folding heading", ">H1", BlockTarget.ToggleHeading(1), "collapsible", "collapse", "fold", "header"),
        new("Toggle heading 2", "Folding heading", ">H2", BlockTarget.ToggleHeading(2), "collapsible", "collapse", "fold", "header"),
        new("Toggle heading 3", "Folding heading", ">H3", BlockTarget.ToggleHeading(3), "collapsible", "collapse", "fold", "header"),
        new("Divider", "A line across the page", "—", BlockTarget.Divider, "separator", "line", "rule", "hr"),
        new("Code", "A block of code", "{ }", BlockTarget.Code, "snippet", "pre"),
    ];

    /// <summary>
    /// The commands that match what was typed after the slash: those whose
    /// title begins with it, then those whose title holds it, then those
    /// another of their names begins with.
    /// </summary>
    public static IReadOnlyList<SlashCommand> Matching(string query)
    {
        if (query.Length == 0) return All;
        bool Starts(SlashCommand command) => command.Title.StartsWith(query, StringComparison.OrdinalIgnoreCase);
        bool Holds(SlashCommand command) => command.Title.Contains(query, StringComparison.OrdinalIgnoreCase);
        return
        [
            .. All.Where(Starts),
            .. All.Where(command => !Starts(command) && Holds(command)),
            .. All.Where(command => !Holds(command)
                && command.OtherNames.Any(name => name.StartsWith(query, StringComparison.OrdinalIgnoreCase))),
        ];
    }

    // A record compares an array by reference: two commands are the same
    // command when they say the same.
    public bool Equals(SlashCommand? other) =>
        other is not null && Title == other.Title && Detail == other.Detail && Glyph == other.Glyph && Target == other.Target
        && OtherNames.SequenceEqual(other.OtherNames);

    public override int GetHashCode() => HashCode.Combine(Title, Target);
}

/// <summary>
/// The list of blocks that opens when a slash is typed. It shows nine rows
/// and scrolls to the rest: with the wheel, by the selection moving past
/// the last row in sight, and with a bar that is drawn the whole time there
/// are rows out of sight. (Up to 0.3.1 it drew nine rows and gave no sign
/// of the others.)
/// </summary>
internal sealed class SlashMenuView : FrameworkElement
{
    private const double RowHeight = 30;
    private const double BarWidth = 10;

    /// <summary>How many rows are in sight at once.</summary>
    public const int MaxRows = 9;

    private IReadOnlyList<SlashCommand> items = [];
    private int selected;
    private int top;

    /// <summary>Called with the index of a command that was clicked.</summary>
    public Action<int> Choose { get; set; } = _ => { };

    public IReadOnlyList<SlashCommand> Items
    {
        get => items;
        set
        {
            items = value;
            top = TopFor(top, selected, items.Count);
            InvalidateVisual();
        }
    }

    public int Selected
    {
        get => selected;
        set
        {
            selected = value;
            top = TopFor(top, selected, items.Count);
            InvalidateVisual();
        }
    }

    /// <summary>The first row in sight.</summary>
    public int FirstRow => top;

    /// <summary>Whether there are more rows than are in sight, so that a bar is drawn.</summary>
    public bool Scrolls => items.Count > MaxRows;

    /// <summary>
    /// The first row to show, given the one shown first now: moved only as
    /// far as it takes to have the selected row in sight, and never past
    /// the end of the list.
    /// </summary>
    public static int TopFor(int top, int selected, int count)
    {
        if (selected >= 0 && selected < top) top = selected;
        if (selected >= top + MaxRows) top = selected - MaxRows + 1;
        return Math.Clamp(top, 0, Math.Max(count - MaxRows, 0));
    }

    /// <summary>Scroll by rows, as the wheel does. The selection stays where it is.</summary>
    public void ScrollBy(int rows)
    {
        var moved = Math.Clamp(top + rows, 0, Math.Max(items.Count - MaxRows, 0));
        if (moved == top) return;
        top = moved;
        InvalidateVisual();
    }

    public Size FittingSize => new(250 + (Scrolls ? BarWidth : 0), Math.Min(Math.Max(items.Count, 1), MaxRows) * RowHeight + 8);

    private FormattedText Words(string text, double size, Brush brush) => new(
        text, System.Globalization.CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
        new Typeface(EditorTheme.Prose, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal), size, brush,
        VisualTreeHelper.GetDpi(this).PixelsPerDip);

    protected override void OnRender(DrawingContext drawing)
    {
        // The theme's own solid surface: the system's "window" colour is
        // white in dark mode too.
        var surface = EditorTheme.Themed(this, "SolidBackgroundFillColorBaseBrush", SystemColors.WindowBrush);
        var ink = EditorTheme.Themed(this, "TextFillColorPrimaryBrush", SystemColors.WindowTextBrush);
        var quiet = EditorTheme.Themed(this, EditorTheme.SecondaryText, Brushes.Gray);
        var frame = new Rect(0.5, 0.5, Math.Max(RenderSize.Width - 1, 0), Math.Max(RenderSize.Height - 1, 0));
        drawing.DrawRoundedRectangle(surface, new Pen(Ui.Hairline, 1), frame, 8, 8);
        if (items.Count == 0)
        {
            drawing.DrawText(Words("No such block", 11, quiet), new Point(12, 12));
            return;
        }
        var first = top;
        var bar = Scrolls ? BarWidth : 0;
        if (Scrolls)
        {
            // The bar: where the rows in sight are among all of them.
            var track = new Rect(RenderSize.Width - bar - 1, 6, 4, Math.Max(RenderSize.Height - 12, 0));
            var thumb = new Rect(
                track.Left, track.Top + track.Height * first / items.Count, track.Width, Math.Max(track.Height * MaxRows / items.Count, 12));
            drawing.DrawRoundedRectangle(quiet, null, thumb, 2, 2);
        }
        for (var row = 0; row < MaxRows && first + row < items.Count; row++)
        {
            var item = items[first + row];
            var line = new Rect(4, 4 + row * RowHeight, Math.Max(RenderSize.Width - 8 - bar, 0), RowHeight);
            if (first + row == selected) drawing.DrawRoundedRectangle(Ui.Accent(0.18), null, line, 5, 5);
            var glyph = Words(item.Glyph, 11, quiet);
            drawing.DrawText(glyph, new Point(line.Left + 17 - glyph.Width / 2, line.Top + (RowHeight - glyph.Height) / 2));
            var title = Words(item.Title, 13, ink);
            drawing.DrawText(title, new Point(line.Left + 36, line.Top + (RowHeight - title.Height) / 2));
            var detail = Words(item.Detail, 11, quiet);
            detail.MaxTextWidth = Math.Max(line.Width - 36 - title.Width - 14, 1);
            detail.MaxLineCount = 1;
            detail.Trimming = TextTrimming.CharacterEllipsis;
            drawing.DrawText(detail, new Point(line.Left + 36 + title.Width + 8, line.Top + (RowHeight - detail.Height) / 2));
        }
    }

    protected override HitTestResult HitTestCore(PointHitTestParameters parameters) =>
        new PointHitTestResult(this, parameters.HitPoint);

    /// <summary>The command drawn at a height in the menu, wherever the list is scrolled to. -1 for none.</summary>
    public int RowAt(double y)
    {
        if (y < 4) return -1;
        var row = (int)((y - 4) / RowHeight);
        return row < MaxRows && top + row < items.Count ? top + row : -1;
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        if (RowAt(e.GetPosition(this).Y) is >= 0 and var row) Choose(row);
        e.Handled = true;
    }

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        // The menu scrolls, and the page under it stays where it is.
        ScrollBy(e.Delta > 0 ? -3 : 3);
        e.Handled = true;
    }
}

/// <summary>Draws the selection of whole blocks over them. Clicks pass through.</summary>
internal sealed class SelectionOverlay : FrameworkElement
{
    private static readonly Brush FlashFill = MakeFlashFill();

    private IReadOnlyList<Rect> rects = [];
    private Rect? flash;

    private static Brush MakeFlashFill()
    {
        var brush = new SolidColorBrush(Colors.Gold) { Opacity = 0.3 };
        brush.Freeze();
        return brush;
    }

    public SelectionOverlay()
    {
        IsHitTestVisible = false;
    }

    public IReadOnlyList<Rect> Rects
    {
        get => rects;
        set
        {
            if (rects.SequenceEqual(value)) return;
            rects = value;
            InvalidateVisual();
        }
    }

    public Rect? Flash
    {
        get => flash;
        set
        {
            flash = value;
            InvalidateVisual();
        }
    }

    protected override void OnRender(DrawingContext drawing)
    {
        var fill = Ui.Accent(0.18);
        foreach (var rect in rects) drawing.DrawRoundedRectangle(fill, null, rect, 4, 4);
        if (flash is { } marked) drawing.DrawRoundedRectangle(FlashFill, null, marked, 4, 4);
    }
}
