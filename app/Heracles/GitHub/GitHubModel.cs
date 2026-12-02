using System.Globalization;
using System.Text.Json;

namespace Heracles.GitHub;

/// <summary>Where the app stands with GitHub.</summary>
internal enum GitHubConnectionKind
{
    /// <summary>This run does not connect to GitHub. The words say why.</summary>
    Unavailable,

    /// <summary>Nobody is signed in. With words when there is something to say about how that came to be.</summary>
    SignedOut,

    /// <summary>GitHub is being asked for a code.</summary>
    AskingForCode,

    /// <summary>The code is showing, and GitHub is being asked whether it has been typed.</summary>
    WaitingForCode,

    Connected,
}

internal sealed record GitHubConnection(GitHubConnectionKind Kind, string? Words = null, DeviceCode? Code = null, string? Login = null)
{
    public static GitHubConnection Unavailable(string why) => new(GitHubConnectionKind.Unavailable, why);

    public static GitHubConnection SignedOut(string? words = null) => new(GitHubConnectionKind.SignedOut, words);

    public static GitHubConnection AskingForCode { get; } = new(GitHubConnectionKind.AskingForCode);

    public static GitHubConnection WaitingForCode(DeviceCode code) => new(GitHubConnectionKind.WaitingForCode, Code: code);

    public static GitHubConnection Connected(string login) => new(GitHubConnectionKind.Connected, Login: login);
}

/// <summary>An issue on its way to GitHub, shown at the foot of its column until GitHub has answered.</summary>
internal sealed record GitHubFiling(Guid Id, long RepoId, string Title, GithubColumn Column);

/// <summary>
/// The app's dealings with GitHub, shared by every window: whether it is
/// connected, looking at GitHub, and carrying the person's changes there.
/// The Mac's <c>GitHubModel</c>.
///
/// It decides nothing about issues. The core says what to ask GitHub and
/// what an answer changes. This model does the asking, one request at a
/// time, and tells the views what is under way. The library records a
/// public change only from GitHub's answer, so while GitHub is being asked
/// the change is held here, in <see cref="Pending"/> and
/// <see cref="Filing"/>, for the views to show as waiting.
///
/// It talks to nobody until the app starts it: a model made in a test never
/// reaches GitHub. It is used from one thread, the one that made it.
/// </summary>
internal sealed class GitHubModel(Store store, string unavailable = "This run does not connect to GitHub.")
{
    /// <summary>No look within this long of the last, unless one is asked for.</summary>
    private static readonly TimeSpan LeastBetweenLooks = TimeSpan.FromSeconds(60);

    /// <summary>While the board shows, GitHub is looked at this often.</summary>
    private static readonly TimeSpan BetweenLooks = TimeSpan.FromMinutes(5);

    private const string NotConnected =
        "Heracles is not connected to GitHub, so this was not changed. Connect from the GitHub board.";

    /// <summary>Where a person withdraws Heracles' authorization altogether, which Heracles cannot do for them.</summary>
    public static readonly Uri AuthorizationsPage = new("https://github.com/settings/apps/authorizations");

    private readonly Dictionary<string, GithubColumn> pending = [];
    private readonly List<GitHubFiling> filing = [];
    private readonly Dictionary<long, string[]> repoLabels = [];
    private readonly Dictionary<string, int> openCards = [];

    private GitHubApp? app;
    private GitHubClient? client;
    private GitHubSignIn? signIn;
    private IGitHubTokenStore? tokens;
    private Func<DateTimeOffset> now = () => DateTimeOffset.UtcNow;
    private Func<TimeSpan, CancellationToken, Task> sleep = (time, cancel) => Task.Delay(time, cancel);
    private CancellationTokenSource? signingIn;
    private CancellationTokenSource? watch;

    /// <summary>How many views are showing the board, or a card of it.</summary>
    private int showing;

    /// <summary>
    /// When a look was last begun, whether or not it got anywhere. The waits
    /// between looks are counted from this, so that a look that keeps
    /// failing is not tried all the more often.
    /// </summary>
    private DateTimeOffset? lastTried;

    /// <summary>What is asked of GitHub without anyone waiting for it, one after another.</summary>
    private Task following = Task.CompletedTask;

