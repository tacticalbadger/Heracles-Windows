using System.Collections.Immutable;
using Heracles.Editor;
using Heracles.Whiteboard;

namespace Heracles.MindMap;

/// <summary>How a topic lays out its children.</summary>
internal enum MapStructure
{
    Map,
    Right,
    Left,
    Org,
    Tree,
    Timeline,
    Fishbone,
}

/// <summary>The side of the centre a main topic lies on, in a map with two.</summary>
internal enum MapSide
{
    Left,
    Right,
}

/// <summary>A topic's checkbox, ticked or not.</summary>
internal enum MapCheck
{
    Todo,
    Done,
}

internal enum MapLookName
{
    Classic,
    Boxes,
    Soft,
    Bold,
    Ink,
}

/// <summary>The names these are stored under: each one's own, in small letters.</summary>
internal static class MapNames
{
    private static class Known<T> where T : struct, Enum
    {
        public static readonly Dictionary<string, T> ByName =
            Enum.GetValues<T>().ToDictionary(value => value.ToString().ToLowerInvariant(), StringComparer.Ordinal);
    }

    /// <summary>The value stored under a name. Null for a name that is none of them.</summary>
    public static T? Named<T>(string? name) where T : struct, Enum =>
        name is not null && Known<T>.ByName.TryGetValue(name, out var value) ? value : null;

    public static string Name<T>(T value) where T : struct, Enum => value.ToString().ToLowerInvariant();
}

/// <summary>
/// One topic of a map. Its children are not in it: the map holds each
/// parent's children in order, so that a topic is changed without copying
/// everything under it. A topic never changes: a change gives another.
/// </summary>
internal sealed record MapTopic(string Id)
{
    private static readonly ImmutableSortedDictionary<string, JsonValue> NoAttrs =
        ImmutableSortedDictionary.Create<string, JsonValue>(StringComparer.Ordinal);

    /// <summary>Null for the centre and for a floating topic.</summary>
    public string? Parent { get; init; }

    /// <summary>Inline nodes, as a paragraph holds.</summary>
    public ImmutableArray<JsonValue> Title { get; init; } = [];

    /// <summary>Blocks, as a page holds.</summary>
    public ImmutableArray<JsonValue> Note { get; init; } = [];

    public ImmutableArray<string> Labels { get; init; } = [];

    public ImmutableArray<string> Markers { get; init; } = [];

    public MapCheck? Check { get; init; }

    public string? Href { get; init; }

    /// <summary>The <c>image</c> node, as it was written.</summary>
    public JsonValue? Image { get; init; }

    public BoardColor? Color { get; init; }

    public MapStructure? Structure { get; init; }

    public MapSide? Side { get; init; }

    public bool Folded { get; init; }

    /// <summary>
    /// Where a floating topic lies: its top left corner, from the middle of
    /// the centre.
    /// </summary>
    public Point? Position { get; init; }

    /// <summary>The siblings a summary's topic sums up. Null for every other topic.</summary>
    public ImmutableArray<string>? Summary { get; init; }

    /// <summary>Attributes this version does not use, written back as they came.</summary>
    public ImmutableSortedDictionary<string, JsonValue> ExtraAttrs { get; init; } = NoAttrs;

    /// <summary>Children this version does not use, written back after the note.</summary>
    public ImmutableArray<JsonValue> ExtraContent { get; init; } = [];

    /// <summary>
    /// Nothing a person gave it: no title, marker, label, picture, link or
    /// note. A checkbox or a colour alone is nothing. A topic just made is
    /// taken away when its typing ends with nothing, and is not saved while
    /// it has nothing: one answer for both, so they cannot disagree.
    /// </summary>
    public bool HasNothing =>
        Title.IsEmpty && Markers.IsEmpty && Labels.IsEmpty && Image is null && string.IsNullOrEmpty(Href) && Note.IsEmpty;

    public bool Equals(MapTopic? other) =>
        other is not null && Id == other.Id && Parent == other.Parent && Check == other.Check && Href == other.Href
        && Color == other.Color && Structure == other.Structure && Side == other.Side && Folded == other.Folded
        && Position == other.Position && Equals(Image, other.Image)
        && Title.SequenceEqual(other.Title) && Note.SequenceEqual(other.Note)
        && Labels.SequenceEqual(other.Labels) && Markers.SequenceEqual(other.Markers)
        && Same(Summary, other.Summary) && ExtraContent.SequenceEqual(other.ExtraContent)
        && ExtraAttrs.Count == other.ExtraAttrs.Count
        && ExtraAttrs.All(member => other.ExtraAttrs.TryGetValue(member.Key, out var value) && value == member.Value);

