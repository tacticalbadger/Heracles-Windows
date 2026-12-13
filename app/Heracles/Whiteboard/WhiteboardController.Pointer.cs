using System.Collections.Immutable;
using System.Windows.Input;

namespace Heracles.Whiteboard;

internal enum BoardSide
{
    Top,
    Bottom,
    Left,
    Right,
}

/// <summary>Something of a selected thing that a drag takes hold of.</summary>
internal readonly record struct BoardHandle
{
    public enum Kinds
    {
        Corner,
        Side,
        ArrowEnd,
    }

    public Kinds Kind { get; private init; }

    public bool Top { get; private init; }

    public bool Left { get; private init; }

    public BoardSide Edge { get; private init; }

    public bool From { get; private init; }

    public static BoardHandle Corner(bool top, bool left) => new() { Kind = Kinds.Corner, Top = top, Left = left };

    public static BoardHandle Side(BoardSide side) => new() { Kind = Kinds.Side, Edge = side };

    public static BoardHandle ArrowEnd(bool from) => new() { Kind = Kinds.ArrowEnd, From = from };
}

/// <summary>What a press of the mouse has begun.</summary>
internal abstract record BoardDrag
{
    public sealed record Nothing : BoardDrag;

    public static readonly BoardDrag None = new Nothing();

    /// <summary>Pressed on a thing. A move, once the pointer has gone far enough.</summary>
    public sealed record Pending(Point Start) : BoardDrag;

    /// <summary>
    /// <paramref name="Before"/> is the board at the press, and
    /// <paramref name="Original"/> the board the move is worked out from:
    /// the same, unless a copy was made first.
    /// </summary>
    public sealed record Move(Point Start, BoardDocument Before, BoardDocument Original, ImmutableHashSet<string> Ids) : BoardDrag;

    public sealed record Box(Point Start, ImmutableHashSet<string> Base) : BoardDrag;

    public sealed record Resize(string Id, BoardHandle Handle, BoardDocument Original, Rect Frame) : BoardDrag;

    public sealed record ArrowEnd(string Id, bool From, BoardDocument Original) : BoardDrag;

    public sealed record Pan(Point Last) : BoardDrag;

    /// <summary>A thing being made by a tool: see the part on tools.</summary>
    public sealed record Making(BoardMaking What) : BoardDrag;
}

// What the mouse does on a board. The surface calls these from its mouse
// events, with the pointer's place on the board. There is no loop here
// waiting for events, so a test can make the same calls.
internal sealed partial class WhiteboardController
{
    /// <summary>What a press of the mouse has begun, until it is let go.</summary>
    private BoardDrag drag = BoardDrag.None;

    /// <summary>Space is held: a drag moves the canvas.</summary>
    public bool IsSpaceDown { get; set; }

    /// <summary>The arrow keys are being pressed one after another: one step.</summary>
    private bool isNudging;

    /// <summary>How near counts as on: six units as the screen shows them.</summary>
    public double Reach => 6 / Math.Max(Zoom, 0.01);

    /// <summary>How far the pointer goes, on the screen, before a press is a drag.</summary>
    private const double Slop = 3;

    private static double Far(Point a, Point b) => (a - b).Length;

    // Handles

    /// <summary>
    /// Where the handles of what is selected are: the eight of one card or
    /// shape selected alone, or the two sides of a link.
    /// </summary>
    public IReadOnlyList<Point> HandlePoints() => [.. Handles().Select(handle => handle.Point)];

    private List<(BoardHandle Handle, Point Point)> Handles()
    {
        if (!IsEditable || Selection.Count != 1 || Document.Item(Selection.First()) is not { } item
            || Document.FrameOf(item, Layout) is not { } frame)
        {
            return [];
        }
        var midX = frame.X + frame.Width / 2;
        var midY = frame.Y + frame.Height / 2;
        List<(BoardHandle, Point)> sides =
        [
            (BoardHandle.Side(BoardSide.Left), new Point(frame.Left, midY)), (BoardHandle.Side(BoardSide.Right), new Point(frame.Right, midY)),
        ];
        switch (item.Kind)
        {
            case BoardKind.Card or BoardKind.Shape:
                return
                [
                    (BoardHandle.Corner(top: true, left: true), frame.TopLeft),
                    (BoardHandle.Corner(top: true, left: false), frame.TopRight),
                    (BoardHandle.Corner(top: false, left: true), frame.BottomLeft),
                    (BoardHandle.Corner(top: false, left: false), frame.BottomRight),
                    (BoardHandle.Side(BoardSide.Top), new Point(midX, frame.Top)),
                    (BoardHandle.Side(BoardSide.Bottom), new Point(midX, frame.Bottom)),
                    .. sides,
                ];
            case BoardKind.Link:
                return sides;
            default:
                return [];
        }
    }

