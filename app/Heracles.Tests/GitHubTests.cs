using Heracles.GitHub;

namespace Heracles.Tests;

// What the GitHub tests use in place of the network, the clock and Windows'
// credentials. No test here reaches GitHub, and only the last one in this
// file, which is skipped unless asked for, reaches the credential store.

/// <summary>The network that is not one: it answers from a script, and remembers what it was sent.</summary>
internal sealed class FakeTransport : IGitHubTransport
{
    private readonly Queue<Func<GitHubCall, GitHubReply>> steps = new();
    private readonly List<GitHubCall> sent = [];
    private Func<GitHubCall, GitHubReply>? otherwise;
    private int active;

    /// <summary>Everything sent so far, in order.</summary>
    public IReadOnlyList<GitHubCall> Sent => sent;

    /// <summary>The most requests that were ever on their way at once.</summary>
    public int MostAtOnce { get; private set; }

    public FakeTransport Then(int status, string body = "", params (string Name, string Value)[] headers)
    {
        steps.Enqueue(_ => new GitHubReply(status, body, headers));
        return this;
    }

    /// <summary>The next request never gets an answer.</summary>
    public FakeTransport ThenFail()
    {
        steps.Enqueue(_ => throw new System.Net.Http.HttpRequestException("the connection was lost"));
        return this;
    }

    /// <summary>What to answer once the script has run out.</summary>
    public FakeTransport Afterwards(Func<GitHubCall, GitHubReply> answer)
    {
        otherwise = answer;
        return this;
    }

    public async Task<GitHubReply> SendAsync(GitHubCall call, CancellationToken cancel)
    {
        Func<GitHubCall, GitHubReply>? step;
        lock (sent)
        {
            sent.Add(call);
            active++;
            MostAtOnce = Math.Max(MostAtOnce, active);
            step = steps.Count > 0 ? steps.Dequeue() : otherwise;
        }
        // Long enough for another request to overlap, if one could.
        for (var turn = 0; turn < 5; turn++) await Task.Yield();
        lock (sent) active--;
        cancel.ThrowIfCancellationRequested();
        if (step is null) throw new System.Net.Http.HttpRequestException("the test has no answer for " + call.Address);
        return step(call);
    }

    public static string? Header(GitHubCall call, string name) =>
        call.Headers.Where(header => string.Equals(header.Name, name, StringComparison.OrdinalIgnoreCase)).Select(header => header.Value).LastOrDefault();
}

/// <summary>A clock that only moves when it is slept on, and remembers each sleep.</summary>
internal sealed class FakeClock
{
    private readonly List<TimeSpan> naps = [];

    public DateTimeOffset Now { get; private set; } = DateTimeOffset.FromUnixTimeSeconds(1_800_000_000);

    public IReadOnlyList<TimeSpan> Slept => naps;

    public Task Sleep(TimeSpan time, CancellationToken cancel)
    {
        cancel.ThrowIfCancellationRequested();
        naps.Add(time);
        Now += time;
        return Task.CompletedTask;
    }

    public void Advance(TimeSpan time) => Now += time;
}

/// <summary>A credential store that is not one.</summary>
internal sealed class MemoryTokenStore(GitHubTokens? tokens = null) : IGitHubTokenStore
{
    private GitHubTokens? held = tokens;

    /// <summary>How many times a sign-in was stored.</summary>
    public int Saves { get; private set; }

    public GitHubTokens? Load() => held;

    public void Save(GitHubTokens tokens)
    {
        held = tokens;
        Saves++;
    }

    public void Clear() => held = null;
}

/// <summary>The pieces a GitHub test starts from.</summary>
internal sealed class GitHubRig(GitHubTokens? signedIn = null)
{
    public const string ClientId = "Iv23invented";

    public FakeTransport Transport { get; } = new();

    public FakeClock Clock { get; } = new();

    public MemoryTokenStore Tokens { get; } = new(signedIn);

    public GitHubSignIn SignIn => new(ClientId, Transport, () => Clock.Now, Clock.Sleep);

    public GitHubClient Client => new(SignIn, Tokens);

    /// <summary>A sign-in with hours left.</summary>
    public GitHubTokens Fresh(string access = "ghu_one") =>
        new(access, Clock.Now + TimeSpan.FromHours(8), "ghr_one", Clock.Now + TimeSpan.FromDays(180), "octo", 502);

    public static GithubRequest Get(string path, string? tag = null) => new("GET", path, null, tag, "{}");

    public static GithubRequest Change(string method, string path, string body) => new(method, path, body, null, "{}");
}

public sealed class GitHubPolicyTests
{
    private static readonly GitHubApp App = new("Iv23invented", "heracles-notes");

    private static Func<string, string?> Environment(params (string Name, string Value)[] variables) =>
        name => variables.Where(variable => variable.Name == name).Select(variable => variable.Value).FirstOrDefault();

    [Fact]
    public void TheEverydayAppConnectsWithItsOwnItem()
    {
        var policy = GitHubPolicy.Decide(Environment(), App);
        Assert.True(policy.IsOn);
        Assert.Equal(GitHubPolicy.EverydayCredential, policy.CredentialName);
        Assert.Equal(App, policy.App);
    }

    [Fact]
    public void ACopyBuiltWithoutTheSettingsSaysItCannotConnect()
    {
        var policy = GitHubPolicy.Decide(Environment(), null);
        Assert.False(policy.IsOn);
        Assert.Contains("built without the settings", policy.WhyOff);
    }

    [Fact]
    public void ARunOnATestLibraryDoesNotConnectUnlessItIsToldTo()
    {
        var quiet = GitHubPolicy.Decide(Environment(("HERACLES_DATA_DIR", "x")), App);
        Assert.False(quiet.IsOn);
        Assert.Contains("HERACLES_GITHUB=trial", quiet.WhyOff);
        // Told to, it connects with an item of its own, never the everyday app's.
        var trial = GitHubPolicy.Decide(Environment(("HERACLES_DATA_DIR", "x"), ("HERACLES_GITHUB", "trial")), App);
        Assert.True(trial.IsOn);
        Assert.Equal(GitHubPolicy.TrialCredential, trial.CredentialName);
        Assert.NotEqual(GitHubPolicy.EverydayCredential, GitHubPolicy.TrialCredential);
        // The word alone, on the everyday library, changes nothing.
        Assert.Equal(GitHubPolicy.EverydayCredential, GitHubPolicy.Decide(Environment(("HERACLES_GITHUB", "trial")), App).CredentialName);
    }

