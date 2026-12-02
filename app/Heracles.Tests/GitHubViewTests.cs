using System.Diagnostics;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using Heracles.GitHub;
using Heracles.Model;
using Heracles.Tests.Editor;

namespace Heracles.Tests;

/// <summary>
/// The GitHub board's views, made and drawn with no window and no network:
/// what they show before anyone has connected, once issues have come in, and
/// in a card's window. Colour and layout are for the eye; this is whether
/// the right things are there.
/// </summary>
public sealed class GitHubViewTests
{
    private const string Installations = """{"total_count":1,"installations":[{"id":9}]}""";

    private const string Repositories =
        """
        {"total_count":1,"repositories":[{"id":7001,"name":"almanac","full_name":"fernhill/almanac","private":true,
        "owner":{"login":"fernhill","id":501,"type":"User"},"has_issues":true,"archived":false,"disabled":false}]}
        """;

    private static string Issue(long id, long number, string title) =>
        $$"""
        {"id":{{id}},"node_id":"I_{{id}}","number":{{number}},"state":"open","state_reason":null,"status":null,
        "html_url":"https://github.com/fernhill/almanac/issues/{{number}}","title":"{{title}}","body":"Steps to see it.",
        "user":{"login":"octo","id":502,"type":"User"},"labels":[{"id":1,"name":"bug","color":"d73a4a"}],"comments":0,
        "closed_at":null,"created_at":"2026-11-01T10:00:00Z","updated_at":"2026-11-20T10:00:00Z","locked":false}
        """;

    private static GitHubReply GitHub(GitHubCall call)
    {
        var path = call.Address.AbsolutePath;
        if (path.EndsWith("/repositories", StringComparison.Ordinal)) return new GitHubReply(200, Repositories);
        if (path == "/user/installations") return new GitHubReply(200, Installations);
        if (path.EndsWith("/issues", StringComparison.Ordinal))
        {
            return new GitHubReply(200, $"[{Issue(9001, 12, "Crash when a tab is dragged out")},{Issue(9002, 9, "Export as HTML")}]");
        }
        return new GitHubReply(200, "[]");
    }

    /// <summary>A library, a model on the views' thread, and GitHub answered from a script.</summary>
    private sealed class Fixture : IDisposable
    {
        public TestLibrary Library { get; } = new();

        public AppModel Model { get; }

        public GitHubRig Rig { get; } = new();

        public Note Board { get; }

        public Fixture(bool signedIn)
        {
            Model = new AppModel(Library.Store, action => action());
            if (signedIn) Rig.Tokens.Save(Rig.Fresh());
            Board = Library.Store.OpenGithubBoard();
            // A wait in these tests never ends by itself: nothing here is about time.
            Model.GitHub.Start(
                new GitHubApp(GitHubRig.ClientId, "heracles-notes"), Rig.Transport, Rig.Tokens, () => Rig.Clock.Now,
                (_, cancel) => Task.Delay(Timeout.Infinite, cancel));
        }

        public void Dispose()
        {
            Model.GitHub.CancelSignIn();
            Model.Dispose();
            Library.Dispose();
        }
    }

    /// <summary>Let the views' thread do what it has put off until something holds, for ten seconds at most.</summary>
    private static bool Until(Func<bool> holds)
    {
        var waited = Stopwatch.StartNew();
        while (!holds() && waited.Elapsed < TimeSpan.FromSeconds(10))
        {
            Views.Pump();
            Thread.Sleep(5);
        }
        return holds();
    }

    private static void Finish(Task work)
    {
        Assert.True(Until(() => work.IsCompleted), "what was asked of GitHub did not finish");
        work.GetAwaiter().GetResult();
    }

    /// <summary>Every element under a root, whether it is drawn there or only held there.</summary>
    private static IEnumerable<DependencyObject> Under(DependencyObject root)
    {
        var seen = new HashSet<DependencyObject>();
        var waiting = new Stack<DependencyObject>();
        waiting.Push(root);
        while (waiting.Count > 0)
        {
            var at = waiting.Pop();
            if (!seen.Add(at)) continue;
            yield return at;
            foreach (var child in LogicalTreeHelper.GetChildren(at).OfType<DependencyObject>()) waiting.Push(child);
            if (at is not (Visual or System.Windows.Media.Media3D.Visual3D)) continue;
            for (var index = 0; index < VisualTreeHelper.GetChildrenCount(at); index++) waiting.Push(VisualTreeHelper.GetChild(at, index));
        }
    }

