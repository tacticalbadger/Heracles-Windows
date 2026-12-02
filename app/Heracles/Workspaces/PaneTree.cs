using System.Collections.Immutable;
using System.Text;
using System.Text.Json;

namespace Heracles.Workspaces;

/// <summary>How a split lays out its panes: side by side, or one above another.</summary>
internal enum SplitAxis
{
    Horizontal,
    Vertical,
}

/// <summary>Which side of a pane a new pane appears on.</summary>
internal enum SplitTarget
{
    Right,
    Down,
    Left,
    Up,
}

internal static class SplitTargets
{
    /// <summary>The way a split runs that has a pane on this side of another.</summary>
    public static SplitAxis Axis(this SplitTarget side) =>
        side is SplitTarget.Right or SplitTarget.Left ? SplitAxis.Horizontal : SplitAxis.Vertical;

    /// <summary>Whether a pane on this side comes after the one it is beside.</summary>
    public static bool ComesAfter(this SplitTarget side) => side is SplitTarget.Right or SplitTarget.Down;
}

/// <summary>
/// What is picked up to be put somewhere else: one tab, or a pane with every
/// tab in it.
/// </summary>
internal abstract record PaneDrag(string LeafId)
{
    /// <summary>One tab of the pane it is dragged from.</summary>
    public sealed record Tab(string LeafId, string NoteId) : PaneDrag(LeafId);

    /// <summary>A whole pane.</summary>
    public sealed record Pane(string LeafId) : PaneDrag(LeafId);

    /// <summary>The name a dragged pane goes under. A tab keeps its own (<see cref="TabDrag.Format"/>).</summary>
    public const string PaneFormat = "Heracles.Pane";

    private const string PanePrefix = "heracles-pane:";

    /// <summary>What is dragged, as text. A tab reads as it always did (see <see cref="TabDrag"/>).</summary>
    public string Text => this switch
    {
        Tab tab => new TabDrag(tab.LeafId, tab.NoteId).Text,
        _ => PanePrefix + LeafId,
    };

    public static PaneDrag? Parse(string? text)
    {
        if (TabDrag.Parse(text) is { } tab) return new Tab(tab.LeafId, tab.NoteId);
        if (text is not null && text.StartsWith(PanePrefix, StringComparison.Ordinal) && text.Length > PanePrefix.Length)
        {
            return new Pane(text[PanePrefix.Length..]);
        }
        return null;
    }

    /// <summary>
    /// What is handed to the system when the drag begins. Under a name of
    /// its own and not as text, as a tab is: a text box takes any text let
    /// go over it for itself.
    /// </summary>
    public IDataObject Data() => new DataObject(this is Tab ? TabDrag.Format : PaneFormat, Text);

    /// <summary>The tab or the pane in what was dragged here, or null when it is something else.</summary>
    public static PaneDrag? From(IDataObject data)
    {
        if (data.GetDataPresent(TabDrag.Format)) return Parse(data.GetData(TabDrag.Format) as string) as Tab;
        if (data.GetDataPresent(PaneFormat)) return Parse(data.GetData(PaneFormat) as string) as Pane;
        return null;
    }
}

/// <summary>Where something dragged would land.</summary>
internal abstract record PaneDropPlace
{
    /// <summary>Among a pane's tabs: at a place in the row, or at its end.</summary>
    public sealed record Tabs(string LeafId, int? Index = null) : PaneDropPlace;

    /// <summary>
    /// In a pane of its own on one side of a pane, or of a split and so of
    /// every pane in it.
    /// </summary>
    public sealed record Beside(string NodeId, SplitTarget Side) : PaneDropPlace;
}

internal abstract record PaneNode(string Id);

/// <summary>One pane: an ordered row of tabs, each a note, with one showing.</summary>
internal sealed record PaneLeaf(string Id, ImmutableArray<string> Tabs, string? ActiveTab) : PaneNode(Id)
{
    public static PaneLeaf Create(string? noteId = null) =>
        new(Guid.NewGuid().ToString(), noteId is null ? [] : [noteId], noteId);

    /// <summary>
    /// Remove a tab. If it was showing, the tab that slides into its place
    /// shows next, or the one before it at the end of the row.
    /// </summary>
    public PaneLeaf Close(string noteId)
    {
        var index = Tabs.IndexOf(noteId);
        if (index < 0) return this;
        var tabs = Tabs.RemoveAt(index);
        var active = ActiveTab != noteId ? ActiveTab : index < tabs.Length ? tabs[index] : tabs.LastOrDefault();
        return this with { Tabs = tabs, ActiveTab = active };
    }
}

