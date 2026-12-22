using System.Windows.Input;

namespace Heracles.MindMap;

/// <summary>What a press of the mouse on a map has begun.</summary>
internal abstract record MapPress
{
    public sealed record None : MapPress;

    /// <summary>
    /// Pressed on a topic. A drag of it once the pointer has gone far
    /// enough; let go before then, a click, which selects that topic alone
    /// when it narrows: it was one of several selected, and stayed so in
    /// case they were all to be dragged.
    /// </summary>
    public sealed record Pending(string Id, Point Start, bool Narrows) : MapPress;

    /// <summary>
    /// Topics being dragged. The size is the frame of the one pressed,
    /// which is the size of what is shown floating.
    /// </summary>
    public sealed record Drag(HashSet<string> Ids, Size Size) : MapPress;

    /// <summary>A box being drawn from empty canvas, added to what was selected.</summary>
    public sealed record Box(Point Start, HashSet<string> Base) : MapPress;

    /// <summary>
    /// Space is held, or the wheel is pressed: the canvas moves under the
    /// pointer, so the point pressed stays under it.
    /// </summary>
    public sealed record Pan(Point Last) : MapPress;

    /// <summary>A relationship being drawn from a topic.</summary>
    public sealed record Relationship(string From) : MapPress;
}

// What the mouse does on a map. The surface calls these when the button
// goes down, the pointer moves with it down, and it comes up, with the
// pointer's place on the map, which is the layout's: there is no loop here
// waiting for events, so a test makes the same calls. Everything under the
// pointer is worked out from the layout, from the same places the canvas
// draws at.
internal sealed partial class MindMapController
{
    /// <summary>How far the pointer goes, on the screen, before a press is a drag.</summary>
    public const double DragSlop = 4;

    /// <summary>How near a gap a drop takes it, on the screen.</summary>
    public const double DropReach = 60;

    /// <summary>
    /// How near a relationship's curve or a boundary's edge a click takes
    /// it, on the screen.
    /// </summary>
    public const double LineReach = 6;

    /// <summary>How far the plus is beyond the fold dot, along the way children grow.</summary>
    public const double PlusDistance = 22;

    private static readonly MapPress NoPress = new MapPress.None();

    /// <summary>What the press of the mouse in hand has begun.</summary>
    internal MapPress Press { get; private set; } = NoPress;

    /// <summary>What a drag in hand would do if let go now, for the canvas to draw.</summary>
    public MapDrop? Drop
    {
        get;
        private set
        {
            if (Equals(field, value)) return;
            field = value;
            Surface.InvalidateOverlay();
        }
    }

    /// <summary>The box of a drag on empty canvas.</summary>
    public Rect? SelectionBox
    {
        get;
        private set
        {
            if (field == value) return;
            field = value;
            Surface.InvalidateOverlay();
        }
    }

    /// <summary>
    /// A press on a topic begins a relationship to another, in place of
    /// selecting: set by the Relationship command, and over at the next
    /// letting go.
    /// </summary>
    public bool IsDrawingRelationship
    {
        get;
        set
        {
            if (field == value) return;
            field = value;
            // The pointer says so: a cross while it lasts.
            Surface.Cursor = value ? Cursors.Cross : null;
            Changed?.Invoke();
        }
    }

    /// <summary>Where the relationship being drawn ends: the pointer.</summary>
    public Point? RelationshipEnd
    {
        get;
        private set
        {
            if (field == value) return;
            field = value;
            Surface.InvalidateOverlay();
        }
    }

    /// <summary>Space is held: a drag moves the canvas.</summary>
    internal bool IsSpaceDown { get; set; }

    /// <summary>True while a press is in hand that the next letting go ends.</summary>
    internal bool IsPressing => Press is not MapPress.None;

    /// <summary>A measure on the screen, as so much of the map at this zoom.</summary>
    public double OnMap(double screen) => screen / Math.Max(Zoom, 0.01);