    [Fact]
    public void TheSettingsAreReadFromTheFileBesideTheProgram()
    {
        var folder = Path.Combine(Path.GetTempPath(), "heracles-github-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            Assert.Null(GitHubApp.Load(folder));
            var file = Path.Combine(folder, GitHubApp.FileName);
            File.WriteAllText(file, """{ "clientId": " Iv23invented ", "slug": "heracles-notes" }""");
            Assert.Equal(App, GitHubApp.Load(folder));
            // A file that does not name both is no settings.
            File.WriteAllText(file, """{ "clientId": "Iv23invented" }""");
            Assert.Null(GitHubApp.Load(folder));
            File.WriteAllText(file, "not json");
            Assert.Null(GitHubApp.Load(folder));
        }
        finally { Directory.Delete(folder, recursive: true); }
    }

    [Fact]
    public void TheInstallationsPageIsGitHubs()
    {
        Assert.Equal("https://github.com/apps/heracles-notes/installations/new", App.InstallationsPage.AbsoluteUri);
        Assert.True(HttpGitHubTransport.IsGitHubs(App.InstallationsPage));
    }
}

public sealed class GitHubSignInTests
{
    private const string Code =
        """{"device_code":"dev-1","user_code":"WDJB-MJHT","verification_uri":"https://github.com/login/device","expires_in":900,"interval":5}""";

    private const string Tokens =
        """{"access_token":"ghu_new","expires_in":28800,"refresh_token":"ghr_new","refresh_token_expires_in":15897600,"token_type":"bearer"}""";

    [Fact]
    public async Task ACodeIsAskedForWithTheClientIdAndNoSecret()
    {
        var rig = new GitHubRig();
        rig.Transport.Then(200, Code);
        var code = await rig.SignIn.RequestCodeAsync(CancellationToken.None);
        Assert.Equal("WDJB-MJHT", code.User);
        Assert.Equal("dev-1", code.Device);
        Assert.Equal(GitHubSignIn.DevicePage, code.Page);
        Assert.Equal(TimeSpan.FromSeconds(5), code.Interval);
        Assert.Equal(rig.Clock.Now + TimeSpan.FromSeconds(900), code.Expires);
        var sent = Assert.Single(rig.Transport.Sent);
        Assert.Equal("https://github.com/login/device/code", sent.Address.AbsoluteUri);
        Assert.Equal("POST", sent.Method);
        Assert.Equal("client_id=" + GitHubRig.ClientId, sent.Body);
        Assert.DoesNotContain("secret", sent.Body);
    }

    [Fact]
    public async Task APageThatIsNotGitHubsIsNotTheOneOpened()
    {
        var rig = new GitHubRig();
        rig.Transport.Then(200, Code.Replace("https://github.com/login/device", "https://example.com/phish"));
        var code = await rig.SignIn.RequestCodeAsync(CancellationToken.None);
        Assert.Equal(GitHubSignIn.DevicePage, code.Page);
    }

    [Fact]
    public async Task AnAnswerWithNoCodeSaysWhatGitHubSaid()
    {
        var rig = new GitHubRig();
        rig.Transport.Then(200, """{"error":"device_flow_disabled","error_description":"Device flow is not enabled for this app."}""");
        var error = await Assert.ThrowsAsync<GitHubException>(() => rig.SignIn.RequestCodeAsync(CancellationToken.None));
        Assert.Equal(GitHubFault.Unreachable, error.Fault);
        Assert.Contains("Device flow is not enabled", error.Message);
    }

    [Fact]
    public async Task WaitingAsksNoFasterThanGitHubAllowsUntilTheCodeIsTyped()
    {
        var rig = new GitHubRig();
        rig.Transport
            .Then(200, """{"error":"authorization_pending"}""")
            .Then(200, """{"error":"slow_down","interval":12}""")
            .ThenFail() // a blip: the next asking may fare better
            .Then(200, Tokens);
        var code = new DeviceCode("dev-1", "WDJB-MJHT", GitHubSignIn.DevicePage, rig.Clock.Now + TimeSpan.FromMinutes(15), TimeSpan.FromSeconds(5));
        var end = await rig.SignIn.WaitForApprovalAsync(code, CancellationToken.None);
        Assert.Equal(SignInEndKind.SignedIn, end.Kind);
        Assert.Equal("ghu_new", end.Tokens!.AccessToken);
        Assert.Equal("ghr_new", end.Tokens.RefreshToken);
        Assert.Equal(rig.Clock.Now + TimeSpan.FromSeconds(28800), end.Tokens.AccessExpires);
        // Five seconds, five, then as long as GitHub said, each time.
        Assert.Equal([5, 5, 12, 12], rig.Clock.Slept.Select(nap => (int)nap.TotalSeconds));
        Assert.All(rig.Transport.Sent, sent => Assert.Contains("device_code=dev-1", sent.Body));
    }

    [Theory]
    [InlineData("""{"error":"access_denied"}""", SignInEndKind.Denied)]
    [InlineData("""{"error":"expired_token"}""", SignInEndKind.Expired)]
    [InlineData("""{"error":"incorrect_client_credentials","error_description":"No such app."}""", SignInEndKind.Failed)]
    public async Task WaitingEndsWhenGitHubSaysItIsOver(string answer, object kind)
    {
        var rig = new GitHubRig();
        rig.Transport.Then(200, answer);
        var code = new DeviceCode("dev-1", "WDJB-MJHT", GitHubSignIn.DevicePage, rig.Clock.Now + TimeSpan.FromMinutes(15), TimeSpan.FromSeconds(5));
        var end = await rig.SignIn.WaitForApprovalAsync(code, CancellationToken.None);
        Assert.Equal((SignInEndKind)kind, end.Kind);
        Assert.Null(end.Tokens);
    }

    [Fact]
    public async Task ACodeThatRunsOutIsNotAskedAboutAgain()
    {
        var rig = new GitHubRig();
        var code = new DeviceCode("dev-1", "WDJB-MJHT", GitHubSignIn.DevicePage, rig.Clock.Now + TimeSpan.FromSeconds(3), TimeSpan.FromSeconds(5));
        var end = await rig.SignIn.WaitForApprovalAsync(code, CancellationToken.None);
        Assert.Equal(SignInEndKind.Expired, end.Kind);
        Assert.Empty(rig.Transport.Sent);
    }