/// <summary>Panes sharing a space, each with a share of it. The shares add up to 1.</summary>
internal sealed record PaneSplit(string Id, SplitAxis Axis, ImmutableArray<PaneNode> Children, ImmutableArray<double> Ratios)
    : PaneNode(Id)
{
    /// <summary>
    /// No pane is dragged smaller than this share of its split, while the two
    /// panes beside the divider have room for it.
    /// </summary>
    public const double SmallestShare = 0.12;

    /// <summary>
    /// The shares after the divider that follows child <paramref name="divider"/>
    /// is dragged by <paramref name="moved"/>, a share of the split. The two
    /// panes beside it trade room, and the rest keep theirs. Where the two
    /// have little between them, as in a row of many, the least is a quarter
    /// of what they have.
    /// </summary>
    public static IReadOnlyList<double> Resized(IReadOnlyList<double> ratios, int divider, double moved)
    {
        if (divider < 0 || divider + 1 >= ratios.Count) return ratios;
        var pair = ratios[divider] + ratios[divider + 1];
        var least = Math.Min(SmallestShare, pair / 4);
        var resized = ratios.ToArray();
        resized[divider] = Math.Min(Math.Max(ratios[divider] + moved, least), pair - least);
        resized[divider + 1] = pair - resized[divider];
        return resized;
    }

    /// <summary>A share for each child, whatever was stored.</summary>
    public ImmutableArray<double> Shares =>
        Ratios.Length == Children.Length ? Ratios : [.. Enumerable.Repeat(1.0 / Math.Max(Children.Length, 1), Children.Length)];
}

/// <summary>
/// One window's panes. A value: every change makes a new tree, which is what
/// lets a window save its layout and compare it.
/// </summary>
internal sealed class PaneTree
{
    public PaneNode Root { get; }

    /// <summary>The pane the next note opens in.</summary>
    public string FocusedLeafId { get; }

    public IReadOnlyList<PaneLeaf> Leaves { get; }

    public PaneTree() : this(PaneLeaf.Create(), "") { }

    /// <summary>A tree is never without a focused pane: one that is missing is replaced by the first.</summary>
    private PaneTree(PaneNode root, string focused)
    {
        Root = root;
        Leaves = LeavesOf(root).ToImmutableArray();
        FocusedLeafId = Leaves.Any(leaf => leaf.Id == focused) ? focused : Leaves[0].Id;
    }

    public PaneLeaf? Leaf(string id) => Leaves.FirstOrDefault(leaf => leaf.Id == id);

    /// <summary>The note showing in the focused pane.</summary>
    public string? ActiveNoteId => Leaf(FocusedLeafId)?.ActiveTab;

    private static IEnumerable<PaneLeaf> LeavesOf(PaneNode node) => node switch
    {
        PaneLeaf leaf => [leaf],
        PaneSplit split => split.Children.SelectMany(LeavesOf),
        _ => [],
    };

    // Changes. Each returns a new tree and leaves this one as it was.

    public PaneTree Focus(string leafId) => Leaf(leafId) is null ? this : new PaneTree(Root, leafId);

    /// <summary>Show a note in a pane, adding a tab for it if it has none there.</summary>
    public PaneTree Open(string noteId, string? leafId = null)
    {
        var target = leafId is not null && Leaf(leafId) is not null ? leafId : FocusedLeafId;
        var root = Replacing(target, Root, leaf => leaf with
        {
            Tabs = leaf.Tabs.Contains(noteId) ? leaf.Tabs : leaf.Tabs.Add(noteId),
            ActiveTab = noteId,
        });
        return new PaneTree(root, target);
    }

    public PaneTree Activate(string noteId, string leafId)
    {
        if (Leaf(leafId)?.Tabs.Contains(noteId) != true) return this;
        return new PaneTree(Replacing(leafId, Root, leaf => leaf with { ActiveTab = noteId }), leafId);
    }

    /// <summary>Close a tab. A pane left with no tabs closes too, unless it is the only one.</summary>
    public PaneTree CloseTab(string noteId, string leafId)
    {
        var closed = Update(leafId, leaf => leaf.Close(noteId));
        return closed.Leaf(leafId)?.Tabs.IsEmpty == true && closed.Leaves.Count > 1 ? closed.CloseLeaf(leafId) : closed;
    }

