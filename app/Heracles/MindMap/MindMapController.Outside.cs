using System.Runtime.InteropServices;
using Heracles.Editor;
using Heracles.Model;
using Heracles.Sidebar;

namespace Heracles.MindMap;

// What goes between a map and the rest of the PC: Copy, Cut, Paste and
// Duplicate, a note dragged from the sidebar, and a picture file dragged
// from Explorer. Done as the whiteboard does them for its own things.
//
// Everything here changes the map through `Change`, as one step, with the
// ids of what it makes worked out before the change: `Change` may run its
// work twice, and must make the same map each time.
internal sealed partial class MindMapController
{
    /// <summary>The map's own kind on the clipboard: a fragment's document.</summary>
    public const string ClipboardFormat = "com.heracles.notes.mindmap";

    /// <summary>
    /// How far each paste of the same copy, and a floating topic's
    /// duplicate, lands down and right of the one before.
    /// </summary>
    public const double PasteOffset = 16;

    /// <summary>
    /// The most lines of pasted text read, as an import stops at 20,000
    /// topics: a paste has no other cap, and is made in one change.
    /// </summary>
    public const int LongestPastedText = 20_000;

    /// <summary>
    /// How many times the same copy has been pasted floating, so that each
    /// lands further on than the last, and the clipboard it was counted for.
    /// </summary>
    private int floatingPastes;
    private long pastedChange = -1;

    /// <summary>
    /// The topics Copy, Cut and Duplicate take: those selected, without
    /// the centre, which is the map itself and is never copied as a topic.
    /// </summary>
    public HashSet<string> CopiedTopics =>
        new(selection.Where(id => id != Document.RootId && Document.Topics.ContainsKey(id)), StringComparer.Ordinal);

    // Copy

    /// <summary>
    /// Put the selected topics on the clipboard three ways: as the map's
    /// own, as a page's blocks, and as an indented list for any other app.
    /// </summary>
    public void CopySelection()
    {
        var topics = CopiedTopics;
        if (topics.Count == 0) return;
        var fragment = Document.Fragment(topics);
        // Neither a page nor plain text can look a note up, so a topic that
        // only stands for one is given the name the map shows for it.
        var named = NamingNotes(fragment);
        var data = new DataObject();
        data.SetData(ClipboardFormat, fragment.Json);
        if (Host?.MindMapBlocksOfTopics(this, named.Json) is { } blocks) data.SetData(BlockEditorController.ClipboardFormat, blocks);
        data.SetData(DataFormats.UnicodeText, IndentedList(named).Replace("\n", "\r\n"));
        Clipboard.Write(data);
        // The first paste of this copy is the first.
        floatingPastes = 0;
        pastedChange = Clipboard.Change;
    }

    /// <summary>
    /// A fragment with each topic that only stands for a note titled with
    /// the note's name, as the canvas draws it.
    /// </summary>
    private MindMapDocument NamingNotes(MindMapDocument fragment)
    {
        var named = fragment.Copy();
        foreach (var (id, topic) in fragment.Topics)
        {
            if (Measurer.ShownName(topic) is not { } shown) continue;
            named.Topics[id] = topic with { Title = MindMapDocument.Inline(shown.Name) };
        }
        return named;
    }

    /// <summary>
    /// The topics under a fragment's centre a line each, a tab for each
    /// level below the first, and a checkbox as a list in Markdown has one.
    /// </summary>
    public static string IndentedList(MindMapDocument fragment)
    {
        var first = fragment.DepthOf(fragment.RootId) + 1;
        return string.Join("\n", fragment.DescendantsOf(fragment.RootId).Select(id =>
        {
            var line = new string('\t', Math.Max(fragment.DepthOf(id) - first, 0));
            line += fragment.Topics.GetValueOrDefault(id)?.Check switch
            {
                MapCheck.Todo => "[ ] ",
                MapCheck.Done => "[x] ",
                _ => "",
            };
            return line + fragment.PlainTitle(id);
        }));
    }

    // Paste

    private static bool Holds(IDataObject data, string format)
    {
        try { return data.GetDataPresent(format); }
        catch (COMException) { return false; }
    }

