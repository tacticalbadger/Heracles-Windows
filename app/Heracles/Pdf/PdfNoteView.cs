using System.Diagnostics;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Heracles.Model;
using Heracles.Workspaces;

namespace Heracles.Pdf;

/// <summary>
/// A PDF note in a pane: a bar, and under it the PDF's own pages, with
/// thumbnails down the left when asked for. The Mac's <c>PDFNoteView</c>
/// and <c>PDFPaneController</c>, over this app's view of a PDF's pages.
///
/// The bar has: thumbnails, the page and how many there are (type a number
/// to go to it), zoom out, in and to the pane's width, Make a Page of Its
/// Text, and a field that finds a word, with Enter for the next and
/// Shift+Enter for the one before.
/// </summary>
internal sealed class PdfNoteView : DockPanel
{
    private const double ThumbnailsWidth = 132;

    private readonly AppModel model;
    private readonly Workspace workspace;
    private readonly string leafId;
    private readonly PdfPagesView pages = new();
    private readonly PdfSearch search = new();
    private readonly ListBox thumbnails;
    private readonly Grid body = new();
    private readonly DockPanel bar = new() { Margin = new Thickness(22, 4, 32, 6) };
    private readonly TextBox pageBox;
    private readonly TextBlock pageCount;
    private readonly Button makePage;
    private readonly TextBox findBox;
    private readonly Brush? findInk;
    private readonly StackPanel message = new() { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
    private readonly Landmark messageFrame;
    private readonly List<Control> controls = [];
    private Note note;
    private PdfFile? file;
    private string? path;
    private int searching;
    private bool settingPage;

    /// <summary>The PDF wants a password. The pane asks for it itself.</summary>
    public bool IsLocked { get; private set; }

    /// <summary>There is no file to show, or it is not one that can be opened.</summary>
    public bool IsMissing { get; private set; }

    /// <summary>
    /// The note's file has not come from the library folder yet. It is
    /// shown when a round brings it.
    /// </summary>
    public bool IsAwaited { get; private set; }

    public const string MissingLine = "This PDF's file is missing from the library.";
    public const string NotArrivedLine = "This PDF hasn't arrived from the folder yet.";

    /// <summary>What the pane says in place of the pages when there are none to show.</summary>
    public string MissingSays => IsAwaited ? NotArrivedLine : MissingLine;

    /// <summary>Hears of files that come from the library folder, while one is waited for.</summary>
    private IDisposable? arrivals;

    internal PdfPagesView Pages => pages;

    // For the tests, which type in the bar's fields and press its buttons.

    internal TextBox PageBox => pageBox;

    internal TextBlock PageCountLabel => pageCount;

    internal TextBox FindBox => findBox;

    internal Button MakePageButton => makePage;

    internal ListBox Thumbnails => thumbnails;

    internal PdfSearch Search => search;

    /// <summary>A word is looked for off to the side. A test has it looked for there and then.</summary>
    internal bool FindsAtOnce { get; set; }

    public PdfNoteView(AppModel model, Workspace workspace, string leafId, Note note)
    {
        this.model = model;
        this.workspace = workspace;
        this.leafId = leafId;
        this.note = note;

        // The bar
        var toggle = BarButton(0xE90C, "Thumbnails", "PdfThumbnailsToggle", () => ThumbnailsShown = !ThumbnailsShown);
        pageBox = new TextBox
        {
            Width = 52, TextAlignment = TextAlignment.Right, VerticalContentAlignment = VerticalAlignment.Center,
            Margin = new Thickness(10, 0, 4, 0), ToolTip = "The page you are on. Type a number to go to it.",
        }.Id("PdfPage").Named("Page");
        pageBox.KeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter) return;
            e.Handled = true;
            GoToTypedPage();
        };
        // A number typed and left is gone to, as one that Enter was pressed
        // on. The number of the page already showing is left alone: going
        // to it again would take the reader back to its top.
        pageBox.LostKeyboardFocus += (_, _) =>
        {
            if (pages.PageCount > 0 && pageBox.Text.Trim() != (pages.PageIndex + 1).ToString()) GoToTypedPage();
            else ShowPageNumber();
        };
        pageBox.GotKeyboardFocus += (_, _) => TakeFocus();
        // A number set without the keyboard (by a screen reader, or a check) is gone to at once.
        pageBox.TextChanged += (_, _) =>
        {
            if (!settingPage && !pageBox.IsKeyboardFocused) GoToTypedPage();
        };
        pageCount = new TextBlock { VerticalAlignment = VerticalAlignment.Center, Opacity = 0.7, Margin = new Thickness(0, 0, 12, 0) }.Id("PdfPageCount");
        var zoomOut = BarButton(0xE71F, "Zoom out", "PdfZoomOut", pages.ZoomOut);
        var zoomIn = BarButton(0xE8A3, "Zoom in", "PdfZoomIn", pages.ZoomIn);
        var fit = BarButton(0xE9A6, "Fit the pages to the pane's width", "PdfFitWidth", pages.FitWidth);