    public Store Store { get; } = store;

    public GitHubConnection Connection { get; private set; } = GitHubConnection.Unavailable(unavailable);

    public bool IsLooking { get; private set; }

    /// <summary>When GitHub was last looked at, and to the end.</summary>
    public DateTimeOffset? LastLooked { get; private set; }

    /// <summary>What went wrong with the last look, for one quiet line on the board.</summary>
    public string? LookProblem { get; private set; }

    /// <summary>Cards whose move is waiting on GitHub, and the column each is shown in meanwhile.</summary>
    public IReadOnlyDictionary<string, GithubColumn> Pending => pending;

    public IReadOnlyList<GitHubFiling> Filing => filing;

    /// <summary>Whether a sign-in is under way.</summary>
    public bool IsSigningIn => signingIn is not null;

    /// <summary>
    /// How many changes are on their way to GitHub and not yet answered.
    /// Quitting waits a little for this to reach nothing.
    /// </summary>
    public int Busy { get; private set; }

    /// <summary>Something the views show has changed.</summary>
    public event Action? Changed;

    /// <summary>Tells the person something went wrong with a change they made.</summary>
    public Action<string> Tell { get; set; } = _ => { };

    /// <summary>Opens an address in the person's browser.</summary>
    public Action<Uri> Open { get; set; } = _ => { };

    /// <summary>Puts text on the clipboard.</summary>
    public Action<string> Copy { get; set; } = _ => { };

    private void Set(Action change)
    {
        change();
        Changed?.Invoke();
    }

    /// <summary>
    /// Let this run talk to GitHub, as the registered app, through this
    /// network, keeping its sign-in there.
    /// </summary>
    public void Start(
        GitHubApp app, IGitHubTransport transport, IGitHubTokenStore tokens, Func<DateTimeOffset>? now = null,
        Func<TimeSpan, CancellationToken, Task>? sleep = null)
    {
        this.now = now ?? this.now;
        this.sleep = sleep ?? this.sleep;
        this.app = app;
        this.tokens = tokens;
        signIn = new GitHubSignIn(app.ClientId, transport, this.now, this.sleep);
        client = new GitHubClient(signIn, tokens);
        Set(() => Connection = Held() is { } held ? GitHubConnection.Connected(held.Login) : GitHubConnection.SignedOut());
    }

    /// <summary>The sign-in that is kept, or null when there is none or it cannot be read.</summary>
    private GitHubTokens? Held()
    {
        try { return tokens?.Load(); }
        catch (IOException) { return null; }
    }

    public bool IsConnected => Connection.Kind == GitHubConnectionKind.Connected;

    /// <summary>Say why this run does not connect, if it does not.</summary>
    public void Explain(string why)
    {
        if (Connection.Kind == GitHubConnectionKind.Unavailable) Set(() => Connection = GitHubConnection.Unavailable(why));
    }

    /// <summary>GitHub's id for the person signed in, to tell their own comments.</summary>
    public long? AccountId => IsConnected ? Held()?.AccountId : null;

    // Signing in and out

    /// <summary>Ask GitHub for a code, show it, and wait for it to be typed.</summary>
    public Task ConnectAsync()
    {
        if (signIn is not { } with || signingIn is not null || Connection.Kind != GitHubConnectionKind.SignedOut) return Task.CompletedTask;
        var called = new CancellationTokenSource();
        signingIn = called;
        Set(() => Connection = GitHubConnection.AskingForCode);
        return Run();

        async Task Run()
        {
            try
            {
                var code = await with.RequestCodeAsync(called.Token);
                Set(() => Connection = GitHubConnection.WaitingForCode(code));
                var end = await with.WaitForApprovalAsync(code, called.Token);
                await SignedIn(end, with, called.Token);
            }
            catch (OperationCanceledException)
            {
                // Cancelled by the person: CancelSignIn has said so.
            }
            catch (Exception error) when (error is GitHubException or IOException or UniffiException)
            {
                Set(() => Connection = GitHubConnection.SignedOut("GitHub could not be asked for a code: " + Words(error)));
            }
            finally
            {
                if (ReferenceEquals(signingIn, called)) signingIn = null;
                called.Dispose();
                Changed?.Invoke();
            }
        }
    }

