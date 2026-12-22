using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Heracles.Editor;
using Heracles.Emojis;
using Heracles.Model;
using Heracles.Sidebar;
using Heracles.Workspaces;

namespace Heracles.Notes;

/// <summary>
/// One note in a pane: its icon and title, then its content: the editor for
/// a page, the board for a todo list, its pages for a PDF.
/// </summary>
internal sealed class NoteDetailView : DockPanel
{
    private readonly AppModel model;
    private readonly Workspace workspace;
    private readonly string leafId;
    private readonly Button iconButton;
    private readonly TextBox title;
    private readonly ContentControl body;
    private readonly DockPanel header;
    private EditorCoordinator? coordinator;
    private Heracles.Boards.BoardView? board;
    private Heracles.GitHub.GitHubBoardView? githubBoard;
    private Heracles.Pdf.PdfNoteView? pdf;
    private Heracles.Whiteboard.WhiteboardNoteView? whiteboard;
    private Heracles.MindMap.MindMapNoteView? mindMap;
    private Note note;
    private bool updating;

    /// <summary>The title being shown, and what it showed when the keyboard came: only what was typed is written.</summary>
    private FieldText titleField;

    /// <summary>The panel of emoji, while it is up for this note's icon.</summary>
    private PanelPopup? iconPanel;

    public string NoteId => note.Id;

    /// <summary>
    /// The note's editor, once it is showing one. A todo list has none, and
    /// a whiteboard has the editor of the card that is being typed in, and
    /// a mind map that of a topic's note, while it has the keyboard.
    /// </summary>
    public BlockEditorController? Editor =>
        mindMap is not null ? mindMap.Map.NoteEditor
        : whiteboard is not null ? whiteboard.Board.EditingCardView?.Editor
        : coordinator?.Editor;

    /// <summary>The mind map this pane is showing, if it is showing one.</summary>
    internal Heracles.MindMap.MindMapNoteView? MindMap => mindMap;

    /// <summary>The whiteboard this pane is showing, if it is showing one.</summary>
    internal Heracles.Whiteboard.WhiteboardNoteView? Whiteboard => whiteboard;

    public NoteDetailView(AppModel model, Workspace workspace, string leafId, Note note)
    {
        this.model = model;
        this.workspace = workspace;
        this.leafId = leafId;
        this.note = note;
        titleField = new FieldText(note.Title);

        iconButton = Ui.QuietButton("", ChooseIcon, "Choose an icon").Id("NoteIcon:" + leafId).Named("Choose an icon");
        iconButton.Width = 44;
        iconButton.Height = 44;

        title = new TextBox
        {
            FontSize = 26,
            FontWeight = FontWeights.Bold,
            BorderThickness = new Thickness(0),
            Background = Brushes.Transparent,
            VerticalAlignment = VerticalAlignment.Center,
            Padding = new Thickness(2, 0, 0, 0),
        }.Id("NoteTitle:" + leafId).Named("Title");
        title.GotKeyboardFocus += (_, _) =>
        {
            titleField.Focus();
            workspace.Tree = workspace.Tree.Focus(leafId);
        };
        title.LostKeyboardFocus += (_, _) => Rename(titleField.Blur());
        // A title changed while the box does not have the keyboard is taken at
        // once: nothing else would ever commit it. (UI Automation's "set
        // value" usually brings the keyboard with it, and then the title is
        // kept like any other, when the keyboard moves on.)
        title.TextChanged += (_, _) =>
        {
            if (updating) return;
            titleField.Type(title.Text);
            if (!title.IsKeyboardFocused) Rename(titleField.Blur());
        };
        title.KeyDown += (_, e) =>
        {
            if (e.Key is not (Key.Enter or Key.Down)) return;
            Rename(titleField.Write());
            // From the title, on into the note.
            coordinator?.Editor.FocusStart();
            whiteboard?.Board.Surface.Focus();
            mindMap?.Map.Surface.Focus();
            e.Handled = true;
        };

        header = new DockPanel();
        SetDock(iconButton, Dock.Left);
        header.Children.Add(iconButton);
        header.Children.Add(title);
        SetDock(header, Dock.Top);
        Children.Add(header);

        body = new ContentControl { Focusable = false };
        Children.Add(body);

        Update(note);
    }

