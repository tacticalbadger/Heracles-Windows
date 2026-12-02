using System.ComponentModel;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;

namespace Heracles.GitHub;

/// <summary>What went wrong with GitHub, of the kinds the app does something about.</summary>
internal enum GitHubFault
{
    /// <summary>Nobody is signed in.</summary>
    NotSignedIn,

    /// <summary>GitHub no longer honours the sign-in, and will not renew it.</summary>
    SignInExpired,

    /// <summary>GitHub has asked for no more requests until a time.</summary>
    Wait,

    /// <summary>GitHub could not be reached, or did not answer. Whether the request arrived is not known.</summary>
    Unreachable,

    /// <summary>The request would have gone somewhere other than GitHub.</summary>
    NotGitHub,
}

internal sealed class GitHubException : Exception
{
    public GitHubFault Fault { get; }

    /// <summary>For <see cref="GitHubFault.Wait"/>: when GitHub may be asked again.</summary>
    public DateTimeOffset? Until { get; }

    private GitHubException(GitHubFault fault, string message, DateTimeOffset? until = null) : base(message)
    {
        Fault = fault;
        Until = until;
    }

    public static GitHubException NotSignedIn() => new(GitHubFault.NotSignedIn, "Nobody is signed in to GitHub.");

    public static GitHubException SignInExpired() => new(GitHubFault.SignInExpired, "GitHub wants you to sign in again.");

    public static GitHubException Wait(DateTimeOffset until) => new(GitHubFault.Wait, "GitHub has asked Heracles to wait.", until);

    public static GitHubException Unreachable(string why) => new(GitHubFault.Unreachable, why);

    public static GitHubException NotGitHub() => new(GitHubFault.NotGitHub, "That request would not have gone to GitHub.");
}

/// <summary>A request as it goes out.</summary>
/// <param name="Body">The body, with its content type, for a request that carries one.</param>
internal sealed record GitHubCall(
    Uri Address, string Method, IReadOnlyList<(string Name, string Value)> Headers, string? Body = null, string? ContentType = null);

/// <summary>An answer as it comes back.</summary>
internal sealed record GitHubReply(int Status, IReadOnlyDictionary<string, string> Headers, string Body)
{
    public GitHubReply(int status, string body, params (string Name, string Value)[] headers)
        : this(status, headers.ToDictionary(header => header.Name, header => header.Value, StringComparer.OrdinalIgnoreCase), body)
    {
    }

    /// <summary>A header by its name, however it is cased. Null when the answer has none.</summary>
    public string? Header(string name) =>
        Headers.FirstOrDefault(header => string.Equals(header.Key, name, StringComparison.OrdinalIgnoreCase)).Value;
}

/// <summary>
/// The network, as the GitHub code sees it: a request goes out and an answer
/// comes back. The app's is <see cref="HttpGitHubTransport"/>. Tests use one
/// that is not the network.
/// </summary>
internal interface IGitHubTransport
{
    Task<GitHubReply> SendAsync(GitHubCall call, CancellationToken cancel);
}

/// <summary>
/// The network, for real: set up so that nothing GitHub sends is kept on
/// disk and the sign-in goes to GitHub and nowhere else.
/// </summary>
internal sealed class HttpGitHubTransport : IGitHubTransport, IDisposable
{
    /// <summary>The only two hosts Heracles talks to for GitHub.</summary>
    private static readonly string[] Hosts = ["api.github.com", "github.com"];

    private const int MostRedirects = 5;

    // No cookies, and no redirect followed by the system: each is looked at here.
    private readonly HttpClient http = new(new SocketsHttpHandler { AllowAutoRedirect = false, UseCookies = false })
    {
        Timeout = TimeSpan.FromSeconds(30),
    };

    /// <summary>Whether an address is one of GitHub's two, over HTTPS, with nobody's name in it and no port of its own.</summary>
    public static bool IsGitHubs(Uri address) =>
        address.IsAbsoluteUri && address.Scheme == Uri.UriSchemeHttps && Hosts.Contains(address.Host, StringComparer.OrdinalIgnoreCase)
        && address.UserInfo.Length == 0 && address.IsDefaultPort;