    [Fact]
    public async Task WaitingThatIsCancelledStops()
    {
        var rig = new GitHubRig();
        using var cancel = new CancellationTokenSource();
        cancel.Cancel();
        var code = new DeviceCode("dev-1", "WDJB-MJHT", GitHubSignIn.DevicePage, rig.Clock.Now + TimeSpan.FromMinutes(15), TimeSpan.FromSeconds(5));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => rig.SignIn.WaitForApprovalAsync(code, cancel.Token));
        Assert.Empty(rig.Transport.Sent);
    }

    [Fact]
    public async Task GitHubIsAskedWhoseSignInItIs()
    {
        var rig = new GitHubRig();
        rig.Transport.Then(200, """{"login":"octo","id":502,"type":"User"}""");
        var known = await rig.SignIn.IdentifyAsync(new GitHubTokens("ghu_new"), CancellationToken.None);
        Assert.Equal(("octo", 502L), (known.Login, known.AccountId));
        var sent = Assert.Single(rig.Transport.Sent);
        Assert.Equal("https://api.github.com/user", sent.Address.AbsoluteUri);
        Assert.Equal("Bearer ghu_new", FakeTransport.Header(sent, "Authorization"));
    }

    [Fact]
    public async Task ARenewedSignInIsStillTheSamePersons()
    {
        var rig = new GitHubRig();
        rig.Transport.Then(200, Tokens);
        var renewed = await rig.SignIn.RefreshAsync(rig.Fresh(), CancellationToken.None);
        Assert.Equal(("ghu_new", "ghr_new", "octo", 502L), (renewed.AccessToken, renewed.RefreshToken, renewed.Login, renewed.AccountId));
        var sent = Assert.Single(rig.Transport.Sent);
        Assert.Contains("grant_type=refresh_token", sent.Body);
        Assert.Contains("refresh_token=ghr_one", sent.Body);
        Assert.DoesNotContain("secret", sent.Body);
    }

    [Fact]
    public async Task ARenewalGitHubRefusesIsTheEndOfTheSignIn()
    {
        var rig = new GitHubRig();
        rig.Transport.Then(200, """{"error":"bad_refresh_token"}""");
        var error = await Assert.ThrowsAsync<GitHubException>(() => rig.SignIn.RefreshAsync(rig.Fresh(), CancellationToken.None));
        Assert.Equal(GitHubFault.SignInExpired, error.Fault);
        // And one with nothing to renew with is not asked about at all.
        error = await Assert.ThrowsAsync<GitHubException>(() => rig.SignIn.RefreshAsync(new GitHubTokens("ghu_x"), CancellationToken.None));
        Assert.Equal(GitHubFault.SignInExpired, error.Fault);
        Assert.Single(rig.Transport.Sent);
    }
}

public sealed class GitHubClientTests
{
    [Fact]
    public async Task ARequestGoesToGitHubsApiAsTheSignedInPerson()
    {
        var rig = new GitHubRig();
        rig.Tokens.Save(rig.Fresh());
        rig.Transport.Then(200, "[]", ("ETag", "\"abc\""));
        var answer = await rig.Client.SendAsync(GitHubRig.Get("/repos/fernhill/almanac/issues?state=open", "\"old\""), CancellationToken.None);
        Assert.Equal((200, "\"abc\"", "[]"), ((int)answer.Status, answer.Etag, answer.Body));
        var sent = Assert.Single(rig.Transport.Sent);
        Assert.Equal("https://api.github.com/repos/fernhill/almanac/issues?state=open", sent.Address.AbsoluteUri);
        Assert.Equal("GET", sent.Method);
        Assert.Equal("Bearer ghu_one", FakeTransport.Header(sent, "Authorization"));
        Assert.Equal("application/vnd.github+json", FakeTransport.Header(sent, "Accept"));
        Assert.Equal(GitHubClient.ApiVersion, FakeTransport.Header(sent, "X-GitHub-Api-Version"));
        Assert.StartsWith("Heracles/", FakeTransport.Header(sent, "User-Agent"));
        Assert.Equal("\"old\"", FakeTransport.Header(sent, "If-None-Match"));
        Assert.Null(sent.Body);
    }

    [Fact]
    public async Task AChangeCarriesItsBody()
    {
        var rig = new GitHubRig();
        rig.Tokens.Save(rig.Fresh());
        rig.Transport.Then(200, "{}");
        await rig.Client.SendAsync(GitHubRig.Change("PATCH", "/repos/fernhill/almanac/issues/12", """{"title":"New"}"""), CancellationToken.None);
        var sent = Assert.Single(rig.Transport.Sent);
        Assert.Equal(("PATCH", """{"title":"New"}""", "application/json"), (sent.Method, sent.Body, sent.ContentType));
    }

    [Fact]
    public async Task WithoutASignInNothingIsSent()
    {
        var rig = new GitHubRig();
        var error = await Assert.ThrowsAsync<GitHubException>(() => rig.Client.SendAsync(GitHubRig.Get("/user"), CancellationToken.None));
        Assert.Equal(GitHubFault.NotSignedIn, error.Fault);
        Assert.Empty(rig.Transport.Sent);
    }

    [Theory]
    [InlineData("//evil.example/x")]
    [InlineData("repos/x")]
    [InlineData("/repos/../../x")]
    [InlineData("/x@evil.example/")]
    [InlineData("https://evil.example/x")]
    public async Task OnlyGitHubIsEverAsked(string path)
    {
        var rig = new GitHubRig();
        rig.Tokens.Save(rig.Fresh());
        Assert.Null(GitHubClient.Address(path));
        var error = await Assert.ThrowsAsync<GitHubException>(() => rig.Client.SendAsync(GitHubRig.Get(path), CancellationToken.None));
        Assert.Equal(GitHubFault.NotGitHub, error.Fault);
        Assert.Empty(rig.Transport.Sent);
    }

    [Fact]
    public void TheRealNetworkTakesNothingButGitHubsTwoHosts()
    {
        Assert.True(HttpGitHubTransport.IsGitHubs(new Uri("https://api.github.com/user")));
        Assert.True(HttpGitHubTransport.IsGitHubs(new Uri("https://github.com/login/device/code")));
        Assert.False(HttpGitHubTransport.IsGitHubs(new Uri("http://api.github.com/user")));
        Assert.False(HttpGitHubTransport.IsGitHubs(new Uri("https://api.github.com.evil.example/user")));
        Assert.False(HttpGitHubTransport.IsGitHubs(new Uri("https://someone@api.github.com/user")));
        Assert.False(HttpGitHubTransport.IsGitHubs(new Uri("https://api.github.com:8443/user")));
        Assert.False(HttpGitHubTransport.IsGitHubs(new Uri("https://raw.githubusercontent.com/x")));
    }

    [Fact]
    public async Task ARefusalThatIsNotALimitIsAnAnswerLikeAnyOther()
    {
        var rig = new GitHubRig();
        rig.Tokens.Save(rig.Fresh());
        rig.Transport.Then(403, """{"message":"Resource not accessible by integration"}""").Then(404, "{}").Then(422, "{}");
        var client = rig.Client;
        Assert.Equal(403, (int)(await client.SendAsync(GitHubRig.Get("/a"), CancellationToken.None)).Status);
        Assert.Equal(404, (int)(await client.SendAsync(GitHubRig.Get("/b"), CancellationToken.None)).Status);
        Assert.Equal(422, (int)(await client.SendAsync(GitHubRig.Get("/c"), CancellationToken.None)).Status);
    }