    /// <summary>Put a new pane beside an existing one, and focus it.</summary>
    public PaneTree Split(string leafId, SplitTarget target, string? noteId, out string newLeafId)
    {
        var added = PaneLeaf.Create(noteId);
        var root = Replacing(leafId, Root, existing => new PaneSplit(
            Guid.NewGuid().ToString(), target.Axis(),
            target.ComesAfter() ? [existing, added] : [added, existing],
            [0.5, 0.5]));
        newLeafId = added.Id;
        // If the pane to split was not there, nothing was added and the focus stays.
        return new PaneTree(root, LeavesOf(root).Any(leaf => leaf.Id == added.Id) ? added.Id : FocusedLeafId);
    }

    /// <summary>
    /// Close a pane. The others take up its space. The last pane is emptied in
    /// place, since a window always has one.
    /// </summary>
    public PaneTree CloseLeaf(string leafId) =>
        new(Pruning(Root, leaf => leaf.Id == leafId ? null : leaf) ?? PaneLeaf.Create(), FocusedLeafId);

    public PaneTree SetRatios(string splitId, IReadOnlyList<double> ratios)
    {
        PaneNode Apply(PaneNode node)
        {
            if (node is not PaneSplit split) return node;
            return split.Id == splitId && split.Ratios.Length == ratios.Count
                ? split with { Ratios = [.. ratios] }
                : split with { Children = [.. split.Children.Select(Apply)] };
        }
        return new PaneTree(Apply(Root), FocusedLeafId);
    }

    /// <summary>Take notes that no longer exist out of every pane. A pane this empties is closed.</summary>
    public PaneTree Remove(IReadOnlySet<string> notes)
    {
        var root = Pruning(Root, leaf =>
        {
            var kept = leaf;
            foreach (var note in leaf.Tabs.Where(notes.Contains)) kept = kept.Close(note);
            return kept.Tabs.IsEmpty && !leaf.Tabs.IsEmpty ? null : kept;
        });
        return new PaneTree(root ?? PaneLeaf.Create(), FocusedLeafId);
    }

    /// <summary>
    /// Keep only tabs for notes in <paramref name="notes"/>. For a layout
    /// restored from an earlier session, whose notes may have gone since.
    /// </summary>
    public PaneTree Keep(IReadOnlySet<string> notes) =>
        Remove(Leaves.SelectMany(leaf => leaf.Tabs).Where(tab => !notes.Contains(tab)).ToHashSet());

    /// <summary>Move a tab to a place in its own pane or another. Out-of-range places mean the end.</summary>
    public PaneTree MoveTab(string noteId, string sourceId, string destinationId, int index)
    {
        if (Leaf(sourceId)?.Tabs.Contains(noteId) != true || Leaf(destinationId) is null) return this;
        var moved = sourceId == destinationId ? this : Update(sourceId, leaf => leaf.Close(noteId));
        moved = moved.Update(destinationId, leaf =>
        {
            var tabs = leaf.Tabs.Remove(noteId);
            return leaf with { Tabs = tabs.Insert(index >= 0 && index <= tabs.Length ? index : tabs.Length, noteId), ActiveTab = noteId };
        });
        if (sourceId != destinationId && moved.Leaf(sourceId)?.Tabs.IsEmpty == true) moved = moved.CloseLeaf(sourceId);
        return moved.Focus(destinationId);
    }

    // Dragging

    /// <summary>
    /// Whether something dragged may be let go at a place: whether that can
    /// be done, and would leave the panes arranged any differently.
    /// </summary>
    public bool Accepts(PaneDrag drag, PaneDropPlace place) => Dropped(drag, place) is not null;