    /// <summary>The handle at a point, if one of what is selected is there.</summary>
    public BoardHandle? HandleAt(Point point)
    {
        if (!IsEditable || Selection.Count != 1 || Document.Item(Selection.First()) is not { } item) return null;
        var near = Reach * 1.2;
        if (item.Kind.IsArrow)
        {
            if (Document.EndsOf(item, Layout) is not { } ends) return null;
            if (Far(point, ends.To) <= near) return BoardHandle.ArrowEnd(from: false);
            if (Far(point, ends.From) <= near) return BoardHandle.ArrowEnd(from: true);
            return null;
        }
        foreach (var (handle, at) in Handles())
        {
            if (Far(point, at) <= near) return handle;
        }
        return null;
    }

    // Down

    public void PointerDown(Point point, ModifierKeys modifiers = ModifierKeys.None, int clicks = 1)
    {
        isNudging = false;
        drag = BoardDrag.None;
        // A click in the card being typed in, where it has no text, goes on
        // typing: a sticky note is mostly empty, and a click there is how a
        // person goes back to it.
        if (EditingCard is { } typing && Tool == BoardTool.Select && !IsSpaceDown && HandleAt(point) is null
            && Document.ItemAt(point, Layout, Reach) == typing && ViewOf(typing) is WhiteboardCardView card)
        {
            PlaceCaret(card, point);
            return;
        }
        EndEditingIfNeeded();
        if (IsSpaceDown)
        {
            drag = new BoardDrag.Pan(point);
            return;
        }
        if (Tool != BoardTool.Select && IsEditable)
        {
            BeginMaking(point, modifiers);
            return;
        }
        if (HandleAt(point) is { } handle && Selection.First() is { } held && Document.FrameOf(held, Layout) is { } frame)
        {
            BeginStep();
            drag = handle.Kind == BoardHandle.Kinds.ArrowEnd
                ? new BoardDrag.ArrowEnd(held, handle.From, Document)
                : new BoardDrag.Resize(held, handle, Document, frame);
            return;
        }
        var shift = (modifiers & ModifierKeys.Shift) != 0;
        if (Document.ItemAt(point, Layout, Reach) is { } id)
        {
            if (clicks >= 2)
            {
                DoubleClick(id, point, modifiers);
                return;
            }
            var group = Document.WithGroups([id]);
            if (shift)
            {
                Select(Selection.IsSupersetOf(group) ? Selection.Except(group) : Selection.Union(group));
                return;
            }
            if (!Selection.Contains(id)) Select(group);
            if (IsEditable) drag = new BoardDrag.Pending(point);
            return;
        }
        if (clicks >= 2 && IsEditable)
        {
            DoubleClickOnCanvas(point);
            return;
        }
        if (!shift) Select([]);
        drag = new BoardDrag.Box(point, shift ? Selection : []);
    }

    private void DoubleClick(string id, Point point, ModifierKeys modifiers)
    {
        if (Document.Item(id) is not { } item) return;
        switch (item.Kind)
        {
            case BoardKind.Link link:
                Host?.Open(this, link.NoteId, beside: (modifiers & ModifierKeys.Control) != 0);
                break;
            case BoardKind.Card:
                Select([id]);
                BeginEditing(id, point);
                break;
            default:
                Select(Document.WithGroups([id]));
                break;
        }
    }

    // Dragged

