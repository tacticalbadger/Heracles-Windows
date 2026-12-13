using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Heracles.Pdf;

/// <summary>What a link in a PDF leads to: an address, or a page of the same PDF, from 0.</summary>
internal sealed record PdfLink(string? Address, int? PageIndex);

/// <summary>Some of a page's letters, from <see cref="Start"/>, so many of them.</summary>
internal readonly record struct PdfRun(int Page, int Start, int Count);

/// <summary>
/// One PDF, open: how many pages it has and how big each is, a page drawn,
/// its text, where on the page its letters are, and what its links lead to.
///
/// Places on a page are in points from its top left corner, as the page is
/// shown, whatever way it is turned in the file.
///
/// Safe to use from any thread: each call takes the library's lock.
/// </summary>
internal sealed unsafe class PdfFile : IDisposable
{
    /// <summary>Places are worked out to a hundredth of a point.</summary>
    private const int Fine = 100;

    private readonly FileStream stream;
    private readonly GCHandle self;
    private readonly Pdfium.FileAccess* access;
    private readonly Dictionary<int, (nint Page, nint Text)> pages = [];
    private readonly List<int> lately = [];
    private nint document;

    private PdfFile(FileStream stream)
    {
        this.stream = stream;
        self = GCHandle.Alloc(this);
        access = (Pdfium.FileAccess*)NativeMemory.AllocZeroed((nuint)sizeof(Pdfium.FileAccess));
        access->Length = (uint)Math.Min(stream.Length, uint.MaxValue);
        access->GetBlock = &ReadBlock;
        access->Param = (void*)GCHandle.ToIntPtr(self);
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int ReadBlock(void* param, uint position, byte* buffer, uint size)
    {
        try
        {
            if (GCHandle.FromIntPtr((nint)param).Target is not PdfFile file) return 0;
            file.stream.Position = position;
            var into = new Span<byte>(buffer, (int)size);
            while (into.Length > 0)
            {
                var read = file.stream.Read(into);
                if (read == 0) return 0;
                into = into[read..];
            }
            return 1;
        }
        catch (Exception error) when (error is IOException or ObjectDisposedException or NotSupportedException)
        {
            return 0;
        }
    }

    /// <summary>
    /// Open the PDF at a path. Null when it is not there, or is not a PDF
    /// the library can read, or wants a password that was not given or is
    /// not this one: <paramref name="wantsPassword"/> says which.
    /// </summary>
    public static PdfFile? Open(string path, string? password, out bool wantsPassword)
    {
        wantsPassword = false;
        FileStream stream;
        try { stream = new FileStream(path, FileMode.Open, System.IO.FileAccess.Read, FileShare.Read | FileShare.Delete); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return null;
        }
        var file = new PdfFile(stream);
        lock (Pdfium.Gate)
        {
            Pdfium.Start();
            file.document = Pdfium.FPDF_LoadCustomDocument(file.access, string.IsNullOrEmpty(password) ? null : password);
            if (file.document == 0) wantsPassword = Pdfium.FPDF_GetLastError() == Pdfium.ErrorPassword;
            else
            {
                file.PageCount = Math.Max(Pdfium.FPDF_GetPageCount(file.document), 0);
                file.AllowsCopying = (Pdfium.FPDF_GetDocPermissions(file.document) & Pdfium.PermitCopy) != 0;
            }
        }
        if (file.document != 0) return file;
        file.Dispose();
        return null;
    }

    public static PdfFile? Open(string path) => Open(path, null, out _);

    public int PageCount { get; private set; }

    /// <summary>Whether the PDF lets its text be copied out of it.</summary>
    public bool AllowsCopying { get; private set; }

    public void Dispose()
    {
        lock (Pdfium.Gate)
        {
            foreach (var (_, loaded) in pages) Close(loaded);
            pages.Clear();
            lately.Clear();
            if (document != 0) Pdfium.FPDF_CloseDocument(document);
            document = 0;
        }
        stream.Dispose();
        if (self.IsAllocated) self.Free();
        NativeMemory.Free(access);
    }

    private static void Close((nint Page, nint Text) loaded)
    {
        if (loaded.Text != 0) Pdfium.FPDFText_ClosePage(loaded.Text);
        if (loaded.Page != 0) Pdfium.FPDF_ClosePage(loaded.Page);
    }

    /// <summary>A page, and its text, kept open while it is one of the last few asked for. Call holding the lock.</summary>
    private (nint Page, nint Text) Loaded(int index)
    {
        if (document == 0 || index < 0 || index >= PageCount) return (0, 0);
        lately.Remove(index);
        lately.Add(index);
        if (pages.TryGetValue(index, out var known)) return known;
        var page = Pdfium.FPDF_LoadPage(document, index);
        var loaded = (page, page == 0 ? 0 : Pdfium.FPDFText_LoadPage(page));
        pages[index] = loaded;
        while (lately.Count > 12)
        {
            var oldest = lately[0];
            lately.RemoveAt(0);
            if (pages.Remove(oldest, out var gone)) Close(gone);
        }
        return loaded;
    }

    /// <summary>What the library writes for a letter the PDF gives no meaning to. By number: it is no character to write down.</summary>
    private static readonly string NoMeaning = ((char)0xFFFE).ToString();

    // Sizes

    /// <summary>A page's size in points, as it is shown. Nothing for a page that is not there.</summary>
    public Size PageSize(int index)
    {
        lock (Pdfium.Gate)
        {
            if (document == 0 || index < 0 || index >= PageCount) return default;
            Pdfium.SizeF size;
            return Pdfium.FPDF_GetPageSizeByIndexF(document, index, &size) != 0 ? new Size(size.Width, size.Height) : default;
        }
    }

    // Drawing

    /// <summary>
    /// A page drawn on white, so many pixels to a point. Null for a page
    /// that is not there, or too big to draw. The picture can be handed to
    /// any thread.
    /// </summary>
    public BitmapSource? Render(int index, double pixelsPerPoint)
    {
        var size = PageSize(index);
        var width = (int)Math.Round(size.Width * pixelsPerPoint);
        var height = (int)Math.Round(size.Height * pixelsPerPoint);
        // A page of a few thousand pixels a side is the most that is drawn in one piece.
        if (width <= 0 || height <= 0 || (long)width * height > 60_000_000) return null;
        var stride = width * 4;
        var pixels = new byte[stride * height];
        lock (Pdfium.Gate)
        {
            var page = Loaded(index).Page;
            if (page == 0) return null;
            fixed (byte* first = pixels)
            {
                var bitmap = Pdfium.FPDFBitmap_CreateEx(width, height, Pdfium.BitmapBgra, first, stride);
                if (bitmap == 0) return null;
                Pdfium.FPDFBitmap_FillRect(bitmap, 0, 0, width, height, 0xFFFFFFFF);
                Pdfium.FPDF_RenderPageBitmap(bitmap, page, 0, 0, width, height, 0, Pdfium.RenderAnnotations);
                Pdfium.FPDFBitmap_Destroy(bitmap);
            }
        }
        var picture = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, pixels, stride);
        picture.Freeze();
        return picture;
    }

