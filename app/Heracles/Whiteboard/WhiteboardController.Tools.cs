using System.Windows.Input;

namespace Heracles.Whiteboard;

/// <summary>A thing that a tool is making, while the mouse is down.</summary>
internal abstract record BoardMaking
{
    /// <summary>A card or a sticky note, made when the mouse comes up.</summary>
    public sealed record Card(Point Start, bool Sticky) : BoardMaking;

    /// <summary>
    /// A shape, which is on the board from the moment the drag begins.
    /// <paramref name="Id"/> is null until then.
    /// </summary>
    public sealed record Shape(BoardShape Outline, Point Start, string? Id, BoardDocument Before) : BoardMaking;

    public sealed record Arrow(Point Start, BoardEnd From, string? Id, BoardDocument Before) : BoardMaking;

    public sealed record Ink(string Id, BoardDocument Before) : BoardMaking;
}

// The tools that make things: a card, a sticky note, a shape, an arrow and
// the pen. After one thing is made the tool is Select again, except the
// pen, which stays in hand.
internal sealed partial class WhiteboardController
{
    public const double CardWidth = 320;
    public const double StickySide = 200;
    public static readonly Size ShapeSize = new(160, 100);

    /// <summary>An arrow shorter than this on the screen is a slip, not an arrow.</summary>
    private const double LeastArrow = 8;

    private bool IsDrag(Point start, Point point) => Far(point, start) * Zoom >= Slop;

    // Down

    private void BeginMaking(Point point, ModifierKeys modifiers)
    {
        Select([]);
        switch (Tool.Kind)
        {
            case BoardTool.Kinds.Card:
                drag = new BoardDrag.Making(new BoardMaking.Card(point, Sticky: false));
                break;
            case BoardTool.Kinds.Sticky:
                drag = new BoardDrag.Making(new BoardMaking.Card(point, Sticky: true));
                break;
            case BoardTool.Kinds.Shape:
                drag = new BoardDrag.Making(new BoardMaking.Shape(Tool.Outline, point, null, Document));
                break;
            case BoardTool.Kinds.Arrow:
            {
                var from = Joinable(point, Document, null) is { } on ? BoardEnd.On(on) : BoardEnd.At(point);
                drag = new BoardDrag.Making(new BoardMaking.Arrow(point, from, null, Document));
                break;
            }
            case BoardTool.Kinds.Pen:
            {
                // A touch of the pen is a dot, so the stroke is there at once.
                var before = Document;
                var id = NewId();
                BeginStep();
                SetWithinStep(Document.Add(new BoardItem(id, new BoardKind.Ink([point], BoardDocument.StrokeWidth, Color))));
                drag = new BoardDrag.Making(new BoardMaking.Ink(id, before));
                break;
            }
        }
    }

    // Dragged

    private void ContinueMaking(Point point, ModifierKeys modifiers)
    {
        if (drag is not BoardDrag.Making(var making)) return;
        switch (making)
        {
            case BoardMaking.Card(var start, var sticky):
                // A card is made when the mouse comes up. Until then the
                // box shows how wide it will be.
                if (!sticky && IsDrag(start, point))
                {
                    Box = new Rect(Math.Min(start.X, point.X), Math.Min(start.Y, point.Y), Math.Abs(point.X - start.X), 1);
                }
                break;
            case BoardMaking.Shape shape:
            {
                var id = shape.Id;
                if (id is null)
                {
                    if (!IsDrag(shape.Start, point)) return;
                    id = NewId();
                    BeginStep();
                    drag = new BoardDrag.Making(shape with { Id = id });
                }
                SetWithinStep(shape.Before.Add(new BoardItem(id, new BoardKind.Shape(Sized(new Rect(shape.Start, point)), shape.Outline, Color))));
                break;
            }
            case BoardMaking.Arrow arrow:
            {
                var id = arrow.Id;
                if (id is null)
                {
                    if (!IsDrag(arrow.Start, point)) return;
                    id = NewId();
                    BeginStep();
                    drag = new BoardDrag.Making(arrow with { Id = id });
                }
                var target = Joinable(point, arrow.Before, null);
                // An arrow does not join a thing to itself.
                if (arrow.From.Item is { } begun && begun == target) target = null;
                JoinTarget = target;
                var to = target is null ? BoardEnd.At(point) : BoardEnd.On(target);
                SetWithinStep(arrow.Before.Add(new BoardItem(id, new BoardKind.Arrow(arrow.From, to, BoardHeads.End, Color))));
                break;
            }
            case BoardMaking.Ink(var id, _):
            {
                if (Document.Item(id) is not { Kind: BoardKind.Ink ink } || (ink.Points.Length > 0 && ink.Points[^1] == point)) return;
                SetWithinStep(Document.WithKind(id, ink with { Points = ink.Points.Add(point) }));
                break;
            }
        }
    }