    /// <summary>
    /// The tree after a tab or a pane is put where it was let go, with the
    /// focus on it. Null when the drop cannot be done or would change nothing.
    /// </summary>
    public PaneTree? Dropped(PaneDrag drag, PaneDropPlace place)
    {
        PaneTree next;
        switch (drag, place)
        {
            case (PaneDrag.Tab tab, PaneDropPlace.Tabs tabs):
                next = MoveTab(tab.NoteId, tab.LeafId, tabs.LeafId, tabs.Index ?? int.MaxValue);
                break;

            case (PaneDrag.Tab tab, PaneDropPlace.Beside beside):
            {
                if (Leaf(tab.LeafId)?.Tabs.Contains(tab.NoteId) != true || PathTo(beside.NodeId, Root) is null) return null;
                var added = PaneLeaf.Create(tab.NoteId);
                next = new PaneTree(Inserting(added, beside.NodeId, beside.Side, Root), FocusedLeafId)
                    .Update(tab.LeafId, leaf => leaf.Close(tab.NoteId));
                if (next.Leaf(tab.LeafId)?.Tabs.IsEmpty == true) next = next.CloseLeaf(tab.LeafId);
                next = next.Focus(added.Id);
                break;
            }

            case (PaneDrag.Pane pane, PaneDropPlace.Tabs tabs):
            {
                if (pane.LeafId == tabs.LeafId || Leaf(pane.LeafId) is not { } moved || Leaf(tabs.LeafId) is null) return null;
                next = Update(tabs.LeafId, leaf =>
                {
                    // A note both panes had is there once, where the dragged pane's tabs go.
                    var kept = leaf.Tabs.RemoveAll(moved.Tabs.Contains);
                    var joined = kept.InsertRange(Math.Min(Math.Max(tabs.Index ?? kept.Length, 0), kept.Length), moved.Tabs);
                    var showing = moved.ActiveTab ?? (leaf.ActiveTab is { } was && joined.Contains(was) ? was : joined.LastOrDefault());
                    return leaf with { Tabs = joined, ActiveTab = showing };
                }).CloseLeaf(pane.LeafId).Focus(tabs.LeafId);
                break;
            }

            case (PaneDrag.Pane pane, PaneDropPlace.Beside beside):
            {
                if (Leaf(pane.LeafId) is not { } moved || PathTo(beside.NodeId, Root) is null) return null;
                // It goes in under another name before it is taken out, so that
                // what it is put beside is still there to be found: a split it
                // is the second pane of is gone the moment it leaves.
                var standIn = moved with { Id = Guid.NewGuid().ToString() };
                var root = Inserting(standIn, beside.NodeId, beside.Side, Root);
                root = Pruning(root, leaf => leaf.Id == pane.LeafId ? null : leaf) ?? PaneLeaf.Create();
                root = Replacing(standIn.Id, root, leaf => leaf with { Id = pane.LeafId });
                next = new PaneTree(root, pane.LeafId);
                // Moved along the row it was in, it changes places and nothing
                // changes size.
                if (ParentOf(pane.LeafId, Root) is { } before && ParentOf(pane.LeafId, next.Root) is { } after && before.Id == after.Id)
                {
                    var had = new Dictionary<string, double>();
                    var shares = before.Shares;
                    for (var index = 0; index < before.Children.Length; index++) had.TryAdd(before.Children[index].Id, shares[index]);
                    if (after.Children.All(child => had.ContainsKey(child.Id)))
                    {
                        next = next.SetRatios(after.Id, [.. after.Children.Select(child => had[child.Id])]);
                    }
                }
                break;
            }

            default:
                return null;
        }
        return SameArrangement(next.Root, Root) ? null : next;
    }

    /// <summary>
    /// The pane's own id, then the id of each split whose edge on that side is
    /// the pane's edge too and which would hold something put beside it there
    /// as a whole: the nearest first, the outermost last. A split that runs
    /// along that side is passed over, since beside it is only the end of its
    /// own row.
    /// </summary>
    public IReadOnlyList<string> Groups(string leafId, SplitTarget side)
    {
        if (PathTo(leafId, Root) is not { } path || path[^1] is not PaneLeaf) return [];
        var ids = new List<string> { leafId };
        var inner = leafId;
        for (var index = path.Count - 2; index >= 0; index--)
        {
            if (path[index] is not PaneSplit split) break;
            if (split.Axis == side.Axis())
            {
                // Only the pane at that end of the row reaches the row's edge.
                var end = side.ComesAfter() ? split.Children[^1] : split.Children[0];
                if (end.Id != inner) break;
            }
            else
            {
                ids.Add(split.Id);
            }
            inner = split.Id;
        }
        return ids;
    }

    /// <summary>
    /// Whether two trees have the same things in the same places, leaving out
    /// how much room each pane has and what the panes and splits are called.
    /// </summary>
    private static bool SameArrangement(PaneNode one, PaneNode other) => (one, other) switch
    {
        (PaneLeaf a, PaneLeaf b) => a.ActiveTab == b.ActiveTab && a.Tabs.SequenceEqual(b.Tabs),
        (PaneSplit a, PaneSplit b) => a.Axis == b.Axis && a.Children.Length == b.Children.Length
            && a.Children.Zip(b.Children).All(pair => SameArrangement(pair.First, pair.Second)),
        _ => false,
    };

