using Microsoft.Win32;

namespace Heracles.LibraryFolder;

/// <summary>
/// The <see cref="Device"/> of this PC, as the core is told it. The
/// hardware id is handed to the core, which hashes it: it is written
/// nowhere else and never logged.
/// </summary>
internal static class ThisPC
{
    /// <summary>What a PC with no name of its own is called.</summary>
    public const string Unnamed = "This PC";

    /// <summary>
    /// HERACLES_DEVICE ("hardware|name") in a trial, a run with
    /// HERACLES_DATA_DIR set; else the id Windows gave this PC when it was
    /// set up, and the PC's name ("This PC" if it has none). It can wait on
    /// the registry: never called on the thread that draws.
    /// </summary>
    public static Device Device(Func<string, string?> environment)
    {
        // Two trial runs on one machine are two PCs only if they say so.
        // An ordinary run is always this PC.
        if (LibraryFolderPolicy.IsTrial(environment) && environment(LibraryFolderPolicy.DeviceVariable) is { Length: > 0 } given)
        {
            var parts = given.Split('|', 2);
            var said = parts.Length > 1 ? parts[1] : "";
            return new Device(parts[0], said.Length == 0 ? Unnamed : said);
        }
        var name = Name();
        return new Device(MachineId() ?? "", name.Length == 0 ? Unnamed : name);
    }

    /// <summary>
    /// The name the person gave the PC, as Settings shows it under "Device
    /// name", with the capitals it was typed with. Asked of this PC alone:
    /// nothing goes to the network.
    /// </summary>
    private static string Name()
    {
        try
        {
            var name = System.Net.Dns.GetHostName();
            if (!string.IsNullOrWhiteSpace(name)) return name.Trim();
        }
        catch (System.Net.Sockets.SocketException) { }
        return Environment.MachineName.Trim();
    }

    /// <summary>
    /// The id Windows made for this PC when it was installed, which every
    /// program may read. It stays the same for as long as it is the same
    /// installation of Windows on the same PC: a library carried to another
    /// PC, or kept across a new installation, finds another, and its
    /// working copy takes a fresh id, which loses nothing.
    /// </summary>
    private static string? MachineId()
    {
        try
        {
            using var machine = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
            using var key = machine.OpenSubKey(@"SOFTWARE\Microsoft\Cryptography");
            return key?.GetValue("MachineGuid") as string;
        }
        catch (Exception error) when (error is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
            return null;
        }
    }
}
