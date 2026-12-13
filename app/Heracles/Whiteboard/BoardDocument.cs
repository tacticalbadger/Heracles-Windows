using System.Collections.Immutable;
using Heracles.Editor;

namespace Heracles.Whiteboard;

/// <summary>
/// The colours a thing on a board can have. Each is drawn in a colour of
/// that name that follows light and dark.
/// </summary>
internal enum BoardColor
{
    Gray,
    Red,
    Orange,
    Yellow,
    Green,
    Teal,
    Blue,
    Purple,
    Pink,
}

internal enum BoardShape
{
    Rectangle,
    Ellipse,
    Diamond,
}

/// <summary>Which ends of an arrow have a head.</summary>
internal enum BoardHeads
{
    End,
    Both,
    None,
}

/// <summary>One end of an arrow: on a thing, which it then follows, or at a point.</summary>
internal readonly record struct BoardEnd
{
    /// <summary>The thing the end is on. Null for an end at a point.</summary>
    public string? Item { get; }

    /// <summary>Where the end is, when it is on nothing.</summary>
    public Point Point { get; }

    private BoardEnd(string? item, Point point)
    {
        Item = item;
        Point = point;
    }

    public static BoardEnd On(string item) => new(item, default);

    public static BoardEnd At(Point point) => new(null, point);

    public static BoardEnd At(double x, double y) => new(null, new Point(x, y));
}

/// <summary>What a thing on a board is.</summary>
internal abstract record BoardKind
{
    /// <summary>
    /// A card of note content. The frame's height is the least the card may
    /// be, and 0 for a card as tall as its text: a card is never shorter
    /// than its text. A sticky note is a card with a colour.
    /// </summary>
    public sealed record Card(Rect Frame, BoardColor? Color, ImmutableArray<JsonValue> Blocks) : BoardKind
    {
        public Card(Rect frame, BoardColor? color = null)
            : this(frame, color, [])
        {
        }

        public bool Equals(Card? other) =>
            other is not null && Frame == other.Frame && Color == other.Color && Blocks.SequenceEqual(other.Blocks);

        public override int GetHashCode() => HashCode.Combine(Frame, Color, Blocks.Length);
    }

    /// <summary>A note of the library, shown as its icon and name.</summary>
    public sealed record Link(Point Origin, double Width, string NoteId) : BoardKind;

    public sealed record Shape(Rect Frame, BoardShape Outline, BoardColor Color) : BoardKind;

    public sealed record Arrow(BoardEnd From, BoardEnd To, BoardHeads Heads, BoardColor Color) : BoardKind;

    /// <summary>A stroke of the pen.</summary>
    public sealed record Ink(ImmutableArray<Point> Points, double Width, BoardColor Color) : BoardKind
    {
        public bool Equals(Ink? other) =>
            other is not null && Width == other.Width && Color == other.Color && Points.SequenceEqual(other.Points);

        public override int GetHashCode() => HashCode.Combine(Width, Color, Points.Length);
    }

    /// <summary>Something this version does not know, kept as it was written.</summary>
    public sealed record Unknown(JsonValue Node) : BoardKind;

    public bool IsUnknown => this is Unknown;

    public bool IsArrow => this is Arrow;

    public bool IsCard => this is Card;

    /// <summary>The colour of a card. Null for a card with none, and for what is not a card.</summary>
    public BoardColor? CardColor => (this as Card)?.Color;

    /// <summary>
    /// True for what has an inside: what an arrow can join, and what other
    /// things are lined up with.
    /// </summary>
    public bool IsSolid => this is Card or Link or Shape;
}

/// <summary>One thing on a board.</summary>
/// <param name="Group">The group it is in, if it is in one.</param>
internal sealed record BoardItem(string Id, BoardKind Kind, string? Group = null);

/// <summary>
/// What is on a whiteboard, back to front.
///
/// It is stored as a document like a page's, whose top-level nodes are the
/// things on the board. The core keeps nodes it does not know, so saving,
/// search and copying are the ones every note has.
///
/// A board never changes: every edit gives another. That is what lets the
/// steps to undo be kept as the boards there were.
/// </summary>
internal sealed partial class BoardDocument : IEquatable<BoardDocument>
{
    /// <summary>Back to front. There is no other record of what is in front of what.</summary>
    public ImmutableArray<BoardItem> Items { get; }

    public BoardDocument(IEnumerable<BoardItem>? items = null)
    {
        Items = items is null ? [] : [.. items];
    }

    public BoardItem? Item(string id) => Items.FirstOrDefault(item => item.Id == id);

    public bool Equals(BoardDocument? other) => other is not null && Items.SequenceEqual(other.Items);

    public override bool Equals(object? other) => Equals(other as BoardDocument);

    public override int GetHashCode() => Items.Length;

    // Measures

