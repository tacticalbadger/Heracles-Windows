using System.Collections.Immutable;

namespace Heracles.MindMap;

// What is done between topics, and copies: relationships, boundaries,
// summaries, a fragment and its graft. They end with Finish(), as every
// edit in MindMapDocument.Editing.cs does, and share its helpers.
internal sealed partial class MindMapDocument
{
    // Between topics

    /// <summary>
    /// An arrow from one topic to another. Null for one topic twice, for
    /// one that is not there, and when one already goes that way.
    /// </summary>
    public string? AddRelation(string from, string to, Func<string> newId)
    {
        if (from == to || !Topics.ContainsKey(from) || !Topics.ContainsKey(to)
            || Relations.Any(relation => relation.From == from && relation.To == to))
        {
            return null;
        }
        var id = newId();
        if (IsTaken(id)) return null;
        Relations.Add(new MapRelation(id, from, to));
        Finish();
        return id;
    }

    /// <summary>
    /// A boundary round the least run of siblings holding every root of
    /// <paramref name="ids"/>, widened past any group it would cut across.
    /// Null unless they can be grouped, and when a boundary is round that
    /// run already.
    /// </summary>
    public string? AddBoundary(IEnumerable<string> ids, Func<string> newId)
    {
        if (GroupRun(SetOf(ids)) is not { } run) return null;
        var members = run.ToHashSet(StringComparer.Ordinal);
        if (Boundaries.Any(boundary => members.SetEquals(boundary.Topics))) return null;
        var id = newId();
        if (IsTaken(id)) return null;
        Boundaries.Add(new MapBoundary(id, [.. run]));
        Finish();
        return id;
    }

    /// <summary>
    /// A summary of the least run of siblings holding every root of
    /// <paramref name="ids"/>, widened as a boundary is. Returns its
    /// topic's id. Null unless they can be grouped, and when a summary of
    /// that run is there already.
    /// </summary>
    public string? AddSummary(IEnumerable<string> ids, Func<string> newId)
    {
        if (GroupRun(SetOf(ids)) is not { } run || Topics.GetValueOrDefault(run[0])?.Parent is not { } parent) return null;
        var members = run.ToHashSet(StringComparer.Ordinal);
        if (SummariesOf(parent).Any(summary => members.SetEquals(Topics.GetValueOrDefault(summary)?.Summary ?? []))) return null;
        var id = newId();
        if (IsTaken(id)) return null;
        Topics[id] = new MapTopic(id) { Parent = parent, Summary = [.. run] };
        ChildOrder[parent] = Under(parent).Add(id);
        Finish();
        return id;
    }

    /// <summary>
    /// Whether these topics can share a boundary or a summary: their roots
    /// are ordinary children of one parent, and on one side of a map.
    /// </summary>
    public bool CanGroup(IEnumerable<string> ids)
    {
        var roots = RootsOf(SetOf(ids));
        if (roots.Count == 0 || Topics.GetValueOrDefault(roots[0])?.Parent is not { } parent) return false;
        var sides = parent == RootId ? MainSides : new Dictionary<string, MapSide>(StringComparer.Ordinal);
        MapSide? Side(string id) => sides.TryGetValue(id, out var side) ? side : null;
        var first = Side(roots[0]);
        return roots.All(id => Topics.GetValueOrDefault(id) is { } topic && topic.Parent == parent && topic.Summary is null && Side(id) == first);
    }

    /// <summary>
    /// The run a new group of these topics covers: from the first root to
    /// the last along their run, widened until it cuts across no boundary
    /// or summary of the same siblings, though it may lie inside one or
    /// hold one. Null unless they can be grouped.
    /// </summary>
    private List<string>? GroupRun(IReadOnlySet<string> ids)
    {
        if (!CanGroup(ids)) return null;
        var roots = RootsOf(ids);
        var line = RunOf(roots[0]);
        var place = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var at = 0; at < line.Count; at++) place[line[at]] = at;
        var ends = roots.Where(place.ContainsKey).Select(root => place[root]).ToList();
        if (ends.Count == 0) return null;
        int low = ends.Min(), high = ends.Max();

