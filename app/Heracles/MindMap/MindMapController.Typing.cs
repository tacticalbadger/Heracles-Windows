using System.Collections.Immutable;
using System.Globalization;
using System.Windows.Input;
using System.Windows.Media;
using Heracles.Editor;
using Heracles.Whiteboard;

namespace Heracles.MindMap;

// Typing a title.
//
// The canvas draws every title itself. The one with the caret is typed in
// the map's one text box, which is put over the title, in its type, and
// moved and grown as the map is laid out round it. What is typed goes into
// the map at every keystroke, with no step of its own, so that what is
// saved always has it; when the typing ends it becomes one step, and a
// topic just made and the first title typed into it are one step together.
// While the caret is in a title, Undo undoes the typing there first.
//
// The Mac reads the marks back from its text view. Here the map's title is
// the truth, as a block's text is in the editor: what the box holds is
// compared with it, what was typed is put into it with the marks the caret
// carries, and the box is given it again when the two have come to differ.
// So the title's own steps to undo are kept here, and not by the box.
internal sealed partial class MindMapController
{
    /// <summary>The room a relationship's words are typed in, centred on its curve.</summary>
    public const double RelationTitleWidth = 160;

    /// <summary>The topic, boundary or relationship whose title has the caret.</summary>
    public string? Typing { get; private set; }

    /// <summary>The one text box a title is typed in, moved to the title with the caret.</summary>
    internal BlockTextBox TextBox { get; } = new();

    /// <summary>The topic with the caret was made for it, by a key or a command.</summary>
    private bool typingIsNew;

    /// <summary>
    /// The step that made the new topic is the one a step was begun for,
    /// and is still the last step: the topic and its first title are one.
    /// </summary>
    private bool typingOwnsStep;

    /// <summary>
    /// The map, and the title, as they were when the caret arrived or the
    /// typing was last made a step: what a step of the typing goes back to.
    /// </summary>
    private MindMapDocument? typingBefore;
    private ImmutableArray<JsonValue> typingStart = [];

    /// <summary>
    /// Where along its curve the words of the relationship with the caret
    /// are typed: the place they had when the caret arrived, kept until it
    /// leaves, so that the text box does not jump from under the caret as
    /// the words grow.
    /// </summary>
    private double? typingWordsPlace;

    /// <summary>
    /// The caret was put in a fresh map's centre before the map was in a
    /// window, and takes the keyboard when it is.
    /// </summary>
    private bool caretWaitsForWindow;

    /// <summary>
    /// What an input method is composing in the title was kept over another
    /// view's title once, and has not changed since: left as it is, it
    /// gives way to the next, so that two compositions at rest in two views
    /// cannot write over each other for ever.
    /// </summary>
    private bool compositionWasKept;

    /// <summary>
    /// The typing is being ended because its title no longer shows, which
    /// can lay the map out again: it is not ended twice.
    /// </summary>
    private bool isEndingUnseenTyping;

    /// <summary>
    /// A keystroke's title is being put in the map: the text box holds it
    /// already, and is not styled again.
    /// </summary>
    private bool isSyncingTitle;

    /// <summary>The centre has been given a title once, and the host told so.</summary>
    private bool centreWasTitled;

    /// <summary>The text box gave the keyboard to something else, which keeps it.</summary>
    private bool isLosingKeyboard;

    /// <summary>More than none while the box is given its text by the map, which is no typing.</summary>
    private int boxCallbacksOff;

    /// <summary>The marks what is typed next will carry, and the place they were chosen at, if they were chosen.</summary>
    private TextStyle typingStyle = TextStyle.Plain;
    private (int Offset, TextStyle Style)? chosenStyle;

    /// <summary>
    /// The title's own steps: the title as it was before each run of
    /// typing, with where the caret was. Emptied each time the caret
    /// arrives.
    /// </summary>
    private readonly List<(RichText Text, int Caret)> titleUndo = [];
    private readonly List<(RichText Text, int Caret)> titleRedo = [];
    private long titleStepAt;

    private void SetUpTyping()
    {
        TextBox.Visibility = Visibility.Collapsed;
        TextBox.Id("MapTitle").Named("Title");
        Surface.TextLayer.Children.Add(TextBox);
        TextBox.TextChanged += (_, _) =>
        {
            if (boxCallbacksOff == 0) TitleDidChange();
        };
        TextBox.SelectionChanged += (_, _) =>
        {
            if (boxCallbacksOff > 0) return;
            UpdateTypingStyle();
            // The caret leaving the run after the slash closes the menu.
            UpdateMenuInTitle();
        };
        TextBox.KeyHandler = TitleKey;
        TextBox.PasteRequested = PasteIntoTitle;
        TextBox.GotKeyboardFocus += (_, _) => TitleDidFocus();
        TextBox.LostKeyboardFocus += (_, e) =>
        {
            // The window going to the back takes the keyboard without
            // giving it to anything: the caret is still the title's.
            if (e.NewFocus is null) return;
            TextBoxLostKeyboard();
        };
    }