    // Text

    /// <summary>How many letters a page has, as the library counts them: a line end is two.</summary>
    public int LetterCount(int index)
    {
        lock (Pdfium.Gate)
        {
            var text = Loaded(index).Text;
            return text == 0 ? 0 : Math.Max(Pdfium.FPDFText_CountChars(text), 0);
        }
    }

    /// <summary>Some of a page's text, as the library has it, a line end as it writes one.</summary>
    public string Text(int index, int start, int count)
    {
        lock (Pdfium.Gate)
        {
            var text = Loaded(index).Text;
            if (text == 0) return "";
            var all = Math.Max(Pdfium.FPDFText_CountChars(text), 0);
            start = Math.Clamp(start, 0, all);
            count = Math.Clamp(count, 0, all - start);
            if (count == 0) return "";
            // Room for the end the library writes after the text.
            var buffer = new char[count + 1];
            int written;
            fixed (char* into = buffer) written = Pdfium.FPDFText_GetText(text, start, count, into);
            var length = Math.Clamp(written - 1, 0, count);
            return new string(buffer, 0, length);
        }
    }

    /// <summary>
    /// All of a page's text, a line of the page to a line, lines parted by
    /// <c>\n</c>. Nothing for a page with none.
    /// </summary>
    public string PageText(int index)
    {
        var raw = Text(index, 0, LetterCount(index));
        // A letter the PDF has no meaning for comes as nothing at all.
        return raw.Replace("\r\n", "\n").Replace('\r', '\n').Replace("\0", "").Replace(NoMeaning, "").TrimEnd('\n', ' ');
    }

    // Where things are

    /// <summary>A place on a page as the file has it, from a place on the page as it is shown.</summary>
    private static (double X, double Y) ToFile(nint page, Size size, Point shown)
    {
        double x, y;
        Pdfium.FPDF_DeviceToPage(
            page, 0, 0, (int)Math.Round(size.Width * Fine), (int)Math.Round(size.Height * Fine), 0,
            (int)Math.Round(shown.X * Fine), (int)Math.Round(shown.Y * Fine), &x, &y);
        return (x, y);
    }