    public async Task<GitHubReply> SendAsync(GitHubCall call, CancellationToken cancel)
    {
        if (!IsGitHubs(call.Address)) throw GitHubException.NotGitHub();
        var address = call.Address;
        for (var hop = 0; ; hop++)
        {
            using var request = new HttpRequestMessage(new HttpMethod(call.Method), address);
            foreach (var (name, value) in call.Headers) request.Headers.TryAddWithoutValidation(name, value);
            if (call.Body is not null) request.Content = new StringContent(call.Body, Encoding.UTF8, call.ContentType ?? "application/json");
            using var response = await http.SendAsync(request, cancel);
            // A redirect is followed only for a question, and only to the
            // same host. A change that is redirected would arrive as a
            // question, with nothing changed, so its redirect is handed
            // back as the answer. And the sign-in is never carried to
            // another host.
            if ((int)response.StatusCode is >= 300 and < 400 && call.Method == "GET" && hop < MostRedirects
                && response.Headers.Location is { } to)
            {
                var next = to.IsAbsoluteUri ? to : new Uri(address, to);
                if (IsGitHubs(next) && string.Equals(next.Host, address.Host, StringComparison.OrdinalIgnoreCase))
                {
                    address = next;
                    continue;
                }
            }
            var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var header in response.Headers.Concat(response.Content.Headers)) headers[header.Key] = string.Join(", ", header.Value);
            return new GitHubReply((int)response.StatusCode, headers, await response.Content.ReadAsStringAsync(cancel));
        }
    }

    public void Dispose() => http.Dispose();
}

/// <summary>A sign-in: what GitHub issued, and for whom.</summary>
/// <param name="AccessExpires">When the token stops working. Null for one that does not expire.</param>
/// <param name="Login">Who it is for, as GitHub names them.</param>
/// <param name="AccountId">GitHub's id for them.</param>
internal sealed record GitHubTokens(
    string AccessToken, DateTimeOffset? AccessExpires = null, string? RefreshToken = null, DateTimeOffset? RefreshExpires = null,
    string Login = "", long AccountId = 0);

/// <summary>Where the sign-in is kept. The app's is Windows' own store of credentials.</summary>
internal interface IGitHubTokenStore
{
    GitHubTokens? Load();

    void Save(GitHubTokens tokens);

    void Clear();
}

/// <summary>
/// The sign-in in Windows' credentials (Credential Manager shows it under
/// "Windows Credentials"): one item, found by its name. The everyday app's
/// item and a trial run's have different names. Windows keeps it for this
/// account only, and encrypts it with the account's own key.
/// </summary>
internal sealed class CredentialTokenStore(string name) : IGitHubTokenStore
{
    private const int Generic = 1;
    private const int PersistLocalMachine = 2;
    private const int NotFound = 1168;

    public GitHubTokens? Load()
    {
        if (!CredRead(name, Generic, 0, out var pointer))
        {
            var error = Marshal.GetLastWin32Error();
            if (error == NotFound) return null;
            throw Failure(error);
        }
        try
        {
            var credential = Marshal.PtrToStructure<Credential>(pointer);
            if (credential.CredentialBlob == IntPtr.Zero || credential.CredentialBlobSize == 0) return null;
            var blob = new byte[credential.CredentialBlobSize];
            Marshal.Copy(credential.CredentialBlob, blob, 0, blob.Length);
            // One that cannot be read is as good as none: the person signs in again.
            try { return JsonSerializer.Deserialize<GitHubTokens>(blob); }
            catch (JsonException) { return null; }
        }
        finally { CredFree(pointer); }
    }

    public void Save(GitHubTokens tokens)
    {
        var blob = JsonSerializer.SerializeToUtf8Bytes(tokens);
        var held = Marshal.AllocHGlobal(blob.Length);
        try
        {
            Marshal.Copy(blob, 0, held, blob.Length);
            var credential = new Credential
            {
                Type = Generic,
                TargetName = name,
                Comment = "Heracles: GitHub sign-in",
                CredentialBlobSize = blob.Length,
                CredentialBlob = held,
                Persist = PersistLocalMachine,
                UserName = tokens.Login.Length > 0 ? tokens.Login : "GitHub",
            };
            if (!CredWrite(ref credential, 0)) throw Failure(Marshal.GetLastWin32Error());
        }
        finally { Marshal.FreeHGlobal(held); }
    }

    public void Clear()
    {
        if (CredDelete(name, Generic, 0)) return;
        var error = Marshal.GetLastWin32Error();
        if (error != NotFound) throw Failure(error);
    }

    private static IOException Failure(int error) =>
        new("Windows would not keep the GitHub sign-in: " + new Win32Exception(error).Message);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct Credential
    {
        public int Flags;
        public int Type;
        public string TargetName;
        public string? Comment;
        public System.Runtime.InteropServices.ComTypes.FILETIME LastWritten;
        public int CredentialBlobSize;
        public IntPtr CredentialBlob;
        public int Persist;
        public int AttributeCount;
        public IntPtr Attributes;
        public string? TargetAlias;
        public string? UserName;
    }

    [DllImport("advapi32.dll", EntryPoint = "CredReadW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CredRead(string target, int type, int flags, out IntPtr credential);

    [DllImport("advapi32.dll", EntryPoint = "CredWriteW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CredWrite(ref Credential credential, int flags);

    [DllImport("advapi32.dll", EntryPoint = "CredDeleteW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CredDelete(string target, int type, int flags);

    [DllImport("advapi32.dll")]
    private static extern void CredFree(IntPtr credential);
}