    private async Task SignedIn(SignInEnd end, GitHubSignIn with, CancellationToken cancel)
    {
        switch (end.Kind)
        {
            case SignInEndKind.SignedIn when end.Tokens is { } fresh:
                try
                {
                    var known = await with.IdentifyAsync(fresh, cancel);
                    tokens?.Save(known);
                    Set(() =>
                    {
                        Connection = GitHubConnection.Connected(known.Login);
                        LookProblem = null;
                    });
                    await LookAsync(force: true);
                }
                catch (Exception error) when (error is GitHubException or IOException)
                {
                    Set(() => Connection = GitHubConnection.SignedOut("GitHub signed you in, and the sign-in could not be kept: " + Words(error)));
                }
                break;
            case SignInEndKind.Denied:
                Set(() => Connection = GitHubConnection.SignedOut("The sign-in was cancelled on GitHub."));
                break;
            case SignInEndKind.Expired:
                Set(() => Connection = GitHubConnection.SignedOut("The code ran out before it was used. Connect again for a new one."));
                break;
            default:
                Set(() => Connection = GitHubConnection.SignedOut("GitHub would not sign you in: " + (end.Why ?? "it did not say why")));
                break;
        }
    }

    /// <summary>Put the code on the clipboard and open GitHub's page for typing it.</summary>
    public void CopyCodeAndOpenGitHub()
    {
        if (Connection is not { Kind: GitHubConnectionKind.WaitingForCode, Code: { } code }) return;
        Copy(code.User);
        Open(code.Page);
    }

    public void CancelSignIn()
    {
        var called = signingIn;
        signingIn = null;
        try { called?.Cancel(); }
        catch (ObjectDisposedException) { }
        if (Connection.Kind is GitHubConnectionKind.AskingForCode or GitHubConnectionKind.WaitingForCode)
        {
            Set(() => Connection = GitHubConnection.SignedOut());
        }
    }

    /// <summary>Forget the sign-in. The cards stay as they last were.</summary>
    public void SignOut()
    {
        if (tokens is null) return;
        try { tokens.Clear(); }
        catch (IOException) { }
        Set(() =>
        {
            Connection = GitHubConnection.SignedOut();
            LookProblem = null;
        });
    }

    /// <summary>Open GitHub's page for choosing which repositories Heracles may see.</summary>
    public void ChooseRepositories()
    {
        if (app is not null) Open(app.InstallationsPage);
    }

    // Looking

    /// <summary>
    /// Look at GitHub: which repositories can be seen, what changed in each
    /// since the last look, and the comments of the cards that are open. It
    /// only reads. Without <paramref name="force"/> it does nothing within a
    /// minute of the last look.
    /// </summary>
    public async Task LookAsync(bool force = false)
    {
        if (!IsConnected || client is not { } asking || IsLooking) return;
        Note? board;
        try { board = Store.GithubBoard(); }
        catch (UniffiException) { return; }
        if (board is null || board.Trashed) return;
        if (!force && lastTried is { } last && now() - last < LeastBetweenLooks) return;
        lastTried = now();
        Set(() => IsLooking = true);
        try
        {
            // Every page of what can be seen is read before any of it is
            // applied: a listing that fails part way must hide nothing.
            var listing = new List<string>();
            foreach (var page in await asking.PagesAsync("/user/installations?per_page=100", CancellationToken.None))
            {
                foreach (var installation in Installations(page))
                {
                    listing.AddRange(await asking.PagesAsync(
                        $"/user/installations/{installation.ToString(CultureInfo.InvariantCulture)}/repositories?per_page=100",
                        CancellationToken.None));
                }
            }
            string? problem = null;
            foreach (var repo in Store.GithubApplyRepositories([.. listing]).Where(repo => repo.Visible))
            {
                var next = Store.GithubLook(repo.Id);
                while (next is not null)
                {
                    var outcome = Store.GithubApply(next, await asking.SendAsync(next, CancellationToken.None));
                    if (!outcome.Accepted && outcome.Next is null && outcome.Message is { } message)
                    {
                        problem ??= $"{repo.Owner}/{repo.Name}: {message}";
                    }
                    next = outcome.Next;
                }
            }
            foreach (var taskId in openCards.Keys.ToList()) await LoadComments(taskId, quietly: true);
            LastLooked = now();
            LookProblem = problem;
        }
        catch (Exception error) when (error is GitHubException or UniffiException or IOException or OperationCanceledException)
        {
            LookFailed(error);
        }
        finally
        {
            Set(() => IsLooking = false);
        }
    }