    /// <summary>
    /// How near a round thing drawn on the map a click takes it: the round
    /// thing as it is drawn, in the map's measure, and a little more. It
    /// does not grow when the map is small on the screen, where it would
    /// reach over the topics beside it.
    /// </summary>
    private static double ReachOf(double radius) => radius + 2;

    private static bool Within(Point one, Point other, double reach) => MapLayout.Hypot(one.X - other.X, one.Y - other.Y) <= reach;

    /// <summary>
    /// The fold dot a press takes: only one that is drawn, a folded topic's
    /// count always and an open topic's ring while that topic is under the
    /// pointer or selected, so that nothing is folded by a press on a dot
    /// that could not be seen. The nearest, the later on a tie.
    /// </summary>
    private string? DrawnToggle(Point point)
    {
        var reach = ReachOf(MapMetrics.Standard.FoldDotRadius);
        (string Id, double Distance)? found = null;
        foreach (var id in Layout.Order)
        {
            if (!Layout.Toggles.TryGetValue(id, out var middle) || !Document.Topics.TryGetValue(id, out var topic)) continue;
            if (!topic.Folded && Hovered != id && !selection.Contains(id)) continue;
            var distance = MapLayout.Hypot(point.X - middle.X, point.Y - middle.Y);
            if (distance <= reach && distance <= (found?.Distance ?? double.PositiveInfinity)) found = (id, distance);
        }
        return found?.Id;
    }

    /// <summary>
    /// Where the plus is: beyond the fold dot of the one topic selected, on
    /// the side its children grow from. Null unless one topic alone is
    /// selected on a map that can be changed.
    /// </summary>
    public Point? PlusPoint
    {
        get
        {
            // The outline makes rows with Enter and Tab, and has no plus.
            if (!IsEditable || Layout.IsOutline || selection.Count != 1) return null;
            var id = selection.First();
            if (!Layout.Frames.TryGetValue(id, out var frame)) return null;
            var distance = MapMetrics.Standard.ToggleDistance;
            var (toggle, way) = (Layout.Growth.TryGetValue(id, out var growth) ? growth : MapGrowth.Right) switch
            {
                MapGrowth.Right => (new Point(frame.Right + distance, frame.MidY()), new Vector(1, 0)),
                MapGrowth.Left => (new Point(frame.Left - distance, frame.MidY()), new Vector(-1, 0)),
                MapGrowth.Down => (new Point(frame.MidX(), frame.Bottom + distance), new Vector(0, 1)),
                _ => (new Point(frame.MidX(), frame.Top - distance), new Vector(0, -1)),
            };
            var from = Layout.Toggles.TryGetValue(id, out var dot) ? dot : toggle;
            return from + way * PlusDistance;
        }
    }

    /// <summary>The topic a relationship being drawn begins at.</summary>
    public string? RelationshipStart => (Press as MapPress.Relationship)?.From;

    private static bool Has(ModifierKeys modifiers, ModifierKeys one) => (modifiers & one) != 0;

    // Down