    /// <summary>
    /// Whether the clipboard holds anything of a kind a map takes: topics
    /// copied on a map, blocks copied in a page, text, a picture, or a
    /// file, which may be one.
    ///
    /// Only the kinds are asked for, never what is in them. The menus ask
    /// this at every change of the map, each keystroke among them. Whether
    /// the text is blank, or the file a picture, is found out by the
    /// paste, which then does nothing.
    /// </summary>
    public bool CanPaste() => CanPaste(Clipboard.Read());

    public static bool CanPaste(IDataObject? data)
    {
        if (data is null) return false;
        string[] taken =
        [
            ClipboardFormat, BlockEditorController.ClipboardFormat, DataFormats.UnicodeText, "PNG", DataFormats.Bitmap,
            DataFormats.FileDrop,
        ];
        return taken.Any(format => Holds(data, format));
    }

    /// <summary>Paste what the clipboard holds: the keys' and the menus' Paste.</summary>
    public void Paste() => PasteFrom(Clipboard.Read());

    /// <summary>
    /// Paste as children of the one topic selected; with none or several,
    /// floating, the first in the middle of what is in view, or at
    /// <paramref name="point"/> when it is given.
    /// </summary>
    public void PasteFrom(IDataObject? data, Point? point = null)
    {
        if (data is null || !IsEditable || Pasted(data) is not { } fragment) return;
        if (fragment.ChildrenOf(fragment.RootId) is not [var first, ..] || !fragment.Topics.TryGetValue(first, out var topic)) return;
        MapPlace place;
        if (point is null && SelectedTopic is { } parent)
        {
            place = new MapPlace.Child(parent);
        }
        else if (Branch is { } branch)
        {
            // Floating, it would not be seen beside a branch shown alone.
            place = new MapPlace.Child(branch);
        }
        else
        {
            if (pastedChange != Clipboard.Change)
            {
                pastedChange = Clipboard.Change;
                floatingPastes = 0;
            }
            // Each paste of the same copy a little further on.
            var shift = point is null ? floatingPastes * PasteOffset : 0;
            var middle = point ?? VisibleMap.Middle();
            var size = Measurer.Box(topic, TopicLevel.Other, Document.Look).Size;
            place = new MapPlace.Floating(new Point(
                Math.Round(middle.X - size.Width / 2 + shift, MidpointRounding.AwayFromZero),
                Math.Round(middle.Y - size.Height / 2 + shift, MidpointRounding.AwayFromZero)));
        }
        var grafted = Graft(fragment, place);
        if (grafted.Count == 0) return;
        // Only a paste that landed moves the next one on.
        if (point is null && place is MapPlace.Floating) floatingPastes++;
        Select(grafted);
    }

    /// <summary>
    /// Paste floating at a point: the right-click menu's Paste on empty
    /// canvas. It hands over and settles what is open first, as a command does.
    /// </summary>
    public void Paste(Point point)
    {
        PrepareForChangeFromOutside();
        var data = Clipboard.Read();
        if (!CanPaste(data)) return;
        PasteFrom(data, point);
    }

    /// <summary>
    /// What a clipboard holds, as a fragment whose centre holds the topics
    /// to paste: the first of the map's own, a page's blocks, a picture, and
    /// text. Null when none of them gives a topic.
    /// </summary>
    private MindMapDocument? Pasted(IDataObject data)
    {
        static MindMapDocument? Topics(string? json) =>
            json is not null && MindMapDocument.FromJson(json) is { } fragment && fragment.ChildrenOf(fragment.RootId).Count > 0
                ? fragment
                : null;

        if (Topics(BlockEditorController.Read<string>(data, ClipboardFormat)) is { } own) return own;
        if (BlockEditorController.Read<string>(data, BlockEditorController.ClipboardFormat) is { } blocks
            && Topics(Host?.MindMapTopicsOfBlocks(this, blocks)) is { } converted)
        {
            return converted;
        }
        // A picture, unless what is copied is text that comes with one, as
        // the whiteboard and the page take it; picture files are pictures.
        // Pictures none of which can be taken paste nothing: the text that
        // comes with picture files is only their names.
        var files = BlockEditorController.ImageFiles(data);
        var text = BlockEditorController.Read<string>(data, DataFormats.UnicodeText);
        if (text is null || files.Count > 0)
        {
            var pictures = files.Count > 0
                ? [.. files.Select(PictureFile).OfType<(byte[] Data, string Mime)>()]
                : BlockEditorController.ImagesOn(data)
                    .Where(image => image.Data.LongLength <= LargestPictureFile)
                    .Select(image => (image.Data, image.Mime))
                    .ToList();
            return PictureTopics(pictures);
        }
        // Text that is empty or only white space makes no topic.
        if (string.IsNullOrWhiteSpace(text)) return null;
        return Topics(Host?.MindMapTopicsOfText(this, FirstLines(text)));
    }