    [Fact]
    public async Task ASignInAboutToRunOutIsRenewedFirstAndStoredBeforeItIsUsed()
    {
        var rig = new GitHubRig();
        rig.Tokens.Save(rig.Fresh() with { AccessExpires = rig.Clock.Now + TimeSpan.FromMinutes(2) });
        var storedWhenUsed = "";
        rig.Transport
            .Then(200, """{"access_token":"ghu_two","expires_in":28800,"refresh_token":"ghr_two","refresh_token_expires_in":15897600}""")
            .Afterwards(_ =>
            {
                storedWhenUsed = rig.Tokens.Load()!.AccessToken;
                return new GitHubReply(200, "[]");
            });
        await rig.Client.SendAsync(GitHubRig.Get("/user"), CancellationToken.None);
        Assert.Equal("https://github.com/login/oauth/access_token", rig.Transport.Sent[0].Address.AbsoluteUri);
        Assert.Equal("Bearer ghu_two", FakeTransport.Header(rig.Transport.Sent[1], "Authorization"));
        // The old one stops working the moment GitHub issues the new: kept first.
        Assert.Equal("ghu_two", storedWhenUsed);
        Assert.Equal("octo", rig.Tokens.Load()!.Login);
    }

    [Fact]
    public async Task ASignInWithTimeLeftIsNotRenewed()
    {
        var rig = new GitHubRig();
        rig.Tokens.Save(rig.Fresh());
        rig.Transport.Then(200, "[]");
        await rig.Client.SendAsync(GitHubRig.Get("/user"), CancellationToken.None);
        Assert.Single(rig.Transport.Sent);
        Assert.Equal(1, rig.Tokens.Saves);
    }

    [Fact]
    public async Task ToldTheSignInIsNoGoodItRenewsOnceAndAsksAgain()
    {
        var rig = new GitHubRig();
        rig.Tokens.Save(rig.Fresh());
        rig.Transport
            .Then(401, "{}")
            .Then(200, """{"access_token":"ghu_two","expires_in":28800,"refresh_token":"ghr_two"}""")
            .Then(200, "[1]");
        var answer = await rig.Client.SendAsync(GitHubRig.Get("/user"), CancellationToken.None);
        Assert.Equal("[1]", answer.Body);
        Assert.Equal(3, rig.Transport.Sent.Count);
        Assert.Equal("Bearer ghu_two", FakeTransport.Header(rig.Transport.Sent[2], "Authorization"));
    }

    [Fact]
    public async Task IfGitHubStillSaysNoTheSignInIsOverAndForgotten()
    {
        var rig = new GitHubRig();
        rig.Tokens.Save(rig.Fresh());
        rig.Transport
            .Then(401, "{}")
            .Then(200, """{"access_token":"ghu_two","expires_in":28800,"refresh_token":"ghr_two"}""")
            .Then(401, "{}");
        var error = await Assert.ThrowsAsync<GitHubException>(() => rig.Client.SendAsync(GitHubRig.Get("/user"), CancellationToken.None));
        Assert.Equal(GitHubFault.SignInExpired, error.Fault);
        Assert.Null(rig.Tokens.Load());
    }

    [Fact]
    public async Task ARenewalThatCouldNotBeAskedForKeepsTheSignIn()
    {
        var rig = new GitHubRig();
        var held = rig.Fresh() with { AccessExpires = rig.Clock.Now + TimeSpan.FromMinutes(1) };
        rig.Tokens.Save(held);
        rig.Transport.ThenFail();
        var error = await Assert.ThrowsAsync<GitHubException>(() => rig.Client.SendAsync(GitHubRig.Get("/user"), CancellationToken.None));
        Assert.Equal(GitHubFault.Unreachable, error.Fault);
        // No network is no reason to make the person sign in again.
        Assert.Equal(held, rig.Tokens.Load());
    }

    [Fact]
    public async Task ChangesAreAtLeastASecondApartAndQuestionsAreNotHeldUp()
    {
        var rig = new GitHubRig();
        rig.Tokens.Save(rig.Fresh());
        rig.Transport.Afterwards(_ => new GitHubReply(200, "{}"));
        var client = rig.Client;
        await client.SendAsync(GitHubRig.Change("PATCH", "/a", "{}"), CancellationToken.None);
        await client.SendAsync(GitHubRig.Get("/b"), CancellationToken.None);
        Assert.Empty(rig.Clock.Slept);
        await client.SendAsync(GitHubRig.Change("POST", "/c", "{}"), CancellationToken.None);
        Assert.Equal([TimeSpan.FromSeconds(1)], rig.Clock.Slept);
        // With the second already gone by, nothing is waited for.
        rig.Clock.Advance(TimeSpan.FromSeconds(5));
        await client.SendAsync(GitHubRig.Change("DELETE", "/d", "{}"), CancellationToken.None);
        Assert.Single(rig.Clock.Slept);
    }

    [Fact]
    public async Task RequestsGoOneAtATime()
    {
        var rig = new GitHubRig();
        rig.Tokens.Save(rig.Fresh());
        rig.Transport.Afterwards(_ => new GitHubReply(200, "{}"));
        var client = rig.Client;
        await Task.WhenAll(Enumerable.Range(0, 6).Select(index => client.SendAsync(GitHubRig.Get("/n/" + index), CancellationToken.None)));
        Assert.Equal(6, rig.Transport.Sent.Count);
        Assert.Equal(1, rig.Transport.MostAtOnce);
    }

    [Fact]
    public async Task ToldToWaitItSaysUntilWhenAndAsksNothingMeanwhile()
    {
        var rig = new GitHubRig();
        rig.Tokens.Save(rig.Fresh());
        rig.Transport.Then(429, "{}", ("Retry-After", "120")).Then(200, "[]");
        var client = rig.Client;
        var error = await Assert.ThrowsAsync<GitHubException>(() => client.SendAsync(GitHubRig.Get("/a"), CancellationToken.None));
        Assert.Equal(GitHubFault.Wait, error.Fault);
        Assert.Equal(rig.Clock.Now + TimeSpan.FromSeconds(120), error.Until);
        // Asked again too soon, it does not go to GitHub at all.
        error = await Assert.ThrowsAsync<GitHubException>(() => client.SendAsync(GitHubRig.Get("/a"), CancellationToken.None));
        Assert.Equal(GitHubFault.Wait, error.Fault);
        Assert.Single(rig.Transport.Sent);
        // Once the time is up it does.
        rig.Clock.Advance(TimeSpan.FromSeconds(121));
        Assert.Equal("[]", (await client.SendAsync(GitHubRig.Get("/a"), CancellationToken.None)).Body);
    }

