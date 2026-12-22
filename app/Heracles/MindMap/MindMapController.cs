using System.Windows.Media;
using Heracles.Editor;
using Heracles.Whiteboard;

namespace Heracles.MindMap;

/// <summary>What a map asks of the app around it.</summary>
internal interface IMindMapHost
{
    /// <summary>The map changed. Time to save it.</summary>
    void MindMapDidChange(MindMapController map);

    void MindMapDidFocus(MindMapController map);

    /// <summary>
    /// The map is about to be worked on: it took the keyboard, its window
    /// did, or it is about to be changed. The time for every other view of
    /// it to hand over what it holds, and for this one to read that. Asked
    /// at every change, a keystroke among them, so it is to cost nothing
    /// when no other view holds anything.
    /// </summary>
    void MindMapWillBeUsed(MindMapController map);

    /// <summary>What to show for a topic that stands for a note. Null for a note that is gone.</summary>
    (string Title, string? Icon)? MindMapNote(MindMapController map, string noteId);

    void MindMapOpen(MindMapController map, string href, bool beside);

    /// <summary>The centre was given its first title, which a new map's note takes as its name.</summary>
    void MindMapCentreWasFirstTitled(MindMapController map, string title);

    /// <summary>The core's <c>mind_map_from_text</c>.</summary>
    string? MindMapTopicsOfText(MindMapController map, string text);

    /// <summary>The core's <c>mind_map_from_document</c>, with no title.</summary>
    string? MindMapTopicsOfBlocks(MindMapController map, string document);

    /// <summary>The core's <c>document_from_mind_map</c>, with no headings.</summary>
    string? MindMapBlocksOfTopics(MindMapController map, string document);

    /// <summary>What a note's editor is given: pictures, links, pasted HTML.</summary>
    IBlockEditorHost? EditorHost { get; }
}

internal enum MapCommandKind
{
    AddChild, AddSibling, AddSiblingAbove, AddParent, EditTitle,
    Delete, DeleteTopicOnly, SelectAll, Duplicate, Copy, Cut, Paste, Undo, Redo,
    MoveUp, MoveDown,
    Relationship, Boundary, Summary,
    Checkbox, Marker, Label, Link, Picture, Note,
    Color, Shape, Look,
    Fold, FoldAll, UnfoldAll, ShowBranchOnly, ShowWholeMap,
    Outline, Find,
    ZoomIn, ZoomOut, ActualSize, ZoomToFit,
    ExportPdf, ExportPng, ExportOpml,
}

/// <summary>
/// Everything that can be asked of a map: by a key, a menu, the bar or the
/// slash menu. A colour, a shape, a look and the outline say which.
/// </summary>
internal readonly record struct MapCommand(
    MapCommandKind Kind, BoardColor? Colour = null, MapStructure? Structure = null, MapLookName Named = MapLookName.Classic, bool On = false)
{
    public static MapCommand Color(BoardColor? colour) => new(MapCommandKind.Color, Colour: colour);

    public static MapCommand Shape(MapStructure? structure) => new(MapCommandKind.Shape, Structure: structure);

    public static MapCommand Look(MapLookName look) => new(MapCommandKind.Look, Named: look);

    public static MapCommand Outline(bool on) => new(MapCommandKind.Outline, On: on);

    public static implicit operator MapCommand(MapCommandKind kind) => new(kind);
}

/// <summary>
/// A mind map in a pane: the map, what is selected on it, the steps to
/// undo, where every topic is, and the views that show them.
///
/// The document is the truth. Everything that changes the map is done to
/// the document first, as one step that can be undone, and the map is then
/// laid out again from it and drawn. The canvas draws every topic itself
/// from the layout, and keeps no view for one.
///
/// The Mac's document is a value. Here a change is made to a copy, which
/// then takes the place of the map that was: so the map a step keeps, and
/// the map another view was handed, are never changed afterwards.
/// </summary>
internal sealed partial class MindMapController
{
    /// <summary>Pan, zoom and the endless canvas: the whiteboard's.</summary>
    public CanvasViewport Viewport { get; }

    /// <summary>The view to put in a pane.</summary>
    public MapSurface Surface { get; }