    /// <summary>The text's first lines, as many as are read.</summary>
    public static string FirstLines(string text)
    {
        var count = 0;
        for (var index = 0; index < text.Length; index++)
        {
            if (text[index] != '\n' && !(text[index] == '\r' && (index + 1 >= text.Length || text[index + 1] != '\n'))) continue;
            count++;
            if (count == LongestPastedText) return text[..index];
        }
        return text;
    }

    // Duplicate

    /// <summary>
    /// Put a copy of the selected topics after the last of them, as its
    /// next siblings; a floating topic's copy floats a little down and
    /// right of it. The clipboard is left alone.
    /// </summary>
    public void DuplicateSelection()
    {
        var topics = CopiedTopics;
        var roots = Document.RootsOf(topics);
        if (roots.Count == 0) return;
        var fragment = Document.Fragment(topics);
        var attached = roots.Where(id => Document.Topics.GetValueOrDefault(id)?.Parent is not null).ToList();
        MapPlace place;
        if (attached.Count > 0 && Document.Topics[attached[^1]].Parent is { } parent)
        {
            // After it, or after the last child for a summary's topic,
            // which has no place among the ordinary children.
            var last = attached[^1];
            var index = Document.ChildrenOf(parent).IndexOf(last);
            place = new MapPlace.Child(parent, index < 0 ? null : index + 1, Document.SideOf(last));
        }
        else
        {
            place = new MapPlace.Floating(Shifted(Document.Topics.GetValueOrDefault(roots[0])?.Position ?? default));
        }
        // The fragment's ordinary roots are the ones `Graft` gives back, in
        // the same order: a floating one's copy is moved off beside it.
        var ordinary = fragment.ChildOrder.GetValueOrDefault(fragment.RootId, [])
            .Where(id => fragment.Topics.GetValueOrDefault(id)?.Summary is null)
            .ToList();
        var grafted = Graft(fragment, place, (map, made) =>
        {
            foreach (var (original, copy) in ordinary.Zip(made))
            {
                if (!map.Topics.TryGetValue(original, out var topic) || topic.Parent is not null) continue;
                map.Move([copy], new MapPlace.Floating(Shifted(topic.Position ?? default)));
            }
        });
        if (grafted.Count > 0) Select(grafted);
    }

    private static Point Shifted(Point point) => new(point.X + PasteOffset, point.Y + PasteOffset);

    // Grafting: `Graft` is beside the drag that copies, in the pointer's file.

    /// <summary>
    /// A fragment of topics each holding one picture, stored through the
    /// app as Picture… stores one. Null when none could be stored.
    /// </summary>
    private MindMapDocument? PictureTopics(IEnumerable<(byte[] Data, string Mime)> pictures)
    {
        askingEditor ??= new BlockEditorController();
        var sources = new List<string>();
        foreach (var (data, mime) in pictures)
        {
            if (Host?.EditorHost?.StoreImage(askingEditor, data, mime) is { } source) sources.Add(source);
        }
        if (sources.Count == 0) return null;
        return FragmentOf(sources.Select((source, at) => new MapTopic($"picture{at}") { Image = ImageNode(source) }));
    }

    /// <summary>A fragment whose centre holds these topics, in order.</summary>
    private static MindMapDocument FragmentOf(IEnumerable<MapTopic> topics)
    {
        var fragment = new MindMapDocument(() => "fragment");
        var order = new List<string>();
        foreach (var topic in topics)
        {
            fragment.Topics[topic.Id] = topic with { Parent = fragment.RootId };
            order.Add(topic.Id);
        }
        fragment.ChildOrder[fragment.RootId] = [.. fragment.ChildOrder.GetValueOrDefault(fragment.RootId, []), .. order];
        return fragment;
    }

    // Drags over the canvas

    private static string? NoteDragged(IDataObject data) =>
        Holds(data, SidebarDrop.Format) ? BlockEditorController.Read<string>(data, SidebarDrop.Format) : null;