    private void WithoutBoxCallbacks(Action work)
    {
        boxCallbacksOff++;
        try
        {
            work();
        }
        finally
        {
            boxCallbacksOff--;
        }
    }

    // The caret arriving

    /// <summary>
    /// Put the caret in the title of a topic, a boundary or a relationship:
    /// at the end of it, or at the place nearest a point of the map. With
    /// text, that is typed in place of the whole title. A new topic is one
    /// just made in a step begun for it.
    /// </summary>
    public void BeginTyping(string id, string? replacingWith = null, Point? at = null, bool isNew = false)
    {
        if (!IsEditable || TitleRect(id) is null) return;
        // The keys are the title's now: a menu opened with no caret is
        // not, and a note or a panel open is settled before the caret goes
        // anywhere.
        CloseMenu();
        CloseNote();
        SettlePanel();
        if (Typing != id)
        {
            EndTyping();
            // Ending one typing can take an empty topic away and change
            // the map: the title must still be there to type in.
            if (TitleRect(id) is null) return;
            Select([id]);
            typingWordsPlace = RelationWordsPlace(id);
            Typing = id;
            typingIsNew = isNew && Document.Topics.ContainsKey(id);
            typingOwnsStep = typingIsNew;
            typingStart = TitleOf(id) ?? [];
            typingBefore = typingOwnsStep ? null : Document;
            compositionWasKept = false;
            titleUndo.Clear();
            titleRedo.Clear();
            chosenStyle = null;
            TextBox.Visibility = Visibility.Visible;
            ShowTitle(id);
            Surface.InvalidateMap();
            Changed?.Invoke();
        }
        if (Surface.IsLoaded) TextBox.Focus();
        var length = TextBox.Length;
        if (at is { } point)
        {
            // Asked once the box has been laid out where its title is.
            TextBox.UpdateLayout();
            var caret = Math.Clamp(TextBox.OffsetAt(Surface.TextLayer.TranslatePoint(point, TextBox)), 0, length);
            WithoutBoxCallbacks(() => TextBox.Select(caret, caret));
        }
        else
        {
            WithoutBoxCallbacks(() => TextBox.Select(length, length));
        }
        UpdateTypingStyle();
        if (replacingWith is { } text) TypeInTitle(text, 0, length);
    }

    /// <summary>The title of a topic, a boundary or a relationship. Null for none of them.</summary>
    public ImmutableArray<JsonValue>? TitleOf(string id)
    {
        if (Document.Topics.TryGetValue(id, out var topic)) return topic.Title;
        if (Document.Boundaries.FirstOrDefault(boundary => boundary.Id == id) is { } boundary) return boundary.Title;
        return Document.Relations.FirstOrDefault(relation => relation.Id == id)?.Title;
    }

    /// <summary>The size of a relationship's words as the canvas draws them; null for none.</summary>
    public Size? RelationWordsSize(MapRelation relation)
    {
        var words = MindMapDocument.PlainText(relation.Title);
        if (words.Length == 0) return null;
        return new Size(TopicMeasurer.WidthOf(words, MapDrawing.WordsFont), MapLook.LineHeight(MapDrawing.WordsFont));
    }

    /// <summary>
    /// Where along its curve a relationship's words go, for the size they
    /// have now. Null for anything else, or a relationship that does not
    /// show.
    /// </summary>
    public double? RelationWordsPlace(string id)
    {
        if (Layout.IsOutline || Document.Relations.FirstOrDefault(each => each.Id == id) is not { } relation
            || Layout.CurveOf(relation) is not { } curve)
        {
            return null;
        }
        if (Layout.Words.TryGetValue(id, out var kept)) return kept.Place;
        // No words yet: where a line of them would go.
        return Layout.WordsFraction(curve, RelationWordsSize(relation) ?? new Size(0, MapLook.LineHeight(MapDrawing.WordsFont)));
    }