    [Fact]
    public void HowLongToWaitIsReadFromWhatGitHubSays()
    {
        var now = DateTimeOffset.FromUnixTimeSeconds(1_800_000_000);
        // A spent allowance waits until GitHub says it is back.
        Assert.Equal(
            DateTimeOffset.FromUnixTimeSeconds(1_800_000_900),
            GitHubClient.ToldToWait(new GitHubReply(403, "{}", ("X-RateLimit-Remaining", "0"), ("X-RateLimit-Reset", "1800000900")), now));
        // Told to wait with no time, it waits a minute.
        Assert.Equal(now + TimeSpan.FromSeconds(60), GitHubClient.ToldToWait(new GitHubReply(429, "{}"), now));
        Assert.Equal(now + TimeSpan.FromSeconds(60), GitHubClient.ToldToWait(new GitHubReply(403, """{"message":"You have exceeded a secondary rate limit."}"""), now));
        // Any other refusal is no request to wait.
        Assert.Null(GitHubClient.ToldToWait(new GitHubReply(403, """{"message":"Resource not accessible by integration"}"""), now));
        Assert.Null(GitHubClient.ToldToWait(new GitHubReply(404, "{}", ("Retry-After", "5")), now));
        Assert.Null(GitHubClient.ToldToWait(new GitHubReply(200, "{}"), now));
    }

    [Fact]
    public async Task ARequestThatMakesSomethingIsNeverSentTwice()
    {
        var rig = new GitHubRig();
        rig.Tokens.Save(rig.Fresh());
        rig.Transport.ThenFail().Then(201, "{}");
        var error = await Assert.ThrowsAsync<GitHubException>(
            () => rig.Client.SendAsync(GitHubRig.Change("POST", "/repos/fernhill/almanac/issues", """{"title":"x"}"""), CancellationToken.None));
        // Whether it arrived is not known. It is not sent again.
        Assert.Equal(GitHubFault.Unreachable, error.Fault);
        Assert.Single(rig.Transport.Sent);
    }

    [Fact]
    public async Task AListingIsFollowedPageByPageByGitHubsOwnLinks()
    {
        var rig = new GitHubRig();
        rig.Tokens.Save(rig.Fresh());
        rig.Transport
            .Then(200, "[1]", ("Link", "<https://api.github.com/user/installations?page=2>; rel=\"next\", <https://api.github.com/user/installations?page=3>; rel=\"last\""))
            .Then(200, "[2]", ("Link", "<https://api.github.com/user/installations?page=1>; rel=\"prev\""));
        var pages = await rig.Client.PagesAsync("/user/installations?per_page=100", CancellationToken.None);
        Assert.Equal(["[1]", "[2]"], pages);
        Assert.Equal("https://api.github.com/user/installations?page=2", rig.Transport.Sent[1].Address.AbsoluteUri);
    }

    [Fact]
    public async Task ALinkThatLeadsAwayFromGitHubIsNotFollowed()
    {
        var rig = new GitHubRig();
        rig.Tokens.Save(rig.Fresh());
        rig.Transport.Then(200, "[1]", ("Link", "<https://evil.example/page=2>; rel=\"next\""));
        Assert.Equal(["[1]"], await rig.Client.PagesAsync("/user/installations", CancellationToken.None));
        Assert.Single(rig.Transport.Sent);
        Assert.Null(GitHubClient.NextPage("<https://github.com/x>; rel=\"next\""));
        Assert.Null(GitHubClient.NextPage(null));
    }

    [Fact]
    public async Task AListingGitHubRefusesIsAFailureNotAnEmptyListing()
    {
        var rig = new GitHubRig();
        rig.Tokens.Save(rig.Fresh());
        rig.Transport.Then(200, "[1]", ("Link", "<https://api.github.com/x?page=2>; rel=\"next\"")).Then(500, "oops");
        var error = await Assert.ThrowsAsync<GitHubException>(() => rig.Client.PagesAsync("/x", CancellationToken.None));
        Assert.Equal(GitHubFault.Unreachable, error.Fault);
    }
}

public sealed class GitHubBoardRulesTests
{
    private static TodoTask Card(string id, string? column, string title = "") =>
        new(
            Id: id, TodoListId: "board", ParentTaskId: null, ColumnId: column, Title: title.Length == 0 ? id : title, Description: "",
            Completed: false, DueDate: null, Deadline: null, Priority: 4, Labels: [], Reminders: [], Location: null, Position: 0,
            CreatedAt: "2026-01-01T00:00:00.000Z", UpdatedAt: "2026-01-01T00:00:00.000Z");

    private static GithubCard Tie(string task, long repo, long number, bool gone = false) =>
        new(
            TaskId: task, RepoId: repo, Number: number, Open: true, Status: null, OtherStatus: null, Body: "", Draft: null,
            BodyChangedSinceDraft: false, Author: "octo", CommentCount: 0, Gone: gone, ClosedAt: null,
            Url: $"https://github.com/fernhill/almanac/issues/{number}");

    private static GithubRepo Repo(long id, string owner, string name, bool visible = true) => new(id, owner, name, visible, null);

    private static readonly Dictionary<string, GithubColumn> Roles = new()
    {
        ["c-new"] = GithubColumn.New, ["c-todo"] = GithubColumn.Todo, ["c-done"] = GithubColumn.Done,
    };

    private static readonly TodoTask[] Tasks =
    [
        Card("a", "c-new", "Crash when a tab is dragged"), Card("b", "c-new", "Export as HTML"), Card("c", "c-todo"),
        Card("sub", null), Card("other", "c-new"),
    ];

    private static readonly Dictionary<string, GithubCard> Ties = new()
    {
        ["a"] = Tie("a", 7001, 12), ["b"] = Tie("b", 7001, 9), ["c"] = Tie("c", 7002, 3), ["other"] = Tie("other", 7002, 4, gone: true),
    };

    private static string[] Ids(IEnumerable<TodoTask> tasks) => [.. tasks.Select(task => task.Id)];

    [Fact]
    public void AColumnShowsTheCardsThatSitInIt()
    {
        var nothing = new Dictionary<string, GithubColumn>();
        Assert.Equal(["a", "b", "other"], Ids(GitHubBoardRules.Cards(GithubColumn.New, Tasks, Ties, Roles, nothing, null)));
        Assert.Equal(["c"], Ids(GitHubBoardRules.Cards(GithubColumn.Todo, Tasks, Ties, Roles, nothing, null)));
        Assert.Empty(GitHubBoardRules.Cards(GithubColumn.Done, Tasks, Ties, Roles, nothing, null));
        // One repository chosen: only its cards.
        Assert.Equal(["a", "b"], Ids(GitHubBoardRules.Cards(GithubColumn.New, Tasks, Ties, Roles, nothing, 7001)));
        Assert.Equal(["other"], Ids(GitHubBoardRules.Cards(GithubColumn.New, Tasks, Ties, Roles, nothing, 7002)));
    }

    [Fact]
    public void ACardWaitingOnGitHubShowsWhereItWasMovedTo()
    {
        var pending = new Dictionary<string, GithubColumn> { ["a"] = GithubColumn.Done };
        Assert.Equal(["b", "other"], Ids(GitHubBoardRules.Cards(GithubColumn.New, Tasks, Ties, Roles, pending, null)));
        Assert.Equal(["a"], Ids(GitHubBoardRules.Cards(GithubColumn.Done, Tasks, Ties, Roles, pending, null)));
    }

