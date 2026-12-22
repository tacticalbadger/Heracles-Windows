using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using Heracles.MindMap;
using Heracles.Model;
using Heracles.Workspaces;

namespace Heracles;

// What the window's menus have for mind maps: the Mind Map menu, the items
// in File, Edit, Note and View, and the keys that are a map's while a map
// has the keyboard. The Mac's Commands.swift, as far as it is about maps.
//
// A key of the Mac's Mind Map menu is given there only while a map has the
// keyboard. Here the canvas answers its own keys before the window is
// asked, so a key bound to the window is reached only from the title being
// typed, a note or the bar; with no map in the pane that has the keyboard
// it does nothing.
public partial class MainWindow
{
    private void BindForMap(Workspace workspace, Key key, ModifierKeys modifiers, Func<MindMapController, MapCommand> command) =>
        InputBindings.Add(new KeyBinding(
            new RelayCommand(() =>
            {
                if (workspace.FocusedMap is { } map) workspace.SendToMap(command(map));
            }),
            key, modifiers));

    /// <summary>File: a map as it looks, as a PDF or a picture, and its topics as OPML.</summary>
    private void AddMindMapExports(MenuItem file, Workspace workspace)
    {
        var items = new List<(MenuItem Item, MapExport Kind)>
        {
            (Ui.Item("Export Mind Map as PDF…", () => ChooseMindMapExportDestination(MapExport.Pdf)).Id("ExportMindMapPdf"), MapExport.Pdf),
            (Ui.Item("Export Mind Map as PNG…", () => ChooseMindMapExportDestination(MapExport.Png)).Id("ExportMindMapPng"), MapExport.Png),
            (Ui.Item("Export Mind Map as OPML…", () => ChooseMindMapExportDestination(MapExport.Opml)).Id("ExportMindMapOpml"), MapExport.Opml),
        };
        foreach (var (item, _) in items) file.Items.Add(item);
        file.SubmenuOpened += (_, _) =>
        {
            foreach (var (item, kind) in items) item.IsEnabled = workspace.CanPerform(kind.Command());
        };
    }

    /// <summary>Note: a map beside a page, and a page beside a map, each made of the other and opened.</summary>
    private static void AddMindMapConversions(MenuItem note, Workspace workspace)
    {
        var makeMap = Ui.Item("Make a Mind Map of This Page", () => workspace.MakeMindMapOfActivePage()).Id("MakeMindMapOfPage");
        var makePage = Ui.Item("Make a Page of This Mind Map", () => workspace.MakePageOfActiveMindMap()).Id("MakePageOfMindMap");
        note.Items.Add(makeMap);
        note.Items.Add(makePage);
        note.SubmenuOpened += (_, _) =>
        {
            makeMap.IsEnabled = Workspace.CanMakeMindMap(workspace.ActiveNote);
            makePage.IsEnabled = Workspace.CanMakePageOfMindMap(workspace.ActiveNote);
        };
    }

    /// <summary>
    /// Edit: Find in Mind Map. Ctrl+F is its key while a mind map has the
    /// keyboard, and Find in PDF's everywhere else.
    /// </summary>
    private void AddMindMapFind(MenuItem edit, MenuItem findInPdf, Workspace workspace)
    {
        var findInMap = Ui.Item("Find in _Mind Map…", () => workspace.SendToMap(MapCommandKind.Find)).Id("FindInMindMap");
        edit.Items.Add(findInMap);
        InputBindings.Add(new KeyBinding(
            new RelayCommand(() =>
            {
                if (workspace.FocusedMap is not null) workspace.SendToMap(MapCommandKind.Find);
                else workspace.FindInPdf();
            }),
            Key.F, ModifierKeys.Control));
        edit.SubmenuOpened += (_, _) =>
        {
            var onMap = workspace.FocusedMap is not null;
            findInMap.IsEnabled = workspace.CanPerform(MapCommandKind.Find);
            findInMap.InputGestureText = onMap ? "Ctrl+F" : "";
            findInPdf.InputGestureText = onMap ? "" : "Ctrl+F";
        };
    }

    /// <summary>
    /// View: a mind map's other view. Its key only does anything while a
    /// map has the keyboard, so that none is taken from anything else.
    /// </summary>
    private void AddMindMapView(MenuItem view, Workspace workspace)
    {
        var outline = Ui.Item(
            "as _Outline",
            () =>
            {
                if (workspace.FocusedMap is { } map) workspace.SendToMap(MapCommand.Outline(!map.IsOutline));
            }).Id("MindMapAsOutline");
        view.Items.Add(outline);
        view.Items.Add(new Separator());
        BindForMap(workspace, Key.O, ModifierKeys.Control | ModifierKeys.Shift, map => MapCommand.Outline(!map.IsOutline));
        view.SubmenuOpened += (_, _) =>
        {
            var map = workspace.FocusedMap;
            var on = map?.IsOutline == true;
            outline.IsEnabled = map is not null && map.CanPerform(MapCommand.Outline(!on));
            outline.InputGestureText = map is null ? "" : "Ctrl+Shift+O";
            // Under the Fluent theme a menu item shows its tick only when it can be ticked.
            outline.IsCheckable = on;
            outline.IsChecked = on;
            AutomationProperties.SetItemStatus(outline, on ? "ticked" : "");
        };
    }