        findBox = new TextBox { Width = 180, VerticalContentAlignment = VerticalAlignment.Center, ToolTip = "Find in this PDF. Enter for the next, Shift+Enter for the one before." }
            .Id("PdfFind").Named("Find");
        findInk = findBox.Foreground;
        findBox.TextChanged += (_, _) =>
        {
            // Typing clears what the last search said.
            search.Typed();
            ShowFindState();
        };
        findBox.GotKeyboardFocus += (_, _) => TakeFocus();
        findBox.KeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter) return;
            e.Handled = true;
            Find(backwards: (Keyboard.Modifiers & ModifierKeys.Shift) != 0);
        };
        var findHint = Ui.Line("Find", 0.5);
        findHint.IsHitTestVisible = false;
        findHint.Margin = new Thickness(11, 0, 0, 0);
        findBox.TextChanged += (_, _) => findHint.Visibility = findBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        var findField = new Grid { Margin = new Thickness(12, 0, 0, 0) };
        findField.Children.Add(findBox);
        findField.Children.Add(findHint);

        makePage = new Button
        {
            Content = "Make a Page of Its Text", Padding = new Thickness(10, 3, 10, 3),
            ToolTip = "Make an ordinary page of this PDF's text, to edit",
        }.Id("PdfMakePage");
        makePage.Click += (_, _) =>
        {
            // In this pane, whichever pane had the keyboard.
            TakeFocus();
            workspace.MakePage(this.note);
        };

        // The next place the word is, and the one before: what Enter and
        // Shift+Enter do in the field, for a mouse.
        var findNext = BarButton(0xE70D, "The next place it is found (Enter)", "PdfFindNext", () => Find());
        var findPrevious = BarButton(0xE70E, "The place before (Shift+Enter)", "PdfFindPrevious", () => Find(backwards: true));
        findNext.Margin = new Thickness(2, 0, 0, 0);
        controls.AddRange([toggle, pageBox, zoomOut, zoomIn, fit, findBox, findNext, findPrevious]);
        SetDock(findNext, Dock.Right);
        SetDock(findPrevious, Dock.Right);
        SetDock(findField, Dock.Right);
        SetDock(makePage, Dock.Right);
        bar.Children.Add(findNext);
        bar.Children.Add(findPrevious);
        bar.Children.Add(findField);
        bar.Children.Add(makePage);
        var left = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var each in new UIElement[] { toggle, pageBox, pageCount, zoomOut, zoomIn, fit }) left.Children.Add(each);
        bar.Children.Add(left);
        bar.Id("PdfBar");
        SetDock(bar, Dock.Top);
        Children.Add(bar);
        var rule = new Border { Height = 1, Background = Ui.Hairline };
        SetDock(rule, Dock.Top);
        Children.Add(rule);

        // The pages, and the thumbnails beside them
        thumbnails = new ListBox
        {
            Width = ThumbnailsWidth, BorderThickness = new Thickness(0), Background = Brushes.Transparent, Visibility = Visibility.Collapsed,
        }.Id("PdfThumbnails").Named("Pages");
        ScrollViewer.SetHorizontalScrollBarVisibility(thumbnails, ScrollBarVisibility.Disabled);
        VirtualizingPanel.SetIsVirtualizing(thumbnails, true);
        thumbnails.SelectionChanged += (_, _) =>
        {
            if (settingPage || thumbnails.SelectedIndex < 0) return;
            TakeFocus();
            pages.GoToPage(thumbnails.SelectedIndex);
        };
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        body.Children.Add(thumbnails);
        Grid.SetColumn(pages, 1);
        body.Children.Add(pages);
        // What is said in place of the pages: the file is gone, or locked.
        messageFrame = new Landmark { Child = message, Visibility = Visibility.Collapsed };
        Grid.SetColumnSpan(messageFrame, 2);
        body.Children.Add(messageFrame);
        Children.Add(body);

        pages.Canvas.Id("PdfPages:" + leafId);
        pages.OnClick = TakeFocus;
        pages.OpenAddress = OpenAddress;
        workspace.PdfFindRequested += FindRequested;
        Show();
    }

    private void TakeFocus() => workspace.Tree = workspace.Tree.Focus(leafId);

    private Button BarButton(int glyph, string says, string id, Action pressed)
    {
        var button = Ui.QuietButton(Ui.Glyph(((char)glyph).ToString(), 14), pressed, says).Id(id).Named(says);
        button.Padding = new Thickness(7, 5, 7, 5);
        return button;
    }

    /// <summary>How a link to the outside world is opened. The system's way, unless a test says otherwise.</summary>
    public Action<string> OpenAddress { get; set; } = address =>
    {
        try { Process.Start(new ProcessStartInfo(address) { UseShellExecute = true })?.Dispose(); }
        catch (Exception error) when (error is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            Log.Error("link: could not be opened", error);
        }
    };

    // Showing the file

    /// <summary>Show the note's PDF, where the reader last was in it.</summary>
    private void Show()
    {
        search.Forget();
        NoteFile? kept;
        try { kept = model.Store.NoteFile(note.Id); }
        catch (UniffiException) { kept = null; }
        path = kept?.Path;
        // With a library folder in use, a file that is not here yet is
        // waited for, and shown when a round brings it.
        IsAwaited = path is null && model.LibraryFolder?.Folder is not null;
        if (IsAwaited) arrivals ??= model.WhenFilesArrive(FilesArrived);
        // Nobody is told the place while the PDF is put up: it would be the
        // first page, written over the place that was kept.
        pages.OnPlace = _ => { };
        Open(null);
        if (file is not null && workspace.PdfPlaces.TryGetValue(note.Id, out var place)) pages.Restore(place);
        var noteId = note.Id;
        pages.OnPlace = at =>
        {
            workspace.PdfPlaces[noteId] = at;
            ShowPageNumber();
        };
        ShowPageNumber();
    }

    /// <summary>
    /// Files came from the library folder: the one waited for may be among
    /// them. It opens at its first page, and a page of its text is offered
    /// once it has come.
    /// </summary>
    private void FilesArrived()
    {
        if (!IsAwaited) return;
        NoteFile? kept;
        try { kept = model.Store.NoteFile(note.Id); }
        catch (UniffiException) { return; }
        if (kept?.Path is not null) Show();
    }

    /// <summary>Open the file, with a password if one was typed, and show what came of it.</summary>
    private void Open(string? password)
    {
        file?.Dispose();
        file = null;
        var wantsPassword = false;
        try
        {
            if (path is not null) file = PdfFile.Open(path, password, out wantsPassword);
        }
        catch (Exception error) when (error is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
        {
            Log.Info("pdf: the reader could not be loaded: " + error.GetType().Name);
        }
        IsLocked = file is null && wantsPassword;
        IsMissing = file is null && !wantsPassword;
        pages.Show(file);
        FillThumbnails();
        ShowState(wrongPassword: password is not null && IsLocked);
    }

    private void ShowState(bool wrongPassword = false)
    {
        var readable = file is not null;
        // Nothing to page through or find in until it is unlocked.
        foreach (var control in controls) control.IsEnabled = readable;
        makePage.IsEnabled = readable && workspace.CanMakePage(note);
        pages.Visibility = readable ? Visibility.Visible : Visibility.Collapsed;
        thumbnails.Visibility = readable && ThumbnailsShown ? Visibility.Visible : Visibility.Collapsed;
        messageFrame.Visibility = readable ? Visibility.Collapsed : Visibility.Visible;
        message.Children.Clear();
        if (IsMissing)
        {
            messageFrame.Id("PdfMissing");
            message.Children.Add(new TextBlock { Text = MissingSays, Opacity = 0.75, FontSize = 15 }.Id("PdfMissingText").Named(MissingSays));
        }
        else if (IsLocked)
        {
            messageFrame.Id("PdfLocked");
            message.Children.Add(new TextBlock { Text = "This PDF is locked. Type its password to read it.", FontSize = 15, Margin = new Thickness(0, 0, 0, 10) });
            var box = new PasswordBox { Width = 220 }.Id("PdfPassword").Named("Password");
            var unlock = new Button { Content = "Unlock", Margin = new Thickness(8, 0, 0, 0), IsDefault = true }.Id("PdfUnlock");
            void Try() => Unlock(box.Password);
            unlock.Click += (_, _) => Try();
            box.KeyDown += (_, e) =>
            {
                if (e.Key != Key.Enter) return;
                e.Handled = true;
                Try();
            };
            var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
            row.Children.Add(box);
            row.Children.Add(unlock);
            message.Children.Add(row);
            if (wrongPassword)
            {
                message.Children.Add(new TextBlock { Text = "That is not its password.", Opacity = 0.75, Margin = new Thickness(0, 8, 0, 0) }.Id("PdfWrongPassword"));
            }
        }
        ShowPageNumber();
    }

    /// <summary>
    /// Open a locked PDF with its password, to read it here. Its text is
    /// not read into the library once it is unlocked: text written there
    /// would be the PDF without its lock.
    /// </summary>
    internal bool Unlock(string password)
    {
        if (!IsLocked || password.Length == 0) return false;
        Open(password);
        return file is not null;
    }

    /// <summary>Show the note as it is now: it may have gone to the trash, or come back.</summary>
    public void Update(Note current)
    {
        var another = current.Id != note.Id;
        note = current;
        if (another) Show();
        else makePage.IsEnabled = file is not null && workspace.CanMakePage(note);
    }

    public void Close()
    {
        workspace.PdfFindRequested -= FindRequested;
        arrivals?.Dispose();
        arrivals = null;
        searching++;
        file?.Dispose();
        file = null;
    }

    // The page

    private void ShowPageNumber()
    {
        settingPage = true;
        try
        {
            if (!pageBox.IsKeyboardFocused) pageBox.Text = pages.PageCount == 0 ? "" : (pages.PageIndex + 1).ToString();
            pageCount.Text = $"of {pages.PageCount}";
            if (thumbnails.Visibility == Visibility.Visible && thumbnails.SelectedIndex != pages.PageIndex)
            {
                thumbnails.SelectedIndex = pages.PageIndex;
                if (thumbnails.SelectedItem is { } item) thumbnails.ScrollIntoView(item);
            }
        }
        finally { settingPage = false; }
    }

    private void GoToTypedPage()
    {
        pages.GoToPage(pageBox.Text);
        settingPage = true;
        try { pageBox.Text = pages.PageCount == 0 ? "" : (pages.PageIndex + 1).ToString(); }
        finally { settingPage = false; }
    }

    // Thumbnails

    public bool ThumbnailsShown
    {
        get;
        set
        {
            field = value;
            thumbnails.Visibility = value && file is not null ? Visibility.Visible : Visibility.Collapsed;
            if (value) ShowPageNumber();
        }
    }

    private void FillThumbnails()
    {
        thumbnails.Items.Clear();
        if (file is not { } shown) return;
        for (var index = 0; index < shown.PageCount; index++)
        {
            thumbnails.Items.Add(new ListBoxItem
            {
                Content = new PdfThumbnail(shown, index), HorizontalContentAlignment = HorizontalAlignment.Center, Padding = new Thickness(6, 6, 6, 2),
            }.Id("PdfThumbnail:" + (index + 1)).Named("Page " + (index + 1)));
        }
    }

    // Find

    private void FindRequested()
    {
        // Find in PDF, from the menu: the pane with the keyboard answers.
        if (workspace.Tree.FocusedLeafId != leafId || file is null) return;
        Keyboard.Focus(findBox);
        findBox.SelectAll();
    }

    private void ShowFindState()
    {
        // Red while the word is nowhere in the PDF.
        findBox.Foreground = search.NotFound ? Brushes.Red : findInk;
        System.Windows.Automation.AutomationProperties.SetName(findBox, search.NotFound ? "Find, not found" : "Find");
        System.Windows.Automation.AutomationProperties.SetItemStatus(
            findBox, search.NotFound ? "not found" : search.IsFinding ? "finding" : search.Shown is { } shown ? $"{shown + 1} of {search.Matches.Count}" : "");
    }

    /// <summary>
    /// Go to the next place the word in the field is, or the one before,
    /// and round from one end of the PDF to the other. Capitals are not
    /// told from small letters. A word that is nowhere is said, and the
    /// reader stays put.
    /// </summary>
    internal void Find(bool backwards = false)
    {
        var word = findBox.Text.Trim();
        if (file is not { } shown || shown.PageCount == 0 || word.Length == 0) return;
        if (word == search.Word)
        {
            if (search.Step(backwards) is { } next) pages.Show(next);
            ShowFindState();
            return;
        }
        pages.ForgetFound();
        search.Begin(word, pages.PageIndex, backwards);
        ShowFindState();
        var asked = ++searching;
        if (FindsAtOnce)
        {
            for (var index = 0; index < shown.PageCount; index++) Told(asked, shown.Find(index, word));
            Told(asked, null);
            return;
        }
        // A word is looked for off to the side, a page at a time.
        Task.Run(() =>
        {
            for (var index = 0; index < shown.PageCount && asked == searching; index++)
            {
                var found = shown.Find(index, word);
                if (found.Count > 0) Dispatcher.BeginInvoke(() => Told(asked, found));
            }
            Dispatcher.BeginInvoke(() => Told(asked, null));
        });
    }

    /// <summary>Word from the looking: more places on a page, or with null, that every page has been looked through.</summary>
    private void Told(int asked, IReadOnlyList<PdfRun>? found)
    {
        // Another word has been asked for since, or the pane has gone.
        if (asked != searching) return;
        var show = found is null ? search.Ended() : search.Found(found);
        if (show is { } place) pages.Show(place);
        ShowFindState();
    }

    internal string FindText
    {
        get => findBox.Text;
        set => findBox.Text = value;
    }
}

