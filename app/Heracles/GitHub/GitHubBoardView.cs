using System.Globalization;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Heracles.Boards;
using Heracles.Model;

namespace Heracles.GitHub;

/// <summary>
/// The GitHub board: the issues of every repository Heracles may see, as
/// cards, in GitHub's own statuses and one more column, New, where issues
/// land. Until someone has connected, it shows how to. The Mac's
/// <c>GitHubBoardView</c>.
///
/// A card is moved by dragging, as on a to-do board. Where the move means
/// something on GitHub, GitHub is asked, and the card shows in its new
/// column, dimmed, until GitHub has answered.
/// </summary>
internal sealed class GitHubBoardView : DockPanel
{
    /// <summary>The repository an issue was last filed in while all were showing. For this run of the app.</summary>
    internal static long LastFiledIn { get; set; }

    private readonly AppModel model;
    private readonly string leafId;
    private readonly Board data;
    private readonly GitHubConnectView connect;
    private readonly DockPanel header = new() { Margin = new Thickness(32, 8, 32, 0) };
    private readonly ComboBox repository = new() { MinWidth = 180, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock lookStatus = new() { FontSize = 11.5, Opacity = 0.65, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly Button look;
    private readonly Button account;
    private readonly StackPanel notConnected = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(32, 8, 32, 0) };
    private readonly TextBlock notConnectedWords = new() { Opacity = 0.7, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap };
    private readonly Button connectAgain;
    private readonly StackPanel row = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(32, 16, 32, 16) };
    private readonly ScrollViewer scroller = new() { HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false };
    private readonly Dictionary<GithubColumn, GitHubColumnView> columnViews = [];
    private readonly Dictionary<string, GitHubCardView> cardViews = [];
    private readonly DispatcherTimer clock = new() { Interval = TimeSpan.FromSeconds(30) };
    private Note board;
    private GithubBoardColumn[] columns = [];
    private Dictionary<string, GithubCard> ties = [];
    private GithubRepo[] repos = [];
    private long chosen;
    private int shownVersion = -1;
    private bool loaded;
    private bool filling;
    private bool appeared;

    private GitHubModel GitHub => model.GitHub;

    internal IReadOnlyList<GithubRepo> Showing => [.. repos.Where(repo => repo.Visible)];

    /// <summary>The one repository chosen, if it still shows. Null for all.</summary>
    internal long? Repository => repos.Any(repo => repo.Visible && repo.Id == chosen) ? chosen : null;

    internal IReadOnlyList<TodoTask> Tasks => data.Tasks;

    internal IReadOnlyDictionary<string, GithubCard> Ties => ties;

    internal IReadOnlyList<GithubRepo> Repos => repos;