    /// <summary>A shape is never smaller than the least a thing may be.</summary>
    private static Rect Sized(Rect rect) =>
        new(rect.X, rect.Y, Math.Max(rect.Width, BoardDocument.LeastSide), Math.Max(rect.Height, BoardDocument.LeastSide));

    // Up

    private void FinishMaking(BoardMaking making, Point point, ModifierKeys modifiers)
    {
        switch (making)
        {
            case BoardMaking.Card(var start, var sticky):
            {
                Rect frame;
                if (sticky)
                {
                    frame = new Rect(start.X, start.Y, StickySide, StickySide);
                }
                else if (IsDrag(start, point))
                {
                    // As wide as the drag, and as tall as its text.
                    frame = new Rect(Math.Min(start.X, point.X), Math.Min(start.Y, point.Y), Math.Max(Math.Abs(point.X - start.X), BoardDocument.LeastSide), 0);
                }
                else
                {
                    frame = new Rect(start.X, start.Y, CardWidth, 0);
                }
                MakeCard(NewId(), frame, sticky ? StickyColor : null);
                break;
            }
            case BoardMaking.Shape shape:
                if (shape.Id is { } drawn)
                {
                    Finish(drawn);
                }
                else
                {
                    // A click: one of the usual size, with its middle where the click was.
                    var made = NewId();
                    var frame = new Rect(shape.Start.X - ShapeSize.Width / 2, shape.Start.Y - ShapeSize.Height / 2, ShapeSize.Width, ShapeSize.Height);
                    Change(board => board.Add(new BoardItem(made, new BoardKind.Shape(frame, shape.Outline, Color))));
                    Finish(made);
                }
                break;
            case BoardMaking.Arrow arrow:
                // A click makes no arrow, and the tool stays in hand.
                if (arrow.Id is not { } line) return;
                if (Document.EndsOfArrow(line, Layout) is { } ends && Far(ends.To, ends.From) * Zoom < LeastArrow)
                {
                    // Too short to see: it was not meant.
                    SetWithinStep(arrow.Before);
                    ForgetStep();
                    return;
                }
                Finish(line);
                break;
            case BoardMaking.Ink(var id, _):
                // The pen stays in hand, and nothing is selected: the next
                // stroke begins wherever it is put down.
                if (Document.Item(id) is not { Kind: BoardKind.Ink ink }) return;
                SetWithinStep(Document.WithKind(id, ink with { Points = BoardInk.Thinned(ink.Points) }));
                break;
        }
    }

    /// <summary>One thing was made: it is selected, and the tool is put down.</summary>
    private void Finish(string made)
    {
        Tool = BoardTool.Select;
        Select([made]);
    }

    private void MakeCard(string id, Rect frame, BoardColor? color)
    {
        Change(board => board.Add(new BoardItem(id, new BoardKind.Card(frame, color))));
        Finish(id);
        // A card is made to be typed in.
        BeginEditing(id);
    }

    /// <summary>A double-click on empty canvas, with no tool in hand, makes a card.</summary>
    private void DoubleClickOnCanvas(Point point) => MakeCard(NewId(), new Rect(point.X, point.Y, CardWidth, 0), null);
}
