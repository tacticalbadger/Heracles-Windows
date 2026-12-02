using System.Globalization;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Heracles.Model;

namespace Heracles.GitHub;

/// <summary>
/// What is on GitHub about a card, in the card's window: which issue it is
/// and its status, then its description, labels and comments. Each change
/// is sent to GitHub as that one change, and shown here once GitHub has
/// answered. The Mac's <c>GitHubPublicFields</c>.
/// </summary>
internal sealed class GitHubPublicFields : StackPanel
{
    private static readonly TimeSpan DraftDelay = TimeSpan.FromMilliseconds(600);

    private readonly AppModel model;
    private readonly TextBlock reference = new() { Opacity = 0.7, VerticalAlignment = VerticalAlignment.Center };
    private readonly Button openOnGitHub;
    private readonly Button status;
    private readonly TextBlock waiting = new() { Text = "Waiting for GitHub…", FontSize = 11.5, Opacity = 0.65, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
    private readonly TextBlock goneNotice = new() { TextWrapping = TextWrapping.Wrap, Opacity = 0.7, Margin = new Thickness(0, 10, 0, 0) };

    private readonly TextBlock draftNote = new() { Text = "Draft, not on GitHub yet", FontSize = 11.5, Opacity = 0.65, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
    private readonly Button discard;
    private readonly Button send;
    private readonly TextBlock changedNote = new()
    {
        Text = "The description changed on GitHub after you began. Sending replaces what is there now.",
        FontSize = 11.5, Opacity = 0.65, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 4),
    };
    private readonly TextBox description;
    private readonly DispatcherTimer keeping = new() { Interval = DraftDelay };

    private readonly WrapPanel labels = new();
    private readonly Button addLabel;
    private readonly StackPanel comments = new();
    private readonly TextBox newComment;
    private readonly Button postComment;

    private TodoTask? task;
    private GithubCard? card;
    private IReadOnlyList<TaskColumn> columns = [];
    private GithubBoardColumn[] roles = [];
    private IReadOnlyList<string> known = [];
    private long knownFor = -1;
    private string? shownTaskId;
    private bool showing;
    private bool sending;
    private bool posting;

    private GitHubModel GitHub => model.GitHub;

    public GitHubPublicFields(AppModel model)
    {
        this.model = model;
        this.Id("GitHubPublic");

        // Which issue this is, a way to it on GitHub, and its status.
        reference.Id("GitHubCardReference");
        openOnGitHub = Link("Open on GitHub", "GitHubCardOpen", () =>
        {
            if (card is not null && Uri.TryCreate(card.Url, UriKind.Absolute, out var page)) GitHub.Open(page);
        });
        openOnGitHub.Margin = new Thickness(10, 0, 0, 0);
        Button? statusButton = null;
        statusButton = new Button { Padding = new Thickness(8, 3, 8, 3), VerticalAlignment = VerticalAlignment.Center };
        statusButton.Click += (_, _) => ShowStatuses(statusButton);
        status = statusButton.Id("GitHubCardStatus");
        var which = new DockPanel { Margin = new Thickness(0, 10, 0, 0) };
        DockPanel.SetDock(status, Dock.Right);
        DockPanel.SetDock(waiting, Dock.Right);
        which.Children.Add(status);
        which.Children.Add(waiting);
        var named = new StackPanel { Orientation = Orientation.Horizontal };
        named.Children.Add(reference);
        named.Children.Add(openOnGitHub);
        which.Children.Add(named);
        goneNotice.Id("GitHubCardGone");

        // The description. What is typed is a draft, kept on this PC, and
        // goes to GitHub only when it is sent: nothing half-written goes
        // public, and nothing typed is lost with no connection or when the
        // app quits.
        discard = Small("Discard", "GitHubDiscardDraft", Discard);
        send = Small("Send to GitHub", "GitHubSendDescription", () => _ = SendAsync());
        var descriptionHeader = new DockPanel { Margin = new Thickness(0, 0, 0, 4) };
        DockPanel.SetDock(send, Dock.Right);
        DockPanel.SetDock(discard, Dock.Right);
        DockPanel.SetDock(draftNote, Dock.Right);
        descriptionHeader.Children.Add(send);
        descriptionHeader.Children.Add(discard);
        descriptionHeader.Children.Add(draftNote);
        descriptionHeader.Children.Add(Caption("Description"));
        description = new TextBox
        {
            AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MinHeight = 90, MaxHeight = 260,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalContentAlignment = VerticalAlignment.Top,
        }.Id("GitHubDescription").Named("Description");
        // The draft is kept once typing pauses, not on every key.
        description.TextChanged += (_, _) =>
        {
            if (showing) return;
            keeping.Stop();
            keeping.Start();
        };
        description.LostKeyboardFocus += (_, _) => Keep();
        keeping.Tick += (_, _) => Keep();
        Unloaded += (_, _) => Keep();

        // Labels: taken off one at a time, and added from the ones the repository has.
        Button? adding = null;
        adding = Link("Add a label", "GitHubAddLabel", () => ShowLabels(adding));
        addLabel = adding;

        // Comments, as GitHub has them, oldest first. Adding one posts it as the person.
        newComment = new TextBox
        {
            AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MaxHeight = 140, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        }.Id("GitHubNewComment").Named("Add a comment");
        newComment.PreviewKeyDown += (_, e) =>
        {
            // Enter posts. Shift+Enter is a new line.
            if (e.Key != Key.Enter || (Keyboard.Modifiers & ModifierKeys.Shift) != 0) return;
            e.Handled = true;
            _ = PostAsync();
        };
        postComment = Small("Comment", "GitHubPostComment", () => _ = PostAsync());
        var commentRow = new DockPanel { Margin = new Thickness(0, 4, 0, 0) };
        DockPanel.SetDock(postComment, Dock.Right);
        commentRow.Children.Add(postComment);
        commentRow.Children.Add(newComment);

        Children.Add(which);
        Children.Add(goneNotice);
        Children.Add(Heading("On GitHub"));
        Children.Add(descriptionHeader);
        Children.Add(changedNote);
        Children.Add(description);
        Children.Add(Spaced(Caption("Labels")));
        Children.Add(labels);
        Children.Add(Spaced(Caption("Comments")));
        Children.Add(comments);
        Children.Add(commentRow);
        Children.Add(Heading("Only in Heracles"));
    }

    private static TextBlock Caption(string text) => new() { Text = text, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };

    private static UIElement Spaced(TextBlock caption)
    {
        caption.Margin = new Thickness(0, 14, 0, 4);
        return caption;
    }

    private static UIElement Heading(string text)
    {
        var words = new TextBlock { Text = text.ToUpperInvariant(), FontSize = 11, FontWeight = FontWeights.SemiBold, Opacity = 0.65 };
        var stack = new StackPanel { Margin = new Thickness(0, 18, 0, 8) };
        stack.Children.Add(words);
        stack.Children.Add(new Border { Height = 1, Background = Ui.Hairline, Margin = new Thickness(0, 4, 0, 0) });
        return stack;
    }

    private static Button Small(string title, string id, Action work)
    {
        var button = new Button { Content = title, Padding = new Thickness(8, 2, 8, 2), Margin = new Thickness(6, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center }.Id(id);
        button.Click += (_, _) => work();
        return button;
    }

    private static Button Link(string title, string id, Action work)
    {
        var button = Ui.QuietButton(title, work).Id(id).Named(title);
        button.Focusable = true;
        button.VerticalAlignment = VerticalAlignment.Center;
        return button;
    }

    /// <summary>Show a card as it is now.</summary>
    /// <param name="columns">The board's columns, for the status menu.</param>
    public void Update(TodoTask shown, GithubCard tie, IReadOnlyList<TaskColumn> columns, IReadOnlyList<GithubComment> issueComments)
    {
        var isAnother = shownTaskId != shown.Id;
        // What was typed for the card that was showing is kept before another takes its place.
        if (isAnother) Keep();
        task = shown;
        card = tie;
        this.columns = columns;
        shownTaskId = shown.Id;
        try { roles = model.Store.GithubBoardColumns(); }
        catch (UniffiException) { roles = []; }

        showing = true;
        try
        {
            GithubRepo? repo = null;
            try { repo = model.Store.GithubRepos().FirstOrDefault(listed => listed.Id == tie.RepoId); }
            catch (UniffiException) { }
            var number = "#" + tie.Number.ToString(CultureInfo.InvariantCulture);
            reference.Text = repo is null ? number : $"{repo.Owner}/{repo.Name} {number}";
            AutomationProperties.SetName(reference, reference.Text);

            // The status is the column, and changing it here is dragging the card.
            var pending = GitHub.Pending.TryGetValue(shown.Id, out var moved) ? moved : (GithubColumn?)null;
            var current = roles.FirstOrDefault(column => column.ColumnId == shown.ColumnId)?.Role;
            status.Content = NameOf(pending ?? current);
            status.IsEnabled = !tie.Gone && pending is null;
            AutomationProperties.SetName(status, "Status");
            AutomationProperties.SetItemStatus(status, NameOf(pending ?? current));
            waiting.Visibility = pending is null ? Visibility.Collapsed : Visibility.Visible;

            goneNotice.Text = "This issue is no longer on GitHub. What is only in Heracles is kept, and the card can be removed.";
            goneNotice.Visibility = tie.Gone ? Visibility.Visible : Visibility.Collapsed;

            // Changed from elsewhere, by GitHub or another window: what is
            // stored is shown, unless this field is being typed in.
            var stored = tie.Draft ?? tie.Body;
            if (isAnother || (!description.IsKeyboardFocusWithin && description.Text != stored)) description.Text = stored;
            description.IsEnabled = !tie.Gone;
            var isDraft = tie.Draft is not null;
            draftNote.Visibility = discard.Visibility = send.Visibility = isDraft ? Visibility.Visible : Visibility.Collapsed;
            send.IsEnabled = !sending && !tie.Gone;
            changedNote.Visibility = isDraft && tie.BodyChangedSinceDraft ? Visibility.Visible : Visibility.Collapsed;

            DrawLabels(shown, tie);
            DrawComments(tie, issueComments);
            newComment.IsEnabled = postComment.IsEnabled = !posting && !tie.Gone;
            if (isAnother) newComment.Text = "";
        }
        finally { showing = false; }

        // The repository's own labels, asked for once.
        if (knownFor != tie.RepoId)
        {
            knownFor = tie.RepoId;
            known = [];
            _ = FetchLabels(tie.RepoId);
        }
    }

    private async Task FetchLabels(long repoId)
    {
        var names = await GitHub.LabelsAsync(repoId);
        if (knownFor == repoId) known = names;
    }

    private string NameOf(GithubColumn? role)
    {
        if (role is null) return "Status";
        var id = roles.FirstOrDefault(column => column.Role == role)?.ColumnId;
        return columns.FirstOrDefault(column => column.Id == id)?.Name ?? GitHubBoardRules.Title(role.Value);
    }

    private void ShowStatuses(UIElement under)
    {
        if (task is not { } shown) return;
        var current = roles.FirstOrDefault(column => column.ColumnId == shown.ColumnId)?.Role;
        var menu = new ContextMenu { PlacementTarget = under, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
        foreach (var column in roles)
        {
            var role = column.Role;
            menu.Items.Add(Ui.Item(NameOf(role), () => Move(shown.Id, role, current), enabled: role != current).Id("GitHubStatus:" + role));
        }
        menu.IsOpen = true;
    }

    /// <summary>A move to Duplicate first asks which issue it duplicates, because GitHub has to be told.</summary>
    private void Move(string taskId, GithubColumn role, GithubColumn? from)
    {
        if (role == GithubColumn.Duplicate && from != GithubColumn.Duplicate)
        {
            try
            {
                var tasks = model.Tasks(task!.TodoListId);
                var ties = model.Store.GithubCards().GroupBy(tie => tie.TaskId).ToDictionary(group => group.Key, group => group.First());
                var picker = new GitHubDuplicatePicker(taskId, tasks, ties) { Owner = Window.GetWindow(this) };
                if (picker.ShowDialog() == true && picker.Chosen is { } original)
                {
                    _ = GitHub.MoveAsync(taskId, GithubColumn.Duplicate, null, original);
                }
            }
            catch (UniffiException error) { model.LastError = error.Message; }
            return;
        }
        _ = GitHub.MoveAsync(taskId, role);
    }

    // The description

    private void Keep()
    {
        keeping.Stop();
        if (showing || task is not { } shown || card is not { } tie || tie.Gone) return;
        // Text equal to the description as GitHub has it is no draft.
        if (description.Text != (tie.Draft ?? tie.Body)) GitHub.SetDraft(shown.Id, description.Text);
    }

    private void Discard()
    {
        keeping.Stop();
        if (task is not { } shown || card is not { } tie) return;
        showing = true;
        try { description.Text = tie.Body; }
        finally { showing = false; }
        GitHub.SetDraft(shown.Id, null);
    }

    private async Task SendAsync()
    {
        if (task is not { } shown || sending) return;
        Keep();
        sending = true;
        send.IsEnabled = false;
        // Refused, or with no connection, the draft stays as it is.
        try { await GitHub.SendDescriptionAsync(shown.Id); }
        finally
        {
            sending = false;
            send.IsEnabled = card is { Gone: false };
        }
    }

    // Labels

    private void DrawLabels(TodoTask shown, GithubCard tie)
    {
        labels.Children.Clear();
        foreach (var label in shown.Labels)
        {
            var name = label;
            var remove = Ui.QuietButton(Ui.Glyph(((char)0xE711).ToString(), 9), () => _ = GitHub.RemoveLabelAsync(shown.Id, name), "Remove")
                .Id("GitHubLabelRemove:" + name).Named("Remove " + name);
            remove.Focusable = true;
            remove.IsEnabled = !tie.Gone;
            remove.Margin = new Thickness(4, 0, 0, 0);
            var chip = new StackPanel { Orientation = Orientation.Horizontal };
            chip.Children.Add(new TextBlock { Text = name, VerticalAlignment = VerticalAlignment.Center });
            chip.Children.Add(remove);
            var border = new Border
            {
                Child = chip, CornerRadius = new CornerRadius(10), Padding = new Thickness(8, 2, 6, 2), Margin = new Thickness(0, 0, 6, 4),
                Background = new SolidColorBrush(Colors.Gray) { Opacity = 0.18 },
            }.Id("GitHubLabel:" + name);
            AutomationProperties.SetName(border, name);
            labels.Children.Add(border);
        }
        addLabel.IsEnabled = !tie.Gone;
        labels.Children.Add(addLabel);
    }

    private void ShowLabels(UIElement? under)
    {
        if (task is not { } shown) return;
        var menu = new ContextMenu { PlacementTarget = under ?? this, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
        var unused = known.Where(label => !shown.Labels.Contains(label)).ToList();
        foreach (var label in unused)
        {
            var name = label;
            menu.Items.Add(Ui.Item(name, () => _ = GitHub.AddLabelAsync(shown.Id, name)));
        }
        if (unused.Count == 0)
        {
            menu.Items.Add(Ui.Item(known.Count == 0 ? "The repository's labels could not be fetched" : "Every label is on it already", () => { }, enabled: false));
        }
        menu.IsOpen = true;
    }

    // Comments

    private void DrawComments(GithubCard tie, IReadOnlyList<GithubComment> issueComments)
    {
        var me = GitHub.AccountId;
        comments.Children.Clear();
        foreach (var comment in issueComments)
        {
            var id = comment.Id;
            var body = comment.Body;
            var when = DateTimeOffset.TryParse(comment.CreatedAt, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var at)
                ? at.ToLocalTime().ToString("d MMM, HH:mm", CultureInfo.CurrentCulture)
                : "";
            var by = new TextBlock { FontSize = 11.5 };
            by.Inlines.Add(new System.Windows.Documents.Run("@" + comment.Author) { FontWeight = FontWeights.SemiBold });
            by.Inlines.Add(new System.Windows.Documents.Run("  " + when) { Foreground = Brushes.Gray });
            // The text GitHub stores, as text: nothing in it is drawn, fetched or followed.
            var words = new TextBox
            {
                Text = body, IsReadOnly = true, TextWrapping = TextWrapping.Wrap, BorderThickness = new Thickness(0),
                Background = Brushes.Transparent, Padding = new Thickness(0), IsTabStop = false,
            };
            var one = new StackPanel { Margin = new Thickness(0, 0, 0, 8) };
            one.Children.Add(by);
            one.Children.Add(words);
            one.Id("GitHubComment:" + id.ToString(CultureInfo.InvariantCulture));
            AutomationProperties.SetName(one, $"@{comment.Author}: {body}");
            // Their own can be edited and deleted.
            if (me is not null && comment.AuthorId == me && !tie.Gone)
            {
                var menu = new ContextMenu();
                menu.Items.Add(Ui.Item("Edit…", () =>
                {
                    if (Prompts.Ask(Window.GetWindow(this), "Edit comment", body, "Save") is { } edited && edited != body)
                    {
                        _ = GitHub.EditCommentAsync(id, edited);
                    }
                }));
                menu.Items.Add(Ui.Item("Delete", () => _ = GitHub.DeleteCommentAsync(id)));
                one.ContextMenu = menu;
                words.ContextMenu = menu;
            }
            comments.Children.Add(one);
        }
    }

    private async Task PostAsync()
    {
        if (task is not { } shown || posting) return;
        var text = newComment.Text.Trim();
        if (text.Length == 0) return;
        posting = true;
        newComment.IsEnabled = postComment.IsEnabled = false;
        try
        {
            // What was typed is cleared only once GitHub has taken it.
            if (await GitHub.AddCommentAsync(shown.Id, text) && shownTaskId == shown.Id) newComment.Text = "";
        }
        finally
        {
            posting = false;
            newComment.IsEnabled = postComment.IsEnabled = card is { Gone: false };
        }
    }
}
