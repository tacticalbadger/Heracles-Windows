using System.Windows.Controls;
using System.Windows.Input;
using Heracles.Model;
using Heracles.Sidebar;
using Heracles.Whiteboard;
using Heracles.Workspaces;

namespace Heracles;

/// <summary>
/// One window: the menu bar, the sidebar, and the panes beside it. Every
/// window shares the same model, so what one changes the others show.
/// </summary>
public partial class MainWindow : Window
{
    private readonly AppModel? model;
    private readonly SidebarView? sidebar;
    private readonly PaneHost? panes;
    private readonly SwitcherView? switcher;
    private MenuItem? favoriteItem;
    private MenuItem[] noteItems = [];

    internal Workspace? Workspace { get; }

    /// <summary>A window on the library.</summary>
    internal MainWindow(AppModel model)
    {
        InitializeComponent();
        this.model = model;
        Workspace = new Workspace(model);

        sidebar = new SidebarView(model, Workspace) { ShowLibraryLocation = ShowLibraryLocation };
        SidebarHost.Child = sidebar;
        panes = new PaneHost(model, Workspace);
        PaneArea.Child = panes;
        switcher = new SwitcherView(Workspace);
        Overlay.Children.Add(switcher);
        Overlay.MouseDown += (_, e) =>
        {
            if (ReferenceEquals(e.OriginalSource, Overlay)) Workspace.IsSwitcherShown = false;
        };

        BuildMenus();

        model.Changed += OnModelChanged;
        // What the library's folder has to say is said at the foot of the sidebar.
        if (model.LibraryFolder is { } folder) folder.Changed += sidebar.ShowFolderLine;
        Workspace.TreeChanged += OnTreeChanged;
        Workspace.SwitcherChanged += OnSwitcherChanged;
        // Nothing typed is lost to a window closing: every editor saves first.
        Closing += (_, _) => model.SaveEverything();
        Closed += (_, _) =>
        {
            panes.Close();
            // The model outlives the window: it must not keep calling it.
            model.Changed -= OnModelChanged;
            if (model.LibraryFolder is { } leaving) leaving.Changed -= sidebar.ShowFolderLine;
            Workspace.TreeChanged -= OnTreeChanged;
            Workspace.SwitcherChanged -= OnSwitcherChanged;
        };
        UpdateTitle();
    }

    /// <summary>A window that only says the library could not be opened, and why.</summary>
    internal MainWindow(string startupError)
    {
        InitializeComponent();
        Shell.Visibility = Visibility.Collapsed;
        StartupFailure.Visibility = Visibility.Visible;
        StartupError.Text = startupError;
    }

    // Following the model and this window's panes

    private void OnModelChanged()
    {
        // A note deleted here or in another window leaves this window's panes.
        Workspace!.LibraryChanged();
        sidebar!.Refresh();
        panes!.Render();
        UpdateTitle();
    }

    private void OnTreeChanged()
    {
        sidebar!.Refresh();
        panes!.Render();
        UpdateTitle();
    }

    private void OnSwitcherChanged()
    {
        if (Workspace!.IsSwitcherShown)
        {
            Overlay.Visibility = Visibility.Visible;
            switcher!.Begin();
        }
        else
        {
            Overlay.Visibility = Visibility.Collapsed;
        }
    }

    /// <summary>File ▸ Library Location…: where the library is kept, and the choosing of a folder for it.</summary>
    private void ShowLibraryLocation()
    {
        if (model?.LibraryFolder is { } folder) Heracles.LibraryFolder.LibraryLocationWindow.Show(this, folder);
    }

    private void UpdateTitle()
    {
        Title = Workspace?.ActiveNote?.DisplayTitle() is { } title ? Cut(title, 80) : "Heracles";
    }

    private static string Cut(string text, int length) => text.Length <= length ? text : text[..length] + "…";

    // Menus and shortcuts: the Mac's, with Ctrl for Command.

