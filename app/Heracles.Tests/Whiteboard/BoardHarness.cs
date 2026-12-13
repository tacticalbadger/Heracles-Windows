using System.Reflection;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using Heracles.Editor;
using Heracles.Tests.Editor;
using Heracles.Whiteboard;

namespace Heracles.Tests.Whiteboard;

/// <summary>A clipboard of a test's own: never the system's, whatever a test goes on to ask.</summary>
internal sealed class TestClipboard : IBoardClipboard
{
    private IDataObject? held;

    public long Change { get; private set; }

    public IDataObject? Read() => held;

    public void Write(IDataObject data) => Put(data);

    /// <summary>Something copied somewhere else.</summary>
    public void Put(IDataObject? data)
    {
        held = data;
        Change++;
    }

    public string? Text(string format) => held?.GetDataPresent(format) == true ? held.GetData(format) as string : null;
}

/// <summary>
/// A whiteboard's surface laid out as a pane 900 by 700 would lay it out,
/// in no window at all, with the test standing in for the app around it.
/// Made and used inside <see cref="Sta.Run"/>.
/// </summary>
internal sealed class BoardHarness : IWhiteboardHost
{
    public WhiteboardController Board { get; }

    public int Changes { get; private set; }

    public int Focuses { get; private set; }

    /// <summary>How many times the board said it was about to be worked on.</summary>
    public int Uses { get; private set; }

    public List<string> Opened { get; } = [];

    public List<bool> OpenedBeside { get; } = [];

    public Dictionary<string, string> Titles { get; } = new() { ["note-1"] = "Trip plan" };

    public TestHost Cards { get; } = new();

    public TestClipboard Clipboard { get; } = new();

    public IBlockEditorHost? EditorHost => Cards;

    public BoardHarness(string? json = null, double width = 900, double height = 700)
    {
        Board = new WhiteboardController(Things.Ids("n")) { Host = this, Clipboard = Clipboard };
        Layout(width, height);
        if (json is not null) Board.Load(json);
        Settle();
    }

    public BoardHarness(params BoardItem[] items) : this(new BoardDocument(items).Json)
    {
    }

    /// <summary>Give the pane a size, as a window would.</summary>
    public void Layout(double width = 900, double height = 700) => Views.Layout(Board.Surface, width, height);

    /// <summary>Let the views catch up with what was done.</summary>
    public void Settle()
    {
        Board.Surface.UpdateLayout();
        Views.Pump();
        Board.Surface.UpdateLayout();
    }

    public void WhiteboardDidChange(WhiteboardController board) => Changes++;

    public void WhiteboardDidFocus(WhiteboardController board) => Focuses++;

    public void WhiteboardWillBeUsed(WhiteboardController board) => Uses++;

    public Note? NoteNamed(WhiteboardController board, string noteId) =>
        Titles.TryGetValue(noteId, out var title) ? new Note(noteId, NoteKind.Page, null, title, null, 0, false, false, false, "", "") : null;

    public void Open(WhiteboardController board, string noteId, bool beside)
    {
        Opened.Add(noteId);
        OpenedBeside.Add(beside);
    }

    /// <summary>The views of the things on the board, back to front.</summary>
    public IReadOnlyList<BoardItemView> ThingViews => Board.Surface.Canvas.Things;

    /// <summary>What can be seen of the board, in the board's own measure.</summary>
    public Rect Visible => Board.VisibleBoard;

    public Rect Frame(string id) => Board.Document.FrameOf(id, Board.Layout) ?? Rect.Empty;

    public Point Middle(string id)
    {
        var frame = Frame(id);
        return new Point(frame.X + frame.Width / 2, frame.Y + frame.Height / 2);
    }

    public T View<T>(string id) where T : BoardItemView =>
        Board.ViewOf(id) as T ?? throw new InvalidOperationException($"{id} is not shown by a {typeof(T).Name}");

    public WhiteboardCardView Card(string id) => View<WhiteboardCardView>(id);