        var spans = new List<(int Low, int High)>();
        void Span(IEnumerable<string> names)
        {
            var at = names.Where(place.ContainsKey).Select(name => place[name]).ToList();
            if (at.Count > 0) spans.Add((at.Min(), at.Max()));
        }
        foreach (var boundary in Boundaries) Span(boundary.Topics);
        if (Topics.GetValueOrDefault(roots[0])?.Parent is { } parent)
        {
            foreach (var summary in SummariesOf(parent)) Span(Topics.GetValueOrDefault(summary)?.Summary ?? []);
        }
        var widened = true;
        while (widened)
        {
            widened = false;
            foreach (var other in spans)
            {
                if (other.Low > high || other.High < low) continue;
                var inside = other.Low >= low && other.High <= high;
                var around = other.Low <= low && other.High >= high;
                if (inside || around) continue;
                low = Math.Min(low, other.Low);
                high = Math.Max(high, other.High);
                widened = true;
            }
        }
        return line.GetRange(low, high - low + 1);
    }

    // Copies

    /// <summary>
    /// A map whose centre is a new untitled topic, <c>fragment</c>, with
    /// copies of the roots of <paramref name="named"/> as its children in
    /// the map's order: their ids kept, and their own fields but the side,
    /// the position and what a summary's topic sums up, with everything
    /// under them as it is. It takes the boundaries and relationships that
    /// lie wholly inside what is copied; the summaries come with the topics
    /// under the roots.
    /// </summary>
    public MindMapDocument Fragment(IEnumerable<string> named)
    {
        var roots = RootsOf(SetOf(named));
        var copy = new MindMapDocument(() => "fragment") { Look = Look };
        // Its children are one list with no sides, so that a boundary or a
        // summary across several of them is not split by the sides a map's
        // centre would give them.
        copy.Change(copy.RootId, topic => topic with { Structure = MapStructure.Right });
        var copied = new HashSet<string>(StringComparer.Ordinal);
        // A summary all of whose topics are copied lies wholly inside the
        // copy, and comes with them, its own topic and what is under it
        // too. Its topic may be one of the roots, selected with its run.
        var summaries = SummariesWhollyIn(SetOf(roots));
        var ordinary = roots.Where(root => !summaries.Contains(root)).ToList();
        foreach (var root in ordinary.Concat(summaries))
        {
            if (!Topics.TryGetValue(root, out var topic)) continue;
            copy.Topics[root] = topic with
            {
                Parent = copy.RootId,
                Side = null,
                Position = null,
                Summary = summaries.Contains(root) ? topic.Summary : null,
            };
            copied.Add(root);
            if (ChildOrder.TryGetValue(root, out var under)) copy.ChildOrder[root] = under;
            foreach (var id in DescendantsOf(root))
            {
                if (Topics.TryGetValue(id, out var below)) copy.Topics[id] = below;
                if (ChildOrder.TryGetValue(id, out var order)) copy.ChildOrder[id] = order;
                copied.Add(id);
            }
        }
        if (roots.Count > 0) copy.ChildOrder[copy.RootId] = [.. ordinary, .. summaries];
        copy.Boundaries = [.. Boundaries.Where(boundary => !boundary.Topics.IsEmpty && boundary.Topics.All(copied.Contains))];
        copy.Relations = [.. Relations.Where(relation => copied.Contains(relation.From) && copied.Contains(relation.To))];
        copy.MakeWhole();
        return copy;
    }

    /// <summary>
    /// Put a copy of a fragment's centre's children at
    /// <paramref name="place"/>. Every topic, boundary and relationship
    /// gets a new id from <paramref name="newId"/>, in the fragment's
    /// order; the topics keep what they carry, and the roots that become
    /// main topics of a map take one side together: the place's, or the
    /// side with fewer. Returns the new ids of the ordinary children:
    /// none, with nothing changed, when the place's parent is not there,
    /// when a topic would lie deeper than the limit, or when
    /// <paramref name="newId"/> gives a name that is taken.
    /// </summary>
    public List<string> Graft(MindMapDocument fragment, MapPlace place, Func<string> newId)
    {
        var roots = fragment.Under(fragment.RootId);
        if (roots.IsEmpty || !Fits([.. roots.Select(fragment.HeightOf)], place, new HashSet<string>())) return [];

        var order = fragment.DescendantsOf(fragment.RootId);
        var names = new Dictionary<string, string>(StringComparer.Ordinal);
        var given = new HashSet<string>(StringComparer.Ordinal);
        string? Name()
        {
            var id = newId();
            return !IsTaken(id) && given.Add(id) ? id : null;
        }
        foreach (var id in order)
        {
            if (Name() is not { } made) return [];
            names[id] = made;
        }
        ImmutableArray<string> Renamed(IEnumerable<string> list) =>
            [.. list.Where(names.ContainsKey).Select(name => names[name])];
        var newBoundaries = new List<MapBoundary>();
        foreach (var boundary in fragment.Boundaries)
        {
            if (Name() is not { } made) return [];
            newBoundaries.Add(new MapBoundary(made, Renamed(boundary.Topics)) { Title = boundary.Title, Color = boundary.Color });
        }
        var newRelations = new List<MapRelation>();
        foreach (var relation in fragment.Relations)
        {
            // One that names a topic the fragment does not hold is let go.
            if (!names.TryGetValue(relation.From, out var from) || !names.TryGetValue(relation.To, out var to)) continue;
            if (Name() is not { } made) return [];
            newRelations.Add(new MapRelation(made, from, to) { Title = relation.Title });
        }

        foreach (var id in order)
        {
            if (!fragment.Topics.TryGetValue(id, out var topic) || !names.TryGetValue(id, out var made)) continue;
            Topics[made] = topic with
            {
                Id = made,
                Parent = topic.Parent is { } parent && names.TryGetValue(parent, out var above) ? above : null,
                Summary = topic.Summary is { } summed ? Renamed(summed) : null,
            };
            if (fragment.ChildOrder.TryGetValue(id, out var children)) ChildOrder[made] = Renamed(children);
        }
        var grafted = Renamed(roots);
        if (place is MapPlace.Child { Of: var target } && target == RootId) PinMainSides();
        Put(grafted, place, new Dictionary<string, MapSide>());
        Boundaries.AddRange(newBoundaries);
        Relations.AddRange(newRelations);
        Finish();
        // A summary's topic that came with them is not one of what was put.
        return [.. roots.Where(root => fragment.Topics.GetValueOrDefault(root)?.Summary is null && names.ContainsKey(root)).Select(root => names[root])];
    }
}
