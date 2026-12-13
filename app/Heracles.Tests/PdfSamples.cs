using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Heracles.Pdf;

namespace Heracles.Tests;

/// <summary>
/// PDFs for the tests, made here: three pages of plain text, written with
/// the app's own writer, and one page with a lock on it, written by hand,
/// since the library the app writes PDFs with puts no lock on one.
/// </summary>
internal sealed class PdfSamples : IDisposable
{
    public string Folder { get; } = Path.Combine(Path.GetTempPath(), $"heracles-pdf-tests-{Guid.NewGuid()}");

    public PdfSamples()
    {
        Directory.CreateDirectory(Folder);
    }

    public void Dispose()
    {
        try { Directory.Delete(Folder, recursive: true); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    /// <summary>What the three pages say, a line to a line.</summary>
    public static readonly string[][] Pages =
    [
        ["Ferry timetable", "Morning 07:40", "Midday 12:15"],
        ["Sundays", "One ferry, at ten"],
        ["Return", "Evening 18:15", "The last ferry waits for nobody"],
    ];

    public string Path_(string name) => Path.Combine(Folder, name);

    /// <summary>
    /// Write the sample. With a password it wants that to open. With
    /// <paramref name="allowsCopying"/> off it opens without one and
    /// forbids its text being copied out. Either way it is then one page,
    /// holding the first page's lines.
    /// </summary>
    public string Write(string name = "Ferry timetable.pdf", string? password = null, bool allowsCopying = true)
    {
        var path = Path_(name);
        if (password is null && allowsCopying)
        {
            Assert.True(PdfBuilder.WriteSample(path, Pages));
        }
        else
        {
            File.WriteAllBytes(path, Locked(Pages[0], password ?? "", owner: "the owner", allowsCopying));
        }
        return path;
    }

    // A PDF with a lock, by hand: the standard security handler in its
    // first form (40-bit RC4), which every reader opens.

    private static readonly byte[] Padding =
    [
        0x28, 0xBF, 0x4E, 0x5E, 0x4E, 0x75, 0x8A, 0x41, 0x64, 0x00, 0x4E, 0x56, 0xFF, 0xFA, 0x01, 0x08,
        0x2E, 0x2E, 0x00, 0xB6, 0xD0, 0x68, 0x3E, 0x80, 0x2F, 0x0C, 0xA9, 0xFE, 0x64, 0x53, 0x69, 0x7A,
    ];

    private static byte[] Padded(string password)
    {
        var bytes = Encoding.Latin1.GetBytes(password);
        var padded = new byte[32];
        var kept = Math.Min(bytes.Length, 32);
        Array.Copy(bytes, padded, kept);
        Array.Copy(Padding, 0, padded, kept, 32 - kept);
        return padded;
    }

    private static byte[] Rc4(byte[] key, byte[] data)
    {
        var state = new byte[256];
        for (var index = 0; index < 256; index++) state[index] = (byte)index;
        for (int index = 0, other = 0; index < 256; index++)
        {
            other = (other + state[index] + key[index % key.Length]) & 0xFF;
            (state[index], state[other]) = (state[other], state[index]);
        }
        var result = new byte[data.Length];
        for (int at = 0, first = 0, second = 0; at < data.Length; at++)
        {
            first = (first + 1) & 0xFF;
            second = (second + state[first]) & 0xFF;
            (state[first], state[second]) = (state[second], state[first]);
            result[at] = (byte)(data[at] ^ state[(state[first] + state[second]) & 0xFF]);
        }
        return result;
    }

    private static string Hex(byte[] bytes) => "<" + Convert.ToHexString(bytes) + ">";

    private static byte[] Locked(string[] lines, string user, string owner, bool allowsCopying)
    {
        // Everything allowed but, perhaps, copying: bit 5 of the permissions.
        var permissions = allowsCopying ? -4 : -20;
        var id = MD5.HashData(Encoding.ASCII.GetBytes("heracles test " + string.Join("|", lines)));

        var ownerKey = MD5.HashData(Padded(owner))[..5];
        var ownerEntry = Rc4(ownerKey, Padded(user));
        var key = MD5.HashData([.. Padded(user), .. ownerEntry, .. BitConverter.GetBytes(permissions), .. id])[..5];
        var userEntry = Rc4(key, Padding);

        var content = new StringBuilder("BT /F1 14 Tf 72 700 Td 22 TL\n");
        foreach (var line in lines) content.Append(CultureInfo.InvariantCulture, $"({line}) Tj T*\n");
        content.Append("ET\n");
        // Each object is locked with a key of its own: the file's, and the object's number.
        const int ContentObject = 4;
        var objectKey = MD5.HashData([.. key, ContentObject, 0, 0, 0, 0])[..10];
        var stream = Rc4(objectKey, Encoding.ASCII.GetBytes(content.ToString()));

        using var file = new MemoryStream();
        var offsets = new List<long>();
        void Ascii(string text) => file.Write(Encoding.ASCII.GetBytes(text));
        void Object(string body)
        {
            offsets.Add(file.Position);
            Ascii($"{offsets.Count} 0 obj\n{body}\nendobj\n");
        }

        Ascii("%PDF-1.4\n");
        Object("<< /Type /Catalog /Pages 2 0 R >>");
        Object("<< /Type /Pages /Kids [3 0 R] /Count 1 >>");
        Object("<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] /Contents 4 0 R /Resources << /Font << /F1 5 0 R >> >> >>");
        offsets.Add(file.Position);
        Ascii($"4 0 obj\n<< /Length {stream.Length} >>\nstream\n");
        file.Write(stream);
        Ascii("\nendstream\nendobj\n");
        Object("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>");
        Object($"<< /Filter /Standard /V 1 /R 2 /O {Hex(ownerEntry)} /U {Hex(userEntry)} /P {permissions} >>");

        var table = file.Position;
        Ascii($"xref\n0 {offsets.Count + 1}\n0000000000 65535 f \n");
        foreach (var offset in offsets) Ascii($"{offset:D10} 00000 n \n");
        Ascii($"trailer\n<< /Size {offsets.Count + 1} /Root 1 0 R /Encrypt 6 0 R /ID [{Hex(id)} {Hex(id)}] >>\nstartxref\n{table}\n%%EOF\n");
        return file.ToArray();
    }
}