    /// <summary>
    /// Where a title is typed, in the map's own measure: over a topic's
    /// text, over a boundary's title strip, or across a relationship's
    /// curve where its words go, the place they had when the caret arrived.
    /// Null for one that does not show.
    /// </summary>
    public Rect? TitleRect(string id)
    {
        if (Layout.Frames.TryGetValue(id, out var frame) && BoxOf(id) is { } box) return box.Text.Moved(frame.Left, frame.Top);
        if (Layout.IsOutline) return null;
        if (Layout.Boundaries.TryGetValue(id, out var rect))
        {
            var padding = MapMetrics.Standard.BoundaryPadding;
            var space = MapMetrics.Standard.BoundaryTitleSpace;
            var tall = MapLook.LineHeight(MapDrawing.BoundaryTitleFont);
            // With no title the strip is not there yet: the title is typed
            // where it will be.
            if (!Layout.TitledBoundaries.Contains(id)) return new Rect(rect.Left + padding, rect.Top, Math.Max(rect.Width - 2 * padding, 1), space);
            return new Rect(rect.Left + padding, rect.Top + (space + padding - tall) / 2, Math.Max(rect.Width - 2 * padding, 1), tall);
        }
        if (Document.Relations.FirstOrDefault(each => each.Id == id) is not { } relation || Layout.CurveOf(relation) is not { } curve) return null;
        var place = (Typing == id ? typingWordsPlace : null) ?? RelationWordsPlace(id) ?? 0.5;
        var middle = curve.PointAt(place);
        var height = MapLook.LineHeight(MapDrawing.WordsFont);
        return new Rect(middle.X - RelationTitleWidth / 2, middle.Y - height / 2, RelationTitleWidth, height);
    }

    /// <summary>
    /// The type and colour a title is typed in: its level's, in the colour
    /// the canvas draws it in.
    /// </summary>
    private (EditorFont Font, Color Colour) TitleStyle(string id)
    {
        if (!Document.Topics.ContainsKey(id))
        {
            var isBoundary = Document.Boundaries.Any(boundary => boundary.Id == id);
            return (isBoundary ? MapDrawing.BoundaryTitleFont : MapDrawing.WordsFont, Colours.Secondary);
        }
        var look = MapLook.Named(Document.Look);
        var level = TopicMeasurer.LevelOf(id, Document, Layout.IsOutline);
        var style = look.StyleFor(level);
        var colour = look.UsesColor ? Colours.Of(Document.ColorOf(id) ?? BoardColor.Gray) : Colours.Label;
        return (style.Font, MapDrawing.FillOf(style, level, look, colour, Colours).Ink ?? Colours.Label);
    }

    /// <summary>The title with the caret, as the map holds it.</summary>
    private RichText TitleText(string id) => RichText.FromInline(TitleOf(id) ?? []);

    /// <summary>Put a title in the text box, in its type and colour, and the text box over it.</summary>
    private void ShowTitle(string id, int? caret = null)
    {
        var style = TitleStyle(id);
        var text = TitleText(id);
        var ink = MapColours.Brush(style.Colour);
        WithoutBoxCallbacks(() =>
        {
            var (start, end) = TextBox.SelectedRange;
            TextBox.Show(text, style.Font, MapLook.LineHeight(style.Font));
            TextBox.Foreground = ink;
            TextBox.CaretBrush = ink;
            TextBox.Document.Foreground = ink;
            var length = text.Length;
            if (caret is { } place) TextBox.Select(Math.Min(place, length), Math.Min(place, length));
            else TextBox.Select(Math.Min(start, length), Math.Min(end, length));
        });
        PlaceTextBox(restyling: false);
    }

    /// <summary>
    /// Move the text box to where the title with the caret now is, the size
    /// it was measured at. Restyling puts the title in again in its type
    /// and colour, after a change that did not come from typing it.
    /// </summary>
    internal void PlaceTextBox(bool restyling)
    {
        if (Typing is not { } id || TitleRect(id) is not { } rect) return;
        if (restyling && !TextBox.IsComposing) ShowTitle(id);
        // Wrapped at the width it was measured at, so that it breaks where
        // the canvas would draw it break; a little wider, for the caret.
        Surface.PlaceTextBox(rect);
    }

    /// <summary>
    /// What is typed next is in the title's type, with the marks of what is
    /// before the caret.
    /// </summary>
    private void UpdateTypingStyle()
    {
        if (Typing is not { } id || TextBox.IsComposing) return;
        var (start, end) = TextBox.SelectedRange;
        if (chosenStyle is { } chosen && start == end && start == chosen.Offset)
        {
            typingStyle = chosen.Style;
            return;
        }
        chosenStyle = null;
        var text = TitleText(id);
        if (start == end)
        {
            typingStyle = text.StyleBefore(start);
        }
        else
        {
            var spans = text.Subtext(start, start + 1).Spans;
            typingStyle = spans.Count > 0 && spans[0].Atom is null ? spans[0].Style : TextStyle.Plain;
        }
    }

    // The caret leaving

    /// <summary>
    /// The typing is over: what was typed is kept, the keyboard is the
    /// canvas's again, and the topic stays selected. A topic just made and
    /// left empty is taken away, with the step that made it.
    /// </summary>
    public void EndTyping() => FinishTyping(removingEmptyNew: true);