    public void PointerDown(Point point, ModifierKeys modifiers, int clicks)
    {
        // As a command does: any other view of the map hands over first.
        OthersHandOver();
        // Any press closes the menu opened with a slash, and settles a
        // panel before the press does anything.
        CloseMenu();
        // The topic whose note was open: a press on its sign only closes it.
        var openNote = NoteSheet?.TopicId;
        // The plus is the selected topic's: whether the press is on it is
        // asked before anything is settled, of the topic it is beside.
        var aimed = selection.ToList();
        var onPlus = Layout.TopicAt(point) is null && PlusPoint is { } beside && Within(point, beside, ReachOf(MapMetrics.Standard.PlusRadius));
        CloseNote();
        SettlePanel();
        // Whatever a letting go that never came could have left.
        Press = NoPress;
        Drop = null;
        SelectionBox = null;
        RelationshipEnd = null;
        EndTyping();
        // A press on the plus beside a topic just made and given nothing
        // takes that topic away, as settling does, and makes no child of
        // the topic before it.
        if (onPlus && HasGone(aimed)) return;
        if (IsSpaceDown)
        {
            Press = new MapPress.Pan(point);
            return;
        }
        if (IsDrawingRelationship)
        {
            BeginRelationship(point);
            return;
        }
        // A point inside a topic is that topic's, whatever dot or plus is near.
        if (Layout.TopicAt(point) is { } topic)
        {
            PressTopic(topic, point, modifiers, clicks, noteWasOpen: openNote == topic);
            return;
        }
        if (PlusPoint is { } plus && Within(point, plus, ReachOf(MapMetrics.Standard.PlusRadius)))
        {
            Perform(MapCommandKind.AddChild);
            return;
        }
        if (DrawnToggle(point) is { } toggle)
        {
            // Folding changes the document, which a map in the trash keeps.
            if (toggle != Document.RootId && Document.Topics.TryGetValue(toggle, out var folding))
            {
                var folded = folding.Folded;
                Change(map => map.SetFolded([toggle], !folded));
            }
            return;
        }
        var line = OnMap(LineReach);
        if ((Document.RelationAt(point, Layout, line, RelationWordsSize) ?? Layout.BoundaryAt(point, line)) is { } group)
        {
            // Not dragged: a press selects it, and a double-click types its words.
            if (clicks >= 2 && IsEditable) BeginTyping(group, at: point);
            else if (Has(modifiers, ModifierKeys.Shift)) Select(Toggled(group));
            else Select([group]);
            return;
        }
        if (clicks >= 2 && IsEditable)
        {
            // Not where a floating topic could not be seen, or in a list.
            if (LetsTopicsFloat) AddFloatingTopic(point);
            return;
        }
        if (!Has(modifiers, ModifierKeys.Shift)) Select([]);
        Press = new MapPress.Box(point, Has(modifiers, ModifierKeys.Shift) ? [.. selection] : []);
    }

    /// <summary>What is selected with one more, or without it if it was.</summary>
    private HashSet<string> Toggled(string id)
    {
        var next = new HashSet<string>(selection, StringComparer.Ordinal);
        if (!next.Remove(id)) next.Add(id);
        return next;
    }

    /// <summary>A press on a topic: on one of its parts, or on the topic.</summary>
    private void PressTopic(string id, Point point, ModifierKeys modifiers, int clicks, bool noteWasOpen)
    {
        if (!Document.Topics.TryGetValue(id, out var topic) || !Layout.Frames.TryGetValue(id, out var frame) || BoxOf(id) is not { } box) return;
        bool On(Rect? part) => part is { } rect && rect.Moved(frame.Left, frame.Top).Holds(point);
        if (On(box.Checkbox))
        {
            Change(map => map.Update([id], each => each with { Check = each.Check == MapCheck.Done ? MapCheck.Todo : MapCheck.Done }));
            return;
        }
        if (On(box.LinkSign) && topic.Href is { } href)
        {
            Host?.MindMapOpen(this, href, beside: Has(modifiers, ModifierKeys.Control));
            return;
        }
        if (On(box.NoteSign))
        {
            // The note is the selection's, as every command's target is.
            // The sign is a switch: a press on the sign of the note that
            // was open has closed it, and leaves it closed.
            Select([id]);
            if (!noteWasOpen) Perform(MapCommandKind.Note);
            return;
        }
        // One click on a marker changes it or takes it away. A second
        // click of a double-click is the topic's, as anywhere else on it.
        // Only a plain single click, on a topic that is already the only
        // thing selected: any other click on a marker is one on its topic.
        if (clicks == 1 && IsEditable && modifiers == ModifierKeys.None && selection.Count == 1 && selection.Contains(id))
        {
            var marker = box.Markers.ToList().FindIndex(rect => On(rect));
            if (marker >= 0 && marker < topic.Markers.Length)
            {
                ShowMarkerPicker(replacing: marker, id, box.Markers[marker].Moved(frame.Left, frame.Top));
                return;
            }
        }
        if (clicks >= 2)
        {
            if (TopicMeasurer.NoteIdOf(topic) is not null && topic.Href is { } note) Host?.MindMapOpen(this, note, beside: Has(modifiers, ModifierKeys.Control));
            else if (IsEditable) BeginTyping(id, at: point);
            else Select([id]);
            return;
        }
        if (Has(modifiers, ModifierKeys.Shift))
        {
            Select(Toggled(id));
            return;
        }
        // One of several selected stays so until the button is let go, in
        // case it is the first of a drag of them all.
        var narrows = selection.Contains(id) && selection.Count > 1;
        if (!selection.Contains(id)) Select([id]);
        // The centre is never dragged, nor a branch shown alone, and on a
        // map in the trash nothing is.
        if (IsEditable && id != Document.RootId && id != Branch) Press = new MapPress.Pending(id, point, narrows);
        else if (narrows) Select([id]);
    }

