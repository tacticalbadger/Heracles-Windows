using System.Collections.Immutable;
using Heracles.Editor;
using Heracles.Whiteboard;

namespace Heracles.MindMap;

/// <summary>Where something is put on a map.</summary>
internal abstract record MapPlace
{
    /// <summary>
    /// Among a topic's children. <paramref name="At"/> counts its children
    /// as <see cref="MindMapDocument.ChildrenOf"/> gives them, both sides
    /// of a map together, once what is moved is taken out; null is after
    /// the last. <paramref name="Side"/> is the side a new main topic of a
    /// map takes.
    /// </summary>
    public sealed record Child(string Of, int? At = null, MapSide? Side = null) : MapPlace;

    /// <summary>Floating, with its top left corner at this point.</summary>
    public sealed record Floating(Point Point) : MapPlace;
}

// What is done to a map. Each of these changes the map and nothing else,
// and ends with Finish(), which unfolds what nothing may fold and makes the
// map whole, so that it is what reading its own document back would give.
// Whoever calls one keeps the step for Undo, on a copy taken first.
//
// Nothing here recurses over the map's nesting, and a move or a copy goes
// through what it touches a fixed number of times, so that a branch of
// thousands of topics is not quadratic.
internal sealed partial class MindMapDocument
{
    /// <summary>
    /// A boundary or a summary, named while its topics are moved: a
    /// boundary by where it is in the list, a summary by its topic.
    /// </summary>
    private abstract record MapGroup
    {
        public sealed record Boundary(int Index) : MapGroup;

        public sealed record Summary(string Topic) : MapGroup;
    }

    /// <summary>The colours new main topics take in turn.</summary>
    public static readonly ImmutableArray<BoardColor> BranchColors =
    [
        BoardColor.Blue, BoardColor.Green, BoardColor.Orange, BoardColor.Purple, BoardColor.Red, BoardColor.Teal,
        BoardColor.Pink, BoardColor.Yellow, BoardColor.Gray,
    ];

    /// <summary>
    /// How far below the one before it each of several floating topics is
    /// put, so that they do not lie on top of one another.
    /// </summary>
    public const double FloatingStep = 48;

    private static HashSet<string> SetOf(IEnumerable<string> ids) =>
        ids as HashSet<string> ?? new HashSet<string>(ids, StringComparer.Ordinal);

    // Adding

    /// <summary>
    /// A new topic under <paramref name="parent"/>, at
    /// <paramref name="at"/> among its children or last. Null when the
    /// parent is not there or the new topic would lie deeper than the
    /// limit.
    /// </summary>
    public string? AddChild(string parent, Func<string> newId, int? at = null, MapSide? side = null)
    {
        if (!Topics.ContainsKey(parent) || DepthOf(parent) >= DepthLimit) return null;
        var id = newId();
        if (IsTaken(id)) return null;
        if (parent == RootId) PinMainSides();
        var topic = new MapTopic(id) { Parent = parent };
        // Every main topic gets a colour of its own, whatever the centre's
        // shape; only a map has sides.
        if (parent == RootId)
        {
            topic = topic with { Color = BranchColor() };
            if (IsTwoSided) topic = topic with { Side = side ?? SideWithFewer(SideCounts()) };
        }
        Topics[id] = topic;
        Insert([id], parent, at);
        Change(parent, above => above with { Folded = false });
        Finish();
        return id;
    }

    /// <summary>
    /// A new topic beside <paramref name="id"/>, below it or above it. On
    /// the centre it is a child; beside a floating topic it floats 48 below
    /// it, or above it. A summary's topic has no siblings.
    /// </summary>
    public string? AddSibling(string id, Func<string> newId, bool above = false)
    {
        if (!Topics.TryGetValue(id, out var topic) || topic.Summary is not null) return null;
        if (id == RootId) return AddChild(id, newId);
        if (topic.Parent is not { } parent)
        {
            var made = newId();
            if (IsTaken(made)) return null;
            var from = topic.Position ?? default;
            Topics[made] = new MapTopic(made)
            {
                Position = Held(new Point(from.X, from.Y + (above ? -FloatingStep : FloatingStep))),
            };
            var where = Floating.IndexOf(id);
            if (where < 0) where = Floating.Count;
            Floating.Insert(Math.Min(above ? where : where + 1, Floating.Count), made);
            Finish();
            return made;
        }
        var place = ChildrenOf(parent).IndexOf(id);
        if (place < 0) return null;
        return AddChild(parent, newId, above ? place : place + 1, SideOf(id));
    }

