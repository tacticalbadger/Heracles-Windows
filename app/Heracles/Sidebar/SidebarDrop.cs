using Heracles.Model;

namespace Heracles.Sidebar;

/// <summary>Which part of a row the pointer is over while something is dragged.</summary>
internal enum DropZone
{
    /// <summary>Its top edge: before it.</summary>
    Above,

    /// <summary>Its middle: on it.</summary>
    On,

    /// <summary>Its bottom edge: after it.</summary>
    Below,
}

/// <summary>
/// Where a drop would put a note: in the core's terms, and in the sidebar's,
/// which shows the person where it is going.
/// </summary>
/// <param name="ParentId">The note it goes inside. Null for a notebook, among the notebooks.</param>
/// <param name="BeforeId">The neighbour it goes before. Null for the end.</param>
/// <param name="OnKey">The row the drop is shown on, when it goes inside that row. Null when it goes between two rows.</param>
/// <param name="LineAt">The row a line is drawn above, when it goes between two rows: an index into the rows, or their count for "after the last". -1 when it is shown on a row.</param>
/// <param name="LineDepth">How far the line is indented: the depth of the rows it goes among.</param>
internal sealed record SidebarLanding(string? ParentId, string? BeforeId, string? OnKey, int LineAt, int LineDepth = 0);

/// <summary>
/// Where a note dragged in the sidebar lands. The Mac's rules
/// (<c>SidebarDrop</c> in <c>SidebarRows.swift</c>), worked out over the
/// rows as this sidebar lists them, with no view in sight:
///
/// Any note in a notebook can be picked up, and a notebook by its heading.
/// Let go between two rows, it goes there. Let go on a notebook, a section
/// or a page, it goes inside at the end. A notebook moves among the
/// notebooks. Nothing goes inside itself, or inside a to-do list or the
/// GitHub board, which show a board and not what is under them: let go on
/// one, a note lands beside it. Favorites, Archive and Trash keep their own
/// order and take no drops, and what is archived or in the trash is put
/// back from its menu, not dragged out.
/// </summary>
internal static class SidebarDrop
{
    /// <summary>The name a dragged note is carried under. Not text: a text box takes any text dropped on it.</summary>
    public const string Format = "Heracles.SidebarNote";

    /// <summary>True for the kinds that show the notes inside them. A to-do list and the GitHub board show a board.</summary>
    public static bool HoldsNotes(this NoteKind kind) => kind is NoteKind.Notebook or NoteKind.Section or NoteKind.Page;

    /// <summary>
    /// The part of a row a pointer is over. A row that holds notes has a
    /// middle, for "inside it"; any other row is before or after.
    /// </summary>
    /// <param name="y">How far down the row the pointer is.</param>
    /// <param name="height">The row's height.</param>
    public static DropZone ZoneAt(double y, double height, bool holdsNotes)
    {
        if (height <= 0) return DropZone.On;
        var part = y / height;
        if (!holdsNotes) return part < 0.5 ? DropZone.Above : DropZone.Below;
        return part < 0.25 ? DropZone.Above : part > 0.75 ? DropZone.Below : DropZone.On;
    }

    /// <summary>The note a row picks up when it is dragged, or null for a row that cannot be: a heading that is not a notebook, and anything archived or in the trash.</summary>
    public static Note? Dragged(SidebarRow row) =>
        row.Note is { Archived: false, Trashed: false } note && (row.Key.StartsWith("note:") || row.Key.StartsWith("notebook:") || row.Key.StartsWith("favorite:"))
            ? note
            : null;

    /// <summary>
    /// Where a dragged note would land, or null when it may not go there.
    /// </summary>
    /// <param name="rows">The rows as the sidebar shows them.</param>
    /// <param name="over">The row the pointer is over.</param>
    public static SidebarLanding? Landing(Note dragged, IReadOnlyList<SidebarRow> rows, int over, DropZone zone, Library library)
    {
        // What is in Archive or Trash is put back from its menu, not dragged out.
        if (dragged.Trashed || dragged.Archived) return null;
        if (over < 0 || over >= rows.Count) return null;
        var row = rows[over];
        // Only the tree takes drops: Favorites, Archive and Trash keep their own order.
        if (row.Note is not { } target || !(row.Key.StartsWith("note:") || row.Key.StartsWith("notebook:"))) return null;
        return dragged.Kind == NoteKind.Notebook
            ? NotebookLanding(dragged, rows, over, zone)
            : NoteLanding(dragged, target, rows, over, zone, library);
    }

    /// <summary>
    /// Where notes that are not in the library yet would land: files being
    /// imported, let go at a place in the sidebar. They land where a page
    /// dragged there would.
    /// </summary>
    public static SidebarLanding? LandingOfNew(IReadOnlyList<SidebarRow> rows, int over, DropZone zone, Library library)
    {
        if (over < 0 || over >= rows.Count) return null;
        var row = rows[over];
        if (row.Note is not { } target || !(row.Key.StartsWith("note:") || row.Key.StartsWith("notebook:"))) return null;
        return NoteLanding(null, target, rows, over, zone, library);
    }