    public TopicMeasurer Measurer { get; } = new();

    public IMindMapHost? Host
    {
        get;
        set
        {
            if (ReferenceEquals(field, value)) return;
            field = value;
            // Pictures wanted before there was anyone to ask are asked for now.
            AskForMissingPictures();
        }
    }

    /// <summary>The note this map is, so that it is not linked to from itself.</summary>
    public string? NoteId { get; set; }

    /// <summary>False for a map in the trash, which is shown and cannot be changed.</summary>
    public bool IsEditable
    {
        get;
        set
        {
            if (field == value) return;
            // Ended while the map can still be changed, so that a topic
            // just made and left empty is taken away as it always is.
            if (!value)
            {
                EndTyping();
                CloseNote();
                CloseMenu();
                ClosePanel();
            }
            field = value;
            Surface.InvalidateOverlay();
            Changed?.Invoke();
        }
    }

    = true;

    /// <summary>The clipboard that Copy, Cut and Paste use: Windows' own, unless a test says otherwise.</summary>
    public IBoardClipboard Clipboard { get; set; } = SystemBoardClipboard.Shared;

    /// <summary>Makes an id for a new thing. Random in the app, in sequence in tests.</summary>
    internal Func<string> NewId { get; }

    public MindMapDocument Document { get; private set; }

    public MapLayout Layout { get; private set; } = new();

    /// <summary>
    /// Topics, boundaries and relationships: only what the map holds and
    /// shows, by the rule at <see cref="Select"/>.
    /// </summary>
    public IReadOnlySet<string> Selection => selection;

    private HashSet<string> selection = new(StringComparer.Ordinal);

    /// <summary>
    /// The selection in the order it was made: what stays selected keeps
    /// its place, and what is added comes after, in reading order. A
    /// relationship between two goes from the one selected first.
    /// </summary>
    private List<string> selectionOrder = [];

    /// <summary>The topic under the pointer, whose fold dot shows while it is.</summary>
    public string? Hovered
    {
        get;
        set
        {
            if (field == value) return;
            field = value;
            Surface.InvalidateOverlay();
        }
    }

    public double Zoom => Viewport.Zoom;

    /// <summary>The colours the map is drawn in: the light's or the dark's, as its window is.</summary>
    public MapColours Colours { get; private set; } = MapColours.Light;

    /// <summary>Something the bar and the menus show has changed: the zoom, the view, what can be done.</summary>
    public event Action? Changed;

    /// <summary>
    /// The map as it was when it was last laid out: where a topic taken
    /// away since then hung, so that its nearest ancestor that shows can be
    /// selected in its place.
    /// </summary>
    private MindMapDocument? laidOut;

    private readonly History<MindMapDocument> history = new();

    /// <summary>
    /// The last step kept is one <see cref="BeginStep"/> kept, and nothing
    /// has been kept or undone since.
    /// </summary>
    private bool hasBegunStep;

    /// <summary>
    /// Each topic's box from the pass that laid the map out, so that what
    /// is drawn and what is clicked are exactly what was laid out; and the
    /// room each row of the outline was given.
    /// </summary>
    private Dictionary<string, TopicBox> boxes = [];
    private Dictionary<string, double> widths = [];

    /// <summary>Pictures that have come, by their source, and those asked for.</summary>
    private readonly Dictionary<string, ImageSource> pictures = new(StringComparer.Ordinal);
    private readonly HashSet<string> askedForPictures = new(StringComparer.Ordinal);

    /// <summary>
    /// An editor that is never shown, for asking the app what editors ask
    /// it: to load a picture.
    /// </summary>
    private BlockEditorController? askingEditor;

    public const double LeastZoom = CanvasViewport.LeastZoom;
    public const double MostZoom = CanvasViewport.MostZoom;
    public const double ZoomStep = CanvasViewport.ZoomStep;

