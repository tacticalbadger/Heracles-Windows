using System.Collections.Immutable;
using System.Windows.Media;
using Heracles.Editor;

namespace Heracles.Whiteboard;

/// <summary>
/// A card on a board: a sheet that holds the page of a real note editor.
/// A sticky note is a card with a colour.
///
/// The editor is the one every page has, set up for a card: its page is
/// put straight into this view and is as tall as its text. The card is
/// typed in only while it is the one being typed in. The rest of the time
/// its editor shows the text and takes nothing.
/// </summary>
internal sealed class WhiteboardCardView : BoardItemView, IBlockEditorHost
{
    public const double Corner = 8;

    private readonly WhiteboardController controller;

    /// <summary>The blocks the editor was last given, or last said it holds.</summary>
    private ImmutableArray<JsonValue>? shown;

    public BlockEditorController Editor { get; } = new(setting: EditorSetting.Card);

    public BoardColor? Color
    {
        get;
        set
        {
            if (field == value) return;
            field = value;
            InvalidateVisual();
        }
    }

    public WhiteboardCardView(string itemId, WhiteboardController controller) : base(itemId)
    {
        this.controller = controller;
        Editor.Host = this;
        Editor.IsEditable = false;
        AddVisualChild(Editor.Page);
        AddLogicalChild(Editor.Page);
    }

    public override string Says => Color is null ? "Card" : "Sticky note";

    /// <summary>
    /// Show these blocks. The editor is loaded only when they are not what
    /// it holds already, so that typing is never interrupted by its own echo.
    /// </summary>
    public void Show(ImmutableArray<JsonValue> blocks)
    {
        // The same list is the same blocks, and most cards are as they were.
        if (shown is { } held && (held == blocks || held.SequenceEqual(blocks))) return;
        shown = blocks;
        Editor.Load(BoardDocument.CardDocument(blocks));
    }

    /// <summary>How tall the editor's page is at a width.</summary>
    public double PageHeight(double width)
    {
        Editor.Page.Measure(new Size(Math.Max(width, 0), double.PositiveInfinity));
        return Editor.Page.DesiredSize.Height;
    }

    protected override int VisualChildrenCount => 1;

    protected override Visual GetVisualChild(int index) => Editor.Page;

    protected override System.Collections.IEnumerator LogicalChildren
    {
        get { yield return Editor.Page; }
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        Editor.Page.Measure(new Size(Math.Max(Frame.Width, 0), double.PositiveInfinity));
        return new Size(0, 0);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        Editor.Page.Arrange(new Rect(0, 0, Math.Max(Frame.Width, 0), Editor.Page.DesiredSize.Height));
        return finalSize;
    }

    /// <summary>The page became taller or shorter: its text did.</summary>
    protected override void OnChildDesiredSizeChanged(UIElement child)
    {
        base.OnChildDesiredSizeChanged(child);
        controller.CardHeightChanged(ItemId);
    }

    protected override void FrameChanged(Rect old)
    {
        if (old.Size == Frame.Size) return;
        InvalidateMeasure();
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext context)
    {
        if (Frame.Width < 1 || Frame.Height < 1) return;
        var dark = IsDark;
        var body = new Rect(0.5, 0.5, Math.Max(Frame.Width - 1, 0), Math.Max(Frame.Height - 1, 0));
        var edge = Color is { } colour ? BoardPalette.Brush(colour, dark, 0.55) : Ui.Hairline;
        context.DrawRoundedRectangle(BoardPalette.Frozen(BoardPalette.Sheet(dark)), null, body, Corner, Corner);
        context.DrawRoundedRectangle(
            Color is { } wash ? BoardPalette.Brush(wash, dark, 0.28) : null, BoardPalette.Line(edge, 1), body, Corner, Corner);
    }

    // What the editor asks

    public void EditorDidChange(BlockEditorController editor)
    {
        var blocks = BoardDocument.BlocksOfCardDocument(editor.Json);
        shown = blocks;
        controller.CardTyped(ItemId, blocks);
    }

    public void EditorDidFocus(BlockEditorController editor) => controller.CardDidFocus(ItemId);

    private IBlockEditorHost? Outer => controller.Host?.EditorHost;

    public void OpenLink(BlockEditorController editor, string href) => Outer?.OpenLink(editor, href);

    public string? StoreImage(BlockEditorController editor, byte[] data, string mime) => Outer?.StoreImage(editor, data, mime);

    public void LoadImage(BlockEditorController editor, string source, Action<ImageSource?> completion)
    {
        if (Outer is { } outer) outer.LoadImage(editor, source, completion);
        else completion(null);
    }

    public string? DocumentFromHtml(BlockEditorController editor, string html) => Outer?.DocumentFromHtml(editor, html);

    public void CopyLinkToBlock(BlockEditorController editor, string id) => Outer?.CopyLinkToBlock(editor, id);
}