    [Fact]
    public void ACardNamesItsIssueAsShortAsIsClear()
    {
        GithubRepo[] repos = [Repo(7001, "fernhill", "almanac"), Repo(7002, "fernhill", "tidepool")];
        Assert.Equal("#12", GitHubBoardRules.Reference(Ties["a"], repos, 7001));
        Assert.Equal("almanac #12", GitHubBoardRules.Reference(Ties["a"], repos, null));
        // Two repositories that show share a name: the owner is said too.
        GithubRepo[] twins = [Repo(7001, "fernhill", "almanac"), Repo(7003, "moss", "Almanac"), Repo(7004, "gone", "almanac", visible: false)];
        Assert.Equal("fernhill/almanac #12", GitHubBoardRules.Reference(Ties["a"], twins, null));
        Assert.Equal("#12", GitHubBoardRules.Reference(Ties["a"], [], null));
    }

    [Fact]
    public void AnOriginalIsAnotherIssueOfTheSameRepositoryThatIsStillThere()
    {
        Assert.Equal(["b"], Ids(GitHubBoardRules.Originals("a", Tasks, Ties, "")));
        Assert.Equal(["b"], Ids(GitHubBoardRules.Originals("a", Tasks, Ties, "#9")));
        Assert.Equal(["b"], Ids(GitHubBoardRules.Originals("a", Tasks, Ties, " 9 ")));
        Assert.Equal(["b"], Ids(GitHubBoardRules.Originals("a", Tasks, Ties, "export")));
        Assert.Empty(GitHubBoardRules.Originals("a", Tasks, Ties, "12"));
        Assert.Empty(GitHubBoardRules.Originals("a", Tasks, Ties, "tidepool"));
        // An issue that has gone from GitHub is no original, and a subtask has none.
        Assert.Empty(GitHubBoardRules.Originals("c", Tasks, Ties, ""));
        Assert.Empty(GitHubBoardRules.Originals("sub", Tasks, Ties, ""));
    }

    [Fact]
    public void AnIssueIsFiledWhereThereIsNoDoubt()
    {
        GithubRepo[] two = [Repo(7001, "fernhill", "almanac"), Repo(7002, "fernhill", "tidepool")];
        Assert.Equal(7002, GitHubBoardRules.RepositoryToFileIn(7002, 7001, two));
        Assert.Equal(7001, GitHubBoardRules.RepositoryToFileIn(null, 7001, two));
        Assert.Null(GitHubBoardRules.RepositoryToFileIn(null, null, two));
        // The one last filed in no longer shows: the person has to say.
        Assert.Null(GitHubBoardRules.RepositoryToFileIn(null, 7009, two));
        // With a single repository there is nothing to choose.
        Assert.Equal(7001, GitHubBoardRules.RepositoryToFileIn(null, null, [Repo(7001, "fernhill", "almanac"), Repo(7002, "x", "y", visible: false)]));
    }

    [Fact]
    public void TheBoardHasItsEightColumnsAndSaysWhenItLastLooked()
    {
        Assert.Equal(8, GitHubBoardRules.Columns.Count);
        Assert.Equal(Enum.GetValues<GithubColumn>(), GitHubBoardRules.Columns.Select(column => column.Role));
        Assert.Equal([GithubColumn.Done, GithubColumn.NotPlanned, GithubColumn.Duplicate], Enum.GetValues<GithubColumn>().Where(GitHubBoardRules.IsClosed));
        Assert.Equal("In progress", GitHubBoardRules.Title(GithubColumn.InProgress));
        var now = DateTimeOffset.FromUnixTimeSeconds(1_800_000_000);
        Assert.Equal("Not updated yet", GitHubBoardRules.Updated(null, now));
        Assert.Equal("Updated just now", GitHubBoardRules.Updated(now - TimeSpan.FromSeconds(20), now));
        Assert.Equal("Updated 2 min ago", GitHubBoardRules.Updated(now - TimeSpan.FromSeconds(150), now));
        Assert.Equal("Updated 3 h ago", GitHubBoardRules.Updated(now - TimeSpan.FromHours(3.5), now));
    }
}

public sealed class GitHubModelTests
{
    private const string Installations = """{"total_count":1,"installations":[{"id":9,"app_slug":"heracles-notes"}]}""";

    private const string Repositories =
        """
        {"total_count":1,"repository_selection":"selected","repositories":[{"id":7001,"node_id":"R_7001","name":"almanac",
        "full_name":"fernhill/almanac","private":true,"owner":{"login":"fernhill","id":501,"type":"User"},
        "html_url":"https://github.com/fernhill/almanac","has_issues":true,"archived":false,"disabled":false}]}
        """;

    private static string Issue(long id, long number, string title) =>
        $$"""
        {"id":{{id}},"node_id":"I_{{id}}","number":{{number}},"state":"open","state_reason":null,"status":null,
        "html_url":"https://github.com/fernhill/almanac/issues/{{number}}","title":"{{title}}","body":"Steps to see it.",
        "user":{"login":"octo","id":502,"type":"User"},"labels":[{"id":1,"name":"bug","color":"d73a4a"}],"comments":0,
        "closed_at":null,"created_at":"2026-11-01T10:00:00Z","updated_at":"2026-11-20T10:00:00Z","locked":false}
        """;

    /// <summary>GitHub, answering as it would for one installation, one repository and two issues.</summary>
    private static GitHubReply GitHub(GitHubCall call)
    {
        var path = call.Address.AbsolutePath;
        if (path.EndsWith("/repositories", StringComparison.Ordinal)) return new GitHubReply(200, Repositories);
        if (path == "/user/installations") return new GitHubReply(200, Installations);
        if (path == "/user") return new GitHubReply(200, """{"login":"octo","id":502,"type":"User"}""");
        if (path.EndsWith("/issues", StringComparison.Ordinal))
        {
            return new GitHubReply(200, $"[{Issue(9001, 12, "Crash when a tab is dragged out")},{Issue(9002, 9, "Export as HTML")}]", ("ETag", "\"one\""));
        }
        return new GitHubReply(200, "[]");
    }

    private sealed class Setup : IDisposable
    {
        public TestLibrary Library { get; } = new();

        public GitHubRig Rig { get; }

        public GitHubModel Model { get; }

        public List<string> Told { get; } = [];

        public Setup(bool signedIn = true, bool withBoard = true)
        {
            Rig = new GitHubRig();
            if (signedIn) Rig.Tokens.Save(Rig.Fresh());
            if (withBoard) Library.Store.OpenGithubBoard();
            Model = new GitHubModel(Library.Store) { Tell = Told.Add };
            Model.Start(new GitHubApp(GitHubRig.ClientId, "heracles-notes"), Rig.Transport, Rig.Tokens, () => Rig.Clock.Now, Rig.Clock.Sleep);
        }