    public void PointerDragged(Point point, ModifierKeys modifiers = ModifierKeys.None)
    {
        switch (drag)
        {
            case BoardDrag.Pending(var start):
            {
                if (Far(point, start) * Zoom < Slop) return;
                var before = Document;
                BeginStep();
                var ids = Selection;
                if ((modifiers & ModifierKeys.Alt) != 0)
                {
                    // A copy is made, and the copy is what moves.
                    var (copied, made) = Document.Paste(Document.Copied(Selection, Layout), default, NewId);
                    ids = made;
                    SetWithinStep(copied);
                    Select(ids);
                }
                drag = new BoardDrag.Move(start, before, Document, ids);
                MoveTo(point, modifiers);
                break;
            }
            case BoardDrag.Move:
                MoveTo(point, modifiers);
                break;
            case BoardDrag.Box(var start, var kept):
            {
                var dragged = new Rect(start, point);
                Box = dragged;
                Select(kept.Union(Document.ItemsTouching(dragged, Layout)));
                break;
            }
            case BoardDrag.Resize(var id, var handle, var original, var frame):
                ResizeTo(id, handle, frame, original, point, modifiers);
                break;
            case BoardDrag.ArrowEnd(var id, var from, var original):
            {
                var target = Joinable(point, original, id);
                JoinTarget = target;
                SetWithinStep(original.SetEnd(target is null ? BoardEnd.At(point) : BoardEnd.On(target), id, from));
                break;
            }
            case BoardDrag.Pan(var last):
                // The canvas moves under the pointer, so the same place on
                // the screen is the same place on the board again afterwards.
                Pan(last - point);
                break;
            case BoardDrag.Making:
                ContinueMaking(point, modifiers);
                break;
        }
    }

    /// <summary>
    /// The frames of what things are lined up with: what has an inside, is
    /// not among those being moved, and is in view or near it.
    /// </summary>
    private List<Rect> SnapTargets(BoardDocument board, ISet<string> not)
    {
        var near = VisibleBoard;
        near.Inflate(200, 200);
        var targets = new List<Rect>();
        foreach (var item in board.Items)
        {
            if (not.Contains(item.Id) || !item.Kind.IsSolid || board.FrameOf(item, Layout) is not { } frame) continue;
            if (frame.IntersectsWith(near)) targets.Add(frame);
        }
        return targets;
    }

    private void MoveTo(Point point, ModifierKeys modifiers)
    {
        if (drag is not BoardDrag.Move(var start, _, var original, var ids)) return;
        var offset = point - start;
        IReadOnlyList<BoardGuide> lines = [];
        // Control held turns snapping off.
        if ((modifiers & ModifierKeys.Control) == 0)
        {
            Rect? moving = null;
            foreach (var id in ids)
            {
                if (original.Item(id) is not { Kind.IsSolid: true } item || original.FrameOf(item, Layout) is not { } frame) continue;
                moving = moving is { } so ? Rect.Union(so, frame) : frame;
            }
            if (moving is { } all)
            {
                all.Offset(offset);
                var snapped = BoardSnap.Move(all, SnapTargets(original, ids), Reach);
                offset += snapped.Offset;
                lines = snapped.Guides;
            }
        }
        Guides = lines;
        SetWithinStep(original.Move(ids, offset));
    }