    public MindMapController(Func<string>? ids = null)
    {
        NewId = ids ?? MindMapDocument.RandomId;
        Document = new MindMapDocument(NewId);
        // Before the surface, which shows the map through it at once.
        Viewport = new CanvasViewport
        {
            PaneSize = () => Surface?.RenderSize ?? default,
            ContentBounds = () => Layout.Bounds,
            Moved = ViewMoved,
        };
        Surface = new MapSurface(this);
        Measurer.NoteNamed = noteId => Host?.MindMapNote(this, noteId);
        SetUpTyping();
        SetUpMenuAndPanels();
        SetUpViews();
        Relayout();
    }

    /// <summary>
    /// What is in view moved or was zoomed: shown, and the menu and an
    /// open note follow their topic, and go when it goes out of sight.
    /// </summary>
    private void ViewMoved()
    {
        var bars = DrawsBars;
        Surface.ShowPlace();
        // Titles too small to read are drawn as bars, and titles that were
        // bars as titles again.
        if (bars != drewBars)
        {
            drewBars = bars;
            Surface.InvalidateMap();
        }
        MenuFollowsScroll();
        NoteFollowsScroll();
        Changed?.Invoke();
    }

    private int drewBars;

    /// <summary>Which levels' titles are bars at this zoom, as one number that changes when any does.</summary>
    private int DrawsBars
    {
        get
        {
            var bars = 0;
            foreach (var level in Enum.GetValues<TopicLevel>())
            {
                if (DrawsAsBar(MapLook.FontFor(level).Size, Zoom)) bars |= 1 << (int)level;
            }
            return bars;
        }
    }

    /// <summary>
    /// A title whose type would be under 4 points on the screen is drawn as
    /// a bar: text that small cannot be read, and costs the most to draw.
    /// </summary>
    public static bool DrawsAsBar(double fontSize, double zoom) => fontSize * zoom < 4;

    /// <summary>The window the map is in went light or dark: every colour is asked for again.</summary>
    internal void ColoursMayHaveChanged()
    {
        var now = MapColours.For(BoardPalette.IsDark(Surface));
        if (ReferenceEquals(now, Colours)) return;
        Colours = now;
        Measurer.Colours = now;
        Surface.InvalidateMap();
        Surface.InvalidateOverlay();
        if (Typing is not null) PlaceTextBox(restyling: true);
    }

    // The document

    /// <summary>
    /// Show a stored map. False when the text is not one, and then the map
    /// that was showing stays. The steps to undo are forgotten: they were
    /// steps of what was showing before.
    /// </summary>
    public bool Load(string json)
    {
        if (MindMapDocument.FromJson(json, NewId) is not { } loaded) return false;
        // Another map, or the same one read again: what was typed is in
        // the map that is going, which has been saved with it.
        StopTyping();
        DropNote();
        CloseMenu();
        // A panel was for a topic of the map that is going.
        ClosePanel();
        Document = loaded;
        history.Clear();
        hasBegunStep = false;
        // Another map opens as a map, whole, with nothing found.
        ResetViews();
        centreWasTitled = loaded.Topics.GetValueOrDefault(loaded.RootId) is { Title.IsEmpty: false };
        // Another map: nothing of the one before says where its topics hung.
        laidOut = null;
        // Laying it out leaves selected only what this map holds and shows.
        Relayout();
        Viewport.PlaceFresh();
        Changed?.Invoke();
        return true;
    }