    /// <summary>Show the note as it is now. Called whenever the library or a document changes.</summary>
    public void Update(Note current)
    {
        if (current.Id != note.Id)
        {
            // A panel of emoji up for the note this pane showed before was for that note.
            iconPanel?.Close();
            // And so was a title still being typed: it is that note's, and
            // the box begins again with this one's.
            Rename(titleField.Blur());
            titleField = new FieldText(current.Title);
            if (title.IsKeyboardFocused) titleField.Focus();
        }
        else
        {
            // Renamed elsewhere: an untouched title follows, even with the
            // keyboard in it. What is being typed is not replaced.
            titleField.Stored(current.Title);
        }
        note = current;
        iconButton.Content = string.IsNullOrWhiteSpace(note.Icon)
            // The icon font's face: a note with no icon of its own.
            ? new TextBlock { Text = ((char)0xE76E).ToString(), FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = 20, Opacity = 0.4 }
            : NoteIcon.EmojiText(note.Icon, 26);
        iconButton.IsEnabled = !note.Trashed;
        title.IsEnabled = !note.Trashed;
        ShowTitle();

        // The header stands over the editor's text column: as wide, and as far in.
        // A board starts at the left, and so does the header over it.
        // A board is as wide as its pane, and so are a PDF, a whiteboard and a
        // mind map.
        // A page keeps to a line's width.
        var isBoard = note.Kind is NoteKind.TodoList or NoteKind.GithubBoard;
        var isWide = !note.Kind.HoldsNotes();
        header.MaxWidth = isWide ? double.PositiveInfinity : EditorTheme.ContentWidth;
        header.Margin = isWide ? new Thickness(22, 20, 32, 0) : new Thickness(EditorTheme.Gutter - 46, 20, EditorTheme.Gutter, 4);

        // A to-do list shows its board, the GitHub board shows its own, and
        // every other kind shows the editor.
        if (note.Kind == NoteKind.GithubBoard)
        {
            if (githubBoard is null)
            {
                githubBoard = new Heracles.GitHub.GitHubBoardView(model, leafId, note, () => workspace.Tree = workspace.Tree.Focus(leafId));
            }
            else githubBoard.Update(note);
            if (!ReferenceEquals(body.Content, githubBoard)) body.Content = githubBoard;
            return;
        }
        if (isBoard)
        {
            if (board is null) board = new Heracles.Boards.BoardView(model, leafId, note, () => workspace.Tree = workspace.Tree.Focus(leafId));
            else board.Update(note);
            if (!ReferenceEquals(body.Content, board)) body.Content = board;
            return;
        }
        if (note.Kind == NoteKind.Pdf)
        {
            // A PDF shows its pages. Its text is the PDF's, not to be typed in.
            if (pdf is null) pdf = new Heracles.Pdf.PdfNoteView(model, workspace, leafId, note);
            else pdf.Update(note);
            if (!ReferenceEquals(body.Content, pdf)) body.Content = pdf;
            return;
        }
        if (note.Kind == NoteKind.Whiteboard)
        {
            // A whiteboard shows its canvas, under a bar of its tools.
            if (whiteboard is null) whiteboard = new Heracles.Whiteboard.WhiteboardNoteView(model, workspace, leafId, note);
            else whiteboard.Update(note);
            if (!ReferenceEquals(body.Content, whiteboard)) body.Content = whiteboard;
            return;
        }
        if (note.Kind == NoteKind.MindMap)
        {
            // A mind map shows its canvas, under a bar of what can be done on it.
            if (mindMap is null) mindMap = new Heracles.MindMap.MindMapNoteView(model, workspace, leafId, note);
            else mindMap.Update(note);
            if (!ReferenceEquals(body.Content, mindMap)) body.Content = mindMap;
            return;
        }
        coordinator ??= MakeEditor();
        if (!ReferenceEquals(body.Content, coordinator.Editor.ScrollView)) body.Content = coordinator.Editor.ScrollView;
        coordinator.Show(note.Id, editable: !note.Trashed, model.DocumentChangeFor(note.Id));
        coordinator.Reveal(workspace.BlockToReveal(note.Id), () => workspace.DidReveal(note.Id));
    }

    private EditorCoordinator MakeEditor()
    {
        var made = new EditorCoordinator(model)
        {
            // Typing in a pane makes it the one the next note opens in.
            OnFocus = () => workspace.Tree = workspace.Tree.Focus(leafId),
        };
        // A screen reader, and the end-to-end checks, read the note from here.
        made.Editor.Page.Id("NoteText:" + leafId);
        return made;
    }

    /// <summary>The view is going: what was typed and not yet saved is saved now.</summary>
    public void Close()
    {
        iconPanel?.Close();
        Rename(titleField.Blur());
        coordinator?.Dispose();
        coordinator = null;
        pdf?.Close();
        pdf = null;
        whiteboard?.Close();
        whiteboard = null;
        mindMap?.Close();
        mindMap = null;
    }

    /// <summary>The view of the PDF this pane is showing, if it is showing one.</summary>
    internal Heracles.Pdf.PdfNoteView? Pdf => pdf;

    /// <summary>
    /// Rename the note, when the person changed its title. Either way the
    /// box then shows what the field holds: with nothing typed, what is
    /// stored.
    /// </summary>
    private void Rename(string? typed)
    {
        if (typed is not null && typed != note.Title && !note.Trashed) model.Rename(note.Id, typed);
        ShowTitle();
    }

    private void ShowTitle()
    {
        if (title.Text == titleField.Shown) return;
        updating = true;
        try { title.Text = titleField.Shown; }
        finally { updating = false; }
    }

    /// <summary>
    /// Ask for the note's icon, in the panel of emoji, by the icon it has.
    /// A note in the trash keeps the icon it has: its button is off.
    /// </summary>
    private void ChooseIcon()
    {
        iconPanel?.Close();
        if (note.Trashed) return;
        var chosenFor = note.Id;
        var picker = new EmojiPicker(
            EmojiPurpose.NoteIcon,
            icon =>
            {
                iconPanel?.Close();
                model.SetIcon(chosenFor, icon);
            },
            current: note.Icon, canRemove: !string.IsNullOrEmpty(note.Icon));
        picker.Cancelled = () => iconPanel?.Close();
        iconPanel = PanelPopup.Show(picker, iconButton);
        picker.TakeKeyboard();
    }
}
