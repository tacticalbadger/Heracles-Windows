using System.Collections.Immutable;

namespace Heracles.Whiteboard;

// What is done to a board. Each of these gives the board as it is
// afterwards and touches nothing else: a view is made to match, and
// whoever asked keeps the board there was for Undo.
//
// Translated from the Mac's BoardDocument+Editing.swift. There a board is
// a value that is changed where it stands. Here it never changes, and each
// edit gives another.
internal sealed partial class BoardDocument
{
    private BoardDocument With(IEnumerable<BoardItem> items) => new(items);

    private BoardDocument Changing(Func<BoardItem, BoardItem> change) => With(Items.Select(change));

    /// <summary>Put a thing on the board, in front of everything.</summary>
    public BoardDocument Add(BoardItem item) => With(Items.Add(item));

    /// <summary>
    /// Take things off the board. An arrow that was on one of them, and is
    /// not itself taken, keeps that end where it was, as a point.
    /// </summary>
    public BoardDocument Remove(IEnumerable<string> removing, BoardLayout layout)
    {
        var ids = removing.ToHashSet();
        if (!Items.Any(item => ids.Contains(item.Id))) return this;
        var kept = new List<BoardItem>();
        foreach (var item in Items)
        {
            if (ids.Contains(item.Id)) continue;
            if (item.Kind is BoardKind.Arrow arrow && EndsOf(item, layout) is { } ends)
            {
                var from = arrow.From.Item is { } start && ids.Contains(start) ? BoardEnd.At(ends.From) : arrow.From;
                var to = arrow.To.Item is { } finish && ids.Contains(finish) ? BoardEnd.At(ends.To) : arrow.To;
                kept.Add(item with { Kind = arrow with { From = from, To = to } });
            }
            else
            {
                kept.Add(item);
            }
        }
        return With(kept).DissolvingGroupsOfOne();
    }

    /// <summary>
    /// Move things. An arrow's end that is on a thing follows that thing
    /// and is not moved here: only its ends that are points move, and only
    /// when the arrow itself is among what is moved.
    /// </summary>
    public BoardDocument Move(IEnumerable<string> moving, Vector offset)
    {
        if (offset == default) return this;
        var ids = moving.ToHashSet();
        BoardEnd Moved(BoardEnd end) => end.Item is null ? BoardEnd.At(end.Point + offset) : end;
        return Changing(item => !ids.Contains(item.Id) ? item : item with
        {
            Kind = item.Kind switch
            {
                BoardKind.Card card => card with { Frame = Rect.Offset(card.Frame, offset) },
                BoardKind.Link link => link with { Origin = link.Origin + offset },
                BoardKind.Shape shape => shape with { Frame = Rect.Offset(shape.Frame, offset) },
                BoardKind.Arrow arrow => arrow with { From = Moved(arrow.From), To = Moved(arrow.To) },
                BoardKind.Ink ink => ink with { Points = [.. ink.Points.Select(point => point + offset)] },
                _ => item.Kind,
            },
        });
    }

    /// <summary>
    /// Give a thing a new frame. A card takes its width from it, and its
    /// height as the least it may be. A link takes its place and width.
    /// Nothing is made smaller than the least a thing may be.
    /// </summary>
    public BoardDocument Resize(string id, Rect frame)
    {
        var width = Math.Max(frame.Width, LeastSide);
        return Changing(item => item.Id != id ? item : item with
        {
            Kind = item.Kind switch
            {
                BoardKind.Card card => card with { Frame = new Rect(frame.X, frame.Y, width, Math.Max(frame.Height, 0)) },
                BoardKind.Link link => link with { Origin = frame.Location, Width = width },
                BoardKind.Shape shape => shape with { Frame = new Rect(frame.X, frame.Y, width, Math.Max(frame.Height, LeastSide)) },
                _ => item.Kind,
            },
        });
    }

    /// <summary>Which ends of these arrows have a head. Nothing else has any.</summary>
    public BoardDocument SetHeads(BoardHeads heads, IEnumerable<string> of)
    {
        var ids = of.ToHashSet();
        return Changing(item => ids.Contains(item.Id) && item.Kind is BoardKind.Arrow arrow ? item with { Kind = arrow with { Heads = heads } } : item);
    }

    /// <summary>
    /// Colour things. A card can also have none. A shape, an arrow and a
    /// stroke always have one, so null leaves theirs as it is.
    /// </summary>
    public BoardDocument SetColor(BoardColor? color, IEnumerable<string> of)
    {
        var ids = of.ToHashSet();
        return Changing(item => !ids.Contains(item.Id) ? item : item with
        {
            Kind = item.Kind switch
            {
                BoardKind.Card card => card with { Color = color },
                BoardKind.Shape shape => shape with { Color = color ?? shape.Color },
                BoardKind.Arrow arrow => arrow with { Color = color ?? arrow.Color },
                BoardKind.Ink ink => ink with { Color = color ?? ink.Color },
                _ => item.Kind,
            },
        });
    }