    /// <summary>The nodes from the root down to the one with this id.</summary>
    private static IReadOnlyList<PaneNode>? PathTo(string id, PaneNode node)
    {
        if (node.Id == id) return [node];
        if (node is not PaneSplit split) return null;
        foreach (var child in split.Children)
        {
            if (PathTo(id, child) is { } rest) return [node, .. rest];
        }
        return null;
    }

    /// <summary>The split a pane or a split is directly in.</summary>
    private static PaneSplit? ParentOf(string id, PaneNode root) =>
        PathTo(id, root) is { Count: > 1 } path ? path[^2] as PaneSplit : null;

    /// <summary>
    /// Put a pane on one side of a pane or a split. In a row that runs the way
    /// it is put, it is one more in the row. Anywhere else, the two make a
    /// split of their own, in halves.
    /// </summary>
    private static PaneNode Inserting(PaneNode added, string nodeId, SplitTarget side, PaneNode node)
    {
        if (node.Id == nodeId)
        {
            // A row asked to take one at its end: an even share of it.
            if (node is PaneSplit row && row.Axis == side.Axis())
            {
                var share = 1.0 / (row.Children.Length + 1);
                var end = side.ComesAfter() ? row.Children.Length : 0;
                return row with
                {
                    Children = row.Children.Insert(end, added),
                    Ratios = row.Shares.Select(ratio => ratio * (1 - share)).ToImmutableArray().Insert(end, share),
                };
            }
            return new PaneSplit(Guid.NewGuid().ToString(), side.Axis(), side.ComesAfter() ? [node, added] : [added, node], [0.5, 0.5]);
        }
        if (node is not PaneSplit split) return node;
        var index = split.Axis == side.Axis() ? IndexOfChild(split, nodeId) : -1;
        if (index >= 0)
        {
            // Beside one of a row: next to it, with half of its room.
            var half = split.Shares[index] / 2;
            var place = side.ComesAfter() ? index + 1 : index;
            return split with
            {
                Children = split.Children.Insert(place, added),
                Ratios = split.Shares.SetItem(index, half).Insert(place, half),
            };
        }
        return split with { Children = [.. split.Children.Select(child => Inserting(added, nodeId, side, child))] };
    }

    private static int IndexOfChild(PaneSplit split, string id)
    {
        for (var index = 0; index < split.Children.Length; index++)
        {
            if (split.Children[index].Id == id) return index;
        }
        return -1;
    }

    // Helpers

    private PaneTree Update(string leafId, Func<PaneLeaf, PaneLeaf> change) =>
        new(Replacing(leafId, Root, change), FocusedLeafId);

    private static PaneNode Replacing(string leafId, PaneNode node, Func<PaneLeaf, PaneNode> make) => node switch
    {
        PaneLeaf leaf => leaf.Id == leafId ? make(leaf) : leaf,
        PaneSplit split => split with { Children = [.. split.Children.Select(child => Replacing(leafId, child, make))] },
        _ => node,
    };

    /// <summary>
    /// Rebuild the tree, letting <paramref name="keep"/> change or drop each
    /// leaf. A split left with one child is replaced by it, and one left with
    /// none goes.
    /// </summary>
    private static PaneNode? Pruning(PaneNode node, Func<PaneLeaf, PaneLeaf?> keep)
    {
        if (node is PaneLeaf leaf) return keep(leaf);
        if (node is not PaneSplit split) return null;

        var children = new List<PaneNode>();
        var ratios = new List<double>();
        for (var index = 0; index < split.Children.Length; index++)
        {
            if (Pruning(split.Children[index], keep) is not { } kept) continue;
            children.Add(kept);
            ratios.Add(index < split.Ratios.Length ? split.Ratios[index] : 1.0 / split.Children.Length);
        }
        if (children.Count <= 1) return children.FirstOrDefault();
        var total = ratios.Sum();
        return split with
        {
            Children = [.. children],
            Ratios = [.. ratios.Select(ratio => total > 0 ? ratio / total : 1.0 / children.Count)],
        };
    }

    // Saving and restoring