    /// <summary>
    /// What a drag carrying this may do on the map: nothing, or leave a
    /// copy, which is what a topic for a note and a picture are.
    /// </summary>
    public DragDropEffects DragEffects(IDataObject data)
    {
        if (!IsEditable) return DragDropEffects.None;
        // A map does not stand for itself.
        if (NoteDragged(data) is { } dropped) return dropped.Length == 0 || dropped == NoteId ? DragDropEffects.None : DragDropEffects.Copy;
        return BlockEditorController.ImageFiles(data).Count == 0 ? DragDropEffects.None : DragDropEffects.Copy;
    }

    /// <summary>
    /// A drag is over the canvas at a point: where it would land is marked,
    /// as a dragged topic's landing is.
    /// </summary>
    public DragDropEffects DragHovers(IDataObject data, Point point)
    {
        var effects = DragEffects(data);
        Drop = effects == DragDropEffects.None ? null : Landing(data, point);
        return effects;
    }

    /// <summary>The drag left the canvas, or ended: nothing is marked.</summary>
    public void DragEnded() => Drop = null;

    public bool TakeDrop(IDataObject data, Point point)
    {
        Drop = null;
        if (DragEffects(data) == DragDropEffects.None) return false;
        // A drop changes a map that may not have the keyboard, and does not
        // pass through `Perform`: it hands over and settles as that does.
        PrepareForChangeFromOutside();
        if (!IsEditable) return false;
        if (NoteDragged(data) is { } dropped)
        {
            if (dropped.Length == 0 || dropped == NoteId || Landing(data, point) is not { } landing) return false;
            var topic = new MapTopic("note") { Href = new AppLink(dropped, null).Url };
            var made = Graft(FragmentOf([topic]), landing.Place);
            if (made.Count > 0) Select(made);
            return made.Count > 0;
        }
        var files = BlockEditorController.ImageFiles(data);
        var pictures = files.Select(PictureFile).OfType<(byte[] Data, string Mime)>().ToList();
        if (pictures.Count == 0) return false;
        if (Layout.TopicAt(point) is { } target)
        {
            // On a topic, the first picture becomes the topic's.
            askingEditor ??= new BlockEditorController();
            if (Host?.EditorHost?.StoreImage(askingEditor, pictures[0].Data, pictures[0].Mime) is not { } source) return false;
            var image = ImageNode(source);
            Change(map => map.Update([target], each => each with { Image = image }));
            Select([target]);
            return true;
        }
        if (Landing(data, point) is not { } place || PictureTopics(pictures) is not { } topics) return false;
        var grafted = Graft(topics, place.Place);
        if (grafted.Count > 0) Select(grafted);
        return grafted.Count > 0;
    }

    /// <summary>
    /// Where what a drag carries would land: a picture on the topic under
    /// it, and anything else where <c>Drop</c> puts something new the size
    /// of the topic it would make.
    /// </summary>
    private MapDrop? Landing(IDataObject data, Point point)
    {
        var probe = new MapTopic("");
        if (NoteDragged(data) is { } dropped)
        {
            probe = probe with { Href = new AppLink(dropped, null).Url };
        }
        else
        {
            if (Layout.TopicAt(point) is { } target) return new MapDrop(new MapPlace.Child(target), new MapDropMark.Onto(target));
            // A picture not yet loaded is measured at the size every such one has.
            probe = probe with { Image = ImageNode("heracles-image://pending") };
        }
        var size = Measurer.Box(probe, TopicLevel.Other, Document.Look).Size;
        return Document.Drop([], point, Layout, OnMap(DropReach), size, floats: LetsTopicsFloat);
    }

    /// <summary>
    /// Select as a click would, for whoever cannot point: a screen reader,
    /// and the checks. What is open on the map is settled first, as a click
    /// settles it.
    /// </summary>
    internal void SelectAsAClickWould(IEnumerable<string> ids)
    {
        var chosen = ids.ToList();
        PrepareForChangeFromOutside();
        Select(chosen.Where(Document.IsTaken));
    }

    /// <summary>
    /// What a command does before it changes the map, for what changes it
    /// without one: every other view of the map hands over what it holds,
    /// and the menu, a note, a panel and a title being typed are settled.
    /// </summary>
    private void PrepareForChangeFromOutside()
    {
        OthersHandOver();
        CloseMenu();
        CloseNote();
        SettlePanel();
        FinishTyping(removingEmptyNew: true);
    }
}