        public void Dispose() => Library.Dispose();
    }

    [Fact]
    public void AModelThatWasNeverStartedTalksToNobody()
    {
        using var library = new TestLibrary();
        var model = new GitHubModel(library.Store);
        Assert.Equal(GitHubConnectionKind.Unavailable, model.Connection.Kind);
        Assert.False(model.IsConnected);
        model.Explain("This copy of Heracles was built without the settings for connecting to GitHub.");
        Assert.Contains("built without the settings", model.Connection.Words);
        Assert.Null(model.AccountId);
    }

    [Fact]
    public void StartedItIsConnectedIfASignInIsKept()
    {
        using var signedIn = new Setup();
        Assert.Equal(GitHubConnection.Connected("octo"), signedIn.Model.Connection);
        Assert.Equal(502, signedIn.Model.AccountId);
        using var signedOut = new Setup(signedIn: false);
        Assert.Equal(GitHubConnectionKind.SignedOut, signedOut.Model.Connection.Kind);
        Assert.Null(signedOut.Model.Connection.Words);
    }

    [Fact]
    public async Task ALookBringsIssuesInAsCards()
    {
        using var setup = new Setup();
        setup.Rig.Transport.Afterwards(GitHub);
        var changes = 0;
        setup.Model.Changed += () => changes++;
        await setup.Model.LookAsync(force: true);

        Assert.Null(setup.Model.LookProblem);
        Assert.Equal(setup.Rig.Clock.Now, setup.Model.LastLooked);
        Assert.False(setup.Model.IsLooking);
        Assert.True(changes >= 2, "the views are told when a look begins and when it ends");
        var repo = Assert.Single(setup.Library.Store.GithubRepos());
        Assert.Equal(("fernhill", "almanac", true), (repo.Owner, repo.Name, repo.Visible));
        var cards = setup.Library.Store.GithubCards();
        Assert.Equal([9L, 12L], cards.Select(card => card.Number).Order());
        Assert.All(cards, card => Assert.Equal("https://github.com/fernhill/almanac/issues/" + card.Number, card.Url));
        // A card is a task of the board, with the issue's title and labels.
        var board = setup.Library.Store.GithubBoard()!;
        var tasks = setup.Library.Store.ListTasks(board.Id);
        Assert.Contains(tasks, task => task.Title == "Crash when a tab is dragged out" && task.Labels.SequenceEqual(["bug"]));
        // Every request went to GitHub's API, as the person.
        Assert.All(setup.Rig.Transport.Sent, sent => Assert.Equal("api.github.com", sent.Address.Host));
        Assert.All(setup.Rig.Transport.Sent, sent => Assert.Equal("GET", sent.Method));
    }

    [Fact]
    public async Task ASecondLookWithinAMinuteIsNotMadeUnlessItIsAskedFor()
    {
        using var setup = new Setup();
        setup.Rig.Transport.Afterwards(GitHub);
        await setup.Model.LookAsync(force: true);
        var asked = setup.Rig.Transport.Sent.Count;
        await setup.Model.LookAsync();
        Assert.Equal(asked, setup.Rig.Transport.Sent.Count);
        setup.Rig.Clock.Advance(TimeSpan.FromSeconds(61));
        await setup.Model.LookAsync();
        Assert.True(setup.Rig.Transport.Sent.Count > asked);
    }

    [Fact]
    public async Task WithNoBoardOrNoSignInNothingIsAsked()
    {
        using var noBoard = new Setup(withBoard: false);
        noBoard.Rig.Transport.Afterwards(GitHub);
        await noBoard.Model.LookAsync(force: true);
        Assert.Empty(noBoard.Rig.Transport.Sent);
        using var signedOut = new Setup(signedIn: false);
        signedOut.Rig.Transport.Afterwards(GitHub);
        await signedOut.Model.LookAsync(force: true);
        Assert.Empty(signedOut.Rig.Transport.Sent);
    }

    [Fact]
    public async Task ALookThatCannotReachGitHubSaysSoInOneQuietLine()
    {
        using var setup = new Setup();
        setup.Rig.Transport.ThenFail();
        await setup.Model.LookAsync(force: true);
        Assert.StartsWith("Could not reach GitHub at ", setup.Model.LookProblem);
        Assert.Null(setup.Model.LastLooked);
        // Still signed in, and nobody was shown a dialog.
        Assert.True(setup.Model.IsConnected);
        Assert.Empty(setup.Told);
    }

    [Fact]
    public async Task ASignInGitHubNoLongerHonoursEndsWithWordsAndKeepsTheCards()
    {
        using var setup = new Setup();
        setup.Rig.Transport.Afterwards(GitHub);
        await setup.Model.LookAsync(force: true);
        var cards = setup.Library.Store.GithubCards().Length;
        // 401, a renewal GitHub refuses.
        setup.Rig.Transport.Afterwards(call =>
            call.Address.Host == "github.com" ? new GitHubReply(200, """{"error":"bad_refresh_token"}""") : new GitHubReply(401, "{}"));
        await setup.Model.LookAsync(force: true);
        Assert.Equal(GitHubConnection.SignedOut("GitHub wants you to sign in again."), setup.Model.Connection);
        Assert.Null(setup.Rig.Tokens.Load());
        Assert.Equal(cards, setup.Library.Store.GithubCards().Length);
    }

    [Fact]
    public async Task ConnectingShowsACodeAndEndsSignedInAndLooking()
    {
        using var setup = new Setup(signedIn: false);
        var states = new List<GitHubConnectionKind>();
        setup.Model.Changed += () =>
        {
            if (states.Count == 0 || states[^1] != setup.Model.Connection.Kind) states.Add(setup.Model.Connection.Kind);
        };
        setup.Rig.Transport
            .Then(200, """{"device_code":"dev-1","user_code":"WDJB-MJHT","verification_uri":"https://github.com/login/device","expires_in":900,"interval":5}""")
            .Then(200, """{"error":"authorization_pending"}""")
            .Then(200, """{"access_token":"ghu_new","expires_in":28800,"refresh_token":"ghr_new","refresh_token_expires_in":15897600}""")
            .Afterwards(GitHub);
        await setup.Model.ConnectAsync();

        Assert.Equal(
            [GitHubConnectionKind.AskingForCode, GitHubConnectionKind.WaitingForCode, GitHubConnectionKind.Connected], states);
        Assert.Equal(GitHubConnection.Connected("octo"), setup.Model.Connection);
        Assert.Equal(("ghu_new", "octo", 502L), (setup.Rig.Tokens.Load()!.AccessToken, setup.Rig.Tokens.Load()!.Login, setup.Rig.Tokens.Load()!.AccountId));
        Assert.False(setup.Model.IsSigningIn);
        // Signed in, it looked at once.
        Assert.Equal(2, setup.Library.Store.GithubCards().Length);
    }

