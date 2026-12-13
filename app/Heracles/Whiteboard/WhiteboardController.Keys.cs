using System.Collections.Immutable;
using System.Runtime.InteropServices;
using System.Windows.Input;
using Heracles.Editor;

namespace Heracles.Whiteboard;

/// <summary>
/// Something a board is asked to do: by a key, by the Edit menu, by the
/// bar, or by the menu bar.
/// </summary>
internal readonly record struct BoardCommand
{
    public enum Kinds
    {
        Delete,
        SelectAll,
        Duplicate,
        Copy,
        Cut,
        Paste,
        Group,
        Ungroup,
        BringToFront,
        SendToBack,
        Color,
        Heads,
        Tool,
        Undo,
        Redo,
        ZoomIn,
        ZoomOut,
        ActualSize,
        ZoomToFit,
        ExportPdf,
        ExportPng,
    }

    public Kinds Kind { get; private init; }

    /// <summary>For <see cref="Kinds.Color"/>. Null takes a card's colour away.</summary>
    public BoardColor? Chosen { get; private init; }

    /// <summary>For <see cref="Kinds.Heads"/>: which ends of the arrows selected have a head.</summary>
    public BoardHeads Arrowheads { get; private init; }

    /// <summary>For <see cref="Kinds.Tool"/>.</summary>
    public BoardTool InHand { get; private init; }

    private static BoardCommand Of(Kinds kind) => new() { Kind = kind };

    public static BoardCommand Delete => Of(Kinds.Delete);

    public static BoardCommand SelectAll => Of(Kinds.SelectAll);

    public static BoardCommand Duplicate => Of(Kinds.Duplicate);

    public static BoardCommand Copy => Of(Kinds.Copy);

    public static BoardCommand Cut => Of(Kinds.Cut);

    public static BoardCommand Paste => Of(Kinds.Paste);

    public static BoardCommand Group => Of(Kinds.Group);

    public static BoardCommand Ungroup => Of(Kinds.Ungroup);

    public static BoardCommand BringToFront => Of(Kinds.BringToFront);

    public static BoardCommand SendToBack => Of(Kinds.SendToBack);

    /// <summary>A colour for what is selected and for what is made next.</summary>
    public static BoardCommand Color(BoardColor? color) => new() { Kind = Kinds.Color, Chosen = color };

    public static BoardCommand Heads(BoardHeads heads) => new() { Kind = Kinds.Heads, Arrowheads = heads };

    public static BoardCommand Tool(BoardTool tool) => new() { Kind = Kinds.Tool, InHand = tool };

    public static BoardCommand Undo => Of(Kinds.Undo);

    public static BoardCommand Redo => Of(Kinds.Redo);

    public static BoardCommand ZoomIn => Of(Kinds.ZoomIn);

    public static BoardCommand ZoomOut => Of(Kinds.ZoomOut);

    public static BoardCommand ActualSize => Of(Kinds.ActualSize);

    public static BoardCommand ZoomToFit => Of(Kinds.ZoomToFit);

    public static BoardCommand ExportPdf => Of(Kinds.ExportPdf);

    public static BoardCommand ExportPng => Of(Kinds.ExportPng);
}

/// <summary>
/// The clipboard a board copies to and pastes from: the system's in the
/// app, and one of its own in a test, which must leave the owner's alone.
/// </summary>
internal interface IBoardClipboard
{
    /// <summary>What is on it. Null when there is nothing, or it cannot be read now.</summary>
    IDataObject? Read();

    void Write(IDataObject data);

    /// <summary>A number that is another one whenever what the clipboard holds is.</summary>
    long Change { get; }
}

/// <summary>Windows' own clipboard.</summary>
internal sealed partial class SystemBoardClipboard : IBoardClipboard
{
    public static SystemBoardClipboard Shared { get; } = new();

    [LibraryImport("user32.dll")]
    private static partial uint GetClipboardSequenceNumber();

    public IDataObject? Read()
    {
        try { return Clipboard.GetDataObject(); }
        catch (COMException) { return null; }
    }

    public void Write(IDataObject data)
    {
        try { Clipboard.SetDataObject(data, copy: true); }
        catch (COMException) { Log.Info("clipboard: could not be written"); }
    }

    public long Change => GetClipboardSequenceNumber();
}

// What the keyboard does on a board, while no card is being typed in, and
// the commands the keys and the menus share.
internal sealed partial class WhiteboardController
{
    /// <summary>The name a copy of things on a board goes under on the clipboard.</summary>
    public const string ClipboardFormat = "com.heracles.notes.board";