    /// <summary>True when a topic just made and left empty was taken away.</summary>
    public bool FinishTyping(bool removingEmptyNew)
    {
        if (Typing is not { } id) return false;
        var ending = TitleOf(id) ?? [];
        var wasNew = typingIsNew;
        var ownsStep = typingOwnsStep;
        var before = typingBefore;
        var start = typingStart;
        // The topic before it, worked out while it is still laid out; for
        // one that does not show, its nearest ancestor that does.
        string? previous;
        var at = Layout.Order.IndexOf(id);
        if (at >= 0) previous = at > 0 ? Layout.Order[at - 1] : Document.Topics.GetValueOrDefault(id)?.Parent;
        else previous = Document.AncestorsOf(id).FirstOrDefault(Layout.Frames.ContainsKey);
        // The steps are settled before the keyboard is given back: taking
        // it can make the host read in another window's map.
        var removing = wasNew && removingEmptyNew && Document.Topics.GetValueOrDefault(id) is { HasNothing: true } && IsEditable;
        if (removing)
        {
            // Undo afterwards must not bring the empty topic back.
            if (!RevertStep()) ChangeWithinStep(map => map.Remove([id]));
        }
        else if (ownsStep)
        {
            EndStep();
        }
        else if (before is not null && !ending.SequenceEqual(start))
        {
            RecordStep(before);
        }
        StopTyping();
        if (removing)
        {
            Select(previous is null ? [] : [previous]);
            return true;
        }
        Select([id]);
        if (id == Document.RootId && start.IsEmpty && !ending.IsEmpty && !centreWasTitled)
        {
            centreWasTitled = true;
            Host?.MindMapCentreWasFirstTitled(this, MindMapDocument.PlainText(ending));
        }
        return false;
    }

    /// <summary>
    /// The document to store. A topic just made that still has nothing is
    /// left out, whether the caret rests in it or its panel or its note is
    /// open: ending either would take it away, and a save made meanwhile
    /// must not keep what the map will not.
    /// </summary>
    public string JsonToSave
    {
        get
        {
            var unsettled = (Typing is not null && typingIsNew ? Typing : null) ?? panelTopic ?? noteTopic;
            if (unsettled is not { } id || Document.Topics.GetValueOrDefault(id) is not { HasNothing: true }) return Json;
            return Document.With(kept =>
            {
                // A parent just made over a topic leaves that topic where it was.
                if (kept.ChildOrder.ContainsKey(id)) kept.RemoveKeepingChildren([id]);
                else kept.Remove([id]);
            }).Json;
        }
    }

    /// <summary>
    /// Take the caret away and change nothing in the map: for a map about
    /// to be replaced, or a title that has gone.
    /// </summary>
    public void StopTyping()
    {
        if (Typing is null) return;
        Typing = null;
        typingWordsPlace = null;
        typingIsNew = false;
        typingOwnsStep = false;
        typingBefore = null;
        compositionWasKept = false;
        titleUndo.Clear();
        titleRedo.Clear();
        chosenStyle = null;
        // The menu in the title goes with the caret.
        CloseMenu();
        // Given back before the box is hidden, which would leave the
        // window with no one to type to. Only taken from the text box: the
        // keyboard somewhere else stays there.
        if (!isLosingKeyboard && TextBox.IsKeyboardFocusWithin) Surface.Focus();
        TextBox.Visibility = Visibility.Collapsed;
        Surface.InvalidateMap();
        Changed?.Invoke();
    }

    /// <summary>
    /// Make one step of what has been typed since the caret arrived, or
    /// since the last time this was done: before anything else is done to
    /// the map, so that undoing that leaves the typing.
    /// </summary>
    public void CommitTyping()
    {
        if (Typing is not { } id) return;
        var now = TitleOf(id) ?? [];
        if (typingOwnsStep) EndStep();
        else if (typingBefore is { } before && !now.SequenceEqual(typingStart)) RecordStep(before);
        typingOwnsStep = false;
        typingBefore = Document;
        typingStart = now;
    }

    /// <summary>
    /// A title as it is stored: written as the map writes it and read back
    /// as the map reads it. A document from elsewhere holds what is not
    /// written back as it came: marks come back in one order, runs of one
    /// style as one run, and an empty run not at all. Two texts that differ
    /// only in such things are the same title, and are only ever compared
    /// here.
    /// </summary>
    private static RichText AsStored(RichText text) => RichText.FromInline(text.InlineJson);

    /// <summary>
    /// Whether the text box holds the words the map now holds for a title:
    /// what it shows is the title, with nothing typed that has not gone in.
    /// </summary>
    public bool TextBoxHoldsTitle(string id) =>
        TitleOf(id) is { } title && EditorTheme.Clean(TextBox.Text) == RichText.FromInline(title).String;