    /// <summary>
    /// Show the same map as it now is, after someone else changed it:
    /// another window, or another pane of this one. The reader stays where
    /// they are. The steps to undo are forgotten: a step kept from before
    /// would write over the other's work.
    ///
    /// A view reads another's map only when it has nothing unsaved, so what
    /// theirs holds of a title being typed here, or of a note open here, is
    /// the later of the two and is shown. Only what is in the text and not
    /// yet in this view's map, a keystroke on its way, is kept over it.
    /// </summary>
    public bool Refresh(string json)
    {
        if (MindMapDocument.FromJson(json, NewId) is not { } loaded) return false;
        if (loaded.Equals(Document)) return true;
        // Asked of this view's own map, before theirs takes its place.
        var titleOnItsWay = IsTitleOnItsWay;
        var noteOnItsWay = IsNoteOnItsWay;
        // A topic just made here, with the caret in it and nothing given
        // it yet, is in no save, so their map has not got it. It is made
        // again in theirs, where it was, with its step begun again: it and
        // its first title are still one step, and left empty it still goes.
        var theirs = loaded.Copy();
        var carried = false;
        if (Typing is { } id && typingIsNew && IsEditable && Document.Topics.GetValueOrDefault(id) is { HasNothing: true }
            && !loaded.Topics.ContainsKey(id))
        {
            carried = loaded.Adopt(id, Document);
            // Theirs with it is this view's own map: nothing was changed.
            if (carried && loaded.Equals(Document)) return true;
        }
        CloseMenu();
        Document = loaded;
        history.Clear();
        hasBegunStep = false;
        if (carried)
        {
            history.Record(theirs);
            hasBegunStep = true;
        }
        // The steps were forgotten: a topic held for its panel is no
        // longer the last step, and is not settled by one. The panel closes.
        panelTopic = null;
        ClosePanel();
        // Laying the map out leaves selected only what it now holds and shows.
        if (Typing is not null) TypingWasRefreshed(titleOnItsWay, carried);
        else Relayout();
        // An open note stays, with its caret, unless its topic has gone.
        NoteWasRefreshed(noteOnItsWay);
        Changed?.Invoke();
        return true;
    }

    /// <summary>The document to store.</summary>
    public string Json => Document.Json;

    // Handing over

    /// <summary>
    /// Before this view changes the map, every other view of it hands over
    /// what it holds and this one reads that, so that no view ever changes
    /// a map that lacks what another has not yet saved.
    ///
    /// This is the one call for it. Everything that changes the document
    /// begins with it, and nothing else sets the document but reading a map
    /// in. So a new way to change the map cannot forget it. What reads the
    /// selection or the layout before it changes the map, a command, a
    /// press, a key, a letter typed, calls it first of all too, so that
    /// another view's map is read in before anything is worked out from
    /// this one. It costs the host a look when no other view holds anything.
    /// </summary>
    public void OthersHandOver() => Host?.MindMapWillBeUsed(this);

    /// <summary>
    /// Change the map, as one step. Recorded so that it can be undone, laid
    /// out again, and the host told. A change that changes nothing is no
    /// step.
    /// </summary>
    public void Change(Action<MindMapDocument> work)
    {
        if (!IsEditable) return;
        OthersHandOver();
        CloseNote();
        SettlePanel();
        if (Typing is not null && typingOwnsStep && ChangeUnderNewTopic(work)) return;
        // What was typed so far is a step before this one, so that undoing
        // this leaves the typing.
        CommitTyping();
        var before = Document;
        var next = before.With(work);
        if (next.Equals(before)) return;
        Document = next;
        history.Record(before);
        hasBegunStep = false;
        // Typing goes on from the map as it now is.
        if (Typing is not null) typingBefore = Document;
        AfterChange();
    }

    /// <summary>
    /// A change made while the caret is in a topic just made, whose step is
    /// still the last: the change is made a step of its own before that
    /// one, so that the topic and its title stay one step, undone first,
    /// and a topic left empty can still be taken away with no trace. False
    /// when that step is not there to work under.
    ///
    /// The work runs twice: once on the map without the new topic, and once
    /// on the map as it is. So it must not make an id inside itself, which
    /// would make two different ones: ids are made before the call.
    /// </summary>
    private bool ChangeUnderNewTopic(Action<MindMapDocument> work)
    {
        if (!hasBegunStep || history.Undo(Document) is not { } bare) return false;
        history.ForgetRedo();
        var changedBare = bare.With(work);
        var before = Document;
        var next = before.With(work);
        if (!changedBare.Equals(bare)) history.Record(bare);
        history.Record(changedBare);
        hasBegunStep = true;
        if (!next.Equals(before))
        {
            Document = next;
            AfterChange();
        }
        return true;
    }

    /// <summary>
    /// The map was changed. Make everything else match, and say so. Laying
    /// it out leaves selected only what it still holds and shows.
    /// </summary>
    private void AfterChange()
    {
        ClosePanelIfItsTopicsAreGone();
        Relayout();
        Host?.MindMapDidChange(this);
        Changed?.Invoke();
    }