    private void BuildMenus()
    {
        var workspace = Workspace!;

        MenuItem Command(string header, Action action, Key key = Key.None, ModifierKeys modifiers = ModifierKeys.None, string? gesture = null)
        {
            if (key != Key.None) InputBindings.Add(new KeyBinding(new RelayCommand(action), key, modifiers));
            return Ui.Item(header, action, gesture);
        }

        var file = new MenuItem { Header = "_File" };
        file.Items.Add(Command("New _Page", () => workspace.CreateNote(NoteKind.Page), Key.N, ModifierKeys.Control, "Ctrl+N"));
        file.Items.Add(Command("New _Section", () => workspace.CreateNote(NoteKind.Section), Key.N, ModifierKeys.Control | ModifierKeys.Shift, "Ctrl+Shift+N"));
        file.Items.Add(Command("New _To-Do List", () => workspace.CreateNote(NoteKind.TodoList), Key.T, ModifierKeys.Control | ModifierKeys.Shift, "Ctrl+Shift+T"));
        file.Items.Add(Command("New _Whiteboard", () => workspace.CreateNote(NoteKind.Whiteboard)).Id("NewWhiteboard"));
        file.Items.Add(Command("New _Mind Map", () => workspace.CreateNote(NoteKind.MindMap)).Id("NewMindMap"));
        file.Items.Add(Command("New Note_book", () => workspace.CreateNote(NoteKind.Notebook)));
        file.Items.Add(new Separator());
        // The library's one GitHub board: opened, and made the first time.
        file.Items.Add(Command("_GitHub Issues", workspace.OpenGitHubBoard).Id("GitHubIssues"));
        file.Items.Add(new Separator());
        file.Items.Add(Command("_Quick Open…", () => workspace.IsSwitcherShown = true, Key.K, ModifierKeys.Control, "Ctrl+K"));
        file.Items.Add(new Separator());
        // Where the library is kept: on this PC only, or in a folder.
        file.Items.Add(Command("Library _Location…", ShowLibraryLocation).Id("LibraryLocationItem"));
        file.Items.Add(new Separator());
        file.Items.Add(Command("_Import…", ChooseFilesToImport, Key.I, ModifierKeys.Control | ModifierKeys.Shift, "Ctrl+Shift+I"));
        var export = Command("_Export as Markdown…", ChooseExportDestination, Key.E, ModifierKeys.Control | ModifierKeys.Shift, "Ctrl+Shift+E");
        file.Items.Add(export);
        // A PDF goes out as the file it is.
        var exportPdf = Command("Export P_DF…", ChoosePdfExportDestination).Id("ExportPdf");
        file.Items.Add(exportPdf);
        // A board as it looks, with everything on it.
        var exportBoardPdf = Command("Export Whiteboard as PD_F…", () => ChooseWhiteboardExportDestination(BoardExport.Pdf)).Id("ExportWhiteboardPdf");
        var exportBoardPng = Command("Export Whiteboard as P_NG…", () => ChooseWhiteboardExportDestination(BoardExport.Png)).Id("ExportWhiteboardPng");
        file.Items.Add(exportBoardPdf);
        file.Items.Add(exportBoardPng);
        // A mind map as it looks, and its topics as an outline other apps read.
        AddMindMapExports(file, workspace);
        // There is something to export only while a note is open, and a
        // PDF that forbids copying is not written out as its text.
        file.SubmenuOpened += (_, _) =>
        {
            export.IsEnabled = workspace.CanExportMarkdown;
            exportPdf.IsEnabled = workspace.ActiveNote?.Kind == NoteKind.Pdf;
            exportBoardPdf.IsEnabled = workspace.CanPerform(BoardCommand.ExportPdf);
            exportBoardPng.IsEnabled = workspace.CanPerform(BoardCommand.ExportPng);
        };
        file.Items.Add(new Separator());
        file.Items.Add(Command("_Close Tab", workspace.CloseActiveTab, Key.W, ModifierKeys.Control, "Ctrl+W"));
        file.Items.Add(new Separator());
        file.Items.Add(Command("E_xit", () => ((App)Application.Current).ExitApp()));

        var note = new MenuItem { Header = "_Note" };
        favoriteItem = Command("Add to _Favorites", workspace.ToggleFavoriteActive, Key.F, ModifierKeys.Control | ModifierKeys.Shift, "Ctrl+Shift+F");
        // Ctrl+D, except with a whiteboard or a mind map in the pane that
        // has the keyboard: there it duplicates what is selected, and this
        // copies the whole note by the menu only.
        var duplicate = Ui.Item("_Duplicate", workspace.DuplicateActive, "Ctrl+D");
        InputBindings.Add(new KeyBinding(
            new RelayCommand(() =>
            {
                if (workspace.FocusedMap is not null) workspace.SendToMap(Heracles.MindMap.MapCommandKind.Duplicate);
                else if (workspace.FocusedBoard is not null) workspace.Perform(BoardCommand.Duplicate);
                else workspace.DuplicateActive();
            }),
            Key.D, ModifierKeys.Control));
        var copyLink = Command("Copy _Link", CopyLink, Key.C, ModifierKeys.Control | ModifierKeys.Shift, "Ctrl+Shift+C");
        var trash = Command("Move to _Trash", workspace.TrashActive);
        note.Items.Add(favoriteItem);
        note.Items.Add(duplicate);
        note.Items.Add(copyLink);
        note.Items.Add(new Separator());
        // An ordinary page of a PDF's text, right after it, to edit.
        var makePage = Command("_Make a Page of Its Text", () => workspace.MakePageOfActivePdf()).Id("MakePageOfPdf");
        note.Items.Add(makePage);
        AddMindMapConversions(note, workspace);
        note.Items.Add(new Separator());
        note.Items.Add(trash);
        noteItems = [favoriteItem, duplicate, copyLink, trash];
        // What the items say and whether they can be chosen depends on the open note.
        note.SubmenuOpened += (_, _) =>
        {
            var active = workspace.ActiveNote;
            foreach (var item in noteItems) item.IsEnabled = active is not null;
            duplicate.InputGestureText = workspace.FocusedBoard is null && workspace.FocusedMap is null ? "Ctrl+D" : "";
            favoriteItem.Header = active?.Favorited == true ? "Remove from _Favorites" : "Add to _Favorites";
            makePage.IsEnabled = workspace.CanMakePageOfActivePdf;
        };

        // Edit and Format act on the editor of the pane that has the focus.
        // Their keys are the editor's own, answered while it is being typed
        // in, so they are shown here and not bound to the window.
        Heracles.Editor.BlockEditorController? Editor() => panes?.EditorFor(workspace.Tree.FocusedLeafId);

        var edit = new MenuItem { Header = "_Edit" };
        // On a whiteboard they are the board's, unless a card is being
        // typed in: then they are that card's first, and it hands on.
        var undo = Ui.Item(
            "_Undo",
            () =>
            {
                if (Editor() is { } editor) editor.Undo();
                else if (workspace.FocusedMap is { } map) map.UndoFromMenu();
                else workspace.Perform(BoardCommand.Undo);
            },
            "Ctrl+Z");
        var redo = Ui.Item(
            "_Redo",
            () =>
            {
                if (Editor() is { } editor) editor.Redo();
                else if (workspace.FocusedMap is { } map) map.RedoFromMenu();
                else workspace.Perform(BoardCommand.Redo);
            },
            "Ctrl+Y");
        var pastePlain = Ui.Item("Paste as Plain Te_xt", () => Editor()?.PasteFromClipboard(plainOnly: true), "Ctrl+Shift+V");
        edit.Items.Add(undo);
        edit.Items.Add(redo);
        edit.Items.Add(new Separator());
        // These go to whatever has the keyboard: a note's text, its title, the search box.
        edit.Items.Add(new MenuItem { Header = "Cu_t", Command = ApplicationCommands.Cut, InputGestureText = "Ctrl+X" });
        edit.Items.Add(new MenuItem { Header = "_Copy", Command = ApplicationCommands.Copy, InputGestureText = "Ctrl+C" });
        edit.Items.Add(new MenuItem { Header = "_Paste", Command = ApplicationCommands.Paste, InputGestureText = "Ctrl+V" });
        edit.Items.Add(pastePlain);
        edit.Items.Add(new Separator());
        edit.Items.Add(new MenuItem { Header = "Select _All", Command = ApplicationCommands.SelectAll, InputGestureText = "Ctrl+A" });
        edit.Items.Add(new Separator());
        // The keyboard goes to the Find field of the PDF in the pane that has it.
        var findInPdf = Ui.Item("_Find in PDF…", workspace.FindInPdf, "Ctrl+F").Id("FindInPdf");
        edit.Items.Add(findInPdf);
        // Ctrl+F is Find in Mind Map's while a mind map has the keyboard.
        AddMindMapFind(edit, findInPdf, workspace);
        edit.SubmenuOpened += (_, _) =>
        {
            findInPdf.IsEnabled = workspace.ActiveNote?.Kind == NoteKind.Pdf;
            var editor = Editor();
            var onMap = editor is null ? workspace.FocusedMap : null;
            undo.IsEnabled = onMap is not null ? onMap.CanUndoNow
                : editor is null ? workspace.CanPerform(BoardCommand.Undo) : editor is { CanUndoAnywhere: true, IsEditable: true };
            redo.IsEnabled = onMap is not null ? onMap.CanRedoNow
                : editor is null ? workspace.CanPerform(BoardCommand.Redo) : editor is { CanRedoAnywhere: true, IsEditable: true };
            pastePlain.IsEnabled = editor is { IsEditable: true };
        };

        var format = new MenuItem { Header = "F_ormat" };
        // A mark is a note's text's, or that of a mind map's title while one is being typed.
        var marks = new List<MenuItem>();
        MenuItem Mark(string header, Heracles.Editor.TextMark mark, string gesture)
        {
            var item = Ui.Item(
                header,
                () =>
                {
                    if (Editor() is { } editor) editor.Apply(new Heracles.Editor.EditorFormat.OfMark(mark));
                    else workspace.FocusedMap?.ToggleInTitle(mark);
                },
                gesture);
            marks.Add(item);
            return item;
        }
        MenuItem Kind(string header, Heracles.Editor.BlockTarget target, string? gesture = null) =>
            Ui.Item(header, () => Editor()?.Apply(new Heracles.Editor.EditorFormat.OfBlock(target)), gesture);
        format.Items.Add(Mark("_Bold", Heracles.Editor.TextMark.Bold, "Ctrl+B"));
        format.Items.Add(Mark("_Italic", Heracles.Editor.TextMark.Italic, "Ctrl+I"));
        format.Items.Add(Mark("_Underline", Heracles.Editor.TextMark.Underline, "Ctrl+U"));
        format.Items.Add(Mark("_Strikethrough", Heracles.Editor.TextMark.Strike, "Ctrl+Shift+X"));
        format.Items.Add(Mark("_Code", Heracles.Editor.TextMark.Code, "Ctrl+E"));
        format.Items.Add(Ui.Item("_Link…", () => Editor()?.Apply(new Heracles.Editor.EditorFormat.OfLink()), "Ctrl+K"));
        // The app's own panel, with every emoji. Windows' is its own: the Windows key and a full stop.
        format.Items.Add(Ui.Item("_Emoji…", () => Editor()?.Apply(new Heracles.Editor.EditorFormat.OfEmoji())));
        format.Items.Add(new Separator());
        format.Items.Add(Kind("_Text", Heracles.Editor.BlockTarget.Paragraph, "Ctrl+Alt+0"));
        format.Items.Add(Kind("Heading _1", Heracles.Editor.BlockTarget.Heading(1), "Ctrl+Alt+1"));
        format.Items.Add(Kind("Heading _2", Heracles.Editor.BlockTarget.Heading(2), "Ctrl+Alt+2"));
        format.Items.Add(Kind("Heading _3", Heracles.Editor.BlockTarget.Heading(3), "Ctrl+Alt+3"));
        format.Items.Add(new Separator());
        format.Items.Add(Kind("B_ullet List", Heracles.Editor.BlockTarget.Bullet, "Ctrl+Shift+8"));
        format.Items.Add(Kind("_Numbered List", Heracles.Editor.BlockTarget.Numbered, "Ctrl+Shift+7"));
        format.Items.Add(Kind("T_ask List", Heracles.Editor.BlockTarget.Todo, "Ctrl+Shift+9"));
        format.Items.Add(new Separator());
        format.Items.Add(Kind("_Quote", Heracles.Editor.BlockTarget.Quote));
        format.Items.Add(Kind("Call_out", Heracles.Editor.BlockTarget.Callout));
        format.Items.Add(Kind("To_ggle", Heracles.Editor.BlockTarget.Toggle));
        format.Items.Add(Kind("Code Bloc_k", Heracles.Editor.BlockTarget.Code));
        format.Items.Add(Kind("_Divider", Heracles.Editor.BlockTarget.Divider));
        format.Items.Add(new Separator());
        // The table menu: the editor's own list, which a right-click in a
        // cell shows too.
        var tableItems = new List<(MenuItem Item, Heracles.Editor.TableCommand Command)>();
        MenuItem TableEntries(string header, IEnumerable<Heracles.Editor.TableMenuEntry> entries)
        {
            var menu = new MenuItem { Header = header };
            foreach (var entry in entries)
            {
                if (entry.IsLine)
                {
                    menu.Items.Add(new Separator());
                }
                else if (entry.Command is { } command)
                {
                    var item = Ui.Item(entry.Title, () => Editor()?.Apply(new Heracles.Editor.EditorFormat.OfTable(command)));
                    tableItems.Add((item, command));
                    menu.Items.Add(item);
                }
                else
                {
                    menu.Items.Add(TableEntries(entry.Title, entry.Inside ?? []));
                }
            }
            return menu;
        }
        var table = TableEntries("Ta_ble", Heracles.Editor.BlockEditorController.TableMenu);
        format.Items.Add(table);
        format.SubmenuOpened += (_, e) =>
        {
            // The Table menu opening inside this one says so here too.
            if (!ReferenceEquals(e.OriginalSource, format)) return;
            var editor = Editor();
            var canFormat = editor is { IsEditable: true };
            foreach (var item in format.Items.OfType<MenuItem>()) item.IsEnabled = canFormat;
            if (editor is null && workspace.FocusedMap is { Typing: not null, IsEditable: true })
            {
                foreach (var item in marks) item.IsEnabled = true;
            }
            // Each table item says whether there is anything for it to do
            // where the caret is, and the switches are ticked when on.
            foreach (var (item, command) in tableItems)
            {
                item.IsEnabled = editor?.CanPerform(command) == true;
                var on = editor?.IsOn(command) == true;
                // Under the Fluent theme a menu item shows its tick only when it can be ticked.
                item.IsCheckable = on;
                item.IsChecked = on;
                System.Windows.Automation.AutomationProperties.SetItemStatus(item, on ? "ticked" : "");
            }
        };

        // The Whiteboard menu. Its items act on the board in the pane with
        // the keyboard, and are greyed out when that pane shows none. A
        // tool's key is the board's own, answered while it has the keyboard.
        var whiteboard = new MenuItem { Header = "White_board" }.Id("WhiteboardMenu");
        var boardItems = new List<(MenuItem Item, BoardCommand Command)>();
        MenuItem OfBoard(string header, BoardCommand command, string? gesture = null, string? id = null)
        {
            var item = Ui.Item(header, () => workspace.Perform(command), gesture);
            if (id is not null) item.Id(id);
            boardItems.Add((item, command));
            return item;
        }
        foreach (var tool in BoardTool.All) whiteboard.Items.Add(OfBoard(tool.Title, BoardCommand.Tool(tool), tool.Key, "BoardMenuTool:" + tool.Name));
        whiteboard.Items.Add(new Separator());
        whiteboard.Items.Add(OfBoard("_Duplicate", BoardCommand.Duplicate, "Ctrl+D"));
        InputBindings.Add(new KeyBinding(new RelayCommand(() => workspace.Perform(BoardCommand.Group)), Key.G, ModifierKeys.Control));
        InputBindings.Add(new KeyBinding(new RelayCommand(() => workspace.Perform(BoardCommand.Ungroup)), Key.G, ModifierKeys.Control | ModifierKeys.Shift));
        whiteboard.Items.Add(OfBoard("_Group", BoardCommand.Group, "Ctrl+G"));
        whiteboard.Items.Add(OfBoard("_Ungroup", BoardCommand.Ungroup, "Ctrl+Shift+G"));
        whiteboard.Items.Add(new Separator());
        whiteboard.Items.Add(OfBoard("Bring to _Front", BoardCommand.BringToFront, "]"));
        whiteboard.Items.Add(OfBoard("Send to _Back", BoardCommand.SendToBack, "["));
        whiteboard.Items.Add(new Separator());
        var boardColour = new MenuItem { Header = "_Colour" };
        foreach (var each in BoardPalette.All) boardColour.Items.Add(OfBoard(BoardPalette.Title(each), BoardCommand.Color(each)));
        boardColour.Items.Add(new Separator());
        boardColour.Items.Add(OfBoard("None", BoardCommand.Color(null)));
        whiteboard.Items.Add(boardColour);
        var boardHeads = new MenuItem { Header = "_Arrowheads" };
        boardHeads.Items.Add(OfBoard("At the End", BoardCommand.Heads(BoardHeads.End)));
        boardHeads.Items.Add(OfBoard("At Both Ends", BoardCommand.Heads(BoardHeads.Both)));
        boardHeads.Items.Add(OfBoard("None", BoardCommand.Heads(BoardHeads.None)));
        whiteboard.Items.Add(boardHeads);
        whiteboard.SubmenuOpened += (_, e) =>
        {
            if (!ReferenceEquals(e.OriginalSource, whiteboard)) return;
            var board = workspace.FocusedBoard;
            foreach (var (item, command) in boardItems)
            {
                item.IsEnabled = board?.CanPerform(command) == true;
                // The tool in hand is ticked.
                var on = command.Kind == BoardCommand.Kinds.Tool && board?.Tool == command.InHand;
                item.IsCheckable = on;
                item.IsChecked = on;
                System.Windows.Automation.AutomationProperties.SetItemStatus(item, on ? "ticked" : "");
            }
            boardColour.IsEnabled = board?.CanPerform(BoardCommand.Color(BoardColor.Gray)) == true;
            boardHeads.IsEnabled = board?.CanPerform(BoardCommand.Heads(BoardHeads.End)) == true;
        };

        var view = new MenuItem { Header = "_View" };
        // A mind map's other view, and then a whiteboard's zoom, or a mind
        // map's, which its outline has not.
        AddMindMapView(view, workspace);
        var zooms = new List<MenuItem>
        {
            Command("Zoom _In", () => workspace.Zoom(BoardCommand.ZoomIn, Heracles.MindMap.MapCommandKind.ZoomIn), Key.OemPlus, ModifierKeys.Control, "Ctrl+="),
            Command("Zoom _Out", () => workspace.Zoom(BoardCommand.ZoomOut, Heracles.MindMap.MapCommandKind.ZoomOut), Key.OemMinus, ModifierKeys.Control, "Ctrl+-"),
            Command("_Actual Size", () => workspace.Zoom(BoardCommand.ActualSize, Heracles.MindMap.MapCommandKind.ActualSize), Key.D0, ModifierKeys.Control, "Ctrl+0"),
            Command("Zoom to _Fit", () => workspace.Zoom(BoardCommand.ZoomToFit, Heracles.MindMap.MapCommandKind.ZoomToFit), Key.D9, ModifierKeys.Control, "Ctrl+9"),
        };
        foreach (var item in zooms) view.Items.Add(item);
        view.Items.Add(new Separator());
        view.SubmenuOpened += (_, _) =>
        {
            foreach (var item in zooms)
            {
                item.IsEnabled = workspace.FocusedBoard is not null || workspace.CanPerform(Heracles.MindMap.MapCommandKind.ZoomIn);
            }
        };
        // Oem5 is the backslash key on the keyboards that have one there.
        view.Items.Add(Command("Split _Right", () => workspace.SplitFocused(SplitTarget.Right), Key.Oem5, ModifierKeys.Control, "Ctrl+\\"));
        view.Items.Add(Command("Split _Down", () => workspace.SplitFocused(SplitTarget.Down), Key.Oem5, ModifierKeys.Control | ModifierKeys.Shift, "Ctrl+Shift+\\"));

        var window = new MenuItem { Header = "_Window" };
        window.Items.Add(Command("_New Window", () => ((App)Application.Current).OpenWindow()));

        var help = new MenuItem { Header = "_Help" };
        help.Items.Add(Command("_About Heracles", () =>
            MessageBox.Show(this, $"Heracles {App.VersionText}", "About Heracles", MessageBoxButton.OK, MessageBoxImage.Information)));
        // Updates over the air: where the Mac has them in its app menu.
        var updates = Heracles.Updates.UpdateCenter.Shared;
        var check = Command("Check for _Updates…", updates.CheckForUpdates).Id("UpdateCheck");
        var automatic = new MenuItem { Header = "Check for Updates Au_tomatically", IsCheckable = true }.Id("UpdateAutomatic");
        automatic.Click += (_, _) => updates.ChecksAutomatically = automatic.IsChecked;
        help.Items.Add(new Separator());
        help.Items.Add(check);
        help.Items.Add(automatic);
        // The two follow the updater: greyed out in a run that does not look
        // for updates, and while a look is under way.
        void FollowUpdates()
        {
            check.IsEnabled = updates.CanCheckForUpdates;
            automatic.IsEnabled = updates.IsActive;
            automatic.IsChecked = updates.ChecksAutomatically;
            // A tick is not something an automation tree says of a menu item.
            System.Windows.Automation.AutomationProperties.SetItemStatus(automatic, automatic.IsChecked ? "ticked" : "");
        }
        FollowUpdates();
        help.SubmenuOpened += (_, _) => FollowUpdates();

        foreach (var menu in new[] { file, edit, note, format, whiteboard, BuildMindMapMenu(workspace), view, window, help }) MenuBar.Items.Add(menu);
    }