    /// <summary>How far down and right of its original a copy lands.</summary>
    public const double CopyOffset = 16;

    /// <summary>The clipboard that Copy, Cut and Paste use: the system's, unless a test says otherwise.</summary>
    public IBoardClipboard Clipboard { get; set; } = SystemBoardClipboard.Shared;

    /// <summary>
    /// How many times the same copy has been pasted, so that each lands
    /// further on than the last, and the clipboard it was counted for.
    /// </summary>
    private int pasteCount;
    private long pasteChange = -1;

    private static readonly Dictionary<Key, BoardTool> ToolKeys = new()
    {
        [Key.V] = BoardTool.Select, [Key.C] = BoardTool.Card, [Key.S] = BoardTool.Sticky,
        [Key.R] = BoardTool.Shape(BoardShape.Rectangle), [Key.O] = BoardTool.Shape(BoardShape.Ellipse),
        [Key.D] = BoardTool.Shape(BoardShape.Diamond), [Key.A] = BoardTool.Arrow, [Key.P] = BoardTool.Pen,
    };

    // Keys

    /// <summary>
    /// A key pressed with the canvas holding the keyboard. False when the
    /// key is not the board's, and goes on to whoever is next: the window,
    /// whose keys are the menus'.
    /// </summary>
    public bool KeyDown(Key key, ModifierKeys modifiers = ModifierKeys.None)
    {
        var plain = (modifiers & ~ModifierKeys.Shift) == ModifierKeys.None;
        var shift = (modifiers & ModifierKeys.Shift) != 0;
        switch (key)
        {
            case Key.Delete or Key.Back when plain:
                Perform(BoardCommand.Delete);
                return true;
            case Key.Left or Key.Right or Key.Down or Key.Up when plain:
            {
                if (!IsEditable || Selection.IsEmpty) return false;
                var step = shift ? 10.0 : 1.0;
                Nudge(key switch
                {
                    Key.Left => new Vector(-step, 0),
                    Key.Right => new Vector(step, 0),
                    Key.Down => new Vector(0, step),
                    _ => new Vector(0, -step),
                });
                return true;
            }
            case Key.Enter when modifiers == ModifierKeys.None:
                // Into the one card selected.
                if (!IsEditable || Selection.Count != 1 || Document.Item(Selection.First())?.Kind.IsCard != true) return false;
                BeginEditing(Selection.First());
                return true;
            case Key.Escape when modifiers == ModifierKeys.None:
                // Put the tool down, then let go of what is selected.
                if (Tool != BoardTool.Select) Tool = BoardTool.Select;
                else Select([]);
                return true;
        }
        if (modifiers == ModifierKeys.None)
        {
            // A bare letter is a tool, and a bracket puts things in front or behind.
            if (ToolKeys.TryGetValue(key, out var chosen))
            {
                Perform(BoardCommand.Tool(chosen));
                return true;
            }
            switch (key)
            {
                case Key.OemCloseBrackets:
                    Perform(BoardCommand.BringToFront);
                    return true;
                case Key.OemOpenBrackets:
                    Perform(BoardCommand.SendToBack);
                    return true;
            }
            return false;
        }
        // With Control, what the Mac's menus send down its chain of
        // responders. Here the board answers them itself while it has the
        // keyboard, before the window's own keys are asked.
        BoardCommand? command = (key, modifiers) switch
        {
            (Key.Z, ModifierKeys.Control) => BoardCommand.Undo,
            (Key.Y, ModifierKeys.Control) or (Key.Z, ModifierKeys.Control | ModifierKeys.Shift) => BoardCommand.Redo,
            (Key.A, ModifierKeys.Control) => BoardCommand.SelectAll,
            (Key.C, ModifierKeys.Control) => BoardCommand.Copy,
            (Key.X, ModifierKeys.Control) => BoardCommand.Cut,
            (Key.V, ModifierKeys.Control) => BoardCommand.Paste,
            (Key.D, ModifierKeys.Control) => BoardCommand.Duplicate,
            (Key.G, ModifierKeys.Control) => BoardCommand.Group,
            (Key.G, ModifierKeys.Control | ModifierKeys.Shift) => BoardCommand.Ungroup,
            _ => null,
        };
        if (command is not { } asked) return false;
        Perform(asked);
        return true;
    }

    /// <summary>
    /// Move what is selected by a little. Presses one after another are
    /// one step to undo.
    /// </summary>
    private void Nudge(Vector offset)
    {
        var moving = Selection;
        if (!isNudging)
        {
            BeginStep();
            isNudging = true;
        }
        // Not through Change, which would end the run of presses.
        SetWithinStep(Document.Move(moving, offset));
    }