    public GitHubBoardView(AppModel model, string leafId, Note board, Action onFocus)
    {
        this.model = model;
        this.leafId = leafId;
        this.board = board;
        data = new Board(model, board.Id);
        this.Id("GitHubBoard:" + leafId).Named("GitHub Issues");

        connect = new GitHubConnectView(GitHub);

        repository.Id("GitHubRepository").Named("Repository");
        repository.SelectionChanged += (_, _) =>
        {
            if (filling) return;
            chosen = (repository.SelectedItem as ComboBoxItem)?.Tag is long id ? id : 0;
            Draw();
        };
        look = Ui.QuietButton(Ui.Glyph(((char)0xE72C).ToString(), 13), () => _ = GitHub.LookAsync(force: true), "Look at GitHub now")
            .Id("GitHubLook").Named("Look at GitHub now");
        look.Focusable = true;
        look.Margin = new Thickness(8, 0, 8, 0);
        Button? accountButton = null;
        accountButton = new Button { Padding = new Thickness(8, 3, 8, 3), VerticalAlignment = VerticalAlignment.Center };
        accountButton.Click += (_, _) => ShowAccountMenu(accountButton);
        account = accountButton.Id("GitHubAccount");
        lookStatus.Id("GitHubStatus");

        SetDock(account, Dock.Right);
        SetDock(look, Dock.Right);
        SetDock(lookStatus, Dock.Right);
        header.Children.Add(account);
        header.Children.Add(look);
        header.Children.Add(lookStatus);
        header.Children.Add(new Border { Child = repository, HorizontalAlignment = HorizontalAlignment.Left });

        connectAgain = new Button { Content = "Connect to GitHub", Margin = new Thickness(10, 0, 0, 0), Padding = new Thickness(8, 3, 8, 3) }.Id("GitHubConnectAgain");
        connectAgain.Click += (_, _) => _ = GitHub.ConnectAsync();
        notConnected.Children.Add(notConnectedWords);
        notConnected.Children.Add(connectAgain);
        notConnectedWords.Id("GitHubNotConnected");

        scroller.Content = row;
        SetDock(header, Dock.Top);
        SetDock(notConnected, Dock.Top);
        Children.Add(header);
        Children.Add(notConnected);
        Children.Add(connect);
        Children.Add(scroller);
        LastChildFill = true;

        // Working in a board makes its pane the one the next note opens in.
        GotKeyboardFocus += (_, _) => onFocus();
        PreviewMouseDown += (_, _) => onFocus();

        // GitHub is asked only while the board, or a card of it, is on screen.
        Loaded += (_, _) =>
        {
            if (appeared) return;
            appeared = true;
            GitHub.Changed += OnGitHubChanged;
            GitHub.BoardAppeared();
            clock.Start();
        };
        Unloaded += (_, _) =>
        {
            if (!appeared) return;
            appeared = false;
            GitHub.Changed -= OnGitHubChanged;
            GitHub.BoardDisappeared();
            clock.Stop();
        };
        // Drawn again every half minute, so that "2 min ago" stays true.
        clock.Tick += (_, _) => ShowLookStatus();

        Update(board);
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new LandmarkPeer(this);

    private void OnGitHubChanged() => Draw();

    /// <summary>
    /// Show the board as it is now. Called whenever anything changes; the
    /// board is read again only when the change feed said it changed: a
    /// look, an answer from GitHub, a card reordered.
    /// </summary>
    public void Update(Note current)
    {
        board = current;
        var version = model.BoardVersion(board.Id);
        if (version != shownVersion || !loaded)
        {
            shownVersion = version;
            Reload();
        }
        Draw();
    }

    private void Reload()
    {
        data.Reload();
        try
        {
            columns = model.Store.GithubBoardColumns();
            ties = model.Store.GithubCards().GroupBy(card => card.TaskId).ToDictionary(group => group.Key, group => group.First());
            repos = model.Store.GithubRepos();
        }
        catch (UniffiException)
        {
            columns = [];
            ties = [];
            repos = [];
        }
        loaded = true;
    }

    /// <summary>Whether the board has nothing to show but how to connect.</summary>
    internal bool ShowsConnecting => GitHub.Connection.Kind switch
    {
        GitHubConnectionKind.AskingForCode or GitHubConnectionKind.WaitingForCode => true,
        GitHubConnectionKind.Unavailable or GitHubConnectionKind.SignedOut => data.Tasks.Count == 0,
        _ => Showing.Count == 0 && data.Tasks.Count == 0,
    };

    private void Draw()
    {
        if (!loaded) return;
        IsEnabled = !board.Trashed;
        var connecting = ShowsConnecting;
        connect.Visibility = connecting ? Visibility.Visible : Visibility.Collapsed;
        header.Visibility = connecting ? Visibility.Collapsed : Visibility.Visible;
        scroller.Visibility = connecting ? Visibility.Collapsed : Visibility.Visible;
        notConnected.Visibility = !connecting && !GitHub.IsConnected ? Visibility.Visible : Visibility.Collapsed;
        if (connecting)
        {
            connect.Draw();
            return;
        }
        ShowHeader();
        ShowColumns();
    }

    // The line above the columns

    private void ShowHeader()
    {
        filling = true;
        try
        {
            var showing = Showing;
            var wanted = new List<(long Id, string Name)> { (0, "All repositories") };
            wanted.AddRange(showing.Select(repo => (repo.Id, $"{repo.Owner}/{repo.Name}")));
            var have = repository.Items.Cast<ComboBoxItem>().Select(item => ((long)item.Tag, (string)item.Content)).ToList();
            if (!have.SequenceEqual(wanted))
            {
                repository.Items.Clear();
                foreach (var (id, name) in wanted) repository.Items.Add(new ComboBoxItem { Content = name, Tag = id });
            }
            var selected = Repository ?? 0;
            repository.SelectedItem = repository.Items.Cast<ComboBoxItem>().FirstOrDefault(item => (long)item.Tag == selected);
        }
        finally { filling = false; }

        look.IsEnabled = GitHub.IsConnected && !GitHub.IsLooking;
        ShowLookStatus();
        if (GitHub.Connection is { Kind: GitHubConnectionKind.Connected, Login: { } login })
        {
            account.Content = "@" + login;
            account.Visibility = Visibility.Visible;
            AutomationProperties.SetName(account, "Signed in as " + login);
        }
        else account.Visibility = Visibility.Collapsed;

        // Shown over cards that are kept while nobody is signed in.
        var why = GitHub.Connection.Words;
        notConnectedWords.Text = "Not connected to GitHub: showing what Heracles last saw." + (why is null ? "" : " " + why);
        connectAgain.Visibility = GitHub.Connection.Kind == GitHubConnectionKind.SignedOut ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>When GitHub was last looked at, or what went wrong with the look: one quiet line, never a dialog.</summary>
    private void ShowLookStatus()
    {
        var words = GitHub.IsLooking ? "Looking at GitHub…"
            : GitHub.LookProblem ?? (GitHub.LastLooked is null ? "" : GitHubBoardRules.Updated(GitHub.LastLooked, DateTimeOffset.UtcNow));
        lookStatus.Text = words;
        lookStatus.ToolTip = words.Length > 40 ? words : null;
        AutomationProperties.SetName(lookStatus, words);
    }

    private void ShowAccountMenu(UIElement under)
    {
        var menu = new ContextMenu { PlacementTarget = under, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
        menu.Items.Add(Ui.Item("Choose Repositories on GitHub…", GitHub.ChooseRepositories).Id("GitHubChooseRepositories"));
        menu.Items.Add(new Separator());
        menu.Items.Add(Ui.Item("Sign Out…", SignOut).Id("GitHubSignOut"));
        menu.IsOpen = true;
    }

    private void SignOut()
    {
        var answer = MessageBox.Show(
            Window.GetWindow(this)!,
            "The cards stay as they are. To withdraw Heracles' access altogether, which only you can do, open your GitHub settings and look under Applications, then Authorized GitHub Apps.",
            "Sign out of GitHub?", MessageBoxButton.OKCancel, MessageBoxImage.Question, MessageBoxResult.Cancel);
        if (answer == MessageBoxResult.OK) GitHub.SignOut();
    }

    // The columns

    private void ShowColumns()
    {
        var roles = columns.GroupBy(column => column.ColumnId).ToDictionary(group => group.Key, group => group.First().Role);
        foreach (var gone in cardViews.Keys.Except(data.Tasks.Select(task => task.Id)).ToList()) cardViews.Remove(gone);

        var wanted = new List<UIElement>();
        foreach (var column in columns)
        {
            // The three closed columns are set apart from the five open ones.
            if (column.Role == GithubColumn.Done) wanted.Add(divider);
            if (!columnViews.TryGetValue(column.Role, out var view)) columnViews[column.Role] = view = new GitHubColumnView(this, column.Role);
            var cards = GitHubBoardRules.Cards(column.Role, data.Tasks, ties, roles, GitHub.Pending, Repository);
            view.Update(
                data.Columns.FirstOrDefault(named => named.Id == column.ColumnId)?.Name ?? GitHubBoardRules.Title(column.Role),
                [.. cards.Select(CardFor)],
                [.. GitHub.Filing.Where(issue => issue.Column == column.Role && (Repository is null || issue.RepoId == Repository))],
                canChange: !board.Trashed);
            wanted.Add(view);
        }
        BoardView.Place(row, wanted);
    }

    private readonly Border divider = new() { Width = 1, Background = Ui.Hairline, Margin = new Thickness(0, 4, 12, 4) };

    private GitHubCardView CardFor(TodoTask task)
    {
        if (!cardViews.TryGetValue(task.Id, out var view)) cardViews[task.Id] = view = new GitHubCardView(this, task.Id);
        var tie = ties[task.Id];
        view.Update(
            task, tie, GitHubBoardRules.Reference(tie, repos, Repository), data.Facts(task), GitHub.Pending.ContainsKey(task.Id),
            canChange: !board.Trashed);
        return view;
    }

    /// <summary>The column a card sits in now, as the library has it.</summary>
    private GithubColumn? ColumnOf(string taskId)
    {
        var columnId = data.Tasks.FirstOrDefault(task => task.Id == taskId)?.ColumnId;
        return columns.FirstOrDefault(column => column.ColumnId == columnId)?.Role;
    }

    /// <summary>
    /// A card let go over a column. A move to Duplicate first asks which
    /// issue it duplicates, because GitHub has to be told.
    /// </summary>
    internal void DropCard(string taskId, GithubColumn role, string? before)
    {
        // Only a card of this board: what is dragged can come from anywhere.
        if (taskId == before || !ties.ContainsKey(taskId) || board.Trashed) return;
        if (role == GithubColumn.Duplicate && ColumnOf(taskId) != GithubColumn.Duplicate)
        {
            var picker = new GitHubDuplicatePicker(taskId, data.Tasks, ties) { Owner = Window.GetWindow(this) };
            if (picker.ShowDialog() == true && picker.Chosen is { } original)
            {
                _ = GitHub.MoveAsync(taskId, GithubColumn.Duplicate, before, original);
            }
            return;
        }
        _ = GitHub.MoveAsync(taskId, role, before);
    }

    /// <summary>Ticking closes the issue as completed, and unticking reopens it.</summary>
    internal void SetClosed(string taskId, bool closed) => _ = GitHub.MoveAsync(taskId, closed ? GithubColumn.Done : GithubColumn.Backlog);

    internal void OpenCard(string taskId) => TaskDetailWindow.Open(Window.GetWindow(this), model, board.Id, taskId);

    internal void OpenOnGitHub(string taskId)
    {
        if (ties.TryGetValue(taskId, out var tie) && Uri.TryCreate(tie.Url, UriKind.Absolute, out var page)) GitHub.Open(page);
    }

    internal void CopyLink(string taskId)
    {
        if (ties.TryGetValue(taskId, out var tie)) GitHub.Copy(tie.Url);
    }

    internal void RemoveCard(string taskId) => GitHub.RemoveCard(taskId);

    /// <summary>File an issue from a column. False when there was nothing to file, or nowhere to file it.</summary>
    internal bool File(GithubColumn role, string typed)
    {
        var title = typed.Trim();
        if (title.Length == 0) return false;
        if (GitHubBoardRules.RepositoryToFileIn(Repository, LastFiledIn == 0 ? null : LastFiledIn, repos) is not { } repoId)
        {
            model.LastError = "Choose which repository to file this issue in, under the field.";
            return false;
        }
        _ = GitHub.FileIssueAsync(repoId, title, role);
        return true;
    }

    internal static CardDrag? Dragged(DragEventArgs e) => CardDrag.From(e.Data);
}

/// <summary>One of the board's eight columns: its name, its cards, issues on their way, and a box for a new issue.</summary>
internal sealed class GitHubColumnView : Border
{
    private static readonly Brush Fill = Frozen(new SolidColorBrush(Colors.Gray) { Opacity = 0.14 });
    private static readonly Brush TargetedFill = Frozen(new SolidColorBrush(Colors.Gray) { Opacity = 0.28 });

    private readonly GitHubBoardView board;
    private readonly GithubColumn role;
    private readonly TextBlock name = new() { FontWeight = FontWeights.SemiBold, FontSize = 14, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock count = new() { Opacity = 0.6, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 4, 0) };
    private readonly StackPanel cards = new();
    private readonly StackPanel filing = new();
    private readonly EntryBox newIssue;
    private readonly Button fileIn;

    private static Brush Frozen(Brush brush)
    {
        brush.Freeze();
        return brush;
    }

    public GitHubColumnView(GitHubBoardView board, GithubColumn role)
    {
        this.board = board;
        this.role = role;

        Width = BoardView.ColumnWidth;
        MinHeight = 120;
        Padding = new Thickness(10);
        Margin = new Thickness(0, 0, 12, 0);
        CornerRadius = new CornerRadius(10);
        Background = Fill;
        VerticalAlignment = VerticalAlignment.Top;
        AllowDrop = true;
        this.Id("GitHubColumn:" + role);

        var header = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 8) };
        header.Children.Add(name);
        header.Children.Add(count);

        newIssue = new EntryBox("Add an issue", "GitHubNewIssue:" + role, title => board.File(role, title), quiet: true);
        Button? chooser = null;
        chooser = Ui.QuietButton("", () => ShowRepositories(chooser), "The repository a new issue is filed in").Id("GitHubFileIn:" + role);
        chooser.Focusable = true;
        chooser.FontSize = 11;
        chooser.Opacity = 0.75;
        chooser.HorizontalAlignment = HorizontalAlignment.Left;
        fileIn = chooser;

        var stack = new StackPanel();
        stack.Children.Add(header);
        stack.Children.Add(cards);
        stack.Children.Add(filing);
        stack.Children.Add(newIssue);
        stack.Children.Add(fileIn);
        Child = stack;

        // A card let go over the column, and not over a card in it, goes to
        // its end. See BoardColumnView for why this is heard on its way down.
        PreviewDragEnter += (_, e) => Target(e);
        PreviewDragOver += (_, e) => Target(e);
        PreviewDrop += (_, e) =>
        {
            if (GitHubBoardView.Dragged(e) is not { } drag || IsOverACard(e)) return;
            Background = Fill;
            board.DropCard(drag.TaskId, role, null);
            e.Handled = true;
        };
        AddHandler(DragLeaveEvent, new DragEventHandler((_, _) => Background = Fill), handledEventsToo: true);
        AddHandler(DropEvent, new DragEventHandler((_, _) => Background = Fill), handledEventsToo: true);
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new LandmarkPeer(this);

    private bool IsOverACard(DragEventArgs e)
    {
        for (var at = e.OriginalSource as DependencyObject; at is not null && !ReferenceEquals(at, this);)
        {
            if (at is GitHubCardView) return true;
            at = at is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(at) : LogicalTreeHelper.GetParent(at);
        }
        return false;
    }

    private void Target(DragEventArgs e)
    {
        if (GitHubBoardView.Dragged(e) is null) return;
        Background = TargetedFill;
        if (IsOverACard(e)) return;
        e.Effects = DragDropEffects.Move;
        e.Handled = true;
    }

    public void Update(string title, IReadOnlyList<GitHubCardView> views, IReadOnlyList<GitHubFiling> onTheirWay, bool canChange)
    {
        name.Text = title;
        count.Text = views.Count.ToString(CultureInfo.CurrentCulture);
        AutomationProperties.SetName(this, title);
        AutomationProperties.SetItemStatus(this, views.Count == 1 ? "1 card" : $"{views.Count} cards");
        foreach (var view in views) view.Role = role;
        BoardView.Place(cards, views);

        // An issue on its way to GitHub: shown where its card will be.
        filing.Children.Clear();
        foreach (var issue in onTheirWay)
        {
            var line = Ui.Line(issue.Title, 0.6);
            line.TextWrapping = TextWrapping.Wrap;
            var waiting = new Border
            {
                Child = line, CornerRadius = new CornerRadius(8), Padding = new Thickness(8), Margin = new Thickness(0, 0, 0, 8),
                BorderThickness = new Thickness(1), BorderBrush = Ui.Hairline,
            };
            AutomationProperties.SetName(waiting, $"Filing {issue.Title} on GitHub");
            filing.Children.Add(waiting);
        }

        // An issue is filed only in a column where it is open.
        var open = !GitHubBoardRules.IsClosed(role) && canChange;
        newIssue.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
        // With every repository showing, the one a new issue goes to.
        var showing = board.Showing;
        if (open && board.Repository is null && showing.Count > 1)
        {
            var target = GitHubBoardRules.RepositoryToFileIn(null, GitHubBoardView.LastFiledIn == 0 ? null : GitHubBoardView.LastFiledIn, board.Repos);
            fileIn.Content = showing.FirstOrDefault(repo => repo.Id == target) is { } repo ? "in " + repo.Name : "Choose a repository";
            fileIn.Visibility = Visibility.Visible;
        }
        else fileIn.Visibility = Visibility.Collapsed;
    }

    private void ShowRepositories(UIElement? under)
    {
        var menu = new ContextMenu { PlacementTarget = under ?? this, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
        foreach (var repo in board.Showing)
        {
            menu.Items.Add(Ui.Item($"{repo.Owner}/{repo.Name}", () =>
            {
                GitHubBoardView.LastFiledIn = repo.Id;
                fileIn.Content = "in " + repo.Name;
            }));
        }
        menu.IsOpen = true;
    }
}

/// <summary>One issue's card: a box to tick, its title, which issue it is, and what is only in Heracles.</summary>
internal sealed class GitHubCardView : Border
{
    private readonly GitHubBoardView board;
    private readonly string taskId;
    private readonly SmallCheck closed;
    private readonly Button open;
    private readonly TextBlock title = new() { TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock reference = new() { FontSize = 11.5, Opacity = 0.65, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 3, 0, 0) };
    private readonly TextBlock facts = new() { FontSize = 11.5, Opacity = 0.65, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 2, 0, 0) };
    private readonly TextBlock labels = new() { FontSize = 11.5, Opacity = 0.65, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 2, 0, 0) };
    private Point? pressedAt;
    private bool gone;
    private bool canChange = true;

    /// <summary>The column the card is in, as last drawn. A card dropped on this one joins it there.</summary>
    public GithubColumn Role { get; set; }

    public GitHubCardView(GitHubBoardView board, string taskId)
    {
        this.board = board;
        this.taskId = taskId;

        CornerRadius = new CornerRadius(8);
        Padding = new Thickness(8);
        Margin = new Thickness(0, 0, 0, 8);
        BorderThickness = new Thickness(1);
        BorderBrush = Ui.Hairline;
        SetResourceReference(BackgroundProperty, "ControlFillColorDefaultBrush");
        AllowDrop = true;

        closed = new SmallCheck("Closed", isClosed => board.SetClosed(taskId, isClosed)) { Margin = new Thickness(0, 2, 8, 0) };
        closed.Id("GitHubCardClosed:" + taskId);

        var words = new StackPanel();
        words.Children.Add(title);
        words.Children.Add(reference);
        words.Children.Add(facts);
        words.Children.Add(labels);
        open = new Button
        {
            Content = words,
            Template = BoardCardView.BareTemplate,
            Cursor = Cursors.Hand,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            MinWidth = 0,
            MinHeight = 0,
        }.Id("GitHubCard:" + taskId);
        open.Click += (_, _) => board.OpenCard(taskId);

        var grid = new DockPanel();
        SetDockLeft(closed);
        grid.Children.Add(closed);
        grid.Children.Add(open);
        Child = grid;

        ContextMenuOpening += (_, _) =>
        {
            var menu = new ContextMenu();
            menu.Items.Add(Ui.Item("Open", () => board.OpenCard(taskId)));
            menu.Items.Add(Ui.Item("Open on GitHub", () => board.OpenOnGitHub(taskId)));
            menu.Items.Add(Ui.Item("Copy Link", () => board.CopyLink(taskId)));
            // No Delete on these cards: only one whose issue has gone from GitHub is taken off.
            if (gone)
            {
                menu.Items.Add(new Separator());
                menu.Items.Add(Ui.Item("Remove Card", () => board.RemoveCard(taskId)));
            }
            ContextMenu = menu;
        };
        ContextMenu = new ContextMenu();

        // A card is picked up once the mouse has moved a little with the button down.
        open.PreviewMouseLeftButtonDown += (_, e) => pressedAt = e.GetPosition(this);
        open.PreviewMouseLeftButtonUp += (_, _) => pressedAt = null;
        open.PreviewMouseMove += (_, e) =>
        {
            if (pressedAt is not { } start || e.LeftButton != MouseButtonState.Pressed || !canChange) return;
            var moved = e.GetPosition(this) - start;
            if (Math.Abs(moved.X) < SystemParameters.MinimumHorizontalDragDistance
                && Math.Abs(moved.Y) < SystemParameters.MinimumVerticalDragDistance) return;
            pressedAt = null;
            open.ReleaseMouseCapture();
            DragDrop.DoDragDrop(this, new CardDrag(taskId).Data(), DragDropEffects.Move);
        };

        // A card let go over this one lands in front of it.
        DragOver += (_, e) =>
        {
            e.Effects = GitHubBoardView.Dragged(e) is null ? DragDropEffects.None : DragDropEffects.Move;
            e.Handled = true;
        };
        Drop += (_, e) =>
        {
            if (GitHubBoardView.Dragged(e) is not { } drag) return;
            board.DropCard(drag.TaskId, Role, taskId);
            e.Handled = true;
        };

        static void SetDockLeft(UIElement element) => DockPanel.SetDock(element, Dock.Left);
    }

    /// <param name="named">Which issue it is, as the board names it: "#12", or "almanac #12".</param>
    /// <param name="waiting">GitHub is being asked to move it, and has not answered.</param>
    public void Update(TodoTask task, GithubCard tie, string named, IReadOnlyList<CardFact> said, bool waiting, bool canChange)
    {
        gone = tie.Gone;
        this.canChange = canChange;
        var name = string.IsNullOrWhiteSpace(task.Title) ? "Untitled" : task.Title;
        closed.Show(task.Completed);
        closed.IsEnabled = !tie.Gone && canChange && !waiting;
        title.Text = name;
        title.TextDecorations = task.Completed ? TextDecorations.Strikethrough : null;
        title.Opacity = task.Completed ? 0.55 : 1;

        // Which issue it is, as GitHub has it.
        var which = new List<string> { named };
        if (tie.Gone) which.Add("No longer on GitHub");
        if (tie.OtherStatus is { } status) which.Add(status);
        reference.Text = string.Join("  ·  ", which);

        // What is only in Heracles, on a line of its own.
        var own = said.Where(fact => fact.Kind != CardFactKind.Label).Select(fact => fact.Kind switch
        {
            CardFactKind.Due => "due " + fact.Text,
            CardFactKind.Subtasks => fact.Text + " subtasks",
            _ => fact.Text,
        }).ToList();
        facts.Text = string.Join("  ·  ", own);
        facts.Visibility = own.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        labels.Text = string.Join(" · ", task.Labels);
        labels.Visibility = task.Labels.Length == 0 ? Visibility.Collapsed : Visibility.Visible;

        Opacity = waiting ? 0.55 : 1;
        AutomationProperties.SetName(open, name);
        var state = new List<string>();
        if (task.Completed) state.Add("closed");
        if (waiting) state.Add("waiting for GitHub");
        state.AddRange(which);
        state.AddRange(own);
        state.AddRange(task.Labels);
        AutomationProperties.SetItemStatus(open, string.Join(", ", state));
    }
}

/// <summary>
/// Which issue a card is a duplicate of: GitHub has to be told, so the card
/// is not moved until one is chosen. Cancelling leaves it where it was.
/// </summary>
internal sealed class GitHubDuplicatePicker : Window
{
    private readonly ListBox list = new() { MinHeight = 180, MaxHeight = 320, Margin = new Thickness(0, 8, 0, 8) };