/// <summary>One page of a PDF, small, with its number under it. Drawn the first time it is in sight.</summary>
internal sealed class PdfThumbnail : FrameworkElement
{
    private const double Across = 84;

    private readonly PdfFile file;
    private readonly int index;
    private readonly Size size;
    private ImageSource? picture;
    private bool asked;

    public PdfThumbnail(PdfFile file, int index)
    {
        this.file = file;
        this.index = index;
        var page = file.PageSize(index);
        size = page.Width > 0 ? new Size(Across, Math.Round(Math.Min(Across * page.Height / page.Width, Across * 2))) : new Size(Across, 108);
    }

    protected override Size MeasureOverride(Size available) => new(size.Width, size.Height + 18);

    protected override void OnRender(DrawingContext drawing)
    {
        var frame = new Rect(size);
        drawing.DrawRectangle(Brushes.White, new Pen(Ui.Hairline, 1), frame);
        if (picture is not null) drawing.DrawImage(picture, frame);
        else if (!asked)
        {
            asked = true;
            var perPoint = Across / Math.Max(file.PageSize(index).Width, 1) * VisualTreeHelper.GetDpi(this).PixelsPerDip;
            Task.Run(() => file.Render(index, perPoint)).ContinueWith(
                drawn => Dispatcher.BeginInvoke(() =>
                {
                    if (drawn.Status != TaskStatus.RanToCompletion || drawn.Result is null) return;
                    picture = drawn.Result;
                    InvalidateVisual();
                }),
                TaskScheduler.Default);
        }
        var number = new FormattedText(
            (index + 1).ToString(), System.Globalization.CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
            new Typeface("Segoe UI"), 11, Heracles.Editor.EditorTheme.TextBrush(this, 0.7), VisualTreeHelper.GetDpi(this).PixelsPerDip);
        drawing.DrawText(number, new Point((size.Width - number.Width) / 2, size.Height + 2));
    }
}