    /// <summary>
    /// Change the map with no step and without telling the host: what a way
    /// of looking needs of it, such as unfolding what hides a topic found.
    /// It is saved with the next change that is one, and that change's step
    /// begins from the map as it is now, so that undoing it does not fold
    /// anything again.
    /// </summary>
    public void ChangeQuietly(Action<MindMapDocument> work)
    {
        OthersHandOver();
        var before = Document;
        var next = before.With(work);
        if (next.Equals(before)) return;
        Document = next;
        Relayout();
    }

    /// <summary>
    /// Keep the map as it is, for a change that is made in many small
    /// parts: a drag. <see cref="ForgetStep"/> throws it away if nothing
    /// came of it.
    /// </summary>
    public void BeginStep()
    {
        if (!IsEditable) return;
        OthersHandOver();
        CloseNote();
        SettlePanel();
        history.Record(Document);
        hasBegunStep = true;
    }

    /// <summary>
    /// Only a step <see cref="BeginStep"/> kept is thrown away: one that
    /// kept nothing must not take an earlier, real step with it.
    /// </summary>
    public void ForgetStep()
    {
        if (!hasBegunStep) return;
        hasBegunStep = false;
        history.ForgetLast();
    }

    /// <summary>
    /// Change the map without a step of its own: part of a change whose
    /// step was begun already.
    /// </summary>
    public void ChangeWithinStep(Action<MindMapDocument> work)
    {
        if (!IsEditable) return;
        OthersHandOver();
        var before = Document;
        var next = before.With(work);
        if (next.Equals(before)) return;
        Document = next;
        AfterChange();
    }

    /// <summary>
    /// Change the map with no step at all: a title as it is typed, which
    /// becomes one step when the typing ends. What had been undone can no
    /// longer be redone.
    /// </summary>
    public void ChangeWithoutStep(Action<MindMapDocument> work)
    {
        if (!IsEditable) return;
        OthersHandOver();
        var before = Document;
        var next = before.With(work);
        if (next.Equals(before)) return;
        Document = next;
        history.ForgetRedo();
        AfterChange();
    }

    /// <summary>Keep the map as it was before changes made without a step.</summary>
    public void RecordStep(MindMapDocument before)
    {
        if (!IsEditable || before.Equals(Document)) return;
        history.Record(before);
        hasBegunStep = false;
    }

    /// <summary>The step <see cref="BeginStep"/> kept stands as it is: nothing more is part of it.</summary>
    public void EndStep() => hasBegunStep = false;

    /// <summary>
    /// Throw away the step <see cref="BeginStep"/> kept and put the map
    /// back exactly as it was then. False when the last step is not one it
    /// kept.
    /// </summary>
    public bool RevertStep()
    {
        if (!IsEditable) return false;
        // Reading another view's map in forgets the steps, this one too:
        // there is then nothing here to go back to.
        OthersHandOver();
        if (!hasBegunStep || history.Undo(Document) is not { } before) return false;
        history.ForgetRedo();
        hasBegunStep = false;
        Document = before;
        AfterChange();
        return true;
    }

    public bool CanUndo => history.CanUndo;

    public bool CanRedo => history.CanRedo;

    /// <summary>
    /// A step <see cref="BeginStep"/> kept is still the last, with nothing
    /// kept or undone since.
    /// </summary>
    public bool IsStepBegun => hasBegunStep;

    public void Undo()
    {
        if (!IsEditable) return;
        // An undo is something done to the map, in a title and in a note
        // too: every other view hands over first.
        OthersHandOver();
        // With a note open, its own history first, whatever the route; with
        // nothing of its own left, the note closes, keeping what is left of
        // it, and the map's step before is undone. A topic just made and
        // given nothing is taken away by that closing, which is the undoing.
        if (NoteSheet is { } sheet)
        {
            if (sheet.Editor.CanUndo)
            {
                sheet.Editor.Undo();
                return;
            }
            if (CloseNote()) return;
        }
        // A topic held for its panel goes first, leaving nothing on either
        // history, and then the step before it is undone.
        SettlePanel();
        // With the caret in a title, its own history first, whatever the
        // route: one rule for Ctrl+Z, the Edit menu and the bar.
        if (Typing is not null)
        {
            UndoInTitle();
            return;
        }
        if (history.Undo(Document) is not { } before) return;
        hasBegunStep = false;
        Document = before;
        AfterChange();
    }

