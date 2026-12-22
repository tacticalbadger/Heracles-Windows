using System.Collections.Immutable;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Heracles.Editor;

namespace Heracles.MindMap;

// A topic's note, open in a sheet under its topic.
//
// The sheet is to an open note what the title's text box is to typing. What
// is typed goes into the topic's note at every change, with no step of its
// own, so that what is saved always has it; when the sheet closes, all that
// was typed in that visit is one step. Like a panel, an open note is
// settled before anything else changes the map or begins a step: the doors
// every route passes through close it first. A topic just made and given
// nothing lives while its note is open, with its step kept open, and goes
// if the note is left empty, as it would at Escape.
internal sealed partial class MindMapController
{
    /// <summary>Between a topic and its note's sheet, on the screen.</summary>
    public const double NoteSheetGap = 6;

    /// <summary>The note open in its sheet, while one is.</summary>
    internal TopicNoteSheet? NoteSheet { get; private set; }

    /// <summary>The editor of the note that is open, while it has the keyboard: what the Edit and Format menus act on.</summary>
    public BlockEditorController? NoteEditor => NoteSheet is { IsKeyboardFocusWithin: true } sheet ? sheet.Editor : null;

    /// <summary>
    /// The map, and the note, as they were when the sheet opened or another
    /// window's map was last read in: what a step of the note goes back to.
    /// </summary>
    private MindMapDocument? noteBefore;
    private ImmutableArray<JsonValue> noteStart = [];

    /// <summary>
    /// What an input method is composing in the note was kept over another
    /// view's note once, and has not changed since: as for a title.
    /// </summary>
    private bool noteCompositionWasKept;

    /// <summary>
    /// A topic just made and still empty, kept with its step open while its
    /// note is: given a note, it stays; given nothing, it goes.
    /// </summary>
    private string? noteTopic;

    /// <summary>
    /// Whether the topic of the note open has gone out of sight is to be
    /// asked once the move or zoom in hand is over.
    /// </summary>
    private bool isNoteSightCheckDue;

    // Opening

    /// <summary>
    /// Open the note of a topic, closing any other first. A topic with no
    /// note on a map that cannot be changed has nothing to open. Holding is
    /// for a topic just made and given nothing, whose step is still open:
    /// it stays only if its note is given something.
    /// </summary>
    public void OpenNote(string id, bool holding = false)
    {
        if (NoteSheet?.TopicId == id) return;
        CloseNote();
        if (!Document.Topics.TryGetValue(id, out var topic) || (!IsEditable && topic.Note.IsEmpty) || !Layout.Frames.TryGetValue(id, out var frame))
        {
            if (holding) SettleHeldTopic(id);
            return;
        }
        if (holding) noteTopic = id;
        Select([id]);
        // In sight, or the first move would close it again.
        Viewport.Show(frame);

        var sheet = new TopicNoteSheet(id, this);
        var editor = sheet.Editor;
        editor.IsEditable = IsEditable;
        // Its clipboard and remembered emoji are the map's.
        editor.EmojiMemory = EmojiMemory;
        // Escape closes the sheet, once the editor's slash menu has had
        // it, and the map has the keyboard again with the topic selected.
        editor.OnEscape = () =>
        {
            CloseNote();
            if (Document.Topics.ContainsKey(id)) Select([id]);
            if (!Surface.IsKeyboardFocused) Surface.Focus();
            return true;
        };
        // With nothing of its own left to undo, the note hands on to the map.
        editor.OuterUndo = new OuterUndo(() => CanUndoNow, Undo, () => CanRedoNow, Redo);
        sheet.Show(topic.Note);

        NoteSheet = sheet;
        noteBefore = Document;
        noteStart = topic.Note;
        noteCompositionWasKept = false;
        // Under the menu opened with a slash, which is in front of everything.
        Panel.SetZIndex(sheet, 5);
        Surface.Floating.Children.Add(sheet);
        PlaceNoteSheet();
        CaretAtEnd(editor);
        // A click anywhere else closes the note: on the map, in the
        // sidebar, in another pane. That is seen by where the keyboard
        // comes to rest.
        sheet.IsKeyboardFocusWithinChanged += NoteKeyboardMoved;
        Changed?.Invoke();
    }