    private void ResizeTo(string id, BoardHandle handle, Rect frame, BoardDocument original, Point point, ModifierKeys modifiers)
    {
        const double Least = BoardDocument.LeastSide;
        bool movesLeft = false, movesRight = false, movesTop = false, movesBottom = false;
        switch (handle.Kind)
        {
            case BoardHandle.Kinds.Corner:
                movesTop = handle.Top;
                movesBottom = !handle.Top;
                movesLeft = handle.Left;
                movesRight = !handle.Left;
                break;
            case BoardHandle.Kinds.Side:
                movesLeft = handle.Edge == BoardSide.Left;
                movesRight = handle.Edge == BoardSide.Right;
                movesTop = handle.Edge == BoardSide.Top;
                movesBottom = handle.Edge == BoardSide.Bottom;
                break;
            default:
                return;
        }
        var x = point.X;
        var y = point.Y;
        var lines = new List<BoardGuide>();
        if ((modifiers & ModifierKeys.Control) == 0)
        {
            var targets = SnapTargets(original, new HashSet<string> { id });
            if (movesLeft || movesRight)
            {
                var snapped = BoardSnap.Edge(x, vertical: true, targets, Reach);
                x = snapped.Value;
                if (snapped.Guide is { } guide) lines.Add(guide);
            }
            if (movesTop || movesBottom)
            {
                var snapped = BoardSnap.Edge(y, vertical: false, targets, Reach);
                y = snapped.Value;
                if (snapped.Guide is { } guide) lines.Add(guide);
            }
        }
        Guides = lines;

        double left = frame.Left, right = frame.Right, top = frame.Top, bottom = frame.Bottom;
        // The edge that moves never passes the one that stays.
        if (movesLeft) left = Math.Min(x, right - Least);
        if (movesRight) right = Math.Max(x, left + Least);
        if (movesTop) top = Math.Min(y, bottom - Least);
        if (movesBottom) bottom = Math.Max(y, top + Least);
        var kind = original.Item(id)?.Kind;
        // With Shift a shape keeps its proportions, from the corner that stays.
        if ((modifiers & ModifierKeys.Shift) != 0 && handle.Kind == BoardHandle.Kinds.Corner && kind is BoardKind.Shape && frame.Width > 0)
        {
            var kept = (right - left) * frame.Height / frame.Width;
            if (movesTop) top = bottom - kept;
            else bottom = top + kept;
        }
        var height = bottom - top;
        // A card's side sets its width and nothing else. The least it may
        // be tall is as it was kept, not as tall as its text made it.
        if (!movesTop && !movesBottom && kind is BoardKind.Card card) height = card.Frame.Height;
        SetWithinStep(original.Resize(id, new Rect(left, top, right - left, Math.Max(height, 0))));
    }

    /// <summary>The thing an arrow's end at this point would be on.</summary>
    public string? Joinable(Point point, BoardDocument board, string? notArrow)
    {
        for (var index = board.Items.Length - 1; index >= 0; index--)
        {
            var item = board.Items[index];
            if (item.Id != notArrow && item.Kind.IsSolid && board.FrameOf(item, Layout) is { } frame && frame.Contains(point)) return item.Id;
        }
        return null;
    }

    // Up

    public void PointerUp(Point point, ModifierKeys modifiers = ModifierKeys.None)
    {
        var ended = drag;
        drag = BoardDrag.None;
        Guides = [];
        Box = null;
        JoinTarget = null;
        switch (ended)
        {
            case BoardDrag.Move move:
                if (Document.Equals(move.Before)) ForgetStep();
                break;
            case BoardDrag.Resize resize:
                if (Document.Equals(resize.Original)) ForgetStep();
                break;
            case BoardDrag.ArrowEnd end:
                if (Document.Equals(end.Original)) ForgetStep();
                break;
            case BoardDrag.Making making:
                FinishMaking(making.What, point, modifiers);
                break;
        }
    }

    /// <summary>True while a press of the mouse is doing something that is not over.</summary>
    internal bool IsDragging => drag is not BoardDrag.Nothing;

    /// <summary>The wheel was pressed: a drag moves the canvas, whatever tool is in hand.</summary>
    public void BeginPan(Point point)
    {
        isNudging = false;
        drag = new BoardDrag.Pan(point);
    }

    // For whoever cannot point: a screen reader, and the checks

    /// <summary>
    /// What a click in the middle of what is in view does. With a tool in
    /// hand, its thing is made there.
    /// </summary>
    public void ClickInTheMiddle()
    {
        var visible = VisibleBoard;
        var middle = new Point(Math.Round(visible.X + visible.Width / 2), Math.Round(visible.Y + visible.Height / 2));
        Host?.WhiteboardWillBeUsed(this);
        PointerDown(middle);
        PointerUp(middle);
    }

    /// <summary>
    /// What a double-click on a thing does: a card is typed in, a link's
    /// note is opened, and anything else is selected.
    /// </summary>
    public void Activate(string id)
    {
        if (Document.Item(id) is not { } item || item.Kind.IsUnknown) return;
        Host?.WhiteboardWillBeUsed(this);
        switch (item.Kind)
        {
            case BoardKind.Link link:
                Host?.Open(this, link.NoteId, beside: false);
                break;
            case BoardKind.Card:
                EndEditingIfNeeded();
                Select([id]);
                BeginEditing(id);
                break;
            default:
                EndEditingIfNeeded();
                Select(Document.WithGroups([id]));
                break;
        }
    }
}