    private static Point ToShown(nint page, Size size, double x, double y)
    {
        int shownX, shownY;
        Pdfium.FPDF_PageToDevice(
            page, 0, 0, (int)Math.Round(size.Width * Fine), (int)Math.Round(size.Height * Fine), 0, x, y, &shownX, &shownY);
        return new Point((double)shownX / Fine, (double)shownY / Fine);
    }

    /// <summary>
    /// The letter at a place on a page, or the nearest within a few points.
    /// Less than nothing where there is none.
    /// </summary>
    public int LetterAt(int index, Point shown, double within = 6)
    {
        var size = PageSize(index);
        lock (Pdfium.Gate)
        {
            var (page, text) = Loaded(index);
            if (page == 0 || text == 0) return -1;
            var (x, y) = ToFile(page, size, shown);
            return Pdfium.FPDFText_GetCharIndexAtPos(text, x, y, within, within);
        }
    }

    /// <summary>Where some of a page's letters are: a rectangle for each run of them on a line.</summary>
    public IReadOnlyList<Rect> Frames(int index, int start, int count)
    {
        var frames = new List<Rect>();
        if (count <= 0) return frames;
        var size = PageSize(index);
        lock (Pdfium.Gate)
        {
            var (page, text) = Loaded(index);
            if (page == 0 || text == 0) return frames;
            var rects = Pdfium.FPDFText_CountRects(text, start, count);
            for (var each = 0; each < rects; each++)
            {
                double left, top, right, bottom;
                if (Pdfium.FPDFText_GetRect(text, each, &left, &top, &right, &bottom) == 0) continue;
                var one = ToShown(page, size, left, top);
                var other = ToShown(page, size, right, bottom);
                frames.Add(new Rect(one, other));
            }
        }
        return frames;
    }

    /// <summary>Every place a word is on a page. Capitals are not told from small letters.</summary>
    public IReadOnlyList<PdfRun> Find(int index, string word)
    {
        var found = new List<PdfRun>();
        if (word.Length == 0) return found;
        lock (Pdfium.Gate)
        {
            var text = Loaded(index).Text;
            if (text == 0) return found;
            var search = Pdfium.FPDFText_FindStart(text, word, 0, 0);
            if (search == 0) return found;
            // A page cannot hold more places than it has letters.
            var most = Math.Max(Pdfium.FPDFText_CountChars(text), 0);
            while (found.Count < most && Pdfium.FPDFText_FindNext(search) != 0)
            {
                found.Add(new PdfRun(index, Pdfium.FPDFText_GetSchResultIndex(search), Pdfium.FPDFText_GetSchCount(search)));
            }
            Pdfium.FPDFText_FindClose(search);
        }
        return found;
    }

    // Links

    /// <summary>The link at a place on a page, if there is one, and what it leads to.</summary>
    public PdfLink? LinkAt(int index, Point shown)
    {
        var size = PageSize(index);
        lock (Pdfium.Gate)
        {
            var page = Loaded(index).Page;
            if (page == 0) return null;
            var (x, y) = ToFile(page, size, shown);
            var link = Pdfium.FPDFLink_GetLinkAtPoint(page, x, y);
            if (link == 0) return null;
            var destination = Pdfium.FPDFLink_GetDest(document, link);
            var action = Pdfium.FPDFLink_GetAction(link);
            if (destination == 0 && action != 0)
            {
                var kind = Pdfium.FPDFAction_GetType(action);
                if (kind == Pdfium.ActionUri)
                {
                    var length = Pdfium.FPDFAction_GetURIPath(document, action, null, 0);
                    // An address is a line of text, not a file's worth.
                    if (length is 0 or > 8192) return new PdfLink(null, null);
                    var bytes = new byte[length];
                    fixed (byte* into = bytes) Pdfium.FPDFAction_GetURIPath(document, action, into, length);
                    return new PdfLink(System.Text.Encoding.UTF8.GetString(bytes).TrimEnd('\0'), null);
                }
                if (kind == Pdfium.ActionGoTo) destination = Pdfium.FPDFAction_GetDest(document, action);
            }
            if (destination == 0) return new PdfLink(null, null);
            var to = Pdfium.FPDFDest_GetDestPageIndex(document, destination);
            return new PdfLink(null, to >= 0 && to < PageCount ? to : null);
        }
    }
}