    /// <summary>
    /// A new topic in the place of <paramref name="id"/>, with its side or
    /// its position, and <paramref name="id"/> its only child. A boundary
    /// or a summary round it is round the new topic instead, which holds
    /// it. Not for the centre, a summary's topic, or a branch already at
    /// the limit.
    /// </summary>
    public string? AddParent(string id, Func<string> newId)
    {
        if (id == RootId || !Topics.TryGetValue(id, out var old) || old.Summary is not null
            || DepthOf(id) + 1 + HeightOf(id) > DepthLimit)
        {
            return null;
        }
        var made = newId();
        if (IsTaken(made)) return null;
        if (old.Parent == RootId) PinMainSides();
        var topic = new MapTopic(made) { Parent = old.Parent, Side = Topics[id].Side };
        if (old.Parent is { } parent)
        {
            ChildOrder[parent] = [.. Under(parent).Select(child => child == id ? made : child)];
        }
        else
        {
            topic = topic with { Position = old.Position };
            Floating = [.. Floating.Select(each => each == id ? made : each)];
        }
        if (old.Parent == RootId) topic = topic with { Color = BranchColor() };
        Topics[made] = topic;
        Change(id, under => under with { Parent = made, Side = null, Position = null });
        ChildOrder[made] = [id];
        RenameInGroups(new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal) { [id] = [made] });
        Finish();
        return made;
    }

    /// <summary>A new floating topic with its top left corner at <paramref name="point"/>.</summary>
    public string AddFloating(Point point, Func<string> newId)
    {
        var id = newId();
        // An id that is taken already would make two topics one; it is
        // given back with nothing made.
        if (IsTaken(id)) return id;
        Topics[id] = new MapTopic(id) { Position = Held(point) };
        Floating.Add(id);
        Finish();
        return id;
    }

    /// <summary>
    /// Make here a topic that <paramref name="other"/>, another reading of
    /// the same map, holds and this one does not: where it is there, by the
    /// edit that made it there, and with what it carries there. For a topic
    /// just made in one view, which is in no save while it has nothing,
    /// when another view's map is read in over it. False, with nothing
    /// changed, when its place is not here: its parent, the topic it was
    /// made over, or the topics it sums up.
    /// </summary>
    public bool Adopt(string id, MindMapDocument other)
    {
        if (IsTaken(id) || !other.Topics.TryGetValue(id, out var theirs)) return false;
        var made = Copy();
        string? added;
        if (theirs.Summary is { } names)
        {
            added = made.AddSummary(names.Where(made.Topics.ContainsKey), () => id);
        }
        else if (other.ChildOrder.TryGetValue(id, out var under) && !under.IsEmpty)
        {
            // A parent made over a topic, which is all it holds.
            if (under.Length != 1) return false;
            added = made.AddParent(under[0], () => id);
        }
        else if (theirs.Parent is { } parent)
        {
            var at = other.ChildrenOf(parent).IndexOf(id);
            added = made.AddChild(parent, () => id, at < 0 ? null : at, theirs.Side);
        }
        else
        {
            added = made.AddFloating(theirs.Position ?? default, () => id);
        }
        if (added != id || !made.Topics.ContainsKey(id)) return false;
        made.Update([id], topic => topic with
        {
            Title = theirs.Title,
            Note = theirs.Note,
            Labels = theirs.Labels,
            Markers = theirs.Markers,
            Check = theirs.Check,
            Href = theirs.Href,
            Image = theirs.Image,
            Color = theirs.Color,
            Structure = theirs.Structure,
        });
        Become(made);
        return true;
    }

    /// <summary>Hold what another map holds, which nobody else keeps.</summary>
    private void Become(MindMapDocument other)
    {
        Look = other.Look;
        Topics = other.Topics;
        ChildOrder = other.ChildOrder;
        RootId = other.RootId;
        Floating = other.Floating;
        Boundaries = other.Boundaries;
        Relations = other.Relations;
        ExtraMapAttrs = other.ExtraMapAttrs;
        UnknownNodes = other.UnknownNodes;
    }

    // Removing

    /// <summary>
    /// Take away topics with everything under them, and boundaries and
    /// relationships, named in one set. The centre stays. Making the map
    /// whole then removes the relationships to what has gone and shrinks
    /// the groups that held it.
    /// </summary>
    public void Remove(IEnumerable<string> named)
    {
        var ids = SetOf(named);
        var roots = RootsOf(Without(ids, RootId));
        if (roots.Any(IsMain)) PinMainSides();
        var gone = new HashSet<string>(roots, StringComparer.Ordinal);
        foreach (var root in roots) gone.UnionWith(DescendantsOf(root));
        var parents = roots.Select(root => Topics.GetValueOrDefault(root)?.Parent).OfType<string>().ToHashSet(StringComparer.Ordinal);
        foreach (var parent in parents)
        {
            if (ChildOrder.TryGetValue(parent, out var order)) ChildOrder[parent] = [.. order.Where(child => !gone.Contains(child))];
        }
        Floating.RemoveAll(gone.Contains);
        foreach (var id in gone)
        {
            Topics.Remove(id);
            ChildOrder.Remove(id);
        }
        Boundaries.RemoveAll(boundary => ids.Contains(boundary.Id));
        Relations.RemoveAll(relation => ids.Contains(relation.Id));
        Finish();
    }

    private static HashSet<string> Without(IEnumerable<string> ids, string one)
    {
        var rest = new HashSet<string>(ids, StringComparer.Ordinal);
        rest.Remove(one);
        return rest;
    }

    /// <summary>
    /// Take away topics and put their children in their places, in order:
    /// under the centre on the side the parent was, and in the place of a
    /// floating topic floating, the first where it was and each next 48
    /// below. A group that held a topic taken away holds its children. The
    /// centre stays.
    /// </summary>
    public void RemoveKeepingChildren(IEnumerable<string> named)
    {
        var removed = named.Where(id => id != RootId && Topics.ContainsKey(id)).ToHashSet(StringComparer.Ordinal);
        if (removed.Count == 0) return;
        if (removed.Any(IsMain)) PinMainSides();

        // A list with each topic taken away replaced by its children, and
        // theirs in turn, each with the topic of the list it stands in for.
        List<(string Id, string? From)> Expanded(IReadOnlyList<string> list)
        {
            var found = new List<(string, string?)>();
            var stack = new Stack<(string Id, string? From)>();
            for (var at = list.Count - 1; at >= 0; at--) stack.Push((list[at], null));
            while (stack.Count > 0)
            {
                var (id, from) = stack.Pop();
                if (removed.Contains(id))
                {
                    var under = Under(id);
                    for (var at = under.Length - 1; at >= 0; at--) stack.Push((under[at], from ?? id));
                }
                else
                {
                    found.Add((id, from));
                }
            }
            return found;
        }

        var inGroups = new HashSet<string>(StringComparer.Ordinal);
        foreach (var boundary in Boundaries) inGroups.UnionWith(boundary.Topics.Where(removed.Contains));
        foreach (var topic in Topics.Values)
        {
            if (topic.Summary is { } names) inGroups.UnionWith(names.Where(removed.Contains));
        }
        var replacements = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);
        foreach (var id in inGroups)
        {
            replacements[id] = [.. Expanded(Under(id)).Select(each => each.Id).Where(each => !IsSummary(each))];
        }

        var parents = new HashSet<string>(StringComparer.Ordinal);
        var floats = false;
        foreach (var id in removed)
        {
            if (Topics[id].Parent is { } parent)
            {
                if (!removed.Contains(parent)) parents.Add(parent);
            }
            else
            {
                floats = true;
            }
        }
        var twoSided = IsTwoSided;
        foreach (var parent in parents)
        {
            var list = Expanded(Under(parent));
            ChildOrder[parent] = [.. list.Select(each => each.Id)];
            foreach (var (id, from) in list)
            {
                if (from is null) continue;
                var side = parent == RootId && twoSided ? Topics.GetValueOrDefault(from)?.Side : null;
                var sided = parent == RootId && twoSided;
                Change(id, topic => topic with { Parent = parent, Position = null, Side = sided ? side : topic.Side });
            }
        }
        if (floats)
        {
            var list = Expanded(Floating);
            Floating = [.. list.Select(each => each.Id)];
            var count = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var (id, from) in list)
            {
                if (from is null) continue;
                var step = count.GetValueOrDefault(from);
                count[from] = step + 1;
                var origin = Topics.GetValueOrDefault(from)?.Position ?? default;
                Change(id, topic => topic with
                {
                    Parent = null,
                    Position = Held(new Point(origin.X, origin.Y + step * FloatingStep)),
                });
            }
        }
        RenameInGroups(replacements);
        foreach (var id in removed)
        {
            Topics.Remove(id);
            ChildOrder.Remove(id);
        }
        Finish();
    }

    // Moving

    /// <summary>
    /// Move topics with everything under them. They are first reduced to
    /// their roots, without the centre. False, with nothing changed, when
    /// there is nothing to move, when the place's parent is not there or is
    /// inside what is moved, or when a topic would lie deeper than the
    /// limit. A summary's topic moved without all it sums up is an ordinary
    /// one; moved with all of it under a parent, it is still their summary.
    /// Several keep the map's order; floating, the first is put at the
    /// point and each next 48 below.
    /// </summary>
    public bool Move(IEnumerable<string> ids, MapPlace place)
    {
        var roots = RootsOf(Without(ids, RootId));
        // A summary all of whose topics are moved goes with them, and so is
        // measured and kept out of the way as they are.
        var going = new List<string>(roots);
        if (place is MapPlace.Child) going.AddRange(SummariesGoingWith(SetOf(roots)));
        if (roots.Count == 0 || !Fits([.. going.Select(HeightOf)], place, SetOf(going))) return false;
        Relocate(roots, place);
        Finish();
        return true;
    }

    /// <summary>
    /// Swap a topic with the sibling <paramref name="step"/> places on,
    /// among those on its side for a main topic of a map. Nothing at the
    /// end of its run.
    /// </summary>
    public void Shift(string id, int step)
    {
        if (step == 0 || !Topics.TryGetValue(id, out var topic) || topic.Summary is not null || topic.Parent is not { } parent) return;
        var run = RunOf(id);
        var at = run.IndexOf(id);
        if (at < 0) return;
        var target = Math.Clamp(at + step, 0, run.Count - 1);
        if (target == at) return;
        var place = ChildrenOf(parent).Where(child => child != id).ToList().IndexOf(run[target]);
        if (place < 0) return;
        Relocate([id], new MapPlace.Child(parent, step > 0 ? place + 1 : place, SideOf(id)));
        Finish();
    }

    /// <summary>
    /// Make a topic the last child of the sibling before it in its run, and
    /// unfold that one so that it stays in sight.
    /// </summary>
    public void Indent(string id)
    {
        if (!Topics.TryGetValue(id, out var topic) || topic.Summary is not null || topic.Parent is null) return;
        var run = RunOf(id);
        var at = run.IndexOf(id);
        if (at <= 0) return;
        var before = run[at - 1];
        var highest = new[] { id }.Concat(SummariesGoingWith(SetOf([id]))).Max(HeightOf);
        if (DepthOf(before) + 1 + highest > DepthLimit) return;
        Relocate([id], new MapPlace.Child(before));
        Change(before, above => above with { Folded = false });
        Finish();
    }

    /// <summary>
    /// Put a topic after its parent, among its parent's siblings, and on
    /// its parent's side. A main topic, a floating topic's child and a
    /// summary's topic are not outdented.
    /// </summary>
    public void Outdent(string id)
    {
        if (!Topics.TryGetValue(id, out var topic) || topic.Summary is not null || topic.Parent is not { } parent
            || parent == RootId || !Topics.TryGetValue(parent, out var above) || above.Parent is not { } grandparent)
        {
            return;
        }
        // A summary's topic is after the last of what it sums up.
        var after = above.Summary is { Length: > 0 } names ? names[^1] : parent;
        var found = ChildrenOf(grandparent).IndexOf(after);
        Relocate([id], new MapPlace.Child(grandparent, found < 0 ? null : found + 1, SideOf(parent)));
        Finish();
    }

    // Folding and fields

    /// <summary>
    /// Fold or unfold topics. Only a topic with something under it folds,
    /// and never the centre.
    /// </summary>
    public void SetFolded(IEnumerable<string> ids, bool folded)
    {
        foreach (var id in ids.ToList())
        {
            if (id == RootId || !Topics.ContainsKey(id)) continue;
            if (folded && Under(id).IsEmpty) continue;
            Change(id, topic => topic with { Folded = folded });
        }
        Finish();
    }

    /// <summary>Fold every child of the centre that has something under it.</summary>
    public void FoldAll()
    {
        foreach (var id in Under(RootId))
        {
            if (!Under(id).IsEmpty) Change(id, topic => topic with { Folded = true });
        }
        Finish();
    }

    public void UnfoldAll()
    {
        foreach (var id in Topics.Where(each => each.Value.Folded).Select(each => each.Key).ToList())
        {
            Change(id, topic => topic with { Folded = false });
        }
        Finish();
    }

    /// <summary>The title of a topic, a boundary or a relationship.</summary>
    public void SetTitle(string id, IEnumerable<JsonValue> inline)
    {
        ImmutableArray<JsonValue> title = [.. inline];
        if (Topics.ContainsKey(id))
        {
            Change(id, topic => topic with { Title = title });
        }
        else if (Boundaries.FindIndex(boundary => boundary.Id == id) is >= 0 and var boundaryAt)
        {
            Boundaries[boundaryAt] = Boundaries[boundaryAt] with { Title = title };
        }
        else if (Relations.FindIndex(relation => relation.Id == id) is >= 0 and var relationAt)
        {
            Relations[relationAt] = Relations[relationAt] with { Title = title };
        }
        Finish();
    }

    /// <summary>
    /// Change topics' own fields. Where a topic hangs, what it sums up, and
    /// what the file held that this version does not use are put back if
    /// the change touched them, and each field is kept as it would read
    /// back. Ids that are not topics are passed over.
    /// </summary>
    public void Update(IEnumerable<string> ids, Func<MapTopic, MapTopic> change)
    {
        foreach (var id in ids.ToList())
        {
            if (!Topics.TryGetValue(id, out var old)) continue;
            var topic = change(old);
            var labels = ImmutableArray.CreateBuilder<string>();
            foreach (var label in topic.Labels.Select(each => PlainText(Inline(each))))
            {
                if (label.Length > 0 && !labels.Contains(label)) labels.Add(label);
            }
            Topics[id] = topic with
            {
                Id = old.Id,
                Parent = old.Parent,
                Summary = old.Summary,
                ExtraAttrs = old.ExtraAttrs,
                ExtraContent = old.ExtraContent,
                Position = old.Parent is null && id != RootId && topic.Position is { } position ? Held(position) : null,
                Href = topic.Href is { Length: > 0 } ? topic.Href : null,
                Image = topic.Image?["type"]?.StringValue == "image" ? topic.Image : null,
                Labels = labels.ToImmutable(),
            };
        }
        Finish();
    }

    // Helpers

    // Those that are not private are shared with MindMapDocument.Groups.cs.
    // They are steps of an edit, not edits: one that changes the map leaves
    // it for the edit to make whole.

    /// <summary>Whether the centre lays out its children on two sides.</summary>
    public bool IsTwoSided => StructureOf(RootId) == MapStructure.Map;

    /// <summary>Whether a topic, a boundary or a relationship has this id already.</summary>
    public bool IsTaken(string id) =>
        Topics.ContainsKey(id) || Boundaries.Any(boundary => boundary.Id == id) || Relations.Any(relation => relation.Id == id);

    /// <summary>How many levels lie under a topic: 0 for one with no children.</summary>
    public int HeightOf(string id)
    {
        var deepest = 0;
        var stack = new Stack<(string At, int Level)>();
        stack.Push((id, 0));
        while (stack.Count > 0)
        {
            var (at, level) = stack.Pop();
            deepest = Math.Max(deepest, level);
            foreach (var child in Under(at)) stack.Push((child, level + 1));
        }
        return deepest;
    }

    /// <summary>
    /// Whether branches this high can be put at a place: its parent is
    /// there and not inside <paramref name="outside"/>, and nothing would
    /// lie deeper than the limit.
    /// </summary>
    public bool Fits(IReadOnlyList<int> heights, MapPlace place, IReadOnlySet<string> outside)
    {
        var highest = heights.Count == 0 ? 0 : heights.Max();
        if (place is not MapPlace.Child { Of: var parent }) return highest <= DepthLimit;
        if (!Topics.ContainsKey(parent) || outside.Contains(parent) || AncestorsOf(parent).Any(outside.Contains)) return false;
        return DepthOf(parent) + 1 + highest <= DepthLimit;
    }

    /// <summary>
    /// Give every main topic of a map that has no side of its own the side
    /// it is on now. A side worked out by counting turns over when a topic
    /// before it comes or goes, and an edit is not to move topics it did
    /// not touch to the other side.
    /// </summary>
    public void PinMainSides()
    {
        var sides = MainSides;
        foreach (var id in ChildrenOf(RootId))
        {
            if (Topics.GetValueOrDefault(id) is { Side: null } && sides.TryGetValue(id, out var side))
            {
                Change(id, topic => topic with { Side = side });
            }
        }
    }

    /// <summary>
    /// How every edit ends. Nothing folds the centre or a topic with
    /// nothing under it, whichever edit took the last thing out from under
    /// it, so each is unfolded here, in one place; then the map is made
    /// whole. Reading keeps <c>folded</c> as it was written, so a map read
    /// and not yet edited may still hold one.
    /// </summary>
    public void Finish()
    {
        Change(RootId, topic => topic.Folded ? topic with { Folded = false } : topic);
        List<string>? empty = null;
        foreach (var (id, topic) in Topics)
        {
            if (topic.Folded && Under(id).IsEmpty) (empty ??= []).Add(id);
        }
        foreach (var id in empty ?? []) Change(id, topic => topic with { Folded = false });
        MakeWhole();
    }

    /// <summary>How many main topics are on each side.</summary>
    private (int Right, int Left) SideCounts()
    {
        var sides = MainSides;
        int right = 0, left = 0;
        foreach (var id in ChildrenOf(RootId))
        {
            if (!sides.TryGetValue(id, out var side)) continue;
            if (side == MapSide.Right) right++;
            else left++;
        }
        return (right, left);
    }

    /// <summary>The side with fewer main topics, and right on a tie.</summary>
    private static MapSide SideWithFewer((int Right, int Left) counts) => counts.Right <= counts.Left ? MapSide.Right : MapSide.Left;

    /// <summary>The first of the branch colours that the fewest main topics have.</summary>
    private BoardColor BranchColor()
    {
        var count = new Dictionary<BoardColor, int>();
        foreach (var id in ChildrenOf(RootId))
        {
            if (Topics.GetValueOrDefault(id)?.Color is { } color) count[color] = count.GetValueOrDefault(color) + 1;
        }
        var best = BranchColors[0];
        foreach (var color in BranchColors)
        {
            if (count.GetValueOrDefault(color) < count.GetValueOrDefault(best)) best = color;
        }
        return best;
    }

    /// <summary>
    /// Put topics into a parent's children before the child
    /// <paramref name="index"/> counts to, or last.
    /// </summary>
    private void Insert(IReadOnlyList<string> ids, string parent, int? index)
    {
        var order = Under(parent);
        var ordinary = order.Where(id => !IsSummary(id)).ToList();
        var position = order.Length;
        // A count before the first is the first.
        if (index is { } wanted && ordinary.Count > 0 && wanted < ordinary.Count)
        {
            var before = order.IndexOf(ordinary[Math.Max(wanted, 0)]);
            if (before >= 0) position = before;
        }
        ChildOrder[parent] = order.InsertRange(position, ids);
        foreach (var id in ids) Change(id, topic => topic with { Parent = parent });
    }

    /// <summary>
    /// In every boundary and summary, put in the place of each name the
    /// names it is given.
    /// </summary>
    private void RenameInGroups(IReadOnlyDictionary<string, IReadOnlyList<string>> names)
    {
        if (names.Count == 0) return;
        ImmutableArray<string> Renamed(ImmutableArray<string> list) =>
            [.. list.SelectMany(name => names.TryGetValue(name, out var given) ? given : [name])];
        for (var index = 0; index < Boundaries.Count; index++)
        {
            Boundaries[index] = Boundaries[index] with { Topics = Renamed(Boundaries[index].Topics) };
        }
        foreach (var (id, topic) in Topics.ToList())
        {
            if (topic.Summary is { } summary) Topics[id] = topic with { Summary = Renamed(summary) };
        }
    }

    /// <summary>
    /// Put topics that hang from nothing at a place: under the centre of a
    /// map all on one side, the place's, or for one topic alone the side it
    /// had in <paramref name="sides"/>, or else the side with fewer counted
    /// without them; under another parent with no side; or floating, each
    /// 48 below the one before. Of those that come to hang from the centre,
    /// each with no colour of its own gets a branch colour;
    /// <paramref name="wereMain"/> were under the centre before, and have
    /// not come to it.
    /// </summary>
    public void Put(IReadOnlyList<string> ids, MapPlace place, IReadOnlyDictionary<string, MapSide> sides, IReadOnlySet<string>? wereMain = null)
    {
        switch (place)
        {
            case MapPlace.Floating(var point):
                for (var step = 0; step < ids.Count; step++)
                {
                    var at = Held(new Point(point.X, point.Y + step * FloatingStep));
                    Change(ids[step], topic => topic with { Parent = null, Side = null, Position = at });
                }
                Floating.AddRange(ids);
                break;
            case MapPlace.Child(var parent, var index, var side):
                // What is put down in one go lands on one side, so that a
                // group that travels with it keeps all its topics. A main
                // topic moved alone keeps its own side.
                var twoSided = parent == RootId && IsTwoSided;
                MapSide? batchSide = null;
                if (twoSided)
                {
                    batchSide = side ?? (ids.Count == 1 && sides.TryGetValue(ids[0], out var own) ? own : (MapSide?)null)
                        ?? SideWithFewer(SideCounts());
                }
                foreach (var id in ids)
                {
                    MapSide? given;
                    if (parent != RootId || IsSummary(id)) given = null;
                    else given = twoSided ? batchSide : sides.TryGetValue(id, out var had) ? had : (MapSide?)null;
                    Change(id, topic => topic with { Position = null, Side = given });
                }
                Insert(ids, parent, index);
                Change(parent, above => above with { Folded = false });
                // A topic that comes to hang from the centre is a main
                // topic, and one with no colour of its own gets one as a
                // new main topic does, whatever the centre's shape. Each is
                // counted before the next is chosen, so several take
                // different ones. A summary's topic gets none, and a main
                // topic only moved among the others is left as it was.
                if (parent == RootId)
                {
                    foreach (var id in ids)
                    {
                        if (wereMain?.Contains(id) == true || Topics.GetValueOrDefault(id) is not { Color: null, Summary: null }) continue;
                        var color = BranchColor();
                        Change(id, topic => topic with { Color = color });
                    }
                }
                break;
        }
    }

    /// <summary>
    /// The topics of the summaries that sum up only topics among
    /// <paramref name="ids"/>, in their parents' order, whether or not a
    /// summary's own topic is among them. Moved or copied, these go with
    /// what they sum up.
    /// </summary>
    public List<string> SummariesWhollyIn(IReadOnlySet<string> ids)
    {
        var parents = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var id in ids.Order(StringComparer.Ordinal))
        {
            if (Topics.GetValueOrDefault(id)?.Parent is { } parent && seen.Add(parent)) parents.Add(parent);
        }
        return
        [
            .. parents.SelectMany(parent => SummariesOf(parent).Where(id =>
                Topics.GetValueOrDefault(id)?.Summary is { Length: > 0 } names && names.All(ids.Contains))),
        ];
    }

    /// <summary>
    /// Those of <see cref="SummariesWhollyIn"/> whose own topic is not
    /// moving: the moving ones are put down with the rest.
    /// </summary>
    private List<string> SummariesGoingWith(IReadOnlySet<string> moving) =>
        [.. SummariesWhollyIn(moving).Where(id => !moving.Contains(id))];

    /// <summary>
    /// Move branches, by the design's rule for runs. A boundary or a
    /// summary all of whose topics are moved goes with them: a boundary
    /// keeps its names, and a summary's topic is moved to their new parent
    /// with what is under it. Floating, they have no siblings to be round,
    /// and so the boundary is removed and the summary's topic stays where
    /// it was, an ordinary one. Of a group only some of whose topics are
    /// moved, each is first taken out, and once it is put down it is put
    /// back where it lies next to a topic of that one, whether one that
    /// stayed or one moved with it. Making the map whole afterwards takes
    /// in what lies between two members.
    /// </summary>
    private void Relocate(IReadOnlyList<string> roots, MapPlace place)
    {
        var moving = SetOf(roots.ToList());
        if (place is MapPlace.Child { Of: var target } && target == RootId) PinMainSides();
        else if (roots.Any(IsMain)) PinMainSides();
        var floats = place is MapPlace.Floating;
        var travelling = floats ? [] : SummariesGoingWith(moving);
        // A summary's topic moved with every topic it sums up stays a
        // summary under their new parent; moved without all of them it is
        // ordinary. Asked before anything is taken from its parent.
        var keptSummaries = floats
            ? []
            : SummariesWhollyIn(moving).Where(moving.Contains).ToHashSet(StringComparer.Ordinal);

        var groupsOf = new Dictionary<string, List<MapGroup>>(StringComparer.Ordinal);
        var movedMembers = new Dictionary<MapGroup, HashSet<string>>();
        void Note(string name, MapGroup group)
        {
            if (!groupsOf.TryGetValue(name, out var groups)) groupsOf[name] = groups = [];
            groups.Add(group);
            if (!movedMembers.TryGetValue(group, out var members)) movedMembers[group] = members = new HashSet<string>(StringComparer.Ordinal);
            members.Add(name);
        }
        for (var index = 0; index < Boundaries.Count; index++)
        {
            var names = Boundaries[index].Topics;
            if (!names.Any(moving.Contains)) continue;
            // Left with no names, making the map whole removes it.
            if (names.All(moving.Contains))
            {
                if (floats) Boundaries[index] = Boundaries[index] with { Topics = [] };
                continue;
            }
            foreach (var name in names.Where(moving.Contains)) Note(name, new MapGroup.Boundary(index));
            Boundaries[index] = Boundaries[index] with { Topics = [.. names.Where(name => !moving.Contains(name))] };
        }
        foreach (var (id, topic) in Topics.ToList())
        {
            if (moving.Contains(id) || topic.Summary is not { } names || !names.Any(moving.Contains)) continue;
            // Left with no names, making the map whole makes it ordinary.
            if (names.All(moving.Contains))
            {
                if (floats) Topics[id] = topic with { Summary = [] };
                continue;
            }
            foreach (var name in names.Where(moving.Contains)) Note(name, new MapGroup.Summary(id));
            Topics[id] = topic with { Summary = [.. names.Where(name => !moving.Contains(name))] };
        }

        var sides = new Dictionary<string, MapSide>(StringComparer.Ordinal);
        var wereMain = roots.Where(id => Topics.GetValueOrDefault(id)?.Parent == RootId).ToHashSet(StringComparer.Ordinal);
        var parents = new HashSet<string>(StringComparer.Ordinal);
        foreach (var id in roots)
        {
            if (Topics.GetValueOrDefault(id) is not { Parent: { } parent } topic) continue;
            parents.Add(parent);
            if (parent == RootId && topic.Summary is null && topic.Side is { } side) sides[id] = side;
        }
        foreach (var parent in parents)
        {
            if (ChildOrder.TryGetValue(parent, out var order)) ChildOrder[parent] = [.. order.Where(child => !moving.Contains(child))];
        }
        Floating.RemoveAll(moving.Contains);
        foreach (var id in roots)
        {
            var keeps = keptSummaries.Contains(id);
            Change(id, topic => topic with { Parent = null, Summary = keeps ? topic.Summary : null });
        }
        Put(roots, place, sides, wereMain);

        if (place is not MapPlace.Child { Of: var parentNow }) return;
        foreach (var id in travelling)
        {
            if (Topics.GetValueOrDefault(id)?.Parent is not { } old || old == parentNow) continue;
            if (ChildOrder.TryGetValue(old, out var order)) ChildOrder[old] = order.Remove(id);
            Change(id, topic => topic with { Parent = parentNow, Side = null });
            ChildOrder[parentNow] = Under(parentNow).Add(id);
        }

        if (groupsOf.Count == 0) return;
        var mainSides = parentNow == RootId ? MainSides : new Dictionary<string, MapSide>(StringComparer.Ordinal);
        var before = new Dictionary<string, string>(StringComparer.Ordinal);
        var after = new Dictionary<string, string>(StringComparer.Ordinal);
        // The last topic met on each side: 0 for no side, then right and left.
        var last = new string?[3];
        foreach (var id in ChildrenOf(parentNow))
        {
            var lane = mainSides.TryGetValue(id, out var side) ? side == MapSide.Right ? 1 : 2 : 0;
            if (last[lane] is { } previous)
            {
                before[id] = previous;
                after[previous] = id;
            }
            last[lane] = id;
        }
        // Each group's members are those it kept and those moved out of
        // it, worked out once and not once for each topic put back.
        var members = new Dictionary<MapGroup, HashSet<string>>();
        foreach (var (group, moved) in movedMembers)
        {
            var all = new HashSet<string>(moved, StringComparer.Ordinal);
            switch (group)
            {
                case MapGroup.Boundary(var index):
                    all.UnionWith(Boundaries[index].Topics);
                    break;
                case MapGroup.Summary(var topic):
                    all.UnionWith(Topics.GetValueOrDefault(topic)?.Summary ?? []);
                    break;
            }
            members[group] = all;
        }
        foreach (var id in roots)
        {
            foreach (var group in groupsOf.GetValueOrDefault(id) ?? [])
            {
                if (!members.TryGetValue(group, out var held)) continue;
                var beside = (before.TryGetValue(id, out var above) && held.Contains(above))
                    || (after.TryGetValue(id, out var below) && held.Contains(below));
                if (!beside) continue;
                switch (group)
                {
                    case MapGroup.Boundary(var index):
                        Boundaries[index] = Boundaries[index] with { Topics = Boundaries[index].Topics.Add(id) };
                        break;
                    case MapGroup.Summary(var topic):
                        Change(topic, summary => summary.Summary is { } names ? summary with { Summary = names.Add(id) } : summary);
                        break;
                }
            }
        }
    }
}