    [Fact]
    public async Task ASignInTheGitHubPageRefusesSaysSoAndCanBeStartedAgain()
    {
        using var setup = new Setup(signedIn: false);
        setup.Rig.Transport
            .Then(200, """{"device_code":"dev-1","user_code":"WDJB-MJHT","expires_in":900,"interval":5}""")
            .Then(200, """{"error":"access_denied"}""");
        await setup.Model.ConnectAsync();
        Assert.Equal(GitHubConnection.SignedOut("The sign-in was cancelled on GitHub."), setup.Model.Connection);
        Assert.Null(setup.Rig.Tokens.Load());
        Assert.False(setup.Model.IsSigningIn);
    }

    [Fact]
    public void TheCodeGoesToTheClipboardAndGitHubsPageOpens()
    {
        using var setup = new Setup(signedIn: false);
        var copied = new List<string>();
        var opened = new List<Uri>();
        setup.Model.Copy = copied.Add;
        setup.Model.Open = opened.Add;
        // Nothing to copy until a code is showing.
        setup.Model.CopyCodeAndOpenGitHub();
        Assert.Empty(copied);
        setup.Model.ChooseRepositories();
        Assert.Equal("https://github.com/apps/heracles-notes/installations/new", Assert.Single(opened).AbsoluteUri);
    }

    [Fact]
    public async Task SigningOutForgetsTheSignInAndKeepsTheCards()
    {
        using var setup = new Setup();
        setup.Rig.Transport.Afterwards(GitHub);
        await setup.Model.LookAsync(force: true);
        setup.Model.SignOut();
        Assert.Equal(GitHubConnection.SignedOut(), setup.Model.Connection);
        Assert.Null(setup.Rig.Tokens.Load());
        Assert.Equal(2, setup.Library.Store.GithubCards().Length);
    }

    [Fact]
    public async Task AChangeWithNoConnectionIsRefusedInWordsAndNothingIsSent()
    {
        using var setup = new Setup();
        setup.Rig.Transport.Afterwards(GitHub);
        await setup.Model.LookAsync(force: true);
        var card = setup.Library.Store.GithubCards().First(tie => tie.Number == 12);
        setup.Model.SignOut();
        var asked = setup.Rig.Transport.Sent.Count;

        Assert.False(await setup.Model.SetTitleAsync(card.TaskId, "A better title"));
        Assert.False(await setup.Model.AddCommentAsync(card.TaskId, "Seen on Windows too."));
        Assert.Equal(asked, setup.Rig.Transport.Sent.Count);
        Assert.Equal(2, setup.Told.Count);
        Assert.All(setup.Told, said => Assert.Contains("not connected to GitHub", said));
        // A draft is the person's own, kept with or without a connection.
        setup.Model.SetDraft(card.TaskId, "Steps: 1. Open two tabs.");
        Assert.Equal("Steps: 1. Open two tabs.", setup.Library.Store.GithubCard(card.TaskId)!.Draft);
        Assert.Equal(asked, setup.Rig.Transport.Sent.Count);
    }

    [Fact]
    public async Task ATitleGoesToGitHubAndIsRecordedFromItsAnswer()
    {
        using var setup = new Setup();
        setup.Rig.Transport.Afterwards(GitHub);
        await setup.Model.LookAsync(force: true);
        var card = setup.Library.Store.GithubCards().First(tie => tie.Number == 12);
        var board = setup.Library.Store.GithubBoard()!;
        setup.Rig.Transport.Afterwards(call =>
            call.Method == "PATCH" ? new GitHubReply(200, Issue(9001, 12, "Crash when a tab is dragged")) : GitHub(call));

        Assert.True(await setup.Model.SetTitleAsync(card.TaskId, "Crash when a tab is dragged"));
        var sent = setup.Rig.Transport.Sent[^1];
        Assert.Equal(("PATCH", "/repos/fernhill/almanac/issues/12"), (sent.Method, sent.Address.AbsolutePath));
        Assert.Contains("Crash when a tab is dragged", sent.Body);
        Assert.Equal("Crash when a tab is dragged", setup.Library.Store.ListTasks(board.Id).First(task => task.Id == card.TaskId).Title);
        Assert.Empty(setup.Told);
        Assert.Equal(0, setup.Model.Busy);
    }

    [Fact]
    public void AListOfInstallationsThatCannotBeReadIsAFailureNotAnEmptyList()
    {
        Assert.Equal([9L, 12L], GitHubModel.Installations("""{"installations":[{"id":9},{"id":12}]}"""));
        Assert.Empty(GitHubModel.Installations("""{"installations":[]}"""));
        Assert.Throws<GitHubException>(() => GitHubModel.Installations("[]"));
        Assert.Throws<GitHubException>(() => GitHubModel.Installations("not json"));
        Assert.Throws<GitHubException>(() => GitHubModel.Installations("""{"installations":[{"name":"x"}]}"""));
    }
}

/// <summary>
/// A test that keeps something in Windows' own credentials. It is skipped
/// unless <c>HERACLES_TEST_CREDENTIALS</c> is 1, because it writes an item
/// for the current account (and removes it), which no other test does.
/// </summary>
public sealed class CredentialFactAttribute : FactAttribute
{
    public const string Variable = "HERACLES_TEST_CREDENTIALS";

    public CredentialFactAttribute()
    {
        if (Environment.GetEnvironmentVariable(Variable) != "1")
        {
            Skip = $"Set {Variable}=1 to keep a made-up sign-in in Windows' credentials and remove it.";
        }
    }
}

/// <summary>
/// Windows' real store of credentials, under a name of the test's own that
/// is new each time. What is kept is made up, and is removed at the end.
/// </summary>
public sealed class CredentialTokenStoreTests
{
    [CredentialFact]
    public void ASignInIsKeptReadBackReplacedAndRemoved()
    {
        var name = "com.heracles.notes.native.github.test." + Guid.NewGuid().ToString("N");
        var store = new CredentialTokenStore(name);
        try
        {
            Assert.Null(store.Load());

            // The sizes GitHub's are: forty characters, eighty, two times and a name.
            var tokens = new GitHubTokens(
                "ghu_" + new string('a', 36), DateTimeOffset.FromUnixTimeSeconds(1_800_000_000),
                "ghr_" + new string('b', 76), DateTimeOffset.FromUnixTimeSeconds(1_815_000_000), "jdoe", 12345);
            store.Save(tokens);
            Assert.Equal(tokens, store.Load());

            // A renewed sign-in takes the place of the one before, and another
            // reader of the same name (the next start of the app) finds it.
            var renewed = tokens with { AccessToken = "ghu_" + new string('c', 36) };
            store.Save(renewed);
            Assert.Equal(renewed, new CredentialTokenStore(name).Load());

            store.Clear();
            Assert.Null(store.Load());
            // Nothing to remove is not a failure: signing out twice is allowed.
            store.Clear();
        }
        finally
        {
            store.Clear();
        }
    }
}
