using Heracles.Whiteboard;

namespace Heracles.Workspaces;

// Whiteboards in a window: which pane shows which, and what the menus ask
// of the one that is open. The Mac's Workspace+Whiteboard.swift, and the
// part of its WhiteboardExport.swift that is the window's.
internal sealed partial class Workspace
{
    private readonly Dictionary<string, WhiteboardController> boards = [];

    /// <summary>
    /// Where the reader was on each whiteboard this window has shown: the
    /// place and the zoom. Kept while the app runs, and not between runs.
    /// </summary>
    public Dictionary<string, BoardPlace> BoardPlaces { get; } = [];

    /// <summary>The board each pane is showing, for a pane that shows one.</summary>
    public IReadOnlyDictionary<string, WhiteboardController> Boards => boards;

    /// <summary>A pane shows a board.</summary>
    public void Register(WhiteboardController board, string leafId) => boards[leafId] = board;

    /// <summary>A pane no longer shows the board it did.</summary>
    public void Unregister(WhiteboardController board, string leafId)
    {
        if (boards.TryGetValue(leafId, out var held) && ReferenceEquals(held, board)) boards.Remove(leafId);
    }

    /// <summary>
    /// The whiteboard in the pane with the keyboard, when the note open in
    /// it is one. The menus are about this one.
    /// </summary>
    public WhiteboardController? FocusedBoard =>
        ActiveNote is { Kind: NoteKind.Whiteboard } && boards.TryGetValue(Tree.FocusedLeafId, out var board) ? board : null;

    public bool CanPerform(BoardCommand command) => FocusedBoard?.CanPerform(command) == true;

    /// <summary>Have the open whiteboard do something a menu asked for. Nothing, when none is open.</summary>
    public void Perform(BoardCommand command) => FocusedBoard?.Perform(command);

    /// <summary>
    /// Write the whiteboard in the pane with the keyboard to a file. False
    /// when that pane shows none, or the board has nothing on it.
    /// </summary>
    public bool ExportActiveWhiteboard(BoardExport kind, string destination)
    {
        if (FocusedBoard is not { } board) return false;
        if ((kind == BoardExport.Pdf ? board.PdfData() : board.PngData()) is not { } data) return false;
        return Model.Attempt(() => File.WriteAllBytes(destination, data));
    }
}