    public override int GetHashCode() => HashCode.Combine(Id, Parent, Title.Length, Labels.Length, Markers.Length, Folded);

    private static bool Same(ImmutableArray<string>? one, ImmutableArray<string>? other) =>
        one is { } left ? other is { } right && left.SequenceEqual(right) : other is null;
}

/// <summary>A frame round a run of sibling topics and everything under them.</summary>
internal sealed record MapBoundary(string Id, ImmutableArray<string> Topics)
{
    public ImmutableArray<JsonValue> Title { get; init; } = [];

    public BoardColor Color { get; init; } = BoardColor.Gray;

    public bool Equals(MapBoundary? other) =>
        other is not null && Id == other.Id && Color == other.Color && Topics.SequenceEqual(other.Topics)
        && Title.SequenceEqual(other.Title);

    public override int GetHashCode() => HashCode.Combine(Id, Topics.Length, Color);
}

/// <summary>An arrow from one topic to another.</summary>
internal sealed record MapRelation(string Id, string From, string To)
{
    public ImmutableArray<JsonValue> Title { get; init; } = [];

    public bool Equals(MapRelation? other) =>
        other is not null && Id == other.Id && From == other.From && To == other.To && Title.SequenceEqual(other.Title);

    public override int GetHashCode() => HashCode.Combine(Id, From, To);
}

/// <summary>
/// A mind map.
///
/// It is stored as a page's document whose top-level nodes are the topics
/// side by side, each naming its parent, then the boundaries and the
/// relationships. The core reads the same document (<c>doc/mindmap.rs</c>)
/// and makes a map written by something else whole by the same rules.
///
/// Nothing here recurses over the map's own nesting: every walk keeps a
/// stack of its own, and a map is at most <see cref="DepthLimit"/> deep.
///
/// The Mac's is a value, which a change copies. Here it is an object that
/// an edit changes where it stands, so **whoever keeps a map and means to
/// change it takes a copy first** (<see cref="Copy"/>, or
/// <see cref="With"/>): the steps to undo, a view's own map and what
/// another view was handed are each a map nobody changes afterwards. What a
/// map holds, its topics, boundaries and relationships, never changes, so
/// a copy is a new list of the same things.
/// </summary>
internal sealed partial class MindMapDocument : IEquatable<MindMapDocument>
{
    /// <summary>How deep a topic may lie, the centre and a floating topic being 0.</summary>
    public const int DepthLimit = 100;

    public MapLookName Look { get; set; }

    /// <summary>Every topic, by id.</summary>
    public Dictionary<string, MapTopic> Topics { get; private set; }

    /// <summary>
    /// Each parent's children in order, summaries' topics among them. A
    /// topic with no children has no entry.
    /// </summary>
    public Dictionary<string, ImmutableArray<string>> ChildOrder { get; private set; }

    public string RootId { get; private set; }

    /// <summary>Floating topics, in order.</summary>
    public List<string> Floating { get; private set; }

    public List<MapBoundary> Boundaries { get; private set; }

    public List<MapRelation> Relations { get; private set; }

    /// <summary>The <c>mindMap</c> node's attributes this version does not use.</summary>
    public Dictionary<string, JsonValue> ExtraMapAttrs { get; private set; }

    /// <summary>
    /// Top-level nodes of a type this version does not know, in the order
    /// they came. They are written after the map.
    /// </summary>
    public List<JsonValue> UnknownNodes { get; private set; }

    /// <summary>A map of one centre with no title.</summary>
    public MindMapDocument(Func<string>? newId = null)
    {
        var id = (newId ?? RandomId)();
        Look = MapLookName.Classic;
        Topics = new Dictionary<string, MapTopic>(StringComparer.Ordinal) { [id] = new MapTopic(id) };
        ChildOrder = new Dictionary<string, ImmutableArray<string>>(StringComparer.Ordinal);
        RootId = id;
        Floating = [];
        Boundaries = [];
        Relations = [];
        ExtraMapAttrs = new Dictionary<string, JsonValue>(StringComparer.Ordinal);
        UnknownNodes = [];
    }

    private MindMapDocument(MindMapDocument other)
    {
        Look = other.Look;
        Topics = new Dictionary<string, MapTopic>(other.Topics, StringComparer.Ordinal);
        ChildOrder = new Dictionary<string, ImmutableArray<string>>(other.ChildOrder, StringComparer.Ordinal);
        RootId = other.RootId;
        Floating = [.. other.Floating];
        Boundaries = [.. other.Boundaries];
        Relations = [.. other.Relations];
        ExtraMapAttrs = new Dictionary<string, JsonValue>(other.ExtraMapAttrs, StringComparer.Ordinal);
        UnknownNodes = [.. other.UnknownNodes];
    }