    /// <summary>A card's blocks, as its editor has them now.</summary>
    public BoardDocument SetBlocks(string id, ImmutableArray<Heracles.Editor.JsonValue> blocks) =>
        Changing(item => item.Id == id && item.Kind is BoardKind.Card card ? item with { Kind = card with { Blocks = blocks } } : item);

    /// <summary>One thing made another, in its place: a stroke of the pen with a point more.</summary>
    public BoardDocument WithKind(string id, BoardKind kind) =>
        Changing(item => item.Id == id ? item with { Kind = kind } : item);

    /// <summary>
    /// Put things in front of all the others, in the order they had among
    /// themselves.
    /// </summary>
    public BoardDocument BringToFront(IEnumerable<string> of)
    {
        var ids = of.ToHashSet();
        return With(Items.Where(item => !ids.Contains(item.Id)).Concat(Items.Where(item => ids.Contains(item.Id))));
    }

    public BoardDocument SendToBack(IEnumerable<string> of)
    {
        var ids = of.ToHashSet();
        return With(Items.Where(item => ids.Contains(item.Id)).Concat(Items.Where(item => !ids.Contains(item.Id))));
    }

    /// <summary>
    /// Make one group of these things and of every group any of them is
    /// in. One thing alone is no group.
    /// </summary>
    public BoardDocument Group(IEnumerable<string> of, string? groupId = null)
    {
        var members = WithGroups(of);
        if (Items.Count(item => members.Contains(item.Id) && !item.Kind.IsUnknown) <= 1) return this;
        var named = groupId ?? MadeId();
        return Changing(item => members.Contains(item.Id) && !item.Kind.IsUnknown ? item with { Group = named } : item);
    }

    /// <summary>Take apart every group any of these things is in.</summary>
    public BoardDocument Ungroup(IEnumerable<string> of)
    {
        var members = WithGroups(of);
        return Changing(item => members.Contains(item.Id) ? item with { Group = null } : item);
    }

    private BoardDocument DissolvingGroupsOfOne()
    {
        var sizes = Items.Where(item => item.Group is not null).GroupBy(item => item.Group!).ToDictionary(group => group.Key, group => group.Count());
        return Changing(item => item.Group is { } group && sizes[group] == 1 ? item with { Group = null } : item);
    }

    /// <summary>Put an arrow's end on a thing, or at a point.</summary>
    public BoardDocument SetEnd(BoardEnd end, string arrowId, bool isFrom) => Changing(item =>
        item.Id == arrowId && item.Kind is BoardKind.Arrow arrow
            ? item with { Kind = isFrom ? arrow with { From = end } : arrow with { To = end } }
            : item);

    /// <summary>
    /// What a copy of these things carries, in their order. An arrow's end
    /// on a thing that is not copied becomes a point where it was, and one
    /// thing of a group, copied without the others, is in no group.
    /// </summary>
    public BoardDocument Copied(IEnumerable<string> copying, BoardLayout layout)
    {
        var ids = copying.ToHashSet();
        var copy = new List<BoardItem>();
        foreach (var item in Items.Where(item => ids.Contains(item.Id) && !item.Kind.IsUnknown))
        {
            if (item.Kind is BoardKind.Arrow arrow && EndsOf(item, layout) is { } ends)
            {
                var from = arrow.From.Item is { } start && !ids.Contains(start) ? BoardEnd.At(ends.From) : arrow.From;
                var to = arrow.To.Item is { } finish && !ids.Contains(finish) ? BoardEnd.At(ends.To) : arrow.To;
                copy.Add(item with { Kind = arrow with { From = from, To = to } });
            }
            else
            {
                copy.Add(item);
            }
        }
        return With(copy).DissolvingGroupsOfOne();
    }

    /// <summary>
    /// Put a copy on the board, in front, moved by an offset. Every thing
    /// gets an id of its own, and the copies' arrows and groups are among
    /// the copies. Gives the board, and the new ids.
    /// </summary>
    public (BoardDocument Board, ImmutableHashSet<string> Ids) Paste(BoardDocument copy, Vector offset, Func<string>? newId = null)
    {
        newId ??= MadeId;
        var names = new Dictionary<string, string>();
        foreach (var item in copy.Items) names[item.Id] = newId();
        var groups = new Dictionary<string, string>();
        foreach (var item in copy.Items)
        {
            if (item.Group is { } group && !groups.ContainsKey(group)) groups[group] = newId();
        }
        BoardEnd Renamed(BoardEnd end) => end.Item is { } id && names.TryGetValue(id, out var name) ? BoardEnd.On(name) : end;
        var fresh = copy.With(copy.Items.Select(item => new BoardItem(
            names[item.Id],
            item.Kind is BoardKind.Arrow arrow ? arrow with { From = Renamed(arrow.From), To = Renamed(arrow.To) } : item.Kind,
            item.Group is { } group ? groups.GetValueOrDefault(group) : null)));
        var ids = fresh.Items.Select(item => item.Id).ToImmutableHashSet();
        fresh = fresh.Move(ids, offset);
        return (With(Items.AddRange(fresh.Items)), ids);
    }
}