    /// <summary>
    /// Put the caret after the last of the note's text. Not the editor's
    /// own way to its end, which begins a new line to write on: the note
    /// would grow a line each time it was opened.
    /// </summary>
    private void CaretAtEnd(BlockEditorController editor)
    {
        if (!IsEditable) return;
        var stops = editor.Document.Stops.ToList();
        if (stops.LastOrDefault(stop => stop.HasText) is { } last) editor.Select(EditorSelection.Caret(last.Id, last.Text.Length));
        // A note of only a picture or a rule: that is selected, and nothing is added.
        else if (stops.Count > 0 && !(stops.Count == 1 && stops[^1].Kind == BlockKind.Paragraph)) editor.Select(EditorSelection.Blocks([stops[^1].Id]));
        else editor.FocusEnd();
    }

    // Closing

    /// <summary>
    /// Close the note that is open: what was typed in it since it opened is
    /// one step, and a topic just made that waited for it goes if the note
    /// is still empty. True when that topic was taken away. Called first by
    /// whatever is about to change the map, begin a step or take the
    /// keyboard elsewhere on it.
    /// </summary>
    public bool CloseNote() => FinishNote(writing: true);

    /// <summary>
    /// Close the note and write nothing: for a map about to be replaced, or
    /// a topic that has gone.
    /// </summary>
    public void DropNote() => FinishNote(writing: false);

    private bool FinishNote(bool writing)
    {
        if (NoteSheet is not { } sheet) return false;
        var id = sheet.TopicId;
        var before = noteBefore;
        var start = noteStart;
        var held = noteTopic == id;
        NoteSheet = null;
        noteBefore = null;
        noteStart = [];
        noteCompositionWasKept = false;
        noteTopic = null;
        sheet.IsKeyboardFocusWithinChanged -= NoteKeyboardMoved;
        var editor = sheet.Editor;
        // Whether the keyboard was in the note, or in what the editor
        // shows over the map, before anything is done: only then is it
        // given to the map. Wherever else it is, it stays.
        var hadKeyboard = IsNoteOwn(Keyboard.FocusedElement as DependencyObject, sheet);
        editor.CloseSlashMenu();
        // A link field or an emoji picker left open goes with its note.
        editor.ClosePanel();
        editor.OnEscape = null;
        editor.OuterUndo = null;
        // Nothing the editor says from now on is the map's.
        sheet.Controller = null;
        // The steps are settled before the keyboard is given back: taking
        // it can make the host read in another window's map.
        var removed = false;
        if (writing)
        {
            if (held) removed = SettleHeldTopic(id);
            else if (before is not null && Document.Topics.TryGetValue(id, out var topic) && !topic.Note.SequenceEqual(start)) RecordStep(before);
        }
        if (hadKeyboard && !Surface.IsKeyboardFocused) Surface.Focus();
        Surface.Floating.Children.Remove(sheet);
        Changed?.Invoke();
        return removed;
    }

    // The keyboard going elsewhere