    /// <summary>
    /// Whether the text box holds something this view's own map does not
    /// yet hold: a keystroke on its way into the map. Asked before another
    /// view's map takes the place of this one's.
    /// </summary>
    public bool IsTitleOnItsWay => Typing is { } id && TitleOf(id) is not null && !TextBoxHoldsTitle(id);

    /// <summary>
    /// Another view's map was read in while a title has the caret. A title
    /// that has gone ends the typing, and nothing is written. Otherwise the
    /// caret stays, and their title, which is the later one, is shown: a
    /// view reads another's map only when it has nothing unsaved, so
    /// whatever was typed here before is in theirs already or was changed
    /// there since. Only a keystroke on its way, in the text and not yet in
    /// this view's map when theirs was read, is kept over it; and so, once,
    /// is what an input method is composing, which is not to be broken
    /// into. A topic carried is one just made here that was made again in
    /// their map: its step was begun again, and is the typing's own.
    /// </summary>
    private void TypingWasRefreshed(bool onItsWay, bool carried)
    {
        if (Typing is not { } id || TitleOf(id) is not { } theirs)
        {
            StopTyping();
            Relayout();
            return;
        }
        typingOwnsStep = carried;
        typingBefore = carried ? null : Document;
        typingStart = theirs;
        var composing = TextBox.IsComposing;
        // The same title as theirs: nothing to choose.
        if (TextBoxHoldsTitle(id))
        {
            Relayout();
        }
        else if (onItsWay || (composing && !compositionWasKept))
        {
            // Kept once: a composition left as it is gives way to the next
            // title read in, so that two at rest in two views do not write
            // over each other for ever. A keystroke is its own reason.
            if (!onItsWay) compositionWasKept = true;
            var held = HeldText(id, RichText.FromInline(theirs));
            isSyncingTitle = true;
            ChangeWithoutStep(map => map.SetTitle(id, held.InlineJson));
            isSyncingTitle = false;
            if ((TitleOf(id) ?? []).SequenceEqual(theirs)) Relayout();
        }
        else
        {
            compositionWasKept = false;
            Relayout();
            // Their title is put in the text box, with the caret where it
            // was, or at the end if that is past it.
            if (Typing == id) ShowTitle(id);
            // The title's own undo would undo to text that is no longer anyone's.
            titleUndo.Clear();
            titleRedo.Clear();
        }
        // The layout ends the typing of a title that no longer shows.
        if (Typing == id && !selection.Contains(id)) Select([id]);
    }

    /// <summary>
    /// What the text box holds, with marks: a title as the map has it, with
    /// what the box holds in place of what differs, in the marks the caret
    /// carries.
    /// </summary>
    private RichText HeldText(string id, RichText title)
    {
        var old = title.String;
        var now = EditorTheme.Clean(TextBox.Text);
        if (now == old) return title;
        var (start, end, inserted) = BlockEditorController.Diff(old, now, TextBox.SelectedRange.End);
        return title.Replace(start, end, new RichText(inserted, typingStyle));
    }

    /// <summary>
    /// The title with the caret no longer shows: another view's map folded
    /// its topic away, or the outline, which draws no boundary and no
    /// relationship, was put in the map's place. The typing ends, keeping
    /// what was typed, as Escape ends it; a topic that does not show gives
    /// its place in the selection to its nearest ancestor that does. Asked
    /// at the end of every layout.
    /// </summary>
    private void EndTypingOutOfSight()
    {
        if (Typing is not { } id || isEndingUnseenTyping || TitleRect(id) is not null) return;
        isEndingUnseenTyping = true;
        try
        {
            EndTyping();
        }
        finally
        {
            isEndingUnseenTyping = false;
        }
    }

    // Every change in the text

    private static bool IsOneCharacter(string text) => text.Length > 0 && new StringInfo(text).LengthInTextElements == 1;

    /// <summary>The title is about to change by typing: keep it as it is, as a step of its own. A run of typing is one step.</summary>
    private void KeepTitleStep(RichText text, int caret, bool always = false)
    {
        var now = Environment.TickCount64;
        if (always || titleUndo.Count == 0 || now - titleStepAt > 1500) titleUndo.Add((text, caret));
        titleStepAt = always ? 0 : now;
        titleRedo.Clear();
    }

    /// <summary>The text box changed by the keyboard: put what it holds in the map.</summary>
    private void TitleDidChange()
    {
        if (Typing is null) return;
        // What an input method is composing has changed, if it was that.
        compositionWasKept = false;
        // A letter typed is something done to the map: every other view
        // hands over first. Their map read in here finds this letter on
        // its way, and keeps it.
        OthersHandOver();
        if (Typing is not { } id) return;
        var old = TitleText(id);
        var now = EditorTheme.Clean(TextBox.Text);
        if (now == old.String) return;
        if (!IsEditable)
        {
            // A box that may not be changed was changed all the same.
            ShowTitle(id);
            return;
        }
        var (start, end, inserted) = BlockEditorController.Diff(old.String, now, TextBox.SelectedRange.End);
        var typed = start == end && IsOneCharacter(inserted) ? inserted : null;
        KeepTitleStep(old, start);
        SetTypedTitle(id, old.Replace(start, end, new RichText(inserted, typingStyle)), typed);
    }