    /// <summary>Another map that holds what this one does, to change without changing this one.</summary>
    public MindMapDocument Copy() => new(this);

    /// <summary>A copy with something done to it. This map is left as it is.</summary>
    public MindMapDocument With(Action<MindMapDocument> change)
    {
        var next = Copy();
        change(next);
        return next;
    }

    public static string RandomId() => Guid.NewGuid().ToString().ToLowerInvariant();

    public bool Equals(MindMapDocument? other)
    {
        if (other is null) return false;
        if (ReferenceEquals(this, other)) return true;
        if (Look != other.Look || RootId != other.RootId || Topics.Count != other.Topics.Count
            || ChildOrder.Count != other.ChildOrder.Count || ExtraMapAttrs.Count != other.ExtraMapAttrs.Count)
        {
            return false;
        }
        if (!Floating.SequenceEqual(other.Floating) || !Boundaries.SequenceEqual(other.Boundaries)
            || !Relations.SequenceEqual(other.Relations) || !UnknownNodes.SequenceEqual(other.UnknownNodes))
        {
            return false;
        }
        foreach (var (id, topic) in Topics)
        {
            if (!other.Topics.TryGetValue(id, out var theirs) || !topic.Equals(theirs)) return false;
        }
        foreach (var (id, order) in ChildOrder)
        {
            if (!other.ChildOrder.TryGetValue(id, out var theirs) || !order.SequenceEqual(theirs)) return false;
        }
        foreach (var (name, value) in ExtraMapAttrs)
        {
            if (!other.ExtraMapAttrs.TryGetValue(name, out var theirs) || value != theirs) return false;
        }
        return true;
    }

    public override bool Equals(object? other) => Equals(other as MindMapDocument);

    public override int GetHashCode() => HashCode.Combine(RootId, Topics.Count, Boundaries.Count, Relations.Count);

    /// <summary>
    /// No number on a map is further from its origin than this. A number
    /// past it is something else's mistake, and is pulled back.
    /// </summary>
    private const double Farthest = 10_000_000;

    private static readonly HashSet<string> TopicAttrs = new(StringComparer.Ordinal)
    {
        "id", "parent", "side", "structure", "color", "check", "markers", "href", "folded", "x", "y", "summary",
    };

    // Reading

    /// <summary>
    /// Read a stored document, made whole by the design's rules for a map
    /// written by something else. Null only when the text is not a
    /// document. <paramref name="newId"/> names a topic, a boundary or a
    /// relationship that has no id, or one that something before it
    /// already took.
    /// </summary>
    public static MindMapDocument? FromJson(string json, Func<string>? newId = null)
    {
        if (JsonValue.Parse(json) is not { } root || root["type"]?.StringValue != "doc") return null;
        newId ??= RandomId;

        var look = MapLookName.Classic;
        Dictionary<string, JsonValue>? mapAttrs = null;
        var topicNodes = new List<JsonValue>();
        var others = new List<JsonValue>();
        var unknown = new List<JsonValue>();
        foreach (var node in root["content"]?.ArrayValue ?? [])
        {
            switch (node["type"]?.StringValue)
            {
                case "mindMap":
                    // Only the first counts. A second would come back first
                    // if the first were not written, so it is let go.
                    if (mapAttrs is not null) continue;
                    var attrs = new Dictionary<string, JsonValue>(StringComparer.Ordinal);
                    foreach (var (name, value) in node["attrs"]?.ObjectValue ?? ImmutableDictionary<string, JsonValue>.Empty)
                    {
                        attrs[name] = value;
                    }
                    if (attrs.Remove("theme", out var theme) && MapNames.Named<MapLookName>(theme.StringValue) is { } named)
                    {
                        look = named;
                    }
                    mapAttrs = attrs;
                    break;
                case "mindTopic":
                    topicNodes.Add(node);
                    break;
                case "mindBoundary" or "mindRelation":
                    others.Add(node);
                    break;
                default:
                    unknown.Add(node);
                    break;
            }
        }

        // A new id is none that the document holds anywhere, so that it
        // cannot take a name something later in the document means.
        var taken = new HashSet<string>(StringComparer.Ordinal);
        foreach (var node in topicNodes.Concat(others))
        {
            if (Text(node["attrs"]?["id"]) is { } id) taken.Add(id);
        }
        string Fresh()
        {
            while (true)
            {
                var id = newId();
                if (taken.Add(id)) return id;
            }
        }
        // Topics claim their names first, because the other nodes name
        // topics. The later of two with one name is renamed.
        var used = new HashSet<string>(StringComparer.Ordinal);
        string Claim(JsonValue node)
        {
            if (Text(node["attrs"]?["id"]) is { } id && used.Add(id)) return id;
            var made = Fresh();
            used.Add(made);
            return made;
        }

        var ids = topicNodes.Select(Claim).ToList();
        var topics = topicNodes.Select((node, at) => TopicOf(node, ids[at])).ToList();
        var index = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var at = 0; at < ids.Count; at++) index[ids[at]] = at;
        var parentName = topicNodes.Select(node => Text(node["attrs"]?["parent"])).ToList();
        var summaryNames = topicNodes.Select(node => Names(node["attrs"]?["summary"])).ToList();