    /// <summary>
    /// A topic floating where the canvas was double-clicked, centred there
    /// and ready to type. It and its first title are one step, as a topic
    /// made by a key is.
    /// </summary>
    public void AddFloatingTopic(Point point)
    {
        var size = Measurer.Box(new MapTopic(""), TopicLevel.Other, Document.Look).Size;
        var corner = new Point(point.X - size.Width / 2, point.Y - size.Height / 2);
        var id = NewId();
        BeginStep();
        ChangeWithinStep(map => map.AddFloating(corner, () => id));
        if (!Document.Topics.ContainsKey(id))
        {
            ForgetStep();
            return;
        }
        Select([id]);
        BeginTyping(id, isNew: true);
        // As for any topic just made: one that could not be given the
        // caret does not show, and is not left there.
        if (Typing != id && !RevertStep()) ChangeWithinStep(map => map.Remove([id]));
    }

    private void BeginRelationship(Point point)
    {
        if (!IsEditable || Layout.TopicAt(point) is not { } id)
        {
            // A press on nothing draws nothing, and the pointer selects again.
            IsDrawingRelationship = false;
            return;
        }
        Press = new MapPress.Relationship(id);
        RelationshipEnd = point;
    }

    /// <summary>The wheel pressed: a drag moves the canvas, as Space and a drag do.</summary>
    internal void BeginPan(Point point)
    {
        CloseMenu();
        Press = new MapPress.Pan(point);
    }

    // Dragged

    public void PointerDragged(Point point, ModifierKeys modifiers)
    {
        switch (Press)
        {
            case MapPress.Pending(var id, var start, _):
                if (MapLayout.Hypot(point.X - start.X, point.Y - start.Y) * Zoom < DragSlop || !Layout.Frames.TryGetValue(id, out var frame)) return;
                // The selection when the topic is in it, and else the topic
                // alone, which became the selection when it was pressed.
                HashSet<string> ids = selection.Contains(id)
                    ? [.. selection.Where(each => Document.Topics.ContainsKey(each) && each != Document.RootId)]
                    : [id];
                if (!selection.Contains(id)) Select([id]);
                Press = new MapPress.Drag(ids, frame.Size);
                UpdateDrop(point);
                break;
            case MapPress.Drag:
                UpdateDrop(point);
                break;
            case MapPress.Box(var start, var selected):
                var box = new Rect(Math.Min(start.X, point.X), Math.Min(start.Y, point.Y), Math.Abs(point.X - start.X), Math.Abs(point.Y - start.Y));
                SelectionBox = box;
                Select(selected.Union(Layout.TopicsIn(box)));
                break;
            case MapPress.Pan(var last):
                // The canvas goes with the pointer, so the point pressed is
                // the point still under it.
                Viewport.Pan(new Vector(last.X - point.X, last.Y - point.Y));
                break;
            case MapPress.Relationship:
                RelationshipEnd = point;
                break;
        }
    }

    /// <summary>
    /// Work out where what is dragged would land if let go here. Nothing is
    /// changed in the map until it is.
    /// </summary>
    private void UpdateDrop(Point point)
    {
        if (Press is not MapPress.Drag(var ids, var size)) return;
        // In the outline a row goes by rows, and nothing floats from a
        // branch shown alone.
        Drop = Document.Drop(ids, point, Layout, OnMap(DropReach), size, floats: LetsTopicsFloat);
    }