    // Import and export: the core reads and writes; the window asks which files.

    /// <summary>Ask for files of the kinds the core reads, and bring them in: as pages, and a PDF as itself.</summary>
    internal void ChooseFilesToImport()
    {
        if (Workspace is not { } workspace) return;
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Import",
            Filter = Transfer.ImportFilter,
            Multiselect = true,
            CheckFileExists = true,
        };
        if (dialog.ShowDialog(this) == true) workspace.ImportFiles(dialog.FileNames);
    }

    /// <summary>Ask where to write the open note as Markdown, and write it there.</summary>
    internal void ChooseExportDestination()
    {
        if (Workspace is not { ActiveNote: { } note } workspace) return;
        // What was typed a moment ago is in the file too.
        workspace.Model.SaveEverything();
        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            Title = "Export as Markdown",
            Filter = Transfer.ExportFilter,
            FileName = Transfer.ExportFileName(note.DisplayTitle()),
            DefaultExt = ".md",
            AddExtension = true,
            OverwritePrompt = true,
        };
        if (dialog.ShowDialog(this) == true) workspace.ExportActiveNote(dialog.FileName);
    }

    /// <summary>Ask where to copy the open PDF to, and copy it there: the file it was, byte for byte.</summary>
    internal void ChoosePdfExportDestination()
    {
        if (Workspace is not { ActiveNote: { Kind: NoteKind.Pdf } note } workspace) return;
        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            Title = "Export PDF",
            Filter = "PDF|*.pdf",
            // Named for the note: the file's old name is not kept.
            FileName = Path.ChangeExtension(Transfer.ExportFileName(note.DisplayTitle()), ".pdf"),
            DefaultExt = ".pdf",
            AddExtension = true,
            OverwritePrompt = true,
        };
        if (dialog.ShowDialog(this) == true) workspace.ExportActivePdf(dialog.FileName);
    }

    /// <summary>Ask where to write the open whiteboard, as a PDF or as a picture, and write it there.</summary>
    internal void ChooseWhiteboardExportDestination(BoardExport kind)
    {
        if (Workspace is not { ActiveNote: { } note } workspace) return;
        if (!workspace.CanPerform(kind == BoardExport.Pdf ? BoardCommand.ExportPdf : BoardCommand.ExportPng)) return;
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
        if (dialog.ShowDialog(this) == true) workspace.ExportActiveWhiteboard(kind, dialog.FileName);
    }

    private void CopyLink()
    {
        if (Workspace?.LinkToActive() is { } link) Clipboard.SetText(link);
    }

    // Remembering the window between runs

    internal SavedWindow Capture()
    {
        // The size to come back to is the one the window has when it is not maximized.
        var bounds = WindowState == WindowState.Normal ? new Rect(Left, Top, Width, Height) : RestoreBounds;
        return new SavedWindow(bounds.Left, bounds.Top, bounds.Width, bounds.Height, WindowState == WindowState.Maximized, Workspace?.Tree.ToJson());
    }

    internal void Restore(SavedWindow saved)
    {
        var screen = new Rect(SystemParameters.VirtualScreenLeft, SystemParameters.VirtualScreenTop, SystemParameters.VirtualScreenWidth, SystemParameters.VirtualScreenHeight);
        var wanted = new Rect(saved.Left, saved.Top, saved.Width, saved.Height);
        var visible = Rect.Intersect(screen, wanted);
        // A window saved on a display that is no longer there opens where it can be seen.
        if (!visible.IsEmpty && visible.Width >= 120 && visible.Height >= 80)
        {
            WindowStartupLocation = WindowStartupLocation.Manual;
            Left = saved.Left;
            Top = saved.Top;
        }
        Width = saved.Width;
        Height = saved.Height;
        if (saved.Maximized) WindowState = WindowState.Maximized;

        if (Workspace is not null && model is not null && PaneTree.FromJson(saved.Panes) is { } tree)
        {
            // Notes deleted since the layout was saved have no tab to come back to.
            Workspace.Tree = tree.Keep(model.Store.ListNotes().Select(note => note.Id).ToHashSet());
        }
    }
}