    private static T? Find<T>(DependencyObject root, string id) where T : DependencyObject =>
        Under(root).OfType<T>().FirstOrDefault(element => AutomationProperties.GetAutomationId(element) == id);

    private static bool Shows(UIElement? element)
    {
        for (DependencyObject? at = element; at is not null; at = at is Visual ? VisualTreeHelper.GetParent(at) ?? LogicalTreeHelper.GetParent(at) : LogicalTreeHelper.GetParent(at))
        {
            if (at is UIElement { Visibility: not Visibility.Visible }) return false;
        }
        return element is not null;
    }

    [Fact]
    public void BeforeAnyoneHasConnectedTheBoardShowsHowTo() => Sta.Run(() =>
    {
        using var fixture = new Fixture(signedIn: false);
        var view = new GitHubBoardView(fixture.Model, "leaf", fixture.Board, () => { });
        Views.Layout(view);
        Assert.True(view.ShowsConnecting);
        Assert.True(Shows(Find<Button>(view, "GitHubConnect")));
        Assert.Null(Find<Button>(view, "GitHubCancel"));
        Assert.False(Shows(Find<ComboBox>(view, "GitHubRepository")));

        // Connect: GitHub is asked for a code, and the code is shown.
        fixture.Rig.Transport.Then(
            200, """{"device_code":"dev-1","user_code":"WDJB-MJHT","verification_uri":"https://github.com/login/device","expires_in":900,"interval":5}""");
        var connecting = fixture.Model.GitHub.ConnectAsync();
        Assert.True(Until(() => fixture.Model.GitHub.Connection.Kind == GitHubConnectionKind.WaitingForCode));
        view.Update(fixture.Board);
        Views.Layout(view);
        Assert.Equal("WDJB-MJHT", Find<TextBox>(view, "GitHubCode")?.Text);
        Assert.True(Shows(Find<Button>(view, "GitHubCopyCode")));
        Assert.Null(Find<Button>(view, "GitHubConnect"));

        // The code and GitHub's page, from the one button.
        var copied = new List<string>();
        var opened = new List<Uri>();
        fixture.Model.GitHub.Copy = copied.Add;
        fixture.Model.GitHub.Open = opened.Add;
        fixture.Model.GitHub.CopyCodeAndOpenGitHub();
        Assert.Equal(["WDJB-MJHT"], copied);
        Assert.Equal(GitHubSignIn.DevicePage, Assert.Single(opened));

        // Cancelled, it is as it was, and can be started again.
        fixture.Model.GitHub.CancelSignIn();
        Finish(connecting);
        view.Update(fixture.Board);
        Assert.Equal(GitHubConnectionKind.SignedOut, fixture.Model.GitHub.Connection.Kind);
        Assert.True(Shows(Find<Button>(view, "GitHubConnect")));
    });