    /// <summary>The task of the issue that was chosen. Null when the window was closed without one.</summary>
    public string? Chosen { get; private set; }

    public GitHubDuplicatePicker(string taskId, IReadOnlyList<TodoTask> tasks, IReadOnlyDictionary<string, GithubCard> ties)
    {
        Title = "Which issue does this duplicate?";
        Width = 480;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;

        var own = tasks.FirstOrDefault(task => task.Id == taskId);
        var heading = new TextBlock { Text = "Which issue does this duplicate?", FontSize = 16, FontWeight = FontWeights.SemiBold };
        var about = Ui.Line(own is null ? "" : string.IsNullOrWhiteSpace(own.Title) ? "Untitled" : own.Title, 0.7);
        about.TextWrapping = TextWrapping.Wrap;
        var query = new TextBox { Margin = new Thickness(0, 10, 0, 0), ToolTip = "A number, or words from the title" }.Id("GitHubDuplicateQuery").Named("A number, or words from the title");
        var none = Ui.Line("No other issue of this repository matches.", 0.6);
        list.Id("GitHubDuplicateList").Named("Issues");

        void Fill()
        {
            list.Items.Clear();
            foreach (var task in GitHubBoardRules.Originals(taskId, tasks, ties, query.Text))
            {
                var number = ties.TryGetValue(task.Id, out var tie) ? "#" + tie.Number.ToString(CultureInfo.InvariantCulture) : "";
                var name = string.IsNullOrWhiteSpace(task.Title) ? "Untitled" : task.Title;
                list.Items.Add(Ui.Row($"{number}  {name}", task.Id).Id("GitHubOriginal:" + task.Id).Named($"{number} {name}"));
            }
            none.Visibility = list.Items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        }
        query.TextChanged += (_, _) => Fill();
        list.SelectionChanged += (_, _) =>
        {
            if ((list.SelectedItem as ListBoxItem)?.Tag is not string original) return;
            Chosen = original;
            DialogResult = true;
        };

        var cancel = new Button { Content = "Cancel", IsCancel = true, HorizontalAlignment = HorizontalAlignment.Right, Padding = new Thickness(14, 4, 14, 4) }.Id("GitHubDuplicateCancel");
        var stack = new StackPanel { Margin = new Thickness(20) };
        stack.Children.Add(heading);
        stack.Children.Add(about);
        stack.Children.Add(query);
        stack.Children.Add(list);
        stack.Children.Add(none);
        stack.Children.Add(cancel);
        Content = stack;
        Fill();
        Loaded += (_, _) => Keyboard.Focus(query);
    }
}

/// <summary>
/// How to connect, in place of the board's columns: the two steps GitHub
/// asks for, and where each stands.
/// </summary>
internal sealed class GitHubConnectView : ScrollViewer
{
    private readonly GitHubModel github;
    private readonly StackPanel signIn = new();
    private readonly StackPanel repositories = new();