    /// <summary>
    /// Type text into the title as the keyboard would, by way of the map:
    /// for what the text box must not be left to do itself, such as a line
    /// break, which it would make a new paragraph of.
    /// </summary>
    private void TypeInTitle(string text, int start, int end)
    {
        if (Typing is not { } id || !IsEditable) return;
        OthersHandOver();
        if (Typing != id) return;
        var old = TitleText(id);
        start = Math.Clamp(start, 0, old.Length);
        end = Math.Clamp(end, start, old.Length);
        KeepTitleStep(old, start);
        var caret = start + text.Length;
        SetTypedTitle(id, old.Replace(start, end, new RichText(text, typingStyle)), start == end && IsOneCharacter(text) ? text : null, caret);
    }

    /// <summary>
    /// Put a title that typing made in the map, with no step of the map's,
    /// after the rules that make marks, a checkbox and links as they are
    /// typed. <paramref name="caret"/> is where the caret goes when the box
    /// is given the text again; null leaves it where the box has it.
    /// </summary>
    private void SetTypedTitle(string id, RichText text, string? typed, int? caret = null)
    {
        TextMark? closed = null;
        var checkbox = false;
        // While an input method is composing, the text is not final.
        var (selectedStart, selectedEnd) = TextBox.SelectedRange;
        var at = caret ?? selectedEnd;
        if (!TextBox.IsComposing && typed is not null && (caret is not null || selectedStart == selectedEnd))
        {
            if (typed is "*" or "_" or "`" or "~" && text.ApplyingInlineShortcut(at) is { } result)
            {
                KeepTitleStep(text, at, always: true);
                text = result.Text;
                caret = result.Caret;
                closed = result.Mark;
            }
            else if (typed == " " && Document.Topics.GetValueOrDefault(id) is { Check: null } && text.String is "[] " or "[ ] ")
            {
                // A checkbox, typed at the start of a title with nothing
                // else in it yet. A topic with one already keeps the words.
                text = new RichText();
                caret = 0;
                checkbox = true;
            }
            else if (typed == " " && text.Autolinked(at) is { } linked)
            {
                KeepTitleStep(text, at, always: true);
                text = linked;
                caret = at;
            }
        }

        // The text box's top left stays where it is in the pane while the
        // map is laid out again round it.
        var anchor = Surface.TextBoxOrigin;
        var screen = Viewport.InPane(anchor);

        var inline = text.InlineJson;
        isSyncingTitle = true;
        ChangeWithoutStep(map =>
        {
            map.SetTitle(id, inline);
            if (checkbox && map.Topics.GetValueOrDefault(id) is { Check: null }) map.Update([id], topic => topic with { Check = MapCheck.Todo });
        });
        isSyncingTitle = false;
        if (Typing != id) return;

        // The box is given the title again when a rule changed it, and
        // when typing left it showing other marks than the map has: text
        // typed where two runs meet goes into the later one.
        var stored = TitleText(id);
        if (caret is not null || (!TextBox.IsComposing && AsStored(TextBox.Read()) != AsStored(stored))) ShowTitle(id, caret);
        if (closed is { } mark)
        {
            // The closing mark ended it: what is typed next does not carry
            // on in it.
            var place = TextBox.SelectedRange.End;
            chosenStyle = (place, stored.StyleBefore(place).With(mark, false));
        }
        UpdateTypingStyle();
        PlaceTextBox(restyling: false);
        if (Surface.TextBoxOrigin != anchor) Viewport.Keep(Surface.TextBoxOrigin, screen);
        // The menu opened with a slash: opened by the slash just typed,
        // and narrowed, moved or closed by every other change.
        if (typed == "/" && closed is null && !checkbox && !TextBox.IsComposing) OpenMenuInTitle();
        UpdateMenuInTitle();
    }

    /// <summary>What is pasted with the caret in a title is text in the title, on one line.</summary>
    private void PasteIntoTitle()
    {
        if (Typing is null || !IsEditable) return;
        string? text = null;
        try
        {
            if (Clipboard.Read() is { } data && data.GetDataPresent(DataFormats.UnicodeText)) text = data.GetData(DataFormats.UnicodeText) as string;
        }
        catch (System.Runtime.InteropServices.COMException)
        {
            // The clipboard is someone else's just now.
        }
        if (string.IsNullOrEmpty(text)) return;
        var words = EditorTheme.Clean(text).Trim('\n');
        var (start, end) = TextBox.SelectedRange;
        TypeInTitle(words, start, end);
    }