    [Fact]
    public void OnceIssuesHaveComeInTheBoardShowsThemInItsEightColumns() => Sta.Run(() =>
    {
        using var fixture = new Fixture(signedIn: true);
        fixture.Rig.Transport.Afterwards(GitHub);
        Finish(fixture.Model.GitHub.LookAsync(force: true));

        var view = new GitHubBoardView(fixture.Model, "leaf", fixture.Board, () => { });
        Views.Layout(view, 1600, 700);
        Assert.False(view.ShowsConnecting);
        var columns = Under(view).OfType<GitHubColumnView>().ToList();
        Assert.Equal(8, columns.Count);
        Assert.Equal(
            Enum.GetValues<GithubColumn>().Select(role => "GitHubColumn:" + role).Order(),
            columns.Select(AutomationProperties.GetAutomationId).Order());

        // Both issues land in New, each named by its repository and number.
        var landed = Find<GitHubColumnView>(view, "GitHubColumn:New")!;
        Assert.Equal("New", AutomationProperties.GetName(landed));
        Assert.Equal("2 cards", AutomationProperties.GetItemStatus(landed));
        var cards = Under(landed).OfType<Button>().Where(button => AutomationProperties.GetAutomationId(button).StartsWith("GitHubCard:")).ToList();
        Assert.Equal(
            ["Crash when a tab is dragged out", "Export as HTML"], cards.Select(AutomationProperties.GetName).Order());
        Assert.Contains(cards, card => AutomationProperties.GetItemStatus(card) == "almanac #12, bug");
        Assert.Equal("0 cards", AutomationProperties.GetItemStatus(Find<GitHubColumnView>(view, "GitHubColumn:Done")!));

        // An issue is filed only where it would be open.
        Assert.True(Shows(Find<FrameworkElement>(landed, "GitHubNewIssue:New")));
        Assert.False(Shows(Find<FrameworkElement>(view, "GitHubNewIssue:Done")));

        // The line above the columns: every repository or one, and who is signed in.
        var repository = Find<ComboBox>(view, "GitHubRepository")!;
        Assert.Equal(["All repositories", "fernhill/almanac"], repository.Items.Cast<ComboBoxItem>().Select(item => (string)item.Content));
        Assert.Equal("@octo", Find<Button>(view, "GitHubAccount")!.Content);
        Assert.Null(view.Repository);
        repository.SelectedIndex = 1;
        Assert.Equal(7001, view.Repository);
        // With one repository chosen a card says the number alone.
        Assert.Contains(
            Under(view).OfType<Button>().Select(AutomationProperties.GetItemStatus), status => status == "#12, bug");

        // Signed out, the cards stay, and the board says it is showing what it last saw.
        fixture.Model.GitHub.SignOut();
        view.Update(fixture.Board);
        Assert.False(view.ShowsConnecting);
        Assert.True(Shows(Find<TextBlock>(view, "GitHubNotConnected")));
        Assert.True(Shows(Find<Button>(view, "GitHubConnectAgain")));
        Assert.Equal(2, view.Ties.Count);
    });

    [Fact]
    public void ACardsWindowShowsWhatIsOnGitHubAndKeepsADescriptionAsADraft() => Sta.Run(() =>
    {
        using var fixture = new Fixture(signedIn: true);
        fixture.Rig.Transport.Afterwards(GitHub);
        Finish(fixture.Model.GitHub.LookAsync(force: true));
        var store = fixture.Library.Store;
        var card = store.GithubCards().First(tie => tie.Number == 12);
        TodoTask Task() => store.ListTasks(fixture.Board.Id).First(task => task.Id == card.TaskId);

        var fields = new GitHubPublicFields(fixture.Model);
        fields.Update(Task(), card, store.ListColumns(fixture.Board.Id), store.GithubComments(card.TaskId));
        Views.Layout(Views.Column(520, fields));
        Assert.Equal("fernhill/almanac #12", Find<TextBlock>(fields, "GitHubCardReference")!.Text);
        Assert.Equal("New", Find<Button>(fields, "GitHubCardStatus")!.Content);
        var description = Find<TextBox>(fields, "GitHubDescription")!;
        Assert.Equal("Steps to see it.", description.Text);
        Assert.False(Shows(Find<Button>(fields, "GitHubSendDescription")));
        Assert.NotNull(Find<Border>(fields, "GitHubLabel:bug"));

        // What is typed is kept as a draft once typing pauses, and goes nowhere.
        var asked = fixture.Rig.Transport.Sent.Count;
        description.Text = "Steps: 1. Open two tabs. 2. Drag one out.";
        Assert.True(Until(() => store.GithubCard(card.TaskId)?.Draft is not null));
        Assert.Equal("Steps: 1. Open two tabs. 2. Drag one out.", store.GithubCard(card.TaskId)!.Draft);
        Assert.Equal("Steps to see it.", store.GithubCard(card.TaskId)!.Body);
        Assert.Equal(asked, fixture.Rig.Transport.Sent.Count);

        // With a draft there is something to send, or to discard.
        fields.Update(Task(), store.GithubCard(card.TaskId)!, store.ListColumns(fixture.Board.Id), []);
        Assert.True(Shows(Find<Button>(fields, "GitHubSendDescription")));
        Assert.True(Shows(Find<Button>(fields, "GitHubDiscardDraft")));
        Assert.Equal("Steps: 1. Open two tabs. 2. Drag one out.", description.Text);
    });
}