    public void Redo()
    {
        if (!IsEditable) return;
        OthersHandOver();
        if (NoteSheet is { } sheet)
        {
            if (sheet.Editor.CanRedo)
            {
                sheet.Editor.Redo();
                return;
            }
            CloseNote();
        }
        SettlePanel();
        if (Typing is not null)
        {
            RedoInTitle();
            return;
        }
        if (history.Redo(Document) is not { } after) return;
        hasBegunStep = false;
        Document = after;
        AfterChange();
    }

    // Selection

    // Selected means selected and shown. A topic folded out of sight, left
    // out of a branch shown alone or taken away is not selected: its
    // nearest ancestor that shows is, in its place. A boundary that is not
    // drawn and a relationship without both ends showing are not selected.
    // So no key and no command acts on what cannot be seen. The rule is
    // Shown, and it is kept in two places only: Select, which everything
    // that selects goes through, and KeepSelectionShown, which every layout
    // ends with.

    /// <summary>Whether the map holds a topic, a boundary or a relationship by this id.</summary>
    public bool IsInDocument(string id) => Document.IsTaken(id);

    /// <summary>
    /// Whether the map holds this and shows it as it is laid out: a topic
    /// with a frame, a boundary that is drawn, a relationship both of whose
    /// ends show. The outline shows topics and nothing else.
    /// </summary>
    private bool Shows(string id)
    {
        if (Document.Topics.ContainsKey(id)) return Layout.Frames.ContainsKey(id);
        if (Layout.IsOutline) return false;
        if (Layout.Boundaries.ContainsKey(id)) return Document.Boundaries.Any(boundary => boundary.Id == id);
        return Document.Relations.Any(relation =>
            relation.Id == id && Layout.Frames.ContainsKey(relation.From) && Layout.Frames.ContainsKey(relation.To));
    }

    /// <summary>
    /// What selecting some ids selects: each that shows, and in place of
    /// each topic that does not, its nearest ancestor that does, once
    /// however many of its hidden descendants were named. A topic the map
    /// no longer holds is looked for in the map as it was, for where it
    /// hung. What has no ancestor showing is left out, and so is a boundary
    /// or a relationship that does not show.
    /// </summary>
    private HashSet<string> Shown(IEnumerable<string> ids, MindMapDocument? former = null)
    {
        var kept = new HashSet<string>(StringComparer.Ordinal);
        foreach (var id in ids)
        {
            if (Shows(id))
            {
                kept.Add(id);
                continue;
            }
            List<string> above;
            if (Document.Topics.ContainsKey(id)) above = Document.AncestorsOf(id);
            else if (former is not null && former.Topics.ContainsKey(id)) above = former.AncestorsOf(id);
            else continue;
            if (above.FirstOrDefault(each => Document.Topics.ContainsKey(each) && Layout.Frames.ContainsKey(each)) is { } showing) kept.Add(showing);
        }
        return kept;
    }

    /// <summary>
    /// After every layout: what was selected and no longer shows gives its
    /// place to what does. A change, an undo, another view's map read in, a
    /// fold, the outline and a branch shown alone all come through here.
    /// </summary>
    private void KeepSelectionShown()
    {
        var kept = Shown(selection, laidOut);
        laidOut = Document;
        if (!kept.SetEquals(selection)) Select(kept);
    }

    /// <summary>Select these, as far as the map holds and shows them.</summary>
    public void Select(IEnumerable<string> ids)
    {
        var present = Shown(ids);
        if (present.SetEquals(selection)) return;
        // The menu was for what was selected.
        CloseMenu();
        selectionOrder = InReadingOrder(present, selectionOrder);
        selection = present;
        Surface.InvalidateOverlay();
        Changed?.Invoke();
    }

    /// <summary>What is selected, in the order it was selected.</summary>
    public List<string> SelectionInOrder => InReadingOrder(selection, selectionOrder);

