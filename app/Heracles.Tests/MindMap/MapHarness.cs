using System.Globalization;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Input;
using Heracles.Core;
using Heracles.Editor;
using Heracles.MindMap;
using Heracles.Tests.Editor;
using Heracles.Tests.Whiteboard;

namespace Heracles.Tests.MindMap;

/// <summary>
/// A mind map's surface laid out as a pane 900 by 700 would lay it out, in
/// no window at all, with the test standing in for the app around it. What
/// it converts, the core converts. Made and used inside <see cref="Sta.Run"/>.
/// </summary>
internal sealed class MapHarness : IMindMapHost
{
    /// <summary>
    /// A small tree to the right: Trip, with Friday (over Ferry) and
    /// Saturday under it.
    /// </summary>
    public static readonly string Small = Doc(
        T("a", null, "Trip", ", 'structure': 'right'"), T("b", "a", "Friday"), T("c", "a", "Saturday"), T("d", "b", "Ferry"));

    /// <summary>A topic's node: its id, its parent, its title, and more attributes written with single quotes.</summary>
    public static string T(string id, string? parent, string title, string more = "") => Maps.Q(
        "{'type': 'mindTopic', 'attrs': {'id': '" + id + "'" + (parent is null ? "" : ", 'parent': '" + parent + "'") + more
        + "}, 'content': [{'type': 'mindTitle', 'content': [{'type': 'text', 'text': '" + title + "'}]}]}");

    public static string Doc(params string[] nodes) =>
        "{\"type\": \"doc\", \"content\": [{\"type\": \"mindMap\", \"attrs\": {\"theme\": \"classic\"}}," + string.Join(",", nodes) + "]}";

    public MindMapController Map { get; }

    public int Changes { get; private set; }

    public int Focuses { get; private set; }

    /// <summary>How many times the map said it was about to be worked on.</summary>
    public int Uses { get; private set; }

    public List<(string Href, bool Beside)> Opened { get; } = [];

    public List<string> CentreTitles { get; } = [];

    public Dictionary<string, (string Title, string? Icon)> Notes { get; } = new() { ["note-1"] = ("Trip plan", null) };

    public TestHost Pictures { get; } = new();

    public TestClipboard Clipboard { get; } = new();

    /// <summary>The panels the map asked to have shown, which no test puts on the screen.</summary>
    public List<FrameworkElement> Panels { get; } = [];

    public IBlockEditorHost? EditorHost => Pictures;

    public MapHarness(string? json = null, double width = 900, double height = 700, bool editable = true)
    {
        Map = new MindMapController(Maps.Counter("n")) { Host = this, Clipboard = Clipboard };
        Map.ShowPanelBeside = (panel, _, _) =>
        {
            Panels.Add(panel);
            return () => { };
        };
        Map.ChoosePictureFile = done => done(null);
        Layout(width, height);
        if (json is not null) Assert.True(Map.Load(json));
        Map.IsEditable = editable;
        Settle();
    }

    /// <summary>Give the pane a size, as a window would.</summary>
    public void Layout(double width = 900, double height = 700) => Views.Layout(Map.Surface, width, height);

    /// <summary>Let the views catch up with what was done.</summary>
    public void Settle()
    {
        Map.Surface.UpdateLayout();
        Views.Pump();
        Map.Surface.UpdateLayout();
    }

    // What the map asks of the app

    public void MindMapDidChange(MindMapController map) => Changes++;

    public void MindMapDidFocus(MindMapController map) => Focuses++;

    public void MindMapWillBeUsed(MindMapController map) => Uses++;

    public (string Title, string? Icon)? MindMapNote(MindMapController map, string noteId) =>
        Notes.TryGetValue(noteId, out var note) ? note : null;

    public void MindMapOpen(MindMapController map, string href, bool beside) => Opened.Add((href, beside));

    public void MindMapCentreWasFirstTitled(MindMapController map, string title) => CentreTitles.Add(title);

    public string? MindMapTopicsOfText(MindMapController map, string text) => Converted(() => CoreApi.MindMapFromText(text));

