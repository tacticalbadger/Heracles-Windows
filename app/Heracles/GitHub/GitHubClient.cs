using System.Globalization;

namespace Heracles.GitHub;

/// <summary>
/// Talks to GitHub's API for the signed-in person.
///
/// It sends the requests the core builds and brings back the answers, and
/// decides nothing about issues. What it does look after is the sign-in,
/// which it renews before it runs out, and the manners GitHub asks of a
/// client: one request at a time, a second between changes, waiting when
/// told to. It never sends a request twice on its own, except when GitHub
/// has said the sign-in was no good, which means the request was not
/// carried out.
/// </summary>
internal sealed class GitHubClient(GitHubSignIn signIn, IGitHubTokenStore tokens)
{
    public const string Api = "https://api.github.com";
    public const string ApiVersion = "2026-03-10";

    /// <summary>GitHub asks every client to say what it is.</summary>
    public static string UserAgent { get; } = "Heracles/" + (AppVersion.Current.Version is { Length: > 0 } version ? version : "dev");

    /// <summary>The headers every request to GitHub's API carries.</summary>
    public static IReadOnlyList<(string Name, string Value)> Dress { get; } =
    [
        ("Accept", "application/vnd.github+json"), ("X-GitHub-Api-Version", ApiVersion), ("User-Agent", UserAgent),
    ];

    /// <summary>A sign-in with less than this left is renewed before it is used.</summary>
    private static readonly TimeSpan RenewWithin = TimeSpan.FromMinutes(5);

    /// <summary>The least time between two changes.</summary>
    private static readonly TimeSpan BetweenChanges = TimeSpan.FromSeconds(1);

    /// <summary>The most pages of one listing that are followed.</summary>
    private const int MostPages = 50;

    // One request at a time: whoever asks waits for everything asked before.
    private readonly SemaphoreSlim turn = new(1, 1);
    private DateTimeOffset? lastChange;

    /// <summary>GitHub has asked for nothing more until then.</summary>
    private DateTimeOffset? waitUntil;

    /// <summary>
    /// Send a request the core built, and bring back GitHub's answer:
    /// whatever its status, unless the status is about the sign-in or about
    /// waiting, which are this client's business.
    /// </summary>
    public async Task<GithubAnswer> SendAsync(GithubRequest request, CancellationToken cancel)
    {
        await turn.WaitAsync(cancel);
        try
        {
            if (Address(request.Path) is not { } address) throw GitHubException.NotGitHub();
            var reply = await Exchange(address, request.Method, request.Body, request.IfNoneMatch, cancel);
            return new GithubAnswer((ushort)Math.Clamp(reply.Status, 0, ushort.MaxValue), reply.Header("ETag"), reply.Body);
        }
        finally { turn.Release(); }
    }

    /// <summary>
    /// Every page of a listing, by following GitHub's own link to the next.
    /// A page GitHub does not give is a failure, never an empty listing.
    /// </summary>
    public async Task<string[]> PagesAsync(string path, CancellationToken cancel)
    {
        await turn.WaitAsync(cancel);
        try
        {
            if (Address(path) is not { } address) throw GitHubException.NotGitHub();
            var bodies = new List<string>();
            while (bodies.Count < MostPages)
            {
                var reply = await Exchange(address, "GET", null, null, cancel);
                if (reply.Status != 200) throw GitHubException.Unreachable($"GitHub answered {reply.Status} to a listing.");
                bodies.Add(reply.Body);
                if (NextPage(reply.Header("Link")) is not { } next) break;
                address = next;
            }
            return [.. bodies];
        }
        finally { turn.Release(); }
    }

    // A request and its answer

    /// <summary>
    /// The address a path stands for at GitHub's API, or null if it would
    /// lead anywhere else.
    /// </summary>
    public static Uri? Address(string path)
    {
        if (!path.StartsWith('/') || path.StartsWith("//", StringComparison.Ordinal) || path.Contains("..", StringComparison.Ordinal)
            || path.Contains('@') || path.Contains((char)92))
        {
            return null;
        }
        return Uri.TryCreate(Api + path, UriKind.Absolute, out var address) && IsTheApi(address) ? address : null;
    }

    private static bool IsTheApi(Uri address) =>
        address.Scheme == Uri.UriSchemeHttps && address.Host == "api.github.com" && address.UserInfo.Length == 0 && address.IsDefaultPort;