    // Commands

    public bool CanPerform(BoardCommand command)
    {
        var hasSelection = !Selection.IsEmpty;
        switch (command.Kind)
        {
            case BoardCommand.Kinds.Copy:
                return hasSelection;
            case BoardCommand.Kinds.SelectAll:
                return Document.Items.Any(item => !item.Kind.IsUnknown);
            case BoardCommand.Kinds.ZoomIn or BoardCommand.Kinds.ZoomOut or BoardCommand.Kinds.ActualSize or BoardCommand.Kinds.ZoomToFit:
                return true;
            case BoardCommand.Kinds.ExportPdf or BoardCommand.Kinds.ExportPng:
                return Document.Bounds(Layout) is not null;
        }
        // Everything else changes the board.
        if (!IsEditable) return false;
        switch (command.Kind)
        {
            case BoardCommand.Kinds.Delete or BoardCommand.Kinds.Duplicate or BoardCommand.Kinds.Cut
                or BoardCommand.Kinds.BringToFront or BoardCommand.Kinds.SendToBack:
                return hasSelection;
            case BoardCommand.Kinds.Color:
                // A colour is also for what is made next, so one is chosen
                // with nothing selected. No colour is for a card that is there.
                return command.Chosen is not null || hasSelection;
            case BoardCommand.Kinds.Heads:
                return Document.Items.Any(item => Selection.Contains(item.Id) && item.Kind.IsArrow);
            case BoardCommand.Kinds.Group:
            {
                var groups = Document.Items.Where(item => Selection.Contains(item.Id)).Select(item => item.Group).Distinct().ToList();
                // More than one thing, and not one group already.
                return Selection.Count > 1 && !(groups.Count == 1 && groups[0] is not null);
            }
            case BoardCommand.Kinds.Ungroup:
                return Document.Items.Any(item => Selection.Contains(item.Id) && item.Group is not null);
            case BoardCommand.Kinds.Paste:
                return CanPaste(Clipboard.Read());
            case BoardCommand.Kinds.Tool:
                return true;
            case BoardCommand.Kinds.Undo:
                return CanUndo;
            case BoardCommand.Kinds.Redo:
                return CanRedo;
            default:
                return false;
        }
    }

    public void Perform(BoardCommand command)
    {
        if (!CanPerform(command)) return;
        switch (command.Kind)
        {
            case BoardCommand.Kinds.Delete:
            {
                var doomed = Selection;
                Change(board => board.Remove(doomed, Layout));
                break;
            }
            case BoardCommand.Kinds.SelectAll:
                Select(Document.Items.Where(item => !item.Kind.IsUnknown).Select(item => item.Id));
                break;
            case BoardCommand.Kinds.Duplicate:
                PasteCopy(Document.Copied(Selection, Layout), new Vector(CopyOffset, CopyOffset));
                break;
            case BoardCommand.Kinds.Copy:
                CopySelection();
                break;
            case BoardCommand.Kinds.Cut:
            {
                CopySelection();
                var doomed = Selection;
                Change(board => board.Remove(doomed, Layout));
                break;
            }
            case BoardCommand.Kinds.Paste:
                PasteFrom(Clipboard.Read());
                break;
            case BoardCommand.Kinds.Group:
            {
                var members = Selection;
                var name = NewId();
                Change(board => board.Group(members, name));
                Select(members);
                break;
            }
            case BoardCommand.Kinds.Ungroup:
            {
                var members = Selection;
                Change(board => board.Ungroup(members));
                break;
            }
            case BoardCommand.Kinds.BringToFront:
            {
                var moved = Selection;
                Change(board => board.BringToFront(moved));
                break;
            }
            case BoardCommand.Kinds.SendToBack:
            {
                var moved = Selection;
                Change(board => board.SendToBack(moved));
                break;
            }
            case BoardCommand.Kinds.Color:
            {
                var chosen = command.Chosen;
                var coloured = Selection;
                if (coloured.IsEmpty)
                {
                    // Nothing is selected: the colour is for what the tool
                    // in hand makes next, and nothing on the board is changed.
                    if (chosen is { } next)
                    {
                        if (Tool == BoardTool.Sticky) StickyColor = next;
                        else Color = next;
                        Changed?.Invoke();
                    }
                    return;
                }
                var kinds = Document.Items.Where(item => coloured.Contains(item.Id)).Select(item => item.Kind).ToList();
                // What is made next takes the colour too: stickies one, and
                // everything else another.
                if (chosen is { } colour)
                {
                    if (kinds.Any(kind => kind.IsCard)) StickyColor = colour;
                    if (kinds.Any(kind => !kind.IsCard)) Color = colour;
                }
                Change(board => board.SetColor(chosen, coloured));
                Changed?.Invoke();
                break;
            }
            case BoardCommand.Kinds.Heads:
            {
                var arrows = Selection;
                Change(board => board.SetHeads(command.Arrowheads, arrows));
                break;
            }
            case BoardCommand.Kinds.Tool:
                Tool = command.InHand;
                break;
            case BoardCommand.Kinds.Undo:
                Undo();
                break;
            case BoardCommand.Kinds.Redo:
                Redo();
                break;
            case BoardCommand.Kinds.ZoomIn:
                ZoomIn();
                break;
            case BoardCommand.Kinds.ZoomOut:
                ZoomOut();
                break;
            case BoardCommand.Kinds.ActualSize:
                ActualSize();
                break;
            case BoardCommand.Kinds.ZoomToFit:
                ZoomToFit();
                break;
            // Export: the app around the board asks where to, and writes the file.
        }
    }