    public string? MindMapTopicsOfBlocks(MindMapController map, string document) => Converted(() => CoreApi.MindMapFromDocument("", document));

    public string? MindMapBlocksOfTopics(MindMapController map, string document) => Converted(() => CoreApi.DocumentFromMindMap(document, 0));

    private static string? Converted(Func<string> convert)
    {
        try
        {
            var made = convert();
            return made.Length == 0 ? null : made;
        }
        catch (UniffiException)
        {
            return null;
        }
    }

    // What a test reads

    public string Title(string id) => Map.Document.PlainTitle(id);

    public string[] Children(string id) => [.. Map.Document.ChildrenOf(id)];

    public string[] Selected => [.. Map.SelectionInOrder];

    public MapTopic Topic(string id) => Map.Document.Topics[id];

    public bool Has(string id) => Map.Document.Topics.ContainsKey(id);

    public Rect Frame(string id) => Map.Layout.Frames[id];

    public Point Middle(string id) => Frame(id).Middle();

    /// <summary>Whether the stored map has a node, or a mark, of this type anywhere.</summary>
    public bool Stores(string type) => Regex.IsMatch(Map.Json, "\"type\"\\s*:\\s*\"" + Regex.Escape(type) + "\"");

    /// <summary>The topic made last: the one with the highest counted id.</summary>
    public string Newest => Map.Document.Topics.Keys
        .Where(id => id.StartsWith('n') && int.TryParse(id[1..], out _))
        .OrderBy(id => int.Parse(id[1..], CultureInfo.InvariantCulture))
        .Last();

    // The keyboard, as the surface and the text box pass it on

    /// <summary>
    /// Press a key: the title's while one is being typed, and otherwise the
    /// canvas's. True when the map took it.
    /// </summary>
    public bool Key(Key key, ModifierKeys modifiers = ModifierKeys.None, bool repeat = false)
    {
        bool taken;
        if (Map.Typing is not null)
        {
            taken = Map.TextBox.OfferKey(key, modifiers);
            if (!taken)
            {
                var command = key switch
                {
                    System.Windows.Input.Key.Back => EditingCommands.Backspace,
                    System.Windows.Input.Key.Delete => EditingCommands.Delete,
                    System.Windows.Input.Key.Left => EditingCommands.MoveLeftByCharacter,
                    System.Windows.Input.Key.Right => EditingCommands.MoveRightByCharacter,
                    _ => null,
                };
                command?.Execute(null, Map.TextBox);
            }
        }
        else
        {
            taken = Map.KeyDown(key, modifiers, repeat);
        }
        Settle();
        return taken;
    }

    /// <summary>
    /// Type, one key at a time, the way the keyboard does: into the title
    /// with the caret, or at the canvas with none.
    /// </summary>
    public void Type(string text)
    {
        var characters = StringInfo.GetTextElementEnumerator(text);
        while (characters.MoveNext())
        {
            var typed = characters.GetTextElement();
            if (Map.Typing is not null) Views.Type(Map.TextBox, typed);
            else Map.TextTyped(typed);
            Settle();
        }
    }

    // The mouse, as the surface passes it on

    /// <summary>Press and let go in one place.</summary>
    public void Click(Point at, ModifierKeys modifiers = ModifierKeys.None, int clicks = 1)
    {
        Map.PointerDown(at, modifiers, clicks);
        Map.PointerUp(at, modifiers);
        Settle();
    }

    public void DoubleClick(Point at)
    {
        Click(at);
        Click(at, clicks: 2);
    }

    /// <summary>Press in one place, move through the middle, and let go in another.</summary>
    public void Drag(Point from, Point to, ModifierKeys modifiers = ModifierKeys.None)
    {
        Map.PointerDown(from, modifiers, 1);
        Map.PointerDragged(new Point((from.X + to.X) / 2, (from.Y + to.Y) / 2), modifiers);
        Map.PointerDragged(to, modifiers);
        Map.PointerUp(to, modifiers);
        Settle();
    }
}