    /// <summary>
    /// Some ids with those selected earlier first, as they were, and the
    /// rest after them in the order the map is read in.
    /// </summary>
    private List<string> InReadingOrder(HashSet<string> ids, List<string> earlier)
    {
        var kept = earlier.Where(ids.Contains).ToList();
        var rest = ids.Where(id => !kept.Contains(id)).ToList();
        if (rest.Count == 0) return kept;
        var place = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var at = 0; at < Layout.Order.Count; at++)
        {
            if (rest.Contains(Layout.Order[at])) place[Layout.Order[at]] = at;
        }
        kept.AddRange(rest.OrderBy(id => place.GetValueOrDefault(id, int.MaxValue)).ThenBy(id => id, StringComparer.Ordinal));
        return kept;
    }

    // Layout

    /// <summary>A topic's parts, as the map was last laid out. Null for one that does not show.</summary>
    public TopicBox? BoxOf(string id) => boxes.GetValueOrDefault(id);

    /// <summary>The room a topic's title was measured in: a row of the outline's. Null for a topic of the map.</summary>
    public double? WidestOf(string id, MapLayout layout) =>
        layout.IsOutline && ReferenceEquals(layout, Layout) && widths.TryGetValue(id, out var widest) ? widest : null;

    /// <summary>
    /// Lay the map out again from the document, in the view it is shown in,
    /// and draw it. Only topics that changed are measured again.
    /// </summary>
    public void Relayout()
    {
        var lostBranch = ViewsWillLayout();
        var made = MakeLayout(Branch, IsOutline ? OutlineWidth : null);
        Layout = made.Layout;
        boxes = made.Boxes;
        widths = made.Widths;
        Measurer.KeepOnlyBoxesUsedSinceLastTime();
        Surface.InvalidateMap();
        Surface.InvalidateOverlay();
        // The text box goes where its title now is, and grows with it.
        if (Typing is not null) PlaceTextBox(restyling: !isSyncingTitle);
        // The menu opened with a slash stays under its topic.
        if (menu is not null) PlaceMenu();
        // So does an open note's sheet.
        PlaceNoteSheet();
        foreach (var source in made.Pictures)
        {
            if (!askedForPictures.Contains(source)) AskForPicture(source);
        }
        KeepSelectionShown();
        ViewsDidLayout(lostBranch);
        // A title that no longer shows is no longer typed in. Last, for
        // ending it can change the map and lay it out again.
        EndTypingOutOfSight();
    }

    /// <summary>
    /// The map laid out from the document, with the box of every topic that
    /// shows and the source of every picture it shows, without changing
    /// what the pane shows. The root is the topic shown as the whole map,
    /// the centre when null; with a width it is the outline, each topic
    /// measured as a row given the room its depth leaves.
    /// </summary>
    public (MapLayout Layout, Dictionary<string, TopicBox> Boxes, Dictionary<string, double> Widths, List<string> Pictures) MakeLayout(
        string? root, double? outlineWidth)
    {
        var document = Document;
        var made = new Dictionary<string, TopicBox>(StringComparer.Ordinal);
        var rooms = new Dictionary<string, double>(StringComparer.Ordinal);
        var wanted = new List<string>();
        var shown = root ?? document.RootId;
        // A relationship's words are measured here, and placed with its way.
        var layout = MapLayout.Make(
            document,
            id =>
            {
                if (!document.Topics.TryGetValue(id, out var topic)) return new Size(0, 0);
                var level = TopicMeasurer.LevelOf(id, document, outlineWidth is not null);
                double? widest = null;
                if (outlineWidth is { } pane)
                {
                    // Counted from the root shown, or from a floating topic.
                    var above = document.AncestorsOf(id);
                    var at = above.IndexOf(shown);
                    var depth = id == shown ? 0 : at >= 0 ? at + 1 : above.Count;
                    widest = Math.Max(pane - depth * MapMetrics.Standard.ListIndent - 2 * MapLook.PaddingFor(level).Width, 40);
                    rooms[id] = widest.Value;
                }
                var box = Measurer.Box(topic, level, document.Look, id == document.RootId, widest);
                made[id] = box;
                if (TopicMeasurer.PictureSource(topic) is { } source) wanted.Add(source);
                return box.Size;
            },
            root, outlineWidth, words: RelationWordsSize);
        return (layout, made, rooms, wanted);
    }

    // Pictures

    /// <summary>A topic's picture, once it has come.</summary>
    public ImageSource? PictureOf(MapTopic topic) =>
        TopicMeasurer.PictureSource(topic) is { } source ? pictures.GetValueOrDefault(source) : null;

    /// <summary>
    /// Ask for each of these pictures that has not come and was never asked
    /// for: what a layout the pane has not shown needs, such as the whole
    /// map written out while a branch is shown alone. True when any of them
    /// has come by the time this returns, as the library's do at once.
    /// </summary>
    public bool AskForPictures(IEnumerable<string> sources)
    {
        var missing = sources.Where(source => !pictures.ContainsKey(source)).ToList();
        foreach (var source in missing) AskForPicture(source);
        return missing.Any(pictures.ContainsKey);
    }

    /// <summary>
    /// Ask again for each picture that did not come, as when files have
    /// come from the library folder. The map is not read again.
    /// </summary>
    public void LookAgainForMissingPictures()
    {
        askedForPictures.RemoveWhere(source => !pictures.ContainsKey(source));
        AskForMissingPictures();
    }

    private void AskForMissingPictures()
    {
        foreach (var id in Layout.Order)
        {
            if (Document.Topics.TryGetValue(id, out var topic) && TopicMeasurer.PictureSource(topic) is { } source) AskForPicture(source);
        }
    }

    /// <summary>
    /// Ask the app for a picture, once. When it comes its size is what the
    /// topic is measured by, and the map is laid out again.
    ///
    /// Asked only once there is someone to ask, so that a map laid out
    /// before it has a host asks again when it has one. A picture that does
    /// not come is not asked for again in this map's life: the app answers
    /// the same for the same source, and asking at every change would cost
    /// a load each time.
    /// </summary>
    private void AskForPicture(string source)
    {
        if (Host?.EditorHost is not { } editorHost || !askedForPictures.Add(source)) return;
        askingEditor ??= new BlockEditorController();
        editorHost.LoadImage(askingEditor, source, image =>
        {
            if (image is null) return;
            pictures[source] = image;
            Measurer.SetPictureSize(new Size(image.Width, image.Height), source);
            Relayout();
        });
    }

    // The canvas's reach

    /// <summary>What can be seen of the map, in the map's own measure.</summary>
    public Rect VisibleMap => Viewport.Visible;

    /// <summary>Put a point of the map in the middle of the pane.</summary>
    public void Center(Point on) => Viewport.Center(on);

    /// <summary>
    /// A map just made opens with the caret in its centre: the keyboard
    /// goes there at once, or when the map is put in a window.
    /// </summary>
    public void TypeInFreshCentre()
    {
        if (!IsEditable) return;
        BeginTyping(Document.RootId);
        caretWaitsForWindow = Typing is not null && !Surface.IsLoaded;
    }

    /// <summary>
    /// The map was put in a window: its pane is on the screen. A caret put
    /// in a fresh map's centre before then takes the keyboard now.
    /// </summary>
    internal void SurfaceWasLoaded()
    {
        ColoursMayHaveChanged();
        Viewport.PlaceIfPossible();
        if (!caretWaitsForWindow) return;
        caretWaitsForWindow = false;
        if (Typing is not null) TextBox.Focus();
    }

    internal void CanvasDidFocus()
    {
        OthersHandOver();
        Host?.MindMapDidFocus(this);
    }

    /// <summary>
    /// The text box a title is typed in took the keyboard: the map is about
    /// to be worked on, as when the canvas takes it.
    /// </summary>
    internal void TitleDidFocus()
    {
        OthersHandOver();
        Host?.MindMapDidFocus(this);
    }

    /// <summary>
    /// The map's window became the one the keyboard goes to. The map may
    /// have had the keyboard in it all along, so nothing else says that it
    /// is about to be worked on.
    /// </summary>
    internal void WindowBecameActive() => OthersHandOver();

    /// <summary>The wheel with Ctrl held: closer or further, about the place under the pointer.</summary>
    public void ScrollZoom(double amount, Point at) => Viewport.ScrollZoom(amount, at);
}
