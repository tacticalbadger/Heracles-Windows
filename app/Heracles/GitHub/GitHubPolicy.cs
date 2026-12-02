using System.Text.Json;

namespace Heracles.GitHub;

/// <summary>
/// The app Heracles is registered as on GitHub. Both values are public:
/// they are in the repository and in every copy of the app. It is the same
/// registered app the Mac's Heracles signs in as.
/// </summary>
/// <param name="ClientId">What a sign-in is asked for with. Not a secret.</param>
/// <param name="Slug">The app's name in GitHub's addresses, as in <c>https://github.com/apps/&lt;slug&gt;</c>.</param>
internal sealed record GitHubApp(string ClientId, string Slug)
{
    /// <summary>The file beside the program that names the app. Only the package step writes it.</summary>
    public const string FileName = "Heracles.github.json";

    /// <summary>Where a person chooses which repositories Heracles may see.</summary>
    public Uri InstallationsPage =>
        Uri.TryCreate($"https://github.com/apps/{Uri.EscapeDataString(Slug)}/installations/new", UriKind.Absolute, out var page)
            ? page
            : GitHubSignIn.DevicePage;

    /// <summary>
    /// What the file beside the program says, or null when it is not there
    /// or does not name both. A build made any other way than by the
    /// package step has no such file, and so nothing to sign in as.
    /// </summary>
    public static GitHubApp? Load(string appFolder)
    {
        try
        {
            using var document = JsonDocument.Parse(File.ReadAllText(Path.Combine(appFolder, FileName)));
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return null;
            string Setting(string name) =>
                root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? (value.GetString() ?? "").Trim() : "";
            var app = new GitHubApp(Setting("clientId"), Setting("slug"));
            return app.ClientId.Length > 0 && app.Slug.Length > 0 ? app : null;
        }
        catch (IOException) { return null; }
        catch (UnauthorizedAccessException) { return null; }
        catch (JsonException) { return null; }
    }
}

/// <summary>
/// Whether this run may talk to GitHub at all, and where it keeps its
/// sign-in. Decided once, in one place, the way updates and reminders are.
/// </summary>
/// <param name="App">The registered app, when the run may connect.</param>
/// <param name="CredentialName">The item in Windows' credentials the sign-in is kept as.</param>
/// <param name="WhyOff">For a run that may not: why, in words for the person.</param>
internal sealed record GitHubPolicy(GitHubApp? App, string CredentialName, string? WhyOff)
{
    /// <summary>The item the everyday app keeps its sign-in as, and only it.</summary>
    public const string EverydayCredential = "com.heracles.notes.native.github";

    /// <summary>The item a trial run uses when it has been told to connect.</summary>
    public const string TrialCredential = "com.heracles.notes.native.github.trial";

    public bool IsOn => App is not null;

    public static GitHubPolicy Off(string why) => new(null, "", why);

    public static GitHubPolicy On(GitHubApp app, string credentialName) => new(app, credentialName, null);

    /// <param name="environment">Reads a variable of the environment; null when it is not set.</param>
    /// <param name="app">What the file beside the program names, if there is one.</param>
    public static GitHubPolicy Decide(Func<string, string?> environment, GitHubApp? app)
    {
        // A copy made without the settings has nothing to sign in as.
        if (app is null)
        {
            return Off(
                "This copy of Heracles was built without the settings for connecting to GitHub. A released copy has them.");
        }
        // A run on a library named in the environment is a trial. It
        // connects only when it is told to, and then with an item of its
        // own, never the everyday app's.
        if (environment("HERACLES_DATA_DIR") is { Length: > 0 })
        {
            return environment("HERACLES_GITHUB") == "trial"
                ? On(app, TrialCredential)
                : Off("A run on a library named in HERACLES_DATA_DIR does not connect to GitHub unless HERACLES_GITHUB=trial is set as well.");
        }
        return On(app, EverydayCredential);
    }
}