    public GitHubConnectView(GitHubModel github)
    {
        this.github = github;
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
        Focusable = false;
        this.Id("GitHubConnectPanel");

        var title = new TextBlock { Text = "Connect Heracles to GitHub", FontSize = 20, FontWeight = FontWeights.SemiBold };
        var about = Ui.Line(
            "Your issues become cards on this board. Heracles asks GitHub for issues and nothing else, and GitHub's own pages for signing in open in your browser.",
            0.7);
        about.TextWrapping = TextWrapping.Wrap;
        about.Margin = new Thickness(0, 10, 0, 16);

        var stack = new StackPanel { Margin = new Thickness(32), MaxWidth = 620, HorizontalAlignment = HorizontalAlignment.Left };
        stack.Children.Add(title);
        stack.Children.Add(about);
        stack.Children.Add(Step(1, "Sign in", signIn));
        stack.Children.Add(Step(2, "Choose which repositories Heracles may see", repositories));
        Content = stack;
        Draw();
    }

    private static UIElement Step(int number, string title, UIElement content)
    {
        var numeral = new TextBlock
        {
            Text = number.ToString(CultureInfo.InvariantCulture), FontSize = 16, FontWeight = FontWeights.SemiBold, Opacity = 0.6, Width = 26,
        };
        var words = new StackPanel();
        words.Children.Add(new TextBlock { Text = title, FontWeight = FontWeights.SemiBold, FontSize = 14, Margin = new Thickness(0, 0, 0, 8) });
        words.Children.Add(content);
        var step = new DockPanel { Margin = new Thickness(0, 0, 0, 18) };
        DockPanel.SetDock(numeral, Dock.Left);
        step.Children.Add(numeral);
        step.Children.Add(words);
        return step;
    }