    /// <summary>The least a card, a link or a shape is wide, and a shape tall.</summary>
    public const double LeastSide = 40;
    public const double LinkWidth = 260;
    public const double StrokeWidth = 3;

    /// <summary>
    /// No number on a board is further from its origin than this. A number
    /// past it is something else's mistake, and is pulled back.
    /// </summary>
    private const double Farthest = 10_000_000;

    private static string MadeId() => Guid.NewGuid().ToString().ToLowerInvariant();

    // Reading

    /// <summary>
    /// Read a stored document. Null when the text is not a document at
    /// all. Whatever in it is not a thing this version knows is kept, in
    /// its place in the order. <paramref name="newId"/> makes an id for a
    /// thing that has none, or has one another thing already took.
    /// </summary>
    public static BoardDocument? FromJson(string json, Func<string>? newId = null)
    {
        if (JsonValue.Parse(json) is not { } root || root["type"]?.StringValue != "doc") return null;
        newId ??= MadeId;
        var seen = new HashSet<string>();
        var items = new List<BoardItem>();
        foreach (var node in root["content"]?.ArrayValue ?? [])
        {
            var attrs = node["attrs"];
            var id = attrs?["id"]?.StringValue ?? "";
            var kind = KindOf(node);
            // Every thing needs a name of its own here, whoever named it.
            if (id.Length == 0 || seen.Contains(id)) id = newId();
            seen.Add(id);
            var group = attrs?["group"]?.StringValue is { Length: > 0 } named ? named : null;
            items.Add(new BoardItem(id, kind, kind.IsUnknown ? null : group));
        }
        return new BoardDocument(items);
    }

    private static T? Named<T>(string? name) where T : struct, Enum =>
        name is not null && Enum.TryParse<T>(name, ignoreCase: true, out var value) && Enum.IsDefined(value)
            && string.Equals(value.ToString(), name, StringComparison.OrdinalIgnoreCase) && name == name.ToLowerInvariant()
            ? value
            : null;

    private static BoardKind KindOf(JsonValue node)
    {
        var attrs = node["attrs"];
        double Number(string name) => NumberOf(attrs?[name]);
        BoardColor? Color() => Named<BoardColor>(attrs?["color"]?.StringValue);
        Rect Frame(double leastHeight) => new(
            Number("x"), Number("y"), Math.Max(Number("width"), LeastSide), Math.Max(Number("height"), leastHeight));

        switch (node["type"]?.StringValue)
        {
            case "boardCard":
                return new BoardKind.Card(Frame(0), Color(), [.. node["content"]?.ArrayValue ?? []]);
            case "boardLink":
                var width = attrs?["width"] is null ? LinkWidth : Math.Max(Number("width"), LeastSide);
                return new BoardKind.Link(new Point(Number("x"), Number("y")), width, attrs?["noteId"]?.StringValue ?? "");
            case "boardShape":
                return new BoardKind.Shape(
                    Frame(LeastSide), Named<BoardShape>(attrs?["shape"]?.StringValue) ?? BoardShape.Rectangle, Color() ?? BoardColor.Gray);
            case "boardArrow":
                return new BoardKind.Arrow(
                    End(attrs?["from"]), End(attrs?["to"]), Named<BoardHeads>(attrs?["ends"]?.StringValue) ?? BoardHeads.End,
                    Color() ?? BoardColor.Gray);
            case "boardInk":
                var numbers = (attrs?["points"]?.ArrayValue ?? []).Select(NumberOf).ToList();
                var points = ImmutableArray.CreateBuilder<Point>();
                for (var index = 0; index + 1 < numbers.Count; index += 2) points.Add(new Point(numbers[index], numbers[index + 1]));
                var stroke = attrs?["width"] is null ? StrokeWidth : Math.Clamp(Number("width"), 0.5, 40);
                return new BoardKind.Ink(points.ToImmutable(), stroke, Color() ?? BoardColor.Gray);
            default:
                return new BoardKind.Unknown(node);
        }
    }

    private static BoardEnd End(JsonValue? value) =>
        value?["item"]?.StringValue is { Length: > 0 } id ? BoardEnd.On(id) : BoardEnd.At(NumberOf(value?["x"]), NumberOf(value?["y"]));

    /// <summary>A number as written, or 0 for what is no number, held within reach.</summary>
    private static double NumberOf(JsonValue? value) =>
        value?.DoubleValue is { } number && double.IsFinite(number) ? Math.Clamp(number, -Farthest, Farthest) : 0;

    // Writing

    /// <summary>The document to store.</summary>
    public string Json
    {
        get
        {
            var root = new Dictionary<string, JsonValue> { ["type"] = JsonValue.Of("doc") };
            if (Items.Length > 0) root["content"] = JsonValue.ArrayOf(Items.Select(Node));
            return JsonValue.ObjectOf(root).Text;
        }
    }

    private static string Name<T>(T value) where T : struct, Enum => value.ToString().ToLowerInvariant();