        // The centre is the first topic with no parent that sums nothing
        // up. With none, one is made after every topic that is there.
        var centre = Enumerable.Range(0, topicNodes.Count).Cast<int?>()
            .FirstOrDefault(at => parentName[at!.Value] is null && summaryNames[at.Value].IsEmpty) ?? -1;
        if (centre < 0)
        {
            var id = Fresh();
            ids.Add(id);
            topics.Add(new MapTopic(id));
            centre = topics.Count - 1;
        }
        var count = topics.Count;

        // A topic whose parent is not there, or is itself, hangs from the
        // centre. One with no parent that is not the centre floats.
        var parent = new int?[count];
        for (var at = 0; at < count; at++)
        {
            if (at == centre || at >= topicNodes.Count || parentName[at] is not { } name) continue;
            parent[at] = index.TryGetValue(name, out var above) && above != at ? above : centre;
        }
        var floatingAt = Enumerable.Range(0, count).Where(at => at != centre && parent[at] is null).ToList();
        BreakRings(parent, centre);
        var children = new List<int>[count];
        for (var at = 0; at < count; at++) children[at] = [];
        for (var at = 0; at < count; at++)
        {
            if (parent[at] is { } above) children[above].Add(at);
        }
        var moved = LimitDepth(parent, children, [centre, .. floatingAt]);

        for (var at = 0; at < count; at++)
        {
            var topic = topics[at] with { Parent = parent[at] is { } above ? ids[above] : null };
            // A topic moved by the depth limit is no longer beside what it
            // summed up.
            if (parent[at] is not null && !moved[at] && at < topicNodes.Count && !summaryNames[at].IsEmpty)
            {
                topic = topic with { Summary = summaryNames[at] };
            }
            topics[at] = topic;
        }
        foreach (var at in floatingAt)
        {
            var attrs = topicNodes[at]["attrs"];
            if (attrs?["x"] is not null || attrs?["y"] is not null)
            {
                topics[at] = topics[at] with { Position = new Point(Number(attrs?["x"]), Number(attrs?["y"])) };
            }
        }

        var boundaries = new List<MapBoundary>();
        var relations = new List<MapRelation>();
        foreach (var node in others)
        {
            var attrs = node["attrs"];
            var id = Claim(node);
            var title = TitleContent(node);
            if (node["type"]?.StringValue == "mindBoundary")
            {
                var color = MapNames.Named<BoardColor>(attrs?["color"]?.StringValue) ?? BoardColor.Gray;
                boundaries.Add(new MapBoundary(id, Names(attrs?["topics"])) { Title = title, Color = color });
            }
            else
            {
                relations.Add(new MapRelation(id, Text(attrs?["from"]) ?? "", Text(attrs?["to"]) ?? "") { Title = title });
            }
        }

