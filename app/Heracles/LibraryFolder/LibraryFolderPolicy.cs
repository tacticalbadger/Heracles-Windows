namespace Heracles.LibraryFolder;

/// <summary>
/// Whether this run keeps its library in a folder, and which. Decided in
/// one place, the way updates, reminders and GitHub are.
/// </summary>
internal static class LibraryFolderPolicy
{
    /// <summary>The one folder a trial run may use.</summary>
    public const string FolderVariable = "HERACLES_LIBRARY_FOLDER";

    /// <summary>Who a trial run says it is, as "hardware|name": two trial runs on one PC are two PCs only if they say so.</summary>
    public const string DeviceVariable = "HERACLES_DEVICE";

    /// <summary>True for a run on a library named in the environment: a trial, or a test.</summary>
    public static bool IsTrial(Func<string, string?> environment) =>
        environment(AppPaths.DataDirectoryVariable) is { Length: > 0 };

    /// <summary>
    /// The folder this run uses, or null. With HERACLES_DATA_DIR set, only
    /// what HERACLES_LIBRARY_FOLDER names.
    /// </summary>
    /// <param name="environment">Reads a variable of the environment; null when it is not set.</param>
    /// <param name="chosen">The folder the person chose, as the setting keeps it.</param>
    public static string? Folder(Func<string, string?> environment, string? chosen)
    {
        // A run against a library named in the environment is a trial or a
        // test. The folder in the setting belongs to the real library, so
        // such a run uses only the folder it is given.
        if (IsTrial(environment)) return environment(FolderVariable) is { Length: > 0 } named ? named : null;
        return chosen;
    }
}