    private static string Clock(DateTimeOffset time) => time.ToLocalTime().ToString("t", CultureInfo.CurrentCulture);

    private void LookFailed(Exception error)
    {
        var at = Clock(now());
        switch ((error as GitHubException)?.Fault)
        {
            case GitHubFault.SignInExpired:
                Connection = GitHubConnection.SignedOut("GitHub wants you to sign in again.");
                LookProblem = null;
                break;
            case GitHubFault.NotSignedIn:
                Connection = GitHubConnection.SignedOut();
                LookProblem = null;
                break;
            case GitHubFault.Wait:
                LookProblem = $"GitHub asked Heracles to wait until {Clock((error as GitHubException)?.Until ?? now())}.";
                break;
            case GitHubFault.Unreachable or GitHubFault.NotGitHub:
                LookProblem = $"Could not reach GitHub at {at}.";
                break;
            default:
                LookProblem = $"The look at {at} did not finish: {Words(error)}";
                break;
        }
    }

    /// <summary>
    /// The installations a page of GitHub's listing names. A page that
    /// cannot be read is a failure, not an empty page.
    /// </summary>
    internal static IReadOnlyList<long> Installations(string page)
    {
        try
        {
            using var document = JsonDocument.Parse(page);
            if (document.RootElement.ValueKind == JsonValueKind.Object
                && document.RootElement.TryGetProperty("installations", out var listed) && listed.ValueKind == JsonValueKind.Array)
            {
                return [.. listed.EnumerateArray().Select(installation => installation.GetProperty("id").GetInt64())];
            }
        }
        catch (Exception error) when (error is JsonException or KeyNotFoundException or InvalidOperationException or FormatException) { }
        throw GitHubException.Unreachable("GitHub's list of installations could not be read.");
    }

    /// <summary>A view of the board has come on screen.</summary>
    public void BoardAppeared()
    {
        showing++;
        LookSoon();
        StartWatching();
    }

    public void BoardDisappeared()
    {
        showing = Math.Max(0, showing - 1);
        if (showing != 0) return;
        try { watch?.Cancel(); }
        catch (ObjectDisposedException) { }
        watch = null;
    }

    /// <summary>The app has come back to the front.</summary>
    public void AppBecameActive()
    {
        if (showing > 0) LookSoon();
    }

    /// <summary>
    /// A window on one of the board's cards counts as the board showing, and
    /// has its comments fetched.
    /// </summary>
    public void CardWindowOpened(string taskId)
    {
        openCards[taskId] = openCards.GetValueOrDefault(taskId) + 1;
        BoardAppeared();
        Follow(() => LoadComments(taskId, quietly: true));
    }

    public void CardWindowClosed(string taskId)
    {
        if (openCards.TryGetValue(taskId, out var count))
        {
            if (count > 1) openCards[taskId] = count - 1;
            else openCards.Remove(taskId);
        }
        BoardDisappeared();
    }

    /// <summary>What has been asked of GitHub with nobody waiting for it. For a test to wait on.</summary>
    internal Task Settled => following;

    private void Follow(Func<Task> work)
    {
        var ahead = following;
        following = Run();

        async Task Run()
        {
            try { await ahead; }
            catch (Exception error) when (error is not (OutOfMemoryException or StackOverflowException)) { }
            try { await work(); }
            catch (Exception error) when (error is not (OutOfMemoryException or StackOverflowException))
            {
                Log.Error("github: something asked of GitHub in passing failed", error);
            }
        }
    }

    private void LookSoon() => Follow(() => LookAsync());

