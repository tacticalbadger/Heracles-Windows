using System.Collections.Immutable;
using Heracles.Editor;

namespace Heracles.Whiteboard;

// Typing in a card.
//
// A card is typed in with the editor every page has. While it is, its text
// takes the mouse and the keyboard, and everything typed goes into the
// document at once, so what is saved always has it. Typing is undone
// inside the card while the caret is there. When the caret leaves, all
// that was typed is one step of the board's.
internal sealed partial class WhiteboardController
{
    internal WhiteboardCardView? EditingCardView => EditingCard is { } id ? views.GetValueOrDefault(id) as WhiteboardCardView : null;

    /// <summary>
    /// Put the keyboard in a card's text: at the end of the block under a
    /// point of the board, or at the end of the card.
    /// </summary>
    public void BeginEditing(string cardId, Point? at = null)
    {
        if (!IsEditable || EditingCard == cardId || ViewOf(cardId) is not WhiteboardCardView card) return;
        EndEditingIfNeeded();
        Select([cardId]);
        EditingCard = cardId;
        editingBefore = Document;
        var editor = card.Editor;
        editor.IsEditable = true;
        // The card's text answers the mouse while it is the one typed in.
        card.IsHitTestVisible = true;
        // Escape ends the typing, once the slash menu has had it.
        editor.OnEscape = () =>
        {
            EndEditingIfNeeded();
            return true;
        };
        // With nothing of its own left to undo, the card hands on to the board.
        editor.OuterUndo = new OuterUndo(() => CanUndo, Undo, () => CanRedo, Redo);
        editor.FloatingHost = () => Surface.Floating;
        PlaceCaret(card, at);
        Changed?.Invoke();
    }

    /// <summary>
    /// Put the caret at the end of the block nearest a point of the board,
    /// or with no point at the end of the card.
    /// </summary>
    internal void PlaceCaret(WhiteboardCardView card, Point? at)
    {
        var editor = card.Editor;
        if (at is { } point)
        {
            // The card's page is at the card's own corner.
            var onPage = new Point(point.X - card.Frame.X, point.Y - card.Frame.Y);
            if (editor.Page.BlockViewAt(onPage, nearest: true)?.Block is { HasText: true } block)
            {
                editor.Select(EditorSelection.Caret(block.Id, block.Text.Length));
                return;
            }
        }
        editor.CaretAtEnd();
    }

    public void EndEditingIfNeeded()
    {
        if (EditingCard is not null) FinishEditing();
    }

    /// <summary>
    /// The typing in a card is over. The card stays selected, and the
    /// keyboard is the board's again.
    /// </summary>
    public void FinishEditing()
    {
        if (EditingCard is not { } id) return;
        CommitTyping();
        EditingCard = null;
        editingBefore = null;
        if (ViewOf(id) is WhiteboardCardView card)
        {
            var hadKeyboard = card.IsKeyboardFocusWithin;
            var editor = card.Editor;
            editor.CloseSlashMenu();
            editor.Select(EditorSelection.None);
            editor.IsEditable = false;
            editor.OnEscape = null;
            editor.OuterUndo = null;
            card.IsHitTestVisible = false;
            if (hadKeyboard) Surface.Focus();
        }
        Changed?.Invoke();
    }

    /// <summary>
    /// Make one step of what has been typed in the card since the typing
    /// began, or since the last time this was done. Before anything else is
    /// done to the board, so that undoing that leaves the typing.
    /// </summary>
    private void CommitTyping()
    {
        if (EditingCard is not { } id || editingBefore is not { } before) return;
        editingBefore = Document;
        // Only the card's own text counts. If the card is gone from either,
        // there is nothing typed to keep a step for.
        if (before.Item(id) is not { } was || Document.Item(id) is not { } now || was.Kind.Equals(now.Kind)) return;
        history.Record(before);
    }

    /// <summary>
    /// The board was put back to another state while a card is being typed
    /// in. The typing starts again from there, with its caret.
    /// </summary>
    private void TypingWasInterrupted()
    {
        if (EditingCard is not { } id) return;
        if (Document.Item(id) is null || ViewOf(id) is not WhiteboardCardView card)
        {
            FinishEditing();
            return;
        }
        editingBefore = Document;
        card.Editor.IsEditable = true;
        card.IsHitTestVisible = true;
        if (card.Editor.Selection is EditorSelection.Nothing) card.Editor.CaretAtEnd();
    }

    /// <summary>
    /// A card's text was changed in its editor. The document takes it at
    /// once, so that what is saved always has it.
    /// </summary>
    internal void CardTyped(string id, ImmutableArray<JsonValue> blocks)
    {
        if (Document.Item(id) is not { Kind: BoardKind.Card card } || card.Blocks.SequenceEqual(blocks)) return;
        Document = Document.SetBlocks(id, blocks);
        // Typing is a change: redoing an older step now would put a board
        // from before it in place of what was just typed.
        history.ForgetRedo();
        Host?.WhiteboardDidChange(this);
        Changed?.Invoke();
    }
}
