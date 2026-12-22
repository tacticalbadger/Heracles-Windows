namespace Heracles.LibraryFolder;

/// <summary>
/// What to do with a folder that was chosen, by the table in the design's
/// "Choosing". The answer names the folder to use, which is the
/// <c>Heracles</c> folder inside the chosen one when that holds other
/// things.
/// </summary>
internal abstract record FolderChoice
{
    private FolderChoice()
    {
    }

    /// <summary>Empty or new: this PC's library goes in.</summary>
    public sealed record Write(string Folder) : FolderChoice;

    /// <summary>Holds this same library.</summary>
    public sealed record Join(string Folder) : FolderChoice;

    /// <summary>Holds another, and this PC's was never used.</summary>
    public sealed record TakeTheirs(string Folder) : FolderChoice;

    /// <summary>Holds another that was never used, and this PC has notes.</summary>
    public sealed record WriteOver(string Folder) : FolderChoice;

    /// <summary>Holds another, and both have notes.</summary>
    public sealed record Ask(string Folder) : FolderChoice;

    public sealed record NeedsAnEmptyFolder : FolderChoice;

    /// <summary>
    /// The folder could not be looked at, or a step before using it failed.
    /// Nothing was kept or written. <see cref="Decide"/> never gives it:
    /// only choosing does.
    /// </summary>
    public sealed record CannotBeReached(string Folder) : FolderChoice;

    /// <summary>The folder made inside one that holds other things.</summary>
    public const string InnerName = "Heracles";

    /// <param name="folder">The folder that was chosen.</param>
    /// <param name="look">A look at <paramref name="folder"/>.</param>
    /// <param name="inner">A look at its <c>Heracles</c> subfolder if there is one, null if there is none.</param>
    public static FolderChoice Decide(
        string folder, Look look, Look? inner, string? libraryId, IReadOnlyList<string> formerIds, bool neverUsed)
    {
        var mine = new Mine(libraryId, formerIds, neverUsed);
        if (Judge(folder, look, mine) is { } choice) return choice;
        // The folder holds other things and no library. A Heracles folder
        // is used inside it: made if it is not there, judged by the same
        // table if it is.
        var innerFolder = Path.Combine(folder, InnerName);
        if (inner is null) return new Write(innerFolder);
        return Judge(innerFolder, inner, mine) ?? new NeedsAnEmptyFolder();
    }

    /// <summary>What this PC holds.</summary>
    private sealed record Mine(string? LibraryId, IReadOnlyList<string> FormerIds, bool NeverUsed)
    {
        /// <summary>True if a library of that id is this one, now or before.</summary>
        public bool IsThis(string id) => id == LibraryId || FormerIds.Contains(id);
    }

    /// <summary>The table for one folder, or null if it holds other things and no library.</summary>
    private static FolderChoice? Judge(string folder, Look look, Mine mine)
    {
        if (look.Mark is null && look.File is null) return look.Others ? null : new Write(folder);
        // A file that is newer than this build, or that cannot be read yet,
        // is still a library: the folder is used, and the round shows the
        // state.
        if (look.File is not { State: LibraryFileState.Good, LibraryId: { } theirs } file) return new Join(folder);
        if (mine.IsThis(theirs)) return new Join(folder);
        if (mine.NeverUsed) return new TakeTheirs(folder);
        if (file.NeverUsed) return new WriteOver(folder);
        return new Ask(folder);
    }
}
