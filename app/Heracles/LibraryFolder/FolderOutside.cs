using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace Heracles.LibraryFolder;

/// <summary>What a round needs from the PC, so a test can stand in for it.</summary>
/// <param name="Now">The clock.</param>
/// <param name="Trash">Moves a file to the Recycle Bin, or throws.</param>
internal sealed record FolderOutside(Func<DateTimeOffset> Now, Action<string> Trash)
{
    /// <summary>
    /// The PC itself: its clock and its Recycle Bin. Only the app uses it;
    /// a test always stands in for it.
    /// </summary>
    public static FolderOutside Real { get; } = new(() => DateTimeOffset.Now, FolderFiles.Recycle);
}

/// <summary>
/// The core's calls a round makes, so a test can stand in for one of them.
/// <see cref="Real"/> passes each straight through.
/// </summary>
internal sealed record FolderCore(
    Func<string, string, FileMark?, bool, Look> Look,
    Func<string, Device, JoinReport> Join,
    Func<string, Device, string> WriteFile,
    Func<string, string, string, FileMark?, FileMark?> Put,
    Func<string, CarryReport> Carry)
{
    public static FolderCore Real(Store store) => new(
        CoreApi.FolderLook,
        store.FolderJoin,
        store.FolderWriteFile,
        CoreApi.FolderPut,
        store.FolderCarry);
}

/// <summary>
/// What a round asks of Windows about the files in a folder: a file's
/// number on its disk, and the Recycle Bin.
/// </summary>
internal static class FolderFiles
{
    /// <summary>The folder's library file.</summary>
    public const string LibraryFile = "library.heracles";

    /// <summary>
    /// A folder's path as it is compared and kept: whole, with no
    /// separator at its end.
    /// </summary>
    public static string Whole(string folder)
    {
        var full = Path.GetFullPath(folder);
        var root = Path.GetPathRoot(full) ?? "";
        return full.Length > root.Length ? Path.TrimEndingDirectorySeparator(full) : full;
    }

    /// <summary>
    /// True if both name the same folder, or neither names one. Windows
    /// takes no notice of capitals in a path.
    /// </summary>
    public static bool SamePlace(string? one, string? other)
    {
        if (one is null || other is null) return one is null && other is null;
        try { return string.Equals(Whole(one), Whole(other), StringComparison.OrdinalIgnoreCase); }
        catch (Exception error) when (error is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return string.Equals(one, other, StringComparison.OrdinalIgnoreCase);
        }
    }

    // A file's number

    /// <summary>
    /// The system's BY_HANDLE_FILE_INFORMATION. Each of its three times is
    /// two halves, as the system lays them out: one whole number in their
    /// place would be set further along, and every field after it read
    /// from the wrong bytes.
    /// </summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct ByHandle
    {
        public uint Attributes;
        public uint CreatedLow;
        public uint CreatedHigh;
        public uint ReadLow;
        public uint ReadHigh;
        public uint WrittenLow;
        public uint WrittenHigh;
        public uint Disk;
        public uint SizeHigh;
        public uint SizeLow;
        public uint Links;
        public uint IndexHigh;
        public uint IndexLow;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFileW(
        string name, uint access, uint share, IntPtr security, uint creation, uint flags, IntPtr template);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetFileInformationByHandle(SafeFileHandle file, out ByHandle told);

    private const uint SharedWithAll = 0x1 | 0x2 | 0x4;
    private const uint OpenExisting = 3;

    /// <summary>A folder can be opened as a file can.</summary>
    private const uint FoldersToo = 0x0200_0000;

    /// <summary>
    /// The file's number on its disk, or null if there is nothing there or
    /// Windows will not say. It is the number the core puts in a
    /// <see cref="FileMark"/>: the file's index, which a file keeps for as
    /// long as it is that file, and which a file put in its place does not
    /// have. The file is opened only to be asked about: it is opened while
    /// another program holds it for itself, and stops nobody.
    /// </summary>
    public static ulong? FileNumber(string path)
    {
        try
        {
            using var file = CreateFileW(Extended(path), 0, SharedWithAll, IntPtr.Zero, OpenExisting, FoldersToo, IntPtr.Zero);
            if (file.IsInvalid || !GetFileInformationByHandle(file, out var told)) return null;
            return ((ulong)told.IndexHigh << 32) | told.IndexLow;
        }
        catch (Exception error) when (error is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return null;
        }
    }

    /// <summary>The path in the form that may be longer than 260 characters.</summary>
    private static string Extended(string path)
    {
        var full = Path.GetFullPath(path);
        if (full.StartsWith(@"\\?\", StringComparison.Ordinal)) return full;
        return full.StartsWith(@"\\", StringComparison.Ordinal) ? @"\\?\UNC\" + full[2..] : @"\\?\" + full;
    }

    // The Recycle Bin

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct FileOperation
    {
        public IntPtr Window;
        public uint Function;
        [MarshalAs(UnmanagedType.LPWStr)] public string From;
        [MarshalAs(UnmanagedType.LPWStr)] public string? To;
        public ushort Flags;
        [MarshalAs(UnmanagedType.Bool)] public bool AnyAborted;
        public IntPtr NameMappings;
        [MarshalAs(UnmanagedType.LPWStr)] public string? ProgressTitle;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BinInfo
    {
        public uint Size;
        public long Bytes;
        public long Items;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHFileOperationW(ref FileOperation operation);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHQueryRecycleBinW(string root, ref BinInfo info);

    private const uint Delete = 3;

    /// <summary>To the Recycle Bin, with no question, no progress and no word of a failure on the screen.</summary>
    private const ushort Quietly = 0x0040 | 0x0010 | 0x0004 | 0x0400;

    /// <summary>
    /// Move a file to the Recycle Bin, with nothing shown. A file on a disk
    /// that has no Recycle Bin (a shared folder on another computer) is
    /// left where it is, and this throws: Windows would otherwise delete
    /// it for good, and what a service's copy held is only let go of where
    /// it can be had back.
    /// </summary>
    public static void Recycle(string path)
    {
        var full = Path.GetFullPath(path);
        var root = Path.GetPathRoot(full);
        var info = new BinInfo { Size = (uint)Marshal.SizeOf<BinInfo>() };
        if (string.IsNullOrEmpty(root) || SHQueryRecycleBinW(root, ref info) != 0)
        {
            throw new IOException("There is no Recycle Bin on that disk.");
        }
        // The name ends with two nulls: it is a list of one.
        var operation = new FileOperation { Function = Delete, From = full + "\0\0", Flags = Quietly };
        var result = SHFileOperationW(ref operation);
        if (result != 0 || operation.AnyAborted) throw new IOException($"The file could not be moved to the Recycle Bin ({result}).");
    }
}