    // Copy and paste

    private void CopySelection()
    {
        var copy = Document.Copied(Selection, Layout);
        if (copy.Items.IsEmpty) return;
        var data = new DataObject();
        data.SetData(ClipboardFormat, copy.Json);
        var cards = copy.Items.Select(item => item.Kind).OfType<BoardKind.Card>().ToList();
        // To anything else, a copy of cards is their words.
        var words = cards.Select(card => BoardDocument.PlainText(card.Blocks)).Where(text => text.Length > 0).ToList();
        if (words.Count > 0) data.SetData(DataFormats.UnicodeText, string.Join("\n\n", words).Replace("\n", "\r\n"));
        // And to a page, or to another card's text, the blocks they hold.
        var blocks = cards.SelectMany(card => card.Blocks).ToList();
        if (blocks.Count > 0) data.SetData(BlockEditorController.ClipboardFormat, BoardDocument.CardDocument(blocks));
        Clipboard.Write(data);
        // The first paste of this copy is the first.
        pasteCount = 0;
        pasteChange = Clipboard.Change;
    }

    private static bool Holds(IDataObject data, string format)
    {
        try { return data.GetDataPresent(format); }
        catch (COMException) { return false; }
    }

    /// <summary>
    /// Whether a clipboard holds anything a board takes: things copied from
    /// a board, or text or a picture from anywhere, which becomes a card.
    /// </summary>
    public bool CanPaste(IDataObject? data)
    {
        if (data is null) return false;
        string[] taken =
        [
            ClipboardFormat, BlockEditorController.ClipboardFormat, DataFormats.UnicodeText, DataFormats.Html, DataFormats.Rtf, "PNG",
            DataFormats.Bitmap,
        ];
        return taken.Any(format => Holds(data, format)) || BlockEditorController.ImageFiles(data).Count > 0;
    }

    /// <summary>Paste what a clipboard holds. For the keys and the menus it is the board's own clipboard.</summary>
    public void PasteFrom(IDataObject? data)
    {
        if (data is null || !IsEditable) return;
        if (BlockEditorController.Read<string>(data, ClipboardFormat) is not { } text)
        {
            PasteFromElsewhere(data);
            return;
        }
        if (BoardDocument.FromJson(text, NewId) is not { Items.IsEmpty: false } copy) return;
        if (pasteChange != Clipboard.Change)
        {
            pasteChange = Clipboard.Change;
            pasteCount = 0;
        }
        pasteCount++;
        // Beside what it was copied from when that is on this board, each
        // paste a little further on. On another board, in the middle of
        // what is in view.
        var isFromHere = copy.Items.Any(item => Document.Item(item.Id) is not null);
        var offset = new Vector(CopyOffset * pasteCount, CopyOffset * pasteCount);
        if (!isFromHere && copy.Bounds(new BoardLayout()) is { } bounds)
        {
            var visible = VisibleBoard;
            offset = new Vector(
                Math.Round(visible.X + visible.Width / 2 - (bounds.X + bounds.Width / 2)),
                Math.Round(visible.Y + visible.Height / 2 - (bounds.Y + bounds.Height / 2)));
        }
        PasteCopy(copy, offset);
    }

    private void PasteCopy(BoardDocument copy, Vector offset)
    {
        if (copy.Items.IsEmpty) return;
        ImmutableHashSet<string> pasted = [];
        Change(board =>
        {
            var (changed, ids) = board.Paste(copy, offset, NewId);
            pasted = ids;
            return changed;
        });
        Select(pasted);
    }
}