    private void StartWatching()
    {
        if (watch is not null) return;
        var called = new CancellationTokenSource();
        watch = called;
        _ = Run();

        async Task Run()
        {
            try
            {
                while (!called.IsCancellationRequested)
                {
                    await sleep(TimeSpan.FromSeconds(30), called.Token);
                    if (called.IsCancellationRequested || showing <= 0) continue;
                    if (lastTried is { } last && now() - last < BetweenLooks) continue;
                    await LookAsync(force: true);
                }
            }
            catch (OperationCanceledException) { }
            catch (Exception error) when (error is not (OutOfMemoryException or StackOverflowException))
            {
                Log.Error("github: the watch on GitHub stopped", error);
            }
            finally { called.Dispose(); }
        }
    }

    // Changes

    /// <summary>
    /// Send a request to GitHub, apply its answer, and follow whatever the
    /// answer leads to. Returns what it came to, or null if GitHub could not
    /// be asked. The person is told when it did not go as asked.
    /// </summary>
    private async Task<GithubOutcome?> CarryOut(GithubRequest request, bool quietly = false)
    {
        if (!IsConnected || client is not { } asking)
        {
            if (!quietly) Tell(NotConnected);
            return null;
        }
        Busy++;
        try
        {
            var outcome = Store.GithubApply(request, await asking.SendAsync(request, CancellationToken.None));
            while (outcome.Next is { } next) outcome = Store.GithubApply(next, await asking.SendAsync(next, CancellationToken.None));
            if (outcome.Message is { } message && !quietly) Tell(message);
            return outcome;
        }
        catch (Exception error) when (error is GitHubException or UniffiException or IOException or OperationCanceledException)
        {
            ChangeFailed(error, making: request.Method == "POST", quietly);
            return null;
        }
        finally { Busy--; }
    }

    private void ChangeFailed(Exception error, bool making, bool quietly)
    {
        void Say(string message)
        {
            if (!quietly) Tell(message);
        }
        var fault = error as GitHubException;
        switch (fault?.Fault)
        {
            case GitHubFault.SignInExpired:
                Set(() => Connection = GitHubConnection.SignedOut("GitHub wants you to sign in again."));
                Say("GitHub wants you to sign in again. Nothing was changed.");
                break;
            case GitHubFault.NotSignedIn:
                Set(() => Connection = GitHubConnection.SignedOut());
                Say(NotConnected);
                break;
            case GitHubFault.Wait:
                Say($"GitHub has asked Heracles to wait until {Clock(fault.Until ?? now())}. Nothing was changed.");
                break;
            case GitHubFault.Unreachable when making:
                // It may have arrived. It is never sent again: Heracles looks.
                Say("GitHub did not answer. It may or may not have been done, so Heracles is looking.");
                Follow(() => LookAsync(force: true));
                break;
            case GitHubFault.Unreachable or GitHubFault.NotGitHub:
                Say("GitHub could not be reached. Nothing was changed.");
                break;
            default:
                Say(Words(error));
                break;
        }
    }

    /// <summary>What the core will not do, said to the person.</summary>
    private void Refused(Action work)
    {
        try { work(); }
        catch (UniffiException error) { Tell(Words(error)); }
    }

    /// <summary>The request for a change, or null when the core will not make one: the person is told why.</summary>
    private GithubRequest? Asking(Func<GithubRequest> make)
    {
        try { return make(); }
        catch (UniffiException error)
        {
            Tell(Words(error));
            return null;
        }
    }

    /// <summary>
    /// Move a card to a column: in front of another card, or at the end. A
    /// move that is only Heracles' own is done at once, connected or not.
    /// Otherwise the card shows in its new column, waiting, until GitHub
    /// has answered.
    /// </summary>
    public async Task MoveAsync(string taskId, GithubColumn column, string? before = null, string? duplicateOf = null)
    {
        // A card whose last move GitHub has not answered stays where it is
        // shown until it has.
        if (pending.ContainsKey(taskId)) return;
        GithubMove step;
        try { step = Store.GithubMove(taskId, column, before, duplicateOf); }
        catch (UniffiException error)
        {
            Tell(Words(error));
            return;
        }
        if (step is not GithubMove.Ask ask) return;
        if (!IsConnected)
        {
            Tell(NotConnected);
            return;
        }
        Set(() => pending[taskId] = column);
        try { await CarryOut(ask.Request); }
        finally { Set(() => pending.Remove(taskId)); }
    }