    private static JsonValue Node(BoardItem item)
    {
        var attrs = new Dictionary<string, JsonValue> { ["id"] = JsonValue.Of(item.Id) };
        if (item.Group is { } group) attrs["group"] = JsonValue.Of(group);
        var node = new Dictionary<string, JsonValue>();

        void Put(Rect frame)
        {
            attrs["x"] = Half(frame.X);
            attrs["y"] = Half(frame.Y);
            attrs["width"] = Half(frame.Width);
            attrs["height"] = Half(frame.Height);
        }

        switch (item.Kind)
        {
            case BoardKind.Card card:
                node["type"] = JsonValue.Of("boardCard");
                Put(card.Frame);
                attrs["color"] = card.Color is { } tint ? JsonValue.Of(Name(tint)) : JsonValue.Null;
                if (card.Blocks.Length > 0) node["content"] = JsonValue.ArrayOf(card.Blocks);
                break;
            case BoardKind.Link link:
                node["type"] = JsonValue.Of("boardLink");
                attrs["x"] = Half(link.Origin.X);
                attrs["y"] = Half(link.Origin.Y);
                attrs["width"] = Half(link.Width);
                attrs["noteId"] = JsonValue.Of(link.NoteId);
                break;
            case BoardKind.Shape shape:
                node["type"] = JsonValue.Of("boardShape");
                Put(shape.Frame);
                attrs["shape"] = JsonValue.Of(Name(shape.Outline));
                attrs["color"] = JsonValue.Of(Name(shape.Color));
                break;
            case BoardKind.Arrow arrow:
                node["type"] = JsonValue.Of("boardArrow");
                attrs["from"] = End(arrow.From);
                attrs["to"] = End(arrow.To);
                attrs["ends"] = JsonValue.Of(Name(arrow.Heads));
                attrs["color"] = JsonValue.Of(Name(arrow.Color));
                break;
            case BoardKind.Ink ink:
                node["type"] = JsonValue.Of("boardInk");
                attrs["points"] = JsonValue.ArrayOf(ink.Points.SelectMany(point => (JsonValue[])[Half(point.X), Half(point.Y)]));
                attrs["width"] = Half(ink.Width);
                attrs["color"] = JsonValue.Of(Name(ink.Color));
                break;
            case BoardKind.Unknown unknown:
                return unknown.Node;
        }
        node["attrs"] = JsonValue.ObjectOf(attrs);
        return JsonValue.ObjectOf(node);
    }

    private static JsonValue End(BoardEnd end) => end.Item is { } id
        ? JsonValue.ObjectOf(("item", JsonValue.Of(id)))
        : JsonValue.ObjectOf(("x", Half(end.Point.X)), ("y", Half(end.Point.Y)));

    /// <summary>A number rounded to a half, which is finer than a screen shows.</summary>
    private static JsonValue Half(double value) => JsonValue.Of(Math.Round(value * 2, MidpointRounding.AwayFromZero) / 2);

    // A card's blocks, for its editor

    /// <summary>A card's blocks as the document its editor loads.</summary>
    public static string CardDocument(IEnumerable<JsonValue> blocks) =>
        JsonValue.ObjectOf(("type", JsonValue.Of("doc")), ("content", JsonValue.ArrayOf(blocks))).Text;

    /// <summary>
    /// The blocks in a document a card's editor wrote. An editor always
    /// holds at least one paragraph, so a card with nothing in it comes
    /// back as one empty paragraph: that is a card with no blocks.
    /// </summary>
    public static ImmutableArray<JsonValue> BlocksOfCardDocument(string json)
    {
        var blocks = JsonValue.Parse(json)?["content"]?.ArrayValue ?? [];
        if (blocks.Count == 1 && blocks[0]["type"]?.StringValue == "paragraph" && (blocks[0]["content"]?.ArrayValue ?? []).Count == 0)
        {
            return [];
        }
        return [.. blocks];
    }

    /// <summary>
    /// The words in some blocks, a block to a line: what a copy of cards
    /// gives to an app that takes text.
    /// </summary>
    public static string PlainText(IEnumerable<JsonValue> blocks)
    {
        static string Words(JsonValue node) => node["type"]?.StringValue switch
        {
            "text" => node["text"]?.StringValue ?? "",
            "hardBreak" => "\n",
            _ => string.Concat((node["content"]?.ArrayValue ?? []).Select(Words)),
        };

        static IEnumerable<string> Lines(JsonValue node)
        {
            var children = node["content"]?.ArrayValue ?? [];
            // A block whose children are text is a line. Any other block is
            // the lines of the blocks inside it.
            var isLine = children.Any(child => child["type"]?.StringValue is "text" or "hardBreak");
            return isLine ? [Words(node)] : children.SelectMany(Lines);
        }

        return string.Join("\n", blocks.SelectMany(Lines).Where(line => line.Length > 0));
    }
}
