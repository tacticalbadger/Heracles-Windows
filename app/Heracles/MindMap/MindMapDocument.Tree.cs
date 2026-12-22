using System.Collections.Immutable;
using Heracles.Whiteboard;

namespace Heracles.MindMap;

// Questions of the tree. Each walk keeps a stack or a list of its own, so
// that none recurses over the map's nesting.
internal sealed partial class MindMapDocument
{
    public MapTopic? Topic(string id) => Topics.GetValueOrDefault(id);

    private ImmutableArray<string> Under(string id) => ChildOrder.TryGetValue(id, out var order) ? order : [];

    /// <summary>A topic's children in order, without its summaries' topics.</summary>
    public List<string> ChildrenOf(string id) => [.. Under(id).Where(child => !IsSummary(child))];

    /// <summary>The topics of the summaries whose parent it is, in order.</summary>
    public List<string> SummariesOf(string id) => [.. Under(id).Where(IsSummary)];

    /// <summary>
    /// Nearest first. The walk stops after as many steps as there are
    /// topics, so that a ring left by a mistake cannot hang it.
    /// </summary>
    public List<string> AncestorsOf(string id)
    {
        var ancestors = new List<string>();
        var at = Topics.GetValueOrDefault(id)?.Parent;
        while (at is { } parent && ancestors.Count < Topics.Count)
        {
            ancestors.Add(parent);
            at = Topics.GetValueOrDefault(parent)?.Parent;
        }
        return ancestors;
    }

    /// <summary>0 for the centre and for a floating topic.</summary>
    public int DepthOf(string id)
    {
        var depth = 0;
        var at = Topics.GetValueOrDefault(id)?.Parent;
        while (at is { } parent && depth < Topics.Count)
        {
            depth++;
            at = Topics.GetValueOrDefault(parent)?.Parent;
        }
        return depth;
    }

    /// <summary>
    /// Everything under a topic, depth first in the order it is written,
    /// summaries' topics too, and not the topic itself.
    /// </summary>
    public List<string> DescendantsOf(string id)
    {
        var found = new List<string>();
        var stack = new Stack<string>(Under(id).Reverse());
        while (stack.Count > 0)
        {
            var next = stack.Pop();
            found.Add(next);
            var under = Under(next);
            for (var at = under.Length - 1; at >= 0; at--) stack.Push(under[at]);
        }
        return found;
    }

    /// <summary>True when no ancestor is folded.</summary>
    public bool IsVisible(string id) => !AncestorsOf(id).Any(above => Topics.GetValueOrDefault(above)?.Folded == true);

    /// <summary>Those of some topics with no ancestor among them, in the map's order.</summary>
    public List<string> RootsOf(IReadOnlySet<string> ids) =>
        [.. AllTopics.Where(id => ids.Contains(id) && !AncestorsOf(id).Any(ids.Contains))];

    /// <summary>
    /// Every topic: the centre and what is under it, depth first, then each
    /// floating topic and what is under it. The order they are written in.
    /// </summary>
    public List<string> AllTopics
    {
        get
        {
            var found = new List<string>(Topics.Count);
            var stack = new Stack<string>();
            for (var at = Floating.Count - 1; at >= 0; at--) stack.Push(Floating[at]);
            stack.Push(RootId);
            while (stack.Count > 0)
            {
                var next = stack.Pop();
                found.Add(next);
                var under = Under(next);
                for (var at = under.Length - 1; at >= 0; at--) stack.Push(under[at]);
            }
            return found;
        }
    }

    public string PlainTitle(string id) => PlainText(Topics.GetValueOrDefault(id)?.Title ?? []);

    /// <summary>A child of the centre.</summary>
    public bool IsMain(string id) => Topics.GetValueOrDefault(id)?.Parent == RootId;

    /// <summary>
    /// The side of a child of the centre when the centre's shape in effect
    /// is a map: its own, or with none, right while the right has no more
    /// than the left, counting the children before it. A summary's topic is
    /// on the side of what it sums up. Null for every other topic.
    ///
    /// The layout asks this too: it is the one place the rule lives. Each
    /// call counts the centre's children, so something that asks for many
    /// topics takes <see cref="MainSides"/> once instead.
    /// </summary>
    public MapSide? SideOf(string id)
    {
        if (Topics.GetValueOrDefault(id)?.Parent != RootId) return null;
        return MainSides.TryGetValue(id, out var side) ? side : null;
    }

    /// <summary>
    /// The side of every child of the centre, as <see cref="SideOf"/> gives
    /// it, worked out in one pass. Empty when the centre's shape in effect
    /// is not a map.
    /// </summary>
    public Dictionary<string, MapSide> MainSides
    {
        get
        {
            var sides = new Dictionary<string, MapSide>(StringComparer.Ordinal);
            if (StructureOf(RootId) != MapStructure.Map) return sides;
            int right = 0, left = 0;
            foreach (var child in ChildrenOf(RootId))
            {
                var side = Topics.GetValueOrDefault(child)?.Side ?? (right <= left ? MapSide.Right : MapSide.Left);
                sides[child] = side;
                if (side == MapSide.Right) right++;
                else left++;
            }
            foreach (var summary in SummariesOf(RootId))
            {
                if (Topics.GetValueOrDefault(summary)?.Summary is { Length: > 0 } names && sides.TryGetValue(names[0], out var side)) sides[summary] = side;
            }
            return sides;
        }
    }

    /// <summary>
    /// The siblings a topic is stacked with, in order, itself among them:
    /// its parent's children, and for a topic with a side, those on its
    /// side. The centre, a floating topic and a summary's topic are stacked
    /// alone.
    ///
    /// Each call goes through its parent's children, and for a main topic
    /// counts the sides, so something that asks for many topics takes
    /// <see cref="MainSides"/> once and the children of each parent once
    /// instead.
    /// </summary>
    public List<string> RunOf(string id)
    {
        if (!Topics.TryGetValue(id, out var topic)) return [];
        if (topic.Parent is not { } parent || topic.Summary is not null) return [id];
        var siblings = ChildrenOf(parent);
        if (parent != RootId) return siblings;
        var sides = MainSides;
        if (!sides.TryGetValue(id, out var side)) return siblings;
        return [.. siblings.Where(sibling => sides.TryGetValue(sibling, out var its) && its == side)];
    }

    /// <summary>
    /// Its own, or the nearest ancestor's; with none, a map under the
    /// centre and a tree to the right under a floating topic.
    /// </summary>
    public MapStructure StructureOf(string id)
    {
        if (Topics.GetValueOrDefault(id)?.Structure is { } own) return own;
        var above = AncestorsOf(id);
        foreach (var ancestor in above)
        {
            if (Topics.GetValueOrDefault(ancestor)?.Structure is { } inherited) return inherited;
        }
        return (above.Count > 0 ? above[^1] : id) == RootId ? MapStructure.Map : MapStructure.Right;
    }

    /// <summary>Its own, or the nearest ancestor's.</summary>
    public BoardColor? ColorOf(string id)
    {
        if (Topics.GetValueOrDefault(id)?.Color is { } own) return own;
        foreach (var ancestor in AncestorsOf(id))
        {
            if (Topics.GetValueOrDefault(ancestor)?.Color is { } inherited) return inherited;
        }
        return null;
    }
}
