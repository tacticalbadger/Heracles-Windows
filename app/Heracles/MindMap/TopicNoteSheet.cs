using System.Collections.Immutable;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Heracles.Editor;
using Heracles.Whiteboard;

namespace Heracles.MindMap;

/// <summary>
/// A topic's note, open in a sheet under its topic: the editor every page
/// has, set up as a whiteboard's card is.
///
/// The sheet lies in the map's floating layer, so it is the same size at
/// every zoom. A card's editor has no scroll view of its own, because its
/// page is as tall as its text; the sheet gives it one, so that a long note
/// scrolls inside a sheet that stops growing. The controller decides where
/// the sheet goes and when it opens and closes; the sheet shows the note,
/// and is its editor's host, handing what is typed to the controller and
/// what editors ask of the app to the map's host.
/// </summary>
internal sealed class TopicNoteSheet : Border, IBlockEditorHost
{
    public BlockEditorController Editor { get; } = new(setting: EditorSetting.Card);

    public string TopicId { get; }

    /// <summary>The map whose note this is. Null once the sheet is closed: nothing the editor says then is the map's.</summary>
    public MindMapController? Controller { get; set; }

    /// <summary>Holds the editor's page, which scrolls once the note is taller than the sheet.</summary>
    private readonly ScrollViewer scroll = new()
    {
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
        Focusable = false,
    };

    /// <summary>The blocks the editor was last given, or last said it holds.</summary>
    public ImmutableArray<JsonValue>? Shown { get; private set; }

    /// <summary>How tall the editor's page is at the sheet's width.</summary>
    public double TextHeight { get; private set; }

    public const double SheetWidth = 360;
    public const double Tallest = 420;

    /// <summary>The least a sheet cut to the room in the pane is: a line or two.</summary>
    public const double Shortest = 60;

    /// <summary>
    /// Between the sheet's edge and its text's scroll view: room for the
    /// hairline and the rounded corner, which the scroll view would cover.
    /// </summary>
    public const double Inset = 4;
    public const double Corner = 8;

    public TopicNoteSheet(string topicId, MindMapController controller)
    {
        TopicId = topicId;
        Controller = controller;
        Width = SheetWidth;
        Padding = new Thickness(Inset);
        CornerRadius = new CornerRadius(Corner);
        BorderThickness = new Thickness(1);
        BorderBrush = Ui.Hairline;
        SetResourceReference(BackgroundProperty, "SolidBackgroundFillColorBaseBrush");
        Focusable = false;
        this.Id("MapNote:" + topicId).Named("Note");
        Editor.Host = this;
        // The editor's slash menu is drawn above the sheet, not clipped by it.
        Editor.FloatingHost = () => Controller?.Surface.Floating;
        scroll.Content = Editor.Page;
        Child = scroll;
        Editor.Page.SizeChanged += (_, e) =>
        {
            if (Math.Abs(e.NewSize.Height - TextHeight) <= 0.5) return;
            TextHeight = e.NewSize.Height;
            Controller?.NoteSheetHeightChanged();
            RevealCaret();
        };
    }

    /// <summary>
    /// Show these blocks. The editor is loaded only when they are not what
    /// it holds already, so that typing is never interrupted by its own echo.
    /// </summary>
    public void Show(ImmutableArray<JsonValue> blocks)
    {
        if (Shown is { } held && held.SequenceEqual(blocks)) return;
        Shown = blocks;
        Editor.Load(BoardDocument.CardDocument(blocks));
        TextHeight = PageHeight();
    }

    /// <summary>
    /// How tall the sheet wants to be: its text and its insets, no taller
    /// than the tallest a sheet is.
    /// </summary>
    public double FittingHeight => Math.Min(Math.Ceiling(TextHeight) + 2 * Inset + 2, Tallest);

    /// <summary>How tall the editor's page is at the width there is for it.</summary>
    private double PageHeight()
    {
        Editor.Page.Measure(new Size(SheetWidth - 2 * Inset - 2, double.PositiveInfinity));
        return Editor.Page.DesiredSize.Height;
    }

    /// <summary>
    /// Keep the line with the caret in sight in the sheet's own scroll
    /// view, as the note grows past what the sheet shows.
    /// </summary>
    public void RevealCaret()
    {
        if (Editor.FocusedText is not { IsLoaded: true } text) return;
        var caret = text.Selection.End.GetCharacterRect(System.Windows.Documents.LogicalDirection.Forward);
        if (caret.IsEmpty) return;
        text.BringIntoView(new Rect(0, Math.Max(caret.Top - 4, 0), 1, caret.Height + 8));
    }

    /// <summary>
    /// A click on the sheet's edge, outside its text, is the sheet's: it
    /// must not reach the map under it.
    /// </summary>
    protected override void OnMouseDown(MouseButtonEventArgs e)
    {
        base.OnMouseDown(e);
        e.Handled = true;
    }

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        base.OnMouseWheel(e);
        // The note scrolls, and the map under it stays where it is.
        e.Handled = true;
    }

    // What the editor asks

    public void EditorDidChange(BlockEditorController editor)
    {
        var blocks = BoardDocument.BlocksOfCardDocument(editor.Json);
        Shown = blocks;
        Controller?.NoteTyped(TopicId, blocks);
        RevealCaret();
    }

    public void EditorDidFocus(BlockEditorController editor) => Controller?.NoteDidFocus();

    private IBlockEditorHost? Outer => Controller?.Host?.EditorHost;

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
