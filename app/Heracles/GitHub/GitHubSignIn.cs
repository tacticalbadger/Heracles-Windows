using System.Text.Json;

namespace Heracles.GitHub;

/// <summary>A code to type at GitHub, and what GitHub said about waiting for it.</summary>
/// <param name="Device">Heracles' own half: what it asks GitHub with while it waits.</param>
/// <param name="User">The person's half: what they type.</param>
/// <param name="Page">GitHub's page for typing it.</param>
/// <param name="Interval">The least time GitHub allows between two askings.</param>
internal sealed record DeviceCode(string Device, string User, Uri Page, DateTimeOffset Expires, TimeSpan Interval);

/// <summary>How waiting for a code to be typed ended.</summary>
internal enum SignInEndKind
{
    SignedIn,

    /// <summary>The person said no on GitHub.</summary>
    Denied,

    /// <summary>The code ran out before it was used.</summary>
    Expired,

    Failed,
}

internal sealed record SignInEnd(SignInEndKind Kind, GitHubTokens? Tokens = null, string? Why = null);

/// <summary>
/// Signing in with a code typed at github.com (GitHub calls it the device
/// flow). It needs the app's Client ID and no secret.
/// </summary>
/// <param name="Now">The time, so that a test can say what it is.</param>
/// <param name="Sleep">A wait, so that a test need not.</param>
internal sealed record GitHubSignIn(
    string ClientId, IGitHubTransport Transport, Func<DateTimeOffset> Now, Func<TimeSpan, CancellationToken, Task> Sleep)
{
    public static readonly Uri DevicePage = new("https://github.com/login/device");

    private const string CodeAddress = "https://github.com/login/device/code";
    private const string TokenAddress = "https://github.com/login/oauth/access_token";
    private const string DeviceGrant = "urn:ietf:params:oauth:grant-type:device_code";

    /// <summary>The sign-in the app uses: the real clock and real waits.</summary>
    public static GitHubSignIn For(string clientId, IGitHubTransport transport) =>
        new(clientId, transport, () => DateTimeOffset.UtcNow, (time, cancel) => Task.Delay(time, cancel));

    /// <summary>Ask GitHub for a code.</summary>
    public async Task<DeviceCode> RequestCodeAsync(CancellationToken cancel)
    {
        var reply = await Reach(() => Post(CodeAddress, [("client_id", ClientId)], cancel));
        if (Read(reply.Body) is not { } answer) throw GitHubException.Unreachable("GitHub's answer could not be read.");
        if (Text(answer, "device_code") is not { } device || Text(answer, "user_code") is not { } user)
        {
            throw GitHubException.Unreachable(Text(answer, "error_description") ?? Text(answer, "error") ?? "GitHub gave no code.");
        }
        // The page is opened in the person's browser, so it is taken from
        // GitHub's answer only if it is GitHub's.
        var page = Uri.TryCreate(Text(answer, "verification_uri"), UriKind.Absolute, out var given)
            && given.Scheme == Uri.UriSchemeHttps && given.Host == "github.com"
            ? given
            : DevicePage;
        return new DeviceCode(
            device, user, page, Now() + TimeSpan.FromSeconds(Number(answer, "expires_in") ?? 900),
            TimeSpan.FromSeconds(Number(answer, "interval") ?? 5));
    }

    /// <summary>
    /// Ask GitHub, no faster than it allows, whether the code has been
    /// typed, until it has, the person says no, or the code runs out.
    /// Throws only when the waiting is cancelled.
    /// </summary>
    public async Task<SignInEnd> WaitForApprovalAsync(DeviceCode code, CancellationToken cancel)
    {
        var interval = code.Interval;
        while (true)
        {
            await Sleep(interval, cancel);
            cancel.ThrowIfCancellationRequested();
            if (Now() >= code.Expires) return new SignInEnd(SignInEndKind.Expired);
            // An asking that gets no answer, or one that cannot be read, is
            // a blip. The next asking may fare better.
            JsonElement answer;
            try
            {
                var reply = await Post(
                    TokenAddress, [("client_id", ClientId), ("device_code", code.Device), ("grant_type", DeviceGrant)], cancel);
                if (Read(reply.Body) is not { } read) continue;
                answer = read;
            }
            catch (OperationCanceledException) when (cancel.IsCancellationRequested) { throw; }
            catch (Exception error) when (error is not (OutOfMemoryException or StackOverflowException)) { continue; }

            if (Tokens(answer) is { } tokens) return new SignInEnd(SignInEndKind.SignedIn, tokens);
            switch (Text(answer, "error"))
            {
                case "authorization_pending":
                    continue;
                case "slow_down":
                    // GitHub says how long to leave it now, or else five seconds more.
                    interval = Number(answer, "interval") is { } seconds ? TimeSpan.FromSeconds(seconds) : interval + TimeSpan.FromSeconds(5);
                    continue;
                case "expired_token":
                    return new SignInEnd(SignInEndKind.Expired);
                case "access_denied":
                    return new SignInEnd(SignInEndKind.Denied);
                default:
                    return new SignInEnd(
                        SignInEndKind.Failed, Why: Text(answer, "error_description") ?? Text(answer, "error") ?? "GitHub did not say why.");
            }
        }
    }

    /// <summary>Ask GitHub whose sign-in this is.</summary>
    public async Task<GitHubTokens> IdentifyAsync(GitHubTokens tokens, CancellationToken cancel)
    {
        var call = new GitHubCall(
            new Uri(GitHubClient.Api + "/user"), "GET", [("Authorization", "Bearer " + tokens.AccessToken), .. GitHubClient.Dress]);
        var reply = await Reach(() => Transport.SendAsync(call, cancel));
        if (reply.Status != 200 || Read(reply.Body) is not { } person || Text(person, "login") is not { } login
            || !person.TryGetProperty("id", out var id) || !id.TryGetInt64(out var accountId))
        {
            throw GitHubException.Unreachable("GitHub did not say whose sign-in this is.");
        }
        return tokens with { Login = login, AccountId = accountId };
    }

    /// <summary>
    /// Trade a sign-in that is running out for a new one. Throws "sign-in
    /// expired" if GitHub will not.
    ///
    /// A sign-in made with a typed code is renewed without the app's secret,
    /// which is why Heracles needs none.
    /// </summary>
    public async Task<GitHubTokens> RefreshAsync(GitHubTokens tokens, CancellationToken cancel)
    {
        if (tokens.RefreshToken is not { } refresh) throw GitHubException.SignInExpired();
        var reply = await Reach(
            () => Post(TokenAddress, [("client_id", ClientId), ("grant_type", "refresh_token"), ("refresh_token", refresh)], cancel));
        if (Read(reply.Body) is not { } answer) throw GitHubException.Unreachable("GitHub's answer could not be read.");
        // GitHub answered, and the answer is no: "bad_refresh_token", or
        // anything else it objects to.
        if (Tokens(answer) is not { } renewed) throw GitHubException.SignInExpired();
        return renewed with { Login = tokens.Login, AccountId = tokens.AccountId };
    }

    // The pieces

    private static JsonElement? Read(string body)
    {
        try
        {
            using var document = JsonDocument.Parse(body);
            return document.RootElement.ValueKind == JsonValueKind.Object ? document.RootElement.Clone() : null;
        }
        catch (JsonException) { return null; }
    }

    private static string? Text(JsonElement answer, string name) =>
        answer.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static double? Number(JsonElement answer, string name) =>
        answer.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetDouble(out var number)
            ? number
            : null;

    private GitHubTokens? Tokens(JsonElement answer)
    {
        if (Text(answer, "access_token") is not { Length: > 0 } access) return null;
        var at = Now();
        return new GitHubTokens(
            access, Number(answer, "expires_in") is { } lasts ? at + TimeSpan.FromSeconds(lasts) : null, Text(answer, "refresh_token"),
            Number(answer, "refresh_token_expires_in") is { } renews ? at + TimeSpan.FromSeconds(renews) : null);
    }

    /// <summary>A form, the way GitHub's sign-in pages take one.</summary>
    private Task<GitHubReply> Post(string address, (string Name, string Value)[] fields, CancellationToken cancel)
    {
        // Everything but letters, digits and four marks is escaped.
        var body = string.Join("&", fields.Select(field => Uri.EscapeDataString(field.Name) + "=" + Uri.EscapeDataString(field.Value)));
        var call = new GitHubCall(
            new Uri(address), "POST", [("Accept", "application/json"), ("User-Agent", GitHubClient.UserAgent)], body,
            "application/x-www-form-urlencoded");
        return Transport.SendAsync(call, cancel);
    }

    /// <summary>
    /// Run something that talks to GitHub. A failure to get through is told
    /// apart from everything else. Being cancelled stays being cancelled.
    /// </summary>
    private static async Task<T> Reach<T>(Func<Task<T>> work)
    {
        try { return await work(); }
        catch (GitHubException) { throw; }
        catch (OperationCanceledException) { throw; }
        catch (Exception error) when (error is not (OutOfMemoryException or StackOverflowException))
        {
            throw GitHubException.Unreachable(error.Message);
        }
    }
}