    /// <summary>
    /// The address GitHub's <c>Link</c> header gives for the next page, if
    /// it gives one and it is GitHub's.
    /// </summary>
    public static Uri? NextPage(string? link)
    {
        foreach (var part in (link ?? "").Split(','))
        {
            var pieces = part.Split(';').Select(piece => piece.Trim()).ToArray();
            if (pieces.Length == 0 || !pieces.Contains("rel=\"next\"")) continue;
            var first = pieces[0];
            if (first.Length > 2 && first.StartsWith('<') && first.EndsWith('>')
                && Uri.TryCreate(first[1..^1], UriKind.Absolute, out var address) && IsTheApi(address))
            {
                return address;
            }
        }
        return null;
    }

    private async Task<GitHubReply> Exchange(Uri address, string method, string? body, string? tag, CancellationToken cancel)
    {
        if (waitUntil is { } until)
        {
            if (signIn.Now() < until) throw GitHubException.Wait(until);
            waitUntil = null;
        }
        var current = await UsableTokens(cancel);
        var isChange = method != "GET";
        if (isChange && lastChange is { } last)
        {
            var since = signIn.Now() - last;
            if (since < BetweenChanges) await signIn.Sleep(BetweenChanges - since, cancel);
        }
        var renewed = false;
        while (true)
        {
            List<(string Name, string Value)> headers = [.. Dress, ("Authorization", "Bearer " + current.AccessToken)];
            if (tag is not null) headers.Add(("If-None-Match", tag));
            var call = new GitHubCall(address, method, headers, body, body is null ? null : "application/json");
            if (isChange) lastChange = signIn.Now();
            GitHubReply reply;
            try { reply = await signIn.Transport.SendAsync(call, cancel); }
            catch (OperationCanceledException) when (cancel.IsCancellationRequested) { throw; }
            catch (GitHubException) { throw; }
            catch (Exception error) when (error is not (OutOfMemoryException or StackOverflowException))
            {
                // Whether it arrived is not known. It is not sent again.
                throw GitHubException.Unreachable(error.Message);
            }
            if (isChange) lastChange = signIn.Now();
            if (reply.Status == 401)
            {
                // The sign-in was no good, so the request was not carried
                // out, and can go again with a new one. Once.
                if (renewed)
                {
                    Quietly(tokens.Clear);
                    throw GitHubException.SignInExpired();
                }
                current = await Renew(current, cancel);
                renewed = true;
                continue;
            }
            if (ToldToWait(reply, signIn.Now()) is { } wait)
            {
                waitUntil = wait;
                throw GitHubException.Wait(wait);
            }
            return reply;
        }
    }

    // The sign-in

    private async Task<GitHubTokens> UsableTokens(CancellationToken cancel)
    {
        if (tokens.Load() is not { } held) throw GitHubException.NotSignedIn();
        if (held.AccessExpires is not { } expires || expires - signIn.Now() >= RenewWithin) return held;
        return await Renew(held, cancel);
    }

    /// <summary>
    /// Trade the sign-in for a new one, and keep the new one before it is
    /// used: the old one stops working the moment GitHub issues the new.
    /// </summary>
    private async Task<GitHubTokens> Renew(GitHubTokens held, CancellationToken cancel)
    {
        try
        {
            var renewed = await signIn.RefreshAsync(held, cancel);
            tokens.Save(renewed);
            return renewed;
        }
        catch (GitHubException error) when (error.Fault == GitHubFault.SignInExpired)
        {
            // GitHub will not renew it. It is of no more use.
            Quietly(tokens.Clear);
            throw;
        }
    }

    private static void Quietly(Action work)
    {
        try { work(); }
        catch (IOException) { }
    }

    // Waiting when told

    /// <summary>
    /// When GitHub has asked for no more requests until, if this answer asks
    /// that. A refusal for any other reason is an answer like any other, and
    /// is for the core to explain.
    /// </summary>
    public static DateTimeOffset? ToldToWait(GitHubReply reply, DateTimeOffset now)
    {
        if (reply.Status is not (429 or 403)) return null;
        if (Seconds(reply.Header("Retry-After")) is { } after) return now + TimeSpan.FromSeconds(after);
        if (reply.Header("X-RateLimit-Remaining") == "0" && Seconds(reply.Header("X-RateLimit-Reset")) is { } reset)
        {
            return DateTimeOffset.FromUnixTimeSeconds((long)reset);
        }
        var saysLimit = reply.Body.Contains("rate limit", StringComparison.OrdinalIgnoreCase);
        return reply.Status == 429 || saysLimit ? now + TimeSpan.FromSeconds(60) : null;
    }

    private static double? Seconds(string? text) =>
        double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var seconds) && seconds >= 0 && seconds < 1e11 ? seconds : null;
}