    /// <summary>The card that is being typed in, for typing in it and pressing its keys.</summary>
    public EditorHarness Typing =>
        new(Board.EditingCardView?.Editor ?? throw new InvalidOperationException("no card is being typed in"));

    /// <summary>The words of a card, a block to a line.</summary>
    public string Words(string id) =>
        Board.Document.Item(id)?.Kind is BoardKind.Card card ? BoardDocument.PlainText(card.Blocks) : throw new InvalidOperationException($"{id} is no card");

    // The mouse, as the surface passes it on

    /// <summary>Press and let go in one place.</summary>
    public void Click(Point at, ModifierKeys modifiers = ModifierKeys.None, int clicks = 1)
    {
        Board.PointerDown(at, modifiers, clicks);
        Board.PointerUp(at, modifiers);
        Settle();
    }

    public void DoubleClick(Point at, ModifierKeys modifiers = ModifierKeys.None)
    {
        Click(at, modifiers);
        Click(at, modifiers, clicks: 2);
    }

    /// <summary>Press, move through some places, and let go at the last.</summary>
    public void Drag(Point from, Point to, ModifierKeys modifiers = ModifierKeys.None, int steps = 4, bool letGo = true)
    {
        Board.PointerDown(from, modifiers);
        for (var step = 1; step <= steps; step++)
        {
            Board.PointerDragged(new Point(from.X + (to.X - from.X) * step / steps, from.Y + (to.Y - from.Y) * step / steps), modifiers);
        }
        if (letGo) Board.PointerUp(to, modifiers);
        Settle();
    }

    /// <summary>The kind of the one thing a test asks about.</summary>
    public BoardKind? Kind(string id) => Board.Document.Item(id)?.Kind;

    /// <summary>
    /// The view in front at a point of the pane: what a click there is
    /// given to. Found as the framework finds it, passing over whatever is
    /// hidden or lets the pointer through, without asking whether the view
    /// is on a screen: these are in no window.
    /// </summary>
    public DependencyObject? Front(Point onScreen)
    {
        DependencyObject? front = null;
        VisualTreeHelper.HitTest(
            Board.Surface,
            at => at is UIElement { Visibility: not Visibility.Visible } or UIElement { IsHitTestVisible: false }
                ? HitTestFilterBehavior.ContinueSkipSelfAndChildren
                : HitTestFilterBehavior.Continue,
            hit =>
            {
                front = hit.VisualHit;
                return HitTestResultBehavior.Stop;
            },
            new PointHitTestParameters(onScreen));
        return front;
    }

    /// <summary>A point of the board as a point of the pane.</summary>
    public Point OnScreen(Point onBoard) => new((onBoard.X - Board.Origin.X) * Board.Zoom, (onBoard.Y - Board.Origin.Y) * Board.Zoom);

    /// <summary>
    /// What Windows tells a view about a drag over it. Nothing public makes
    /// one, so this makes it the way the framework does.
    /// </summary>
    public static DragEventArgs DragArgs(RoutedEvent what, IDataObject data, UIElement over, Point at, DragDropEffects allowed = DragDropEffects.Move | DragDropEffects.Copy)
    {
        var make = typeof(DragEventArgs).GetConstructors(BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)
            .Single(constructor => constructor.GetParameters().Length == 5);
        var args = (DragEventArgs)make.Invoke([data, DragDropKeyStates.LeftMouseButton, allowed, over, at]);
        args.RoutedEvent = what;
        return args;
    }
}

internal static partial class MoreThings
{
    /// <summary>A card holding one paragraph.</summary>
    public static BoardItem Card(string id, double x, double y, string text, double width = 320, BoardColor? color = null, double least = 0)
    {
        var block = JsonValue.Parse(
            $$"""{"type":"paragraph","attrs":{"blockId":"{{id}}-p"},"content":[{"type":"text","text":"{{text}}"}]}""")!;
        return new BoardItem(id, new BoardKind.Card(new Rect(x, y, width, least), color, [block]));
    }
}