    private static TextBlock Quiet(string words, string? id = null)
    {
        var line = Ui.Line(words, 0.7);
        line.TextWrapping = TextWrapping.Wrap;
        line.Margin = new Thickness(0, 0, 0, 6);
        if (id is not null) line.Id(id).Named(words);
        return line;
    }

    private static Button Action(string title, string id, Action work, bool isDefault = false)
    {
        var button = new Button { Content = title, Padding = new Thickness(10, 4, 10, 4), Margin = new Thickness(0, 0, 8, 0), IsDefault = isDefault }.Id(id);
        button.Click += (_, _) => work();
        return button;
    }

    private static StackPanel Across(params UIElement[] parts)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 6) };
        foreach (var part in parts) row.Children.Add(part);
        return row;
    }

    /// <summary>Show where connecting stands now.</summary>
    public void Draw()
    {
        signIn.Children.Clear();
        var connection = github.Connection;
        switch (connection.Kind)
        {
            case GitHubConnectionKind.Unavailable:
                signIn.Children.Add(Quiet(connection.Words ?? "This run does not connect to GitHub.", "GitHubWhyNot"));
                break;
            case GitHubConnectionKind.SignedOut:
                if (connection.Words is { } why) signIn.Children.Add(Quiet(why, "GitHubWhyNot"));
                signIn.Children.Add(Across(Action("Connect to GitHub", "GitHubConnect", () => _ = github.ConnectAsync(), isDefault: true)));
                break;
            case GitHubConnectionKind.AskingForCode:
                signIn.Children.Add(Across(Quiet("Asking GitHub for a code…"), Action("Cancel", "GitHubCancel", github.CancelSignIn)));
                break;
            case GitHubConnectionKind.WaitingForCode when connection.Code is { } code:
                var typed = new TextBox
                {
                    Text = code.User, IsReadOnly = true, BorderThickness = new Thickness(0), Background = Brushes.Transparent,
                    FontFamily = new FontFamily("Cascadia Mono, Consolas"), FontSize = 18, FontWeight = FontWeights.Bold,
                    VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 12, 0),
                }.Id("GitHubCode").Named("Your code");
                var label = Ui.Line("Your code:");
                label.VerticalAlignment = VerticalAlignment.Center;
                signIn.Children.Add(Across(label, typed, Action("Copy Code and Open GitHub", "GitHubCopyCode", github.CopyCodeAndOpenGitHub, isDefault: true)));
                signIn.Children.Add(Across(Quiet("Waiting for you to type it on GitHub…"), Action("Cancel", "GitHubCancel", github.CancelSignIn)));
                var caution = Quiet("Type this code only if you asked for it here, in Heracles.");
                caution.FontSize = 11.5;
                signIn.Children.Add(caution);
                break;
            case GitHubConnectionKind.Connected:
                signIn.Children.Add(Quiet("Signed in as @" + connection.Login, "GitHubSignedIn"));
                break;
        }

        repositories.Children.Clear();
        if (!github.IsConnected)
        {
            repositories.Children.Add(Quiet("Once you are signed in."));
        }
        else if (github.IsLooking)
        {
            repositories.Children.Add(Quiet("Looking at GitHub…"));
        }
        else
        {
            repositories.Children.Add(Quiet("Heracles cannot see any repositories yet.", "GitHubNoRepositories"));
            if (github.LookProblem is { } problem) repositories.Children.Add(Quiet(problem));
            repositories.Children.Add(Across(
                Action("Choose on GitHub…", "GitHubChoose", github.ChooseRepositories),
                Action("Look Again", "GitHubLookAgain", () => _ = github.LookAsync(force: true))));
        }
    }
}
