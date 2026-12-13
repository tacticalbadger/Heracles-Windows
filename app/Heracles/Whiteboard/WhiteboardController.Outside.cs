using System.Collections.Immutable;
using Heracles.Editor;
using Heracles.Sidebar;

namespace Heracles.Whiteboard;

// What comes onto a board from outside it: a note dragged from the sidebar,
// a picture file dragged from Explorer, and text or a picture pasted from
// anywhere else.
internal sealed partial class WhiteboardController
{
    private static readonly Size LinkSize = new(BoardDocument.LinkWidth, BoardLayout.LinkHeight);

    /// <summary>
    /// An editor that is never shown, for asking the app what editors ask
    /// it: to keep a picture, to convert pasted text.
    /// </summary>
    private BlockEditorController AskingEditor => field ??= new BlockEditorController(setting: EditorSetting.Card);

    /// <summary>
    /// A note let go on the board becomes a link to it, with its middle
    /// where it was let go. False when it is not taken.
    /// </summary>
    public bool DropNote(string dropped, Point point)
    {
        // A board is not linked to from itself.
        if (!IsEditable || dropped.Length == 0 || dropped == NoteId) return false;
        var id = NewId();
        var origin = new Point(Math.Round(point.X - LinkSize.Width / 2), Math.Round(point.Y - LinkSize.Height / 2));
        Change(board => board.Add(new BoardItem(id, new BoardKind.Link(origin, LinkSize.Width, dropped))));
        Select([id]);
        return true;
    }

    /// <summary>
    /// Picture files let go on the board become cards, each holding its
    /// picture. False when none of them is a picture.
    /// </summary>
    public bool DropPictures(IReadOnlyList<string> files, Point point)
    {
        if (!IsEditable) return false;
        var blocks = ImageBlocks(BlockEditorController.ImagesIn(files));
        if (blocks.Count == 0) return false;
        var made = new List<string>();
        Change(board =>
        {
            for (var index = 0; index < blocks.Count; index++)
            {
                var id = NewId();
                // Each a little down and right of the one before.
                var shift = index * CopyOffset;
                var frame = new Rect(point.X + shift, point.Y + shift, CardWidth, 0);
                board = board.Add(new BoardItem(id, new BoardKind.Card(frame, null, [blocks[index]])));
                made.Add(id);
            }
            return board;
        });
        Select(made);
        return true;
    }

    /// <summary>
    /// Pictures as image blocks, each kept by the app first: a card holds
    /// the address the app gives, never a file's path.
    /// </summary>
    private List<JsonValue> ImageBlocks(IEnumerable<BlockEditorController.Picture> pictures)
    {
        var blocks = new List<JsonValue>();
        foreach (var picture in pictures)
        {
            if (Host?.EditorHost?.StoreImage(AskingEditor, picture.Data, picture.Mime) is not { } source) continue;
            blocks.Add(JsonValue.ObjectOf(
                ("type", JsonValue.Of("image")),
                ("attrs", JsonValue.ObjectOf(
                    ("src", JsonValue.Of(source)),
                    ("alt", picture.Name is null ? JsonValue.Null : JsonValue.Of(picture.Name)),
                    ("title", JsonValue.Null)))));
        }
        return blocks;
    }

    /// <summary>
    /// Text or a picture from anywhere else becomes a new card holding it,
    /// in the middle of what is in view.
    /// </summary>
    private void PasteFromElsewhere(IDataObject data)
    {
        if (!IsEditable) return;
        IReadOnlyList<JsonValue> blocks = [];
        // Blocks copied in a page, or in a card's text: the blocks they are.
        if (BlockEditorController.Read<string>(data, BlockEditorController.ClipboardFormat) is { } own)
        {
            blocks = BoardDocument.BlocksOfCardDocument(own);
        }
        var text = BlockEditorController.Read<string>(data, DataFormats.UnicodeText);
        var hasText = text is not null || Holds(data, DataFormats.Html) || Holds(data, DataFormats.Rtf);
        var files = BlockEditorController.ImageFiles(data);
        if (blocks.Count == 0 && (!hasText || files.Count > 0))
        {
            // A picture, or picture files copied in Explorer.
            blocks = ImageBlocks(files.Count > 0 ? BlockEditorController.ImagesIn(files) : BlockEditorController.ImagesOn(data));
        }
        if (blocks.Count == 0 && BlockEditorController.Read<string>(data, DataFormats.Html) is { Length: > 0 } html
            && Host?.EditorHost?.DocumentFromHtml(AskingEditor, BlockEditorController.HtmlFragment(html)) is { } converted)
        {
            // Converted by the app, by the rules it has for a page.
            blocks = BoardDocument.BlocksOfCardDocument(converted);
        }
        if (blocks.Count == 0 && text is not null)
        {
            // A paragraph for each line that has words.
            blocks =
            [
                .. text.Replace("\r\n", "\n").Split('\n').Where(line => line.Trim().Length > 0).Select(line => JsonValue.ObjectOf(
                    ("type", JsonValue.Of("paragraph")),
                    ("content", JsonValue.ArrayOf([JsonValue.ObjectOf(("type", JsonValue.Of("text")), ("text", JsonValue.Of(line)))])))),
            ];
        }
        if (blocks.Count == 0) return;
        var visible = VisibleBoard;
        var id = NewId();
        var frame = new Rect(
            Math.Round(visible.X + visible.Width / 2 - CardWidth / 2), Math.Round(visible.Y + visible.Height / 2 - 40), CardWidth, 0);
        ImmutableArray<JsonValue> held = [.. blocks];
        Change(board => board.Add(new BoardItem(id, new BoardKind.Card(frame, null, held))));
        Select([id]);
    }

    // Drags over the canvas

    /// <summary>The note a drag from the sidebar carries. Null when it carries none.</summary>
    private static string? NoteDragged(IDataObject data) =>
        Holds(data, SidebarDrop.Format) ? BlockEditorController.Read<string>(data, SidebarDrop.Format) : null;

    /// <summary>
    /// What a drag carrying this may do on the board: nothing, or leave a
    /// copy, which is what a link to a note and a card of a picture are.
    /// </summary>
    public DragDropEffects DragEffects(IDataObject data)
    {
        if (!IsEditable) return DragDropEffects.None;
        if (NoteDragged(data) is { } dropped) return dropped == NoteId || dropped.Length == 0 ? DragDropEffects.None : DragDropEffects.Copy;
        return BlockEditorController.ImageFiles(data).Count == 0 ? DragDropEffects.None : DragDropEffects.Copy;
    }

    public bool TakeDrop(IDataObject data, Point point)
    {
        // A drop changes a board that may not have the keyboard.
        Host?.WhiteboardWillBeUsed(this);
        if (NoteDragged(data) is { } dropped) return DropNote(dropped, point);
        return DropPictures(BlockEditorController.ImageFiles(data), point);
    }
}