    /// <summary>Ask GitHub to change an issue's title. False if it did not.</summary>
    public async Task<bool> SetTitleAsync(string taskId, string title) =>
        Asking(() => Store.GithubEditTitle(taskId, title)) is { } request && (await CarryOut(request))?.Accepted == true;

    /// <summary>Keep a description that is being written. It goes nowhere.</summary>
    public void SetDraft(string taskId, string? text) => Refused(() => Store.GithubSetDraft(taskId, text));

    /// <summary>
    /// Send the draft to GitHub as the issue's description. False if GitHub
    /// did not take it, and the draft is kept.
    /// </summary>
    public async Task<bool> SendDescriptionAsync(string taskId) =>
        Asking(() => Store.GithubSendDescription(taskId)) is { } request && (await CarryOut(request))?.Accepted == true;

    public async Task AddLabelAsync(string taskId, string name)
    {
        if (Asking(() => Store.GithubAddLabel(taskId, name)) is { } request) await CarryOut(request);
    }

    public async Task RemoveLabelAsync(string taskId, string name)
    {
        if (Asking(() => Store.GithubRemoveLabel(taskId, name)) is { } request) await CarryOut(request);
    }

    /// <summary>The labels a repository has, to choose from. Asked for once.</summary>
    public async Task<IReadOnlyList<string>> LabelsAsync(long repoId)
    {
        if (repoLabels.TryGetValue(repoId, out var known)) return known;
        if (!IsConnected || client is not { } asking) return [];
        try
        {
            var answer = await asking.SendAsync(Store.GithubRepoLabels(repoId), CancellationToken.None);
            if (answer.Status != 200) return [];
            var names = CoreApi.GithubLabelNames(answer.Body);
            repoLabels[repoId] = names;
            return names;
        }
        catch (Exception error) when (error is GitHubException or UniffiException or IOException or OperationCanceledException) { return []; }
    }

    /// <summary>Fetch an issue's comments.</summary>
    public Task LoadCommentsAsync(string taskId) => LoadComments(taskId, quietly: false);

    private async Task LoadComments(string taskId, bool quietly)
    {
        if (!IsConnected) return;
        GithubRequest request;
        try { request = Store.GithubLoadComments(taskId); }
        catch (UniffiException) { return; }
        await CarryOut(request, quietly);
    }

    /// <summary>
    /// Post a comment. False if GitHub did not take it, so that what was
    /// typed can be kept.
    /// </summary>
    public async Task<bool> AddCommentAsync(string taskId, string body) =>
        Asking(() => Store.GithubAddComment(taskId, body)) is { } request && (await CarryOut(request))?.Accepted == true;

    public async Task EditCommentAsync(long commentId, string body)
    {
        if (Asking(() => Store.GithubEditComment(commentId, body)) is { } request) await CarryOut(request);
    }

    public async Task DeleteCommentAsync(long commentId)
    {
        if (Asking(() => Store.GithubDeleteComment(commentId)) is { } request) await CarryOut(request);
    }

    /// <summary>
    /// File an issue from a column of the board. It shows at the foot of the
    /// column, waiting, until GitHub has answered. It is sent once.
    /// </summary>
    public async Task FileIssueAsync(long repoId, string title, GithubColumn column)
    {
        if (Asking(() => Store.GithubNewIssue(repoId, title, column)) is not { } request) return;
        if (!IsConnected)
        {
            Tell(NotConnected);
            return;
        }
        var waiting = new GitHubFiling(Guid.NewGuid(), repoId, title, column);
        Set(() => filing.Add(waiting));
        try { await CarryOut(request); }
        finally { Set(() => filing.Remove(waiting)); }
    }

    /// <summary>Take the card of an issue that has gone from GitHub off the board.</summary>
    public void RemoveCard(string taskId) => Refused(() => Store.GithubRemoveCard(taskId));

    private static string Words(Exception error) => error.Message;
}