    /// <summary>
    /// The Mind Map menu, in the order the design lists it. Its items act
    /// on the map in the pane with the keyboard, and are greyed out when
    /// that pane shows none.
    /// </summary>
    private MenuItem BuildMindMapMenu(Workspace workspace)
    {
        var menu = new MenuItem { Header = "_Mind Map" }.Id("MindMapMenu");
        var items = new List<(MenuItem Item, MapCommand Command, string? Gesture)>();
        MenuItem Of(string header, MapCommandKind kind, string? gesture = null)
        {
            MapCommand command = kind;
            var item = Ui.Item(header, () => workspace.SendToMap(command)).Id("MapMenu:" + kind);
            items.Add((item, command, gesture));
            return item;
        }

        // Tab and Enter are the canvas's own: said here, bound nowhere else.
        menu.Items.Add(Of("Add _Child", MapCommandKind.AddChild, "Tab"));
        menu.Items.Add(Of("Add _Sibling", MapCommandKind.AddSibling, "Enter"));
        menu.Items.Add(Of("Add _Parent", MapCommandKind.AddParent));
        menu.Items.Add(Of("_Edit Title", MapCommandKind.EditTitle, "Ctrl+Enter"));
        menu.Items.Add(Of("Delete _Topic Only", MapCommandKind.DeleteTopicOnly));
        menu.Items.Add(Of("_Duplicate", MapCommandKind.Duplicate, "Ctrl+D"));
        menu.Items.Add(new Separator());
        menu.Items.Add(Of("_Relationship", MapCommandKind.Relationship, "Ctrl+L"));
        menu.Items.Add(Of("_Boundary", MapCommandKind.Boundary));
        menu.Items.Add(Of("S_ummary", MapCommandKind.Summary));
        menu.Items.Add(new Separator());
        menu.Items.Add(Of("Chec_kbox", MapCommandKind.Checkbox));
        menu.Items.Add(Of("_Marker…", MapCommandKind.Marker));
        menu.Items.Add(Of("_Label…", MapCommandKind.Label));
        menu.Items.Add(Of("L_ink…", MapCommandKind.Link));
        menu.Items.Add(Of("Pictur_e…", MapCommandKind.Picture));
        menu.Items.Add(Of("_Note", MapCommandKind.Note));
        menu.Items.Add(new Separator());
        var colour = new MenuItem { Header = "C_olour" }.Id("MapMenuColour");
        var shape = new MenuItem { Header = "S_hape" }.Id("MapMenuShape");
        var look = new MenuItem { Header = "Loo_k" }.Id("MapMenuLook");
        menu.Items.Add(colour);
        menu.Items.Add(shape);
        menu.Items.Add(look);
        menu.Items.Add(new Separator());
        menu.Items.Add(Of("_Fold", MapCommandKind.Fold, "Ctrl+/"));
        menu.Items.Add(Of("Fold _All", MapCommandKind.FoldAll));
        menu.Items.Add(Of("U_nfold All", MapCommandKind.UnfoldAll));
        menu.Items.Add(Of("Show _Branch Only", MapCommandKind.ShowBranchOnly));
        menu.Items.Add(Of("Show _Whole Map", MapCommandKind.ShowWholeMap));

        // The keys the canvas does not answer for itself while a title is
        // being typed: the window's, for the map in the pane with the keyboard.
        BindForMap(workspace, Key.L, ModifierKeys.Control, _ => MapCommandKind.Relationship);
        BindForMap(workspace, Key.OemQuestion, ModifierKeys.Control, _ => MapCommandKind.Fold);

        static void Fill(MenuItem inside, IEnumerable<object>? entries)
        {
            inside.Items.Clear();
            // Something to open, so that it is drawn as a menu even when greyed out.
            foreach (var entry in entries ?? [new MenuItem { Header = "None", IsEnabled = false }]) inside.Items.Add(entry);
        }
        Fill(colour, null);
        Fill(shape, null);
        Fill(look, null);
        menu.SubmenuOpened += (_, e) =>
        {
            if (!ReferenceEquals(e.OriginalSource, menu)) return;
            var map = workspace.FocusedMap;
            foreach (var (item, command, gesture) in items)
            {
                item.IsEnabled = map?.CanPerform(command) == true;
                // A key is a map's only while a map has the keyboard.
                item.InputGestureText = map is null ? "" : gesture ?? "";
            }
            colour.IsEnabled = map?.CanPerform(MapCommand.Color(null)) == true;
            shape.IsEnabled = map?.CanPerform(MapCommand.Shape(MapStructure.Map)) == true;
            look.IsEnabled = map?.CanPerform(MapCommand.Look(MapLookName.Classic)) == true;
            Fill(colour, map is null ? null : MindMapBar.ColourItems(map));
            Fill(shape, map is null ? null : MindMapBar.ShapeItems(map));
            Fill(look, map is null ? null : MindMapBar.LookItems(map));
        };
        return menu;
    }

    /// <summary>Ask where to write the open mind map, as a PDF, a picture or OPML, and write it there.</summary>
    internal void ChooseMindMapExportDestination(MapExport kind)
    {
        if (Workspace is not { ActiveNote: { } note } workspace) return;
        if (!workspace.CanPerform(kind.Command())) return;
        var extension = "." + kind.FileExtension();
        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            Title = kind.Title(),
            Filter = kind.Filter(),
            FileName = Path.ChangeExtension(Transfer.ExportFileName(note.DisplayTitle()), extension),
            DefaultExt = extension,
            AddExtension = true,
            OverwritePrompt = true,
        };
        if (dialog.ShowDialog(this) == true) workspace.ExportActiveMindMap(kind, dialog.FileName);
    }
}