        var map = new MindMapDocument(() => ids[centre]) { Look = look };
        map.Topics.Clear();
        foreach (var topic in topics) map.Topics[topic.Id] = topic;
        for (var at = 0; at < count; at++)
        {
            if (children[at].Count > 0) map.ChildOrder[ids[at]] = [.. children[at].Select(child => ids[child])];
        }
        map.Floating = [.. floatingAt.Select(at => ids[at])];
        map.Boundaries = boundaries;
        map.Relations = relations;
        if (mapAttrs is not null) map.ExtraMapAttrs = mapAttrs;
        map.UnknownNodes = unknown;
        map.MakeWhole();
        return map;
    }

    /// <summary>A topic's own fields, read from its node, with no parent yet.</summary>
    private static MapTopic TopicOf(JsonValue node, string id)
    {
        var attrs = node["attrs"];
        var extra = ImmutableSortedDictionary.CreateBuilder<string, JsonValue>(StringComparer.Ordinal);
        foreach (var (name, value) in attrs?.ObjectValue ?? ImmutableDictionary<string, JsonValue>.Empty)
        {
            if (!TopicAttrs.Contains(name)) extra[name] = value;
        }

        // The first of each known child counts. A second one would take the
        // first's place if the first were empty and not written, so it is
        // let go rather than kept.
        bool sawTitle = false, sawNote = false;
        ImmutableArray<JsonValue> title = [], note = [];
        JsonValue? image = null;
        var labels = ImmutableArray.CreateBuilder<string>();
        var extraContent = ImmutableArray.CreateBuilder<JsonValue>();
        foreach (var child in node["content"]?.ArrayValue ?? [])
        {
            switch (child["type"]?.StringValue)
            {
                case "mindTitle":
                    if (!sawTitle) title = [.. child["content"]?.ArrayValue ?? []];
                    sawTitle = true;
                    break;
                case "mindNote":
                    if (!sawNote) note = [.. child["content"]?.ArrayValue ?? []];
                    sawNote = true;
                    break;
                case "image":
                    image ??= child;
                    break;
                case "mindLabel":
                    var label = PlainText(child["content"]?.ArrayValue ?? []);
                    if (label.Length > 0 && !labels.Contains(label)) labels.Add(label);
                    break;
                default:
                    extraContent.Add(child);
                    break;
            }
        }
        return new MapTopic(id)
        {
            Side = MapNames.Named<MapSide>(attrs?["side"]?.StringValue),
            Structure = MapNames.Named<MapStructure>(attrs?["structure"]?.StringValue),
            Color = MapNames.Named<BoardColor>(attrs?["color"]?.StringValue),
            Check = MapNames.Named<MapCheck>(attrs?["check"]?.StringValue),
            Markers = Names(attrs?["markers"]),
            Href = Text(attrs?["href"]),
            Folded = attrs?["folded"]?.BoolValue ?? false,
            ExtraAttrs = extra.ToImmutable(),
            Title = title,
            Note = note,
            Image = image,
            Labels = labels.ToImmutable(),
            ExtraContent = extraContent.ToImmutable(),
        };
    }

    private static ImmutableArray<JsonValue> TitleContent(JsonValue node)
    {
        var title = (node["content"]?.ArrayValue ?? []).FirstOrDefault(child => child["type"]?.StringValue == "mindTitle");
        return [.. title?["content"]?.ArrayValue ?? []];
    }

    /// <summary>A string that is there and not empty.</summary>
    private static string? Text(JsonValue? value) => value?.StringValue is { Length: > 0 } text ? text : null;

    /// <summary>The strings of an array, and nothing of what else it holds.</summary>
    private static ImmutableArray<string> Names(JsonValue? value) =>
        [.. (value?.ArrayValue ?? []).Select(item => item.StringValue).OfType<string>()];

    /// <summary>
    /// A number as written, or 0 for what is no number, held within reach
    /// and rounded to halves as it is written, so that a map read and
    /// written comes back equal.
    /// </summary>
    private static double Number(JsonValue? value) => Held(value?.DoubleValue ?? double.NaN);

    /// <summary>
    /// A number as it is written and read back: 0 for one that is not
    /// finite, held within reach, and rounded to halves. An edit that puts
    /// a topic somewhere stores this, so that the map it leaves reads back
    /// equal.
    /// </summary>
    public static double Held(double number) =>
        double.IsFinite(number)
            ? Math.Round(Math.Clamp(number, -Farthest, Farthest) * 2, MidpointRounding.AwayFromZero) / 2
            : 0;

    /// <summary>A point as it is written and read back.</summary>
    public static Point Held(Point point) => new(Held(point.X), Held(point.Y));

    /// <summary>
    /// A topic that is its own ancestor hangs from the centre. Of each ring
    /// of topics that name one another, the first in the document is let
    /// go, so the others keep the parents they name. As the core does it.
    /// </summary>
    private static void BreakRings(int?[] parent, int centre)
    {
        // 0 for new, 1 for on the path, 2 for done.
        var state = new byte[parent.Length];
        for (var start = 0; start < parent.Length; start++)
        {
            var path = new List<int>();
            var at = start;
            while (true)
            {
                if (state[at] == 2) break;
                if (state[at] == 1)
                {
                    var from = Math.Max(path.IndexOf(at), 0);
                    parent[path.Skip(from).Min()] = centre;
                    break;
                }
                state[at] = 1;
                path.Add(at);
                if (parent[at] is not { } above) break;
                at = above;
            }
            foreach (var passed in path) state[passed] = 2;
        }
    }

    /// <summary>
    /// Hang everything deeper than the limit from its ancestor at depth 99,
    /// after that ancestor's own children, in the document's order. Returns
    /// which topics were moved. As the core does it.
    /// </summary>
    private static bool[] LimitDepth(int?[] parent, List<int>[] children, IReadOnlyList<int> roots)
    {
        var moved = new bool[parent.Length];
        var stack = new Stack<(int At, int Depth)>();
        foreach (var root in roots) stack.Push((root, 0));
        while (stack.Count > 0)
        {
            var (at, depth) = stack.Pop();
            if (depth + 1 < DepthLimit)
            {
                foreach (var child in children[at]) stack.Push((child, depth + 1));
                continue;
            }
            var below = new List<int>();
            var walk = new Stack<int>(children[at]);
            while (walk.Count > 0)
            {
                var next = walk.Pop();
                var under = children[next];
                children[next] = [];
                foreach (var child in under) walk.Push(child);
                below.AddRange(under);
            }
            below.Sort();
            foreach (var each in below)
            {
                parent[each] = at;
                moved[each] = true;
            }
            children[at].AddRange(below);
        }
        return moved;
    }

    // Making whole

    /// <summary>
    /// Make boundaries, summaries and relationships whole, as the design's
    /// table and "After every change" say: a relationship with an end gone
    /// is removed; a summary or a boundary keeps the names that are still
    /// its siblings, on the side of the first of them, and takes in what
    /// lies between them; a boundary with none left is removed, and a
    /// summary with none left is an ordinary topic where it lies. Each
    /// summary's topic is then put after the last topic of its run, which
    /// is where it is written.
    /// </summary>
    public void MakeWhole()
    {
        Relations.RemoveAll(relation =>
            relation.From == relation.To || !Topics.ContainsKey(relation.From) || !Topics.ContainsKey(relation.To));

        // A summary that stops being one becomes an ordinary child, which
        // may move the sides of the centre's children and so the runs of
        // the others. A second round ends none, because every name a round
        // keeps is an ordinary child of the summary's parent, and so this
        // ends after at most two.
        while (true)
        {
            var made = WholeSummaries();
            foreach (var (id, names) in made) Change(id, topic => topic with { Summary = names });
            if (!made.Any(each => each.Names is null)) break;
        }
        Boundaries = WholeBoundaries();

        foreach (var (parent, order) in ChildOrder.ToList())
        {
            if (order.IsEmpty)
            {
                ChildOrder.Remove(parent);
                continue;
            }
            var ordinary = order.Where(id => !IsSummary(id)).ToList();
            if (ordinary.Count == order.Length) continue;
            var isOrdinary = ordinary.ToHashSet(StringComparer.Ordinal);
            var after = new Dictionary<string, List<string>>(StringComparer.Ordinal);
            var loose = new List<string>();
            foreach (var id in order)
            {
                if (Topics.GetValueOrDefault(id)?.Summary is not { } names) continue;
                if (names.Length > 0 && isOrdinary.Contains(names[^1]))
                {
                    if (!after.TryGetValue(names[^1], out var list)) after[names[^1]] = list = [];
                    list.Add(id);
                }
                else
                {
                    loose.Add(id);
                }
            }
            var placed = ImmutableArray.CreateBuilder<string>(order.Length);
            foreach (var id in ordinary)
            {
                placed.Add(id);
                if (after.TryGetValue(id, out var list)) placed.AddRange(list);
            }
            placed.AddRange(loose);
            ChildOrder[parent] = placed.ToImmutable();
        }
    }

    private bool IsSummary(string id) => Topics.GetValueOrDefault(id)?.Summary is not null;

    /// <summary>Put another topic in the place of one, if it is there.</summary>
    private void Change(string id, Func<MapTopic, MapTopic> change)
    {
        if (Topics.TryGetValue(id, out var topic)) Topics[id] = change(topic);
    }

    /// <summary>
    /// Each summary's names made whole, or null for one with none left,
    /// from the map as it is. Worked out apart from
    /// <see cref="MakeWhole"/> so that the runs it holds are let go before
    /// the map is changed.
    /// </summary>
    private List<(string Id, ImmutableArray<string>? Names)> WholeSummaries()
    {
        var runs = new Runs(this);
        var made = new List<(string, ImmutableArray<string>?)>();
        foreach (var topic in Topics.Values)
        {
            if (topic.Summary is not { } names) continue;
            if (topic.Parent is not { } parent)
            {
                made.Add((topic.Id, null));
                continue;
            }
            made.Add((topic.Id, runs.Through([.. names.Where(name => IsOrdinaryChild(name, parent))])));
        }
        return made;
    }

    /// <summary>The boundaries made whole, without those with none left.</summary>
    private List<MapBoundary> WholeBoundaries()
    {
        var runs = new Runs(this);
        var whole = new List<MapBoundary>();
        foreach (var boundary in Boundaries)
        {
            var first = boundary.Topics.FirstOrDefault(id =>
                Topics.GetValueOrDefault(id) is { Parent: not null, Summary: null });
            if (first is null || Topics[first].Parent is not { } parent) continue;
            if (runs.Through([.. boundary.Topics.Where(name => IsOrdinaryChild(name, parent))]) is not { } names) continue;
            whole.Add(boundary with { Topics = names });
        }
        return whole;
    }

    private bool IsOrdinaryChild(string id, string parent) =>
        Topics.GetValueOrDefault(id) is { } topic && topic.Parent == parent && topic.Summary is null;

    /// <summary>
    /// The runs of a map, each worked out once when first asked for, so
    /// that making many summaries and boundaries whole goes through each
    /// parent's children once and not once for each of them.
    /// </summary>
    private sealed class Runs(MindMapDocument map)
    {
        private readonly Dictionary<string, MapSide> sides = map.MainSides;

        /// <summary>Each run, by its parent and its side, with where each topic lies in it.</summary>
        private readonly Dictionary<string, (List<string> Line, Dictionary<string, int> Place)> lines = new(StringComparer.Ordinal);

        /// <summary>
        /// The run from the first of some siblings to the last of them,
        /// along the run of the first, without those not on it. Null for
        /// none.
        /// </summary>
        public ImmutableArray<string>? Through(IReadOnlyList<string> siblings)
        {
            if (siblings.Count == 0 || map.Topics.GetValueOrDefault(siblings[0])?.Parent is not { } parent) return null;
            MapSide? side = parent == map.RootId && sides.TryGetValue(siblings[0], out var found) ? found : null;
            var key = $"{(side is { } named ? MapNames.Name(named) : "")}/{parent}";
            if (!lines.TryGetValue(key, out var entry))
            {
                var line = map.ChildrenOf(parent);
                if (side is { } wanted) line = [.. line.Where(id => sides.TryGetValue(id, out var its) && its == wanted)];
                var place = new Dictionary<string, int>(StringComparer.Ordinal);
                for (var at = 0; at < line.Count; at++) place[line[at]] = at;
                lines[key] = entry = (line, place);
            }
            int? low = null, high = null;
            foreach (var sibling in siblings)
            {
                if (!entry.Place.TryGetValue(sibling, out var at)) continue;
                low = low is { } least ? Math.Min(least, at) : at;
                high = high is { } most ? Math.Max(most, at) : at;
            }
            if (low is not { } from || high is not { } to) return null;
            return [.. entry.Line.Skip(from).Take(to - from + 1)];
        }
    }

    // Writing

    /// <summary>The document to store.</summary>
    public string Json
    {
        get
        {
            var content = new List<JsonValue>();
            if (Look != MapLookName.Classic || ExtraMapAttrs.Count > 0)
            {
                var attrs = new Dictionary<string, JsonValue>(ExtraMapAttrs, StringComparer.Ordinal);
                if (Look != MapLookName.Classic) attrs["theme"] = JsonValue.Of(MapNames.Name(Look));
                content.Add(JsonValue.ObjectOf(("type", JsonValue.Of("mindMap")), ("attrs", JsonValue.ObjectOf(attrs))));
            }
            foreach (var id in AllTopics)
            {
                if (Topics.TryGetValue(id, out var topic)) content.Add(NodeOf(topic));
            }
            foreach (var boundary in Boundaries)
            {
                var attrs = new Dictionary<string, JsonValue>(StringComparer.Ordinal)
                {
                    ["id"] = JsonValue.Of(boundary.Id),
                    ["topics"] = JsonValue.ArrayOf(boundary.Topics.Select(JsonValue.Of)),
                    ["color"] = JsonValue.Of(MapNames.Name(boundary.Color)),
                };
                content.Add(Node("mindBoundary", attrs, TitleNode(boundary.Title)));
            }
            foreach (var relation in Relations)
            {
                var attrs = new Dictionary<string, JsonValue>(StringComparer.Ordinal)
                {
                    ["id"] = JsonValue.Of(relation.Id),
                    ["from"] = JsonValue.Of(relation.From),
                    ["to"] = JsonValue.Of(relation.To),
                };
                content.Add(Node("mindRelation", attrs, TitleNode(relation.Title)));
            }
            content.AddRange(UnknownNodes);
            return JsonValue.ObjectOf(("type", JsonValue.Of("doc")), ("content", JsonValue.ArrayOf(content))).Text;
        }
    }

    /// <summary>A topic's node. An attribute at its default is left out.</summary>
    private JsonValue NodeOf(MapTopic topic)
    {
        var attrs = new Dictionary<string, JsonValue>(topic.ExtraAttrs, StringComparer.Ordinal) { ["id"] = JsonValue.Of(topic.Id) };
        if (topic.Parent is { } parent) attrs["parent"] = JsonValue.Of(parent);
        if (topic.Side is { } side) attrs["side"] = JsonValue.Of(MapNames.Name(side));
        if (topic.Structure is { } structure) attrs["structure"] = JsonValue.Of(MapNames.Name(structure));
        if (topic.Color is { } color) attrs["color"] = JsonValue.Of(MapNames.Name(color));
        if (topic.Check is { } check) attrs["check"] = JsonValue.Of(MapNames.Name(check));
        if (!topic.Markers.IsEmpty) attrs["markers"] = JsonValue.ArrayOf(topic.Markers.Select(JsonValue.Of));
        if (topic.Href is { Length: > 0 } href) attrs["href"] = JsonValue.Of(href);
        if (topic.Folded) attrs["folded"] = JsonValue.Of(true);
        if (topic.Parent is null && topic.Id != RootId && topic.Position is { } position)
        {
            attrs["x"] = Half(position.X);
            attrs["y"] = Half(position.Y);
        }
        if (topic.Summary is { } summary) attrs["summary"] = JsonValue.ArrayOf(summary.Select(JsonValue.Of));

        var content = new List<JsonValue>(TitleNode(topic.Title));
        foreach (var label in topic.Labels) content.Add(Node("mindLabel", null, Inline(label)));
        if (topic.Image is { } image) content.Add(image);
        if (!topic.Note.IsEmpty) content.Add(Node("mindNote", null, topic.Note));
        content.AddRange(topic.ExtraContent);
        return Node("mindTopic", attrs, content);
    }

    private static JsonValue Node(string type, Dictionary<string, JsonValue>? attrs, IReadOnlyCollection<JsonValue> content)
    {
        var node = new Dictionary<string, JsonValue>(StringComparer.Ordinal) { ["type"] = JsonValue.Of(type) };
        if (attrs is not null) node["attrs"] = JsonValue.ObjectOf(attrs);
        if (content.Count > 0) node["content"] = JsonValue.ArrayOf(content);
        return JsonValue.ObjectOf(node);
    }

    /// <summary>A <c>mindTitle</c> child, or none for no title.</summary>
    private static JsonValue[] TitleNode(ImmutableArray<JsonValue> title) =>
        title.IsEmpty ? [] : [Node("mindTitle", null, title)];

    /// <summary>A number rounded to a half point, which is finer than a screen shows.</summary>
    private static JsonValue Half(double value) => JsonValue.Of(Math.Round(value * 2, MidpointRounding.AwayFromZero) / 2);

    // Text

    /// <summary>The words of a line of inline nodes, a line break read as a space.</summary>
    public static string PlainText(IEnumerable<JsonValue> inline) => string.Concat(inline.Select(node => node["type"]?.StringValue switch
    {
        "text" => node["text"]?.StringValue ?? "",
        "hardBreak" => " ",
        _ => "",
    }));

    /// <summary>
    /// Plain text as inline nodes, a line break as a <c>hardBreak</c>. A
    /// text node is never empty.
    /// </summary>
    public static ImmutableArray<JsonValue> Inline(string text)
    {
        var inline = ImmutableArray.CreateBuilder<JsonValue>();
        var lines = text.Split('\n');
        for (var at = 0; at < lines.Length; at++)
        {
            if (at > 0) inline.Add(JsonValue.ObjectOf(("type", JsonValue.Of("hardBreak"))));
            var line = lines[at].EndsWith('\r') ? lines[at][..^1] : lines[at];
            if (line.Length > 0) inline.Add(JsonValue.ObjectOf(("type", JsonValue.Of("text")), ("text", JsonValue.Of(line))));
        }
        return inline.ToImmutable();
    }
}