    // Up

    public void PointerUp(Point point, ModifierKeys modifiers)
    {
        var ended = Press;
        var landing = Drop;
        Press = NoPress;
        Drop = null;
        SelectionBox = null;
        switch (ended)
        {
            case MapPress.Pending(var id, _, var narrows):
                if (narrows) Select([id]);
                break;
            case MapPress.Drag(var ids, _):
                if (landing is null) return;
                if (Has(modifiers, ModifierKeys.Alt))
                {
                    Copy(ids, landing.Place);
                }
                else
                {
                    Change(map => map.Move(ids, landing.Place));
                    Select(ids);
                }
                break;
            case MapPress.Relationship(var from):
                RelationshipEnd = null;
                IsDrawingRelationship = false;
                if (Layout.TopicAt(point) is not { } to || to == from) return;
                var made = NewId();
                Change(map => map.AddRelation(from, to, () => made));
                if (Document.Relations.Any(relation => relation.Id == made)) Select([made]);
                break;
        }
    }

    /// <summary>
    /// Put a copy of topics and everything under them at a place, as one
    /// step, and select what was put there.
    /// </summary>
    private void Copy(HashSet<string> ids, MapPlace drop)
    {
        // A drop counts its parent's children without what is dragged, as
        // a move takes it out first. A copy leaves it where it is, and so
        // is put before the same child counted with it.
        var place = drop;
        if (drop is MapPlace.Child(var parent, { } index, var side))
        {
            var all = Document.ChildrenOf(parent);
            var kept = all.Where(id => !ids.Contains(id)).ToList();
            var before = index < kept.Count ? all.IndexOf(kept[Math.Max(index, 0)]) : -1;
            place = new MapPlace.Child(parent, before < 0 ? null : before, side);
        }
        var fragment = Document.Fragment(ids);
        var grafted = Graft(fragment, place);
        if (grafted.Count > 0) Select(grafted);
    }

    /// <summary>
    /// Put a copy of a fragment at a place, as one step. Every id the copy
    /// takes is made before the change, which must make the same map each
    /// time it is run. Returns the new ids of what was put there.
    /// </summary>
    internal List<string> Graft(MindMapDocument fragment, MapPlace place, Action<MindMapDocument, List<string>>? then = null)
    {
        var count = fragment.DescendantsOf(fragment.RootId).Count + fragment.Boundaries.Count + fragment.Relations.Count;
        var names = Enumerable.Range(0, count).Select(_ => NewId()).ToList();
        List<string> grafted = [];
        Change(map =>
        {
            var next = 0;
            grafted = map.Graft(fragment, place, () => next < names.Count ? names[next++] : "");
            // What else is done to the map in the same step.
            if (grafted.Count > 0) then?.Invoke(map, grafted);
        });
        return [.. grafted.Where(Document.Topics.ContainsKey)];
    }

    // Escape

    /// <summary>
    /// Let go of what the mouse is doing with nothing done: Escape. The
    /// next letting go of the button does nothing. False when nothing was
    /// in hand, and Escape goes on to mean what it means with no drag.
    /// </summary>
    public bool CancelPointer()
    {
        var ended = Press;
        var wasDrawing = IsDrawingRelationship;
        Press = NoPress;
        Drop = null;
        SelectionBox = null;
        RelationshipEnd = null;
        IsDrawingRelationship = false;
        switch (ended)
        {
            case MapPress.Box(_, var selected):
                // As the selection was before the box.
                Select(selected);
                return true;
            case MapPress.Drag or MapPress.Pan or MapPress.Relationship:
                return true;
            default:
                return wasDrawing;
        }
    }

    // The pointer moving

    /// <summary>
    /// The pointer moved with no button down: its topic shows its fold dot,
    /// and so does the topic whose dot it is over.
    /// </summary>
    public void PointerMoved(Point point) =>
        Hovered = Layout.TopicAt(point) ?? Layout.ToggleAt(point, ReachOf(MapMetrics.Standard.FoldDotRadius));
}
