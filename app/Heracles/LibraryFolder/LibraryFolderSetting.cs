using System.Text.Json;

namespace Heracles.LibraryFolder;

/// <summary>
/// The folder chosen for the library, kept in a small file of the app's
/// own. The choice belongs to this PC, not to the library, so the file is
/// beside the log and not in the library.
///
/// It is kept as a path. The Mac keeps a bookmark as well, which follows a
/// folder that is renamed or moved; Windows has none, so a folder that was
/// moved is one that cannot be reached, until it is chosen again where it
/// now is.
///
/// A round writes it off the thread that draws. It may be used from any
/// thread.
/// </summary>
internal sealed class LibraryFolderSetting(string path)
{
    public const string FileName = "library-folder.json";

    private static readonly JsonSerializerOptions Form = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase, WriteIndented = true };

    private readonly object gate = new();

    private sealed record Kept(string? Path);

    /// <summary>
    /// The folder, or null if none was chosen. A folder that cannot be
    /// found is still named: the round says it cannot be reached. A file
    /// that cannot be read is as if nothing had been chosen yet.
    /// </summary>
    public string? Folder
    {
        get
        {
            lock (gate)
            {
                try
                {
                    var kept = JsonSerializer.Deserialize<Kept>(File.ReadAllText(path), Form);
                    return kept?.Path is { Length: > 0 } folder ? folder : null;
                }
                catch (IOException) { return null; }
                catch (UnauthorizedAccessException) { return null; }
                catch (JsonException) { return null; }
            }
        }
        set
        {
            lock (gate)
            {
                try
                {
                    if (value is null)
                    {
                        File.Delete(path);
                        return;
                    }
                    if (Path.GetDirectoryName(path) is { Length: > 0 } folder) Directory.CreateDirectory(folder);
                    File.WriteAllText(path, JsonSerializer.Serialize(new Kept(value), Form));
                }
                // The choice still holds for this run: only the next start
                // does not know of it, and the log says why.
                catch (IOException error) { Log.Error("folder: the choice could not be kept", error); }
                catch (UnauthorizedAccessException error) { Log.Error("folder: the choice could not be kept", error); }
            }
        }
    }
}