    /// <summary>
    /// Turn a mark on or off for the selected words, or for what is typed
    /// next when nothing is selected.
    /// </summary>
    public void ToggleInTitle(TextMark mark)
    {
        if (Typing is not { } id || !IsEditable || TextBox.IsComposing) return;
        var (start, end) = TextBox.SelectedRange;
        if (start == end)
        {
            var style = typingStyle;
            if (mark == TextMark.Code) style = style.Code ? new TextStyle(Other: style.Other) : new TextStyle(Code: true, Other: style.Other);
            else if (!style.Code) style = style.With(mark, !style.Has(mark));
            chosenStyle = (start, style);
            typingStyle = style;
            return;
        }
        OthersHandOver();
        if (Typing != id) return;
        var text = TitleText(id);
        KeepTitleStep(text, start, always: true);
        var marked = text.Set(mark, !text.Has(mark, start, end), start, end);
        isSyncingTitle = true;
        ChangeWithoutStep(map => map.SetTitle(id, marked.InlineJson));
        isSyncingTitle = false;
        if (Typing != id) return;
        ShowTitle(id);
        WithoutBoxCallbacks(() => TextBox.Select(start, end));
    }

    // Undo in a title

    // CanUndoNow and CanRedoNow are the one answer the keys, the Edit menu
    // and CanPerform all read, so that what is offered and what is done
    // cannot differ: with nothing to do, every route does nothing.

    /// <summary>
    /// Undo has something to do: the title's own typing; a topic just made
    /// and left empty, which ending the typing takes away; a title changed
    /// since the caret arrived, which ending the typing makes a step; or a
    /// step of the map's.
    /// </summary>
    public bool CanUndoNow
    {
        get
        {
            if (!IsEditable) return false;
            if (NoteSheet is not null) return NoteCanUndo;
            if (Typing is not { } id) return CanUndo;
            if (titleUndo.Count > 0 || CanUndo) return true;
            if (typingIsNew && Document.Topics.GetValueOrDefault(id) is { HasNothing: true }) return true;
            return !typingOwnsStep && typingBefore is not null && !(TitleOf(id) ?? []).SequenceEqual(typingStart);
        }
    }

    /// <summary>
    /// Redo has something to do: the title's or the note's own typing, or a
    /// step of the map's. Typing forgets the map's redo, so that is only
    /// there while nothing has been typed since the caret arrived.
    /// </summary>
    /// <summary>
    /// Give a topic, a boundary or a relationship a title in place of the
    /// one it has: for whoever cannot type it, a screen reader's "set
    /// value", dictation, and the checks. With the caret in that title it
    /// goes in as typing does; otherwise it is one step of the map's.
    /// False when the map cannot be changed, or nothing has that id.
    /// </summary>
    internal bool ReplaceTitle(string id, string text)
    {
        if (!IsEditable || TitleOf(id) is null) return false;
        if (Typing == id)
        {
            TypeInTitle(text, 0, TextBox.Length);
            return true;
        }
        SelectAsAClickWould([id]);
        var inline = MindMapDocument.Inline(text);
        Change(map => map.SetTitle(id, inline));
        return true;
    }

    /// <summary>
    /// The Edit menu's Undo, with a map in the pane that has the keyboard:
    /// the title's own while one is being typed, and otherwise the map's.
    /// </summary>
    public void UndoFromMenu()
    {
        if (Typing is not null) UndoInTitle();
        else if (CanPerform(MapCommandKind.Undo)) Perform(MapCommandKind.Undo);
    }

    public void RedoFromMenu()
    {
        if (Typing is not null) RedoInTitle();
        else if (CanPerform(MapCommandKind.Redo)) Perform(MapCommandKind.Redo);
    }

    public bool CanRedoNow => IsEditable && ((Typing is not null && titleRedo.Count > 0) || NoteSheet?.Editor.CanRedo == true || CanRedo);

    /// <summary>Put a title of the title's own history back, with no step of the map's.</summary>
    private void RestoreTitle(string id, (RichText Text, int Caret) step)
    {
        isSyncingTitle = true;
        ChangeWithoutStep(map => map.SetTitle(id, step.Text.InlineJson));
        isSyncingTitle = false;
        if (Typing != id) return;
        ShowTitle(id, step.Caret);
        UpdateTypingStyle();
        UpdateMenuInTitle();
    }