    public string ToJson()
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            writer.WriteStartObject();
            writer.WriteString("focused", FocusedLeafId);
            writer.WritePropertyName("root");
            Write(writer, Root);
            writer.WriteEndObject();
        }
        return Encoding.UTF8.GetString(stream.ToArray());
    }

    private static void Write(Utf8JsonWriter writer, PaneNode node)
    {
        writer.WriteStartObject();
        if (node is PaneLeaf leaf)
        {
            writer.WriteStartObject("leaf");
            writer.WriteString("id", leaf.Id);
            writer.WriteStartArray("tabs");
            foreach (var tab in leaf.Tabs) writer.WriteStringValue(tab);
            writer.WriteEndArray();
            if (leaf.ActiveTab is null) writer.WriteNull("active");
            else writer.WriteString("active", leaf.ActiveTab);
            writer.WriteEndObject();
        }
        else if (node is PaneSplit split)
        {
            writer.WriteStartObject("split");
            writer.WriteString("id", split.Id);
            writer.WriteString("axis", split.Axis == SplitAxis.Horizontal ? "h" : "v");
            writer.WriteStartArray("children");
            foreach (var child in split.Children) Write(writer, child);
            writer.WriteEndArray();
            writer.WriteStartArray("ratios");
            foreach (var ratio in split.Ratios) writer.WriteNumberValue(ratio);
            writer.WriteEndArray();
            writer.WriteEndObject();
        }
        writer.WriteEndObject();
    }

    /// <summary>
    /// Read a saved tree. Null for anything that is not one: the file belongs
    /// to an earlier run and may hold anything at all.
    /// </summary>
    public static PaneTree? FromJson(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try
        {
            using var document = JsonDocument.Parse(json);
            var top = document.RootElement;
            if (top.ValueKind != JsonValueKind.Object || !top.TryGetProperty("root", out var rootElement)) return null;
            var seen = new HashSet<string>();
            if (Read(rootElement, seen) is not { } root) return null;
            var focused = top.TryGetProperty("focused", out var f) && f.ValueKind == JsonValueKind.String ? f.GetString()! : "";
            return new PaneTree(root, focused);
        }
        catch (JsonException) { return null; }
        catch (InvalidOperationException) { return null; }
    }

    private static PaneNode? Read(JsonElement element, HashSet<string> seen)
    {
        if (element.ValueKind != JsonValueKind.Object) return null;
        if (element.TryGetProperty("leaf", out var leaf))
        {
            if (Text(leaf, "id") is not { Length: > 0 } id || !seen.Add(id)) return null;
            if (!leaf.TryGetProperty("tabs", out var tabsElement) || tabsElement.ValueKind != JsonValueKind.Array) return null;
            var tabs = new List<string>();
            foreach (var tab in tabsElement.EnumerateArray())
            {
                if (tab.ValueKind != JsonValueKind.String) return null;
                var note = tab.GetString()!;
                if (note.Length > 0 && !tabs.Contains(note)) tabs.Add(note);
            }
            var active = Text(leaf, "active");
            return new PaneLeaf(id, [.. tabs], active is not null && tabs.Contains(active) ? active : tabs.FirstOrDefault());
        }
        if (element.TryGetProperty("split", out var split))
        {
            if (Text(split, "id") is not { Length: > 0 } id || !seen.Add(id)) return null;
            var axis = Text(split, "axis") switch { "h" => SplitAxis.Horizontal, "v" => SplitAxis.Vertical, _ => (SplitAxis?)null };
            if (axis is null) return null;
            if (!split.TryGetProperty("children", out var childrenElement) || childrenElement.ValueKind != JsonValueKind.Array) return null;
            var children = new List<PaneNode>();
            foreach (var childElement in childrenElement.EnumerateArray())
            {
                if (Read(childElement, seen) is not { } child) return null;
                children.Add(child);
            }
            if (children.Count < 2) return null;

            // Shares that do not fit the children are replaced by equal ones.
            var ratios = new List<double>();
            if (split.TryGetProperty("ratios", out var ratiosElement) && ratiosElement.ValueKind == JsonValueKind.Array)
            {
                foreach (var ratio in ratiosElement.EnumerateArray())
                {
                    if (ratio.ValueKind == JsonValueKind.Number && ratio.TryGetDouble(out var value) && value > 0 && double.IsFinite(value)) ratios.Add(value);
                }
            }
            var total = ratios.Sum();
            var shares = ratios.Count == children.Count && total > 0
                ? ratios.Select(ratio => ratio / total)
                : Enumerable.Repeat(1.0 / children.Count, children.Count);
            return new PaneSplit(id, axis.Value, [.. children], [.. shares]);
        }
        return null;
    }

    private static string? Text(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
}