    /// <summary>A notebook goes among the notebooks and nowhere else.</summary>
    private static SidebarLanding? NotebookLanding(Note dragged, IReadOnlyList<SidebarRow> rows, int over, DropZone zone)
    {
        // The notebook the pointer is in: its heading, or anything under it.
        var header = over;
        while (header >= 0 && !rows[header].Key.StartsWith("notebook:")) header--;
        if (header < 0) return null;
        // Held over itself, it stays where it is.
        if (rows[header].Note?.Id == dragged.Id) return null;
        // Above a notebook's own heading: before it. Anywhere else in it: after it.
        var place = over == header && zone == DropZone.Above ? header : EndOf(rows, header);
        // Let go just above itself it stays where it is, which is before the notebook after it.
        var before = place;
        if (before < rows.Count && rows[before].Note?.Id == dragged.Id && rows[before].Key.StartsWith("notebook:")) before = EndOf(rows, before);
        var beforeId = before < rows.Count && rows[before].Key.StartsWith("notebook:") ? rows[before].Note?.Id : null;
        return new SidebarLanding(null, beforeId, null, place);
    }

    /// <param name="dragged">Null for a note that is not in the library yet.</param>
    private static SidebarLanding? NoteLanding(Note? dragged, Note target, IReadOnlyList<SidebarRow> rows, int over, DropZone zone, Library library)
    {
        var row = rows[over];
        string parentId;
        string? beforeId;
        string? onKey = null;
        var lineAt = -1;
        var lineDepth = 0;

        if (row.Key.StartsWith("notebook:") && zone == DropZone.Above)
        {
            // Only notebooks are at the top. Between two of them, a note
            // goes to the end of the one above (and above the first, into it).
            var above = over - 1;
            while (above >= 0 && !rows[above].Key.StartsWith("notebook:")) above--;
            var into = above >= 0 ? above : over;
            parentId = rows[into].Note!.Id;
            beforeId = null;
            if (above >= 0)
            {
                lineAt = over;
                lineDepth = 1;
            }
            else onKey = row.Key;
        }
        else if (zone == DropZone.On && target.Kind.HoldsNotes())
        {
            // Inside it, at the end.
            parentId = target.Id;
            beforeId = null;
            onKey = row.Key;
        }
        else if (zone == DropZone.Below && target.Kind.HoldsNotes() && (row.IsExpanded || row.Key.StartsWith("notebook:")))
        {
            // Under an open row, or a notebook's heading: inside it, first.
            parentId = target.Id;
            var first = row.IsExpanded && over + 1 < rows.Count ? rows[over + 1].Note : null;
            beforeId = Skip(first, dragged, () => NextSibling(library, first));
            lineAt = over + 1;
            lineDepth = row.Depth + 1;
        }
        else if (zone == DropZone.Above)
        {
            // Before this row, among its own.
            if (target.ParentId is not { } parent) return null;
            parentId = parent;
            beforeId = Skip(target, dragged, () => NextSibling(library, target));
            lineAt = over;
            lineDepth = row.Depth;
        }
        else
        {
            // After this row, among its own. A to-do list shows a board, not
            // what is under it: let go on one, a note goes beside it.
            if (target.ParentId is not { } parent) return null;
            parentId = parent;
            var next = NextSibling(library, target);
            beforeId = Skip(next, dragged, () => NextSibling(library, next));
            lineAt = EndOf(rows, over);
            lineDepth = row.Depth;
        }

        // Never inside itself, or inside anything under itself.
        if (dragged is not null && library.Path(parentId).Any(note => note.Id == dragged.Id)) return null;
        if (library.Note(parentId) is not { } holder || !holder.Kind.HoldsNotes()) return null;
        return new SidebarLanding(parentId, beforeId, onKey, lineAt, lineDepth);
    }

    /// <summary>
    /// The id of a neighbour to go before. The rows still hold the dragged
    /// note: let go just above itself it stays where it is, which is before
    /// the row after it.
    /// </summary>
    private static string? Skip(Note? neighbour, Note? dragged, Func<Note?> afterIt) =>
        dragged is not null && neighbour?.Id == dragged.Id ? afterIt()?.Id : neighbour?.Id;

    /// <summary>The note listed after one, under the same parent. Null for the last.</summary>
    private static Note? NextSibling(Library library, Note? note)
    {
        if (note?.ParentId is not { } parentId) return null;
        var siblings = Children(library, parentId);
        var index = siblings.FindIndex(sibling => sibling.Id == note.Id);
        return index >= 0 && index + 1 < siblings.Count ? siblings[index + 1] : null;
    }

    /// <summary>What a note holds, in the order the sidebar lists it.</summary>
    private static List<Note> Children(Library library, string parentId)
    {
        LibraryNode? Find(IReadOnlyList<LibraryNode> nodes)
        {
            foreach (var node in nodes)
            {
                if (node.Id == parentId) return node;
                if (Find(node.Children) is { } inside) return inside;
            }
            return null;
        }
        return Find(library.Notebooks)?.Children.Select(node => node.Note).ToList() ?? [];
    }

    /// <summary>The first row after a row and everything shown under it.</summary>
    private static int EndOf(IReadOnlyList<SidebarRow> rows, int index)
    {
        var depth = rows[index].Depth;
        var isNotebook = rows[index].Key.StartsWith("notebook:");
        var end = index + 1;
        while (end < rows.Count && !rows[end].IsHeader && (isNotebook || rows[end].Depth > depth)) end++;
        return end;
    }
}