    private void NoteKeyboardMoved(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (sender is not TopicNoteSheet sheet || (bool)e.NewValue) return;
        // Asked one turn later, against where the keyboard is then: the
        // editor swaps its own text boxes as blocks change, and nothing
        // holds the keyboard for an instant between them.
        sheet.Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
        {
            if (!ReferenceEquals(NoteSheet, sheet)) return;
            // The window going to the back moves no keyboard and closes
            // nothing, so another app, or a panel in a window of its own,
            // leaves the note open.
            if (Keyboard.FocusedElement is not DependencyObject focused || IsNoteOwn(focused, sheet)) return;
            CloseNote();
        });
    }

    /// <summary>
    /// The sheet and what is in it, and what the floating layer shows for
    /// it: the editor's slash menu and any field it puts there.
    /// </summary>
    private bool IsNoteOwn(DependencyObject? focused, TopicNoteSheet sheet)
    {
        for (var at = focused; at is not null; at = at is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(at) : LogicalTreeHelper.GetParent(at))
        {
            if (ReferenceEquals(at, sheet)) return true;
            // In the layer over the canvas, but not the layer itself.
            if (ReferenceEquals(at, Surface.Floating)) return !ReferenceEquals(focused, Surface.Floating);
            // A panel of the editor's is a window of its own.
            if (at is System.Windows.Controls.Primitives.Popup) return true;
        }
        return false;
    }

    // What is typed

    /// <summary>
    /// The note's editor changed: put what it holds in the map, with no
    /// step, and tell the host, as a title's keystroke does.
    /// </summary>
    internal void NoteTyped(string id, ImmutableArray<JsonValue> blocks)
    {
        if (NoteSheet?.TopicId != id || !IsEditable || Document.Topics.GetValueOrDefault(id) is not { } old || old.Note.SequenceEqual(blocks)) return;
        // What an input method is composing has changed, if it was that.
        noteCompositionWasKept = false;
        // A letter typed in a note is something done to the map: every
        // other view hands over first. Their map read in here finds this
        // letter on its way, and keeps it; it may also close the sheet,
        // when the note's topic has gone from theirs.
        OthersHandOver();
        if (NoteSheet?.TopicId != id || !Document.Topics.ContainsKey(id)) return;
        ChangeWithoutStep(map => map.Update([id], topic => topic with { Note = blocks }));
    }

    /// <summary>
    /// The note's editor took the keyboard: the map is about to be worked
    /// on, as when the canvas takes it.
    /// </summary>
    internal void NoteDidFocus()
    {
        OthersHandOver();
        Host?.MindMapDidFocus(this);
    }

    /// <summary>
    /// Undo has something to do while a note is open: the note's own
    /// typing; a topic just made with nothing, which closing takes away; a
    /// note changed since it opened, which closing makes a step; or a step
    /// of the map's.
    /// </summary>
    private bool NoteCanUndo
    {
        get
        {
            if (NoteSheet is not { } sheet) return false;
            if (sheet.Editor.CanUndo || CanUndo) return true;
            var id = sheet.TopicId;
            if (noteTopic == id) return Document.Topics.GetValueOrDefault(id) is { HasNothing: true };
            return noteBefore is not null && Document.Topics.TryGetValue(id, out var topic) && !topic.Note.SequenceEqual(noteStart);
        }
    }

    // Another window's map

    /// <summary>
    /// Whether the sheet holds something this view's own map does not yet
    /// hold: a keystroke on its way into the map. Asked before another
    /// view's map takes the place of this one's.
    /// </summary>
    private bool IsNoteOnItsWay =>
        NoteSheet is { Shown: { } held } sheet && Document.Topics.TryGetValue(sheet.TopicId, out var own) && !held.SequenceEqual(own.Note);

    /// <summary>
    /// Another view's map was read in while a note is open. A topic that
    /// has gone closes it, writing nothing. Otherwise it stays, and their
    /// note, which is the later one, is shown, by the rule a title being
    /// typed has: only a keystroke on its way, in the sheet and not yet in
    /// this view's map when theirs was read, is kept over it, and so, once,
    /// is what an input method is composing.
    /// </summary>
    private void NoteWasRefreshed(bool onItsWay)
    {
        if (NoteSheet is not { } sheet) return;
        var id = sheet.TopicId;
        // The steps were forgotten: a topic held for its note is no longer
        // the last step.
        noteTopic = null;
        if (!Document.Topics.TryGetValue(id, out var topic))
        {
            DropNote();
            return;
        }
        var theirs = topic.Note;
        noteBefore = Document;
        noteStart = theirs;
        var held = sheet.Shown ?? [];
        if (!held.SequenceEqual(theirs))
        {
            var composing = sheet.Editor.FocusedText?.IsComposing == true;
            if (IsEditable && (onItsWay || (composing && !noteCompositionWasKept)))
            {
                if (!onItsWay) noteCompositionWasKept = true;
                ChangeWithoutStep(map => map.Update([id], each => each with { Note = held }));
            }
            else
            {
                noteCompositionWasKept = false;
                var hadKeyboard = sheet.IsKeyboardFocusWithin;
                // Loading it forgets the editor's own undo, which would
                // undo to text that is no longer anyone's.
                sheet.Show(theirs);
                if (hadKeyboard) CaretAtEnd(sheet.Editor);
            }
        }
        // Folded away elsewhere: out of the map, and out of sight.
        if (!ReferenceEquals(NoteSheet, sheet)) return;
        if (!Layout.Frames.ContainsKey(id)) CloseNote();
        else if (!selection.Contains(id)) Select([id]);
    }

    // Where the sheet is

    /// <summary>
    /// Under its topic, or above it when it would pass the bottom of the
    /// pane, inside the pane from side to side, at its own size whatever
    /// the zoom. With room for it on neither side, it goes on the side with
    /// more and is cut to that room, scrolling inside, so that it never
    /// covers its topic or passes the edge of the pane.
    /// </summary>
    private void PlaceNoteSheet()
    {
        if (NoteSheet is not { } sheet || !Layout.Frames.TryGetValue(sheet.TopicId, out var frame)) return;
        var anchor = new Rect(Viewport.InPane(frame.TopLeft), Viewport.InPane(frame.BottomRight));
        var room = new Rect(Viewport.Screen);
        var below = room.Bottom - (anchor.Bottom + NoteSheetGap);
        var above = anchor.Top - NoteSheetGap - room.Top;
        var height = sheet.FittingHeight;
        var goesBelow = height <= below || (height > above && below >= above);
        height = Math.Max(Math.Min(height, goesBelow ? below : above), TopicNoteSheet.Shortest);
        var x = Math.Min(Math.Max(anchor.Left, room.Left + 8), Math.Max(room.Right - TopicNoteSheet.SheetWidth - 8, room.Left));
        var y = goesBelow ? anchor.Bottom + NoteSheetGap : anchor.Top - NoteSheetGap - height;
        sheet.Height = Math.Round(height);
        Canvas.SetLeft(sheet, Math.Round(x));
        Canvas.SetTop(sheet, Math.Round(y));
    }

    /// <summary>The note's text grew or shrank.</summary>
    internal void NoteSheetHeightChanged() => PlaceNoteSheet();

    /// <summary>
    /// What is in view moved: the sheet goes with its topic, and closes
    /// when the topic has gone out of sight. That is asked once the move in
    /// hand is over: a zoom passes through places on its way where the
    /// topic is not in view, and a layout can move the view in the middle
    /// of its work.
    /// </summary>
    private void NoteFollowsScroll()
    {
        if (NoteSheet is null) return;
        PlaceNoteSheet();
        if (isNoteSightCheckDue || IsNoteTopicInSight) return;
        isNoteSightCheckDue = true;
        Surface.Dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
        {
            isNoteSightCheckDue = false;
            CloseNoteIfOutOfSight();
        });
    }

    /// <summary>
    /// Close the note open if its topic cannot be seen, or is not on the
    /// map as it is shown.
    /// </summary>
    internal void CloseNoteIfOutOfSight()
    {
        if (NoteSheet is not null && !IsNoteTopicInSight) CloseNote();
    }

    private bool IsNoteTopicInSight =>
        NoteSheet?.TopicId is { } id && Layout.Frames.TryGetValue(id, out var frame) && frame.Meets(VisibleMap);

    /// <summary>
    /// Whether a command leaves an open note open: the zooms, which only
    /// change the view; Undo and Redo, which undo the note's own typing
    /// first; and Note for the topic whose note it is, which does nothing.
    /// </summary>
    private bool KeepsNoteOpen(MapCommand command)
    {
        if (NoteSheet is not { } sheet) return true;
        return command.Kind switch
        {
            MapCommandKind.ZoomIn or MapCommandKind.ZoomOut or MapCommandKind.ActualSize or MapCommandKind.ZoomToFit or MapCommandKind.Undo
                or MapCommandKind.Redo => true,
            MapCommandKind.Note => SelectedTopic == sheet.TopicId,
            _ => false,
        };
    }
}