    /// <summary>
    /// Undo with the caret in a title, by whatever route it comes: the
    /// typing there while there is any; then the typing ends, keeping what
    /// is left, and the map's step before is undone. A topic just made and
    /// left empty is taken away by that ending, which is the undoing, and
    /// nothing more is.
    /// </summary>
    private void UndoInTitle()
    {
        // An undo in a title is something done to the map, by whatever
        // route it comes: every other view hands over first.
        OthersHandOver();
        if (!CanUndoNow || Typing is not { } id) return;
        if (titleUndo.Count > 0)
        {
            var step = titleUndo[^1];
            titleUndo.RemoveAt(titleUndo.Count - 1);
            titleRedo.Add((TitleText(id), TextBox.SelectedRange.End));
            titleStepAt = 0;
            RestoreTitle(id, step);
            return;
        }
        if (FinishTyping(removingEmptyNew: true)) return;
        Undo();
    }

    /// <summary>
    /// Redo with the caret in a title: the typing there while there is any,
    /// and then the typing ends and the map's step is redone.
    /// </summary>
    private void RedoInTitle()
    {
        OthersHandOver();
        if (!CanRedoNow || Typing is not { } id) return;
        if (titleRedo.Count > 0)
        {
            var step = titleRedo[^1];
            titleRedo.RemoveAt(titleRedo.Count - 1);
            titleUndo.Add((TitleText(id), TextBox.SelectedRange.End));
            titleStepAt = 0;
            RestoreTitle(id, step);
            return;
        }
        if (FinishTyping(removingEmptyNew: true)) return;
        Redo();
    }

    /// <summary>
    /// The text box lost the keyboard to something else: another pane, the
    /// sidebar, a field. The typing ends as Escape ends it, and the
    /// keyboard stays where it went.
    /// </summary>
    private void TextBoxLostKeyboard()
    {
        // The map ending the typing itself has taken the caret first.
        if (Typing is null) return;
        isLosingKeyboard = true;
        try
        {
            EndTyping();
        }
        finally
        {
            isLosingKeyboard = false;
        }
    }

    // Keys with the caret in a title

    /// <summary>
    /// A key in the title's text box, before the box has it: Enter, Tab,
    /// Shift+Enter and Escape, the marks, Undo and Redo, and the keys of
    /// the menu while it is open. False for a key the box is to have.
    /// </summary>
    private bool TitleKey(Key key, ModifierKeys modifiers)
    {
        if (Typing is not { } id) return false;
        // While the menu is open, the arrows, Enter, Tab and Escape are its own.
        if (menu?.Slash is not null && HandleMenuKeyInTitle(key, modifiers)) return true;
        // Held down, Tab and Enter would make a topic at every repeat.
        if (TextBox.IsRepeatedKey && key is Key.Enter or Key.Tab) return true;
        var isTopic = Document.Topics.ContainsKey(id);
        switch (key, modifiers)
        {
            case (Key.Enter, ModifierKeys.None):
                var wasNew = typingIsNew;
                var removed = FinishTyping(removingEmptyNew: true);
                // A run of topics is typed with Enter between them.
                if (isTopic && wasNew && !removed) Perform(MapCommandKind.AddSibling);
                return true;
            case (Key.Tab, ModifierKeys.None) when isTopic && Layout.IsOutline:
                // In the outline Tab moves the row in, and the caret stays in it.
                MoveRow(id, outward: false);
                return true;
            case (Key.Tab, ModifierKeys.Shift) when isTopic && Layout.IsOutline:
                MoveRow(id, outward: true);
                return true;
            case (Key.Tab, ModifierKeys.None):
                // An empty topic just made is kept, to hold the child.
                FinishTyping(removingEmptyNew: false);
                if (isTopic) Perform(MapCommandKind.AddChild);
                return true;
            case (Key.Tab, ModifierKeys.Shift):
                // Shift+Tab would take the keyboard to another view.
                return true;
            case (Key.Enter, ModifierKeys.Shift):
                var (start, end) = TextBox.SelectedRange;
                TypeInTitle("\n", start, end);
                return true;
            case (Key.Escape, ModifierKeys.None):
                EndTyping();
                return true;
            case (Key.B, ModifierKeys.Control):
                ToggleInTitle(TextMark.Bold);
                return true;
            case (Key.I, ModifierKeys.Control):
                ToggleInTitle(TextMark.Italic);
                return true;
            case (Key.U, ModifierKeys.Control):
                ToggleInTitle(TextMark.Underline);
                return true;
            case (Key.E, ModifierKeys.Control):
                ToggleInTitle(TextMark.Code);
                return true;
            case (Key.X, ModifierKeys.Control | ModifierKeys.Shift):
                ToggleInTitle(TextMark.Strike);
                return true;
            case (Key.Z, ModifierKeys.Control):
                Perform(MapCommandKind.Undo);
                return true;
            case (Key.Y, ModifierKeys.Control) or (Key.Z, ModifierKeys.Control | ModifierKeys.Shift):
                Perform(MapCommandKind.Redo);
                return true;
            default:
                return false;
        }
    }
}
