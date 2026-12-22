using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Heracles.Pdf;

/// <summary>
/// Makes a PDF: pages, and on them text, shapes and pictures. A whiteboard
/// is written out with it, and so are the small PDFs the checks and the
/// tests import.
///
/// Places are in points from the top left corner of the page, as on a
/// screen. A PDF counts from the bottom left: the turning over is done
/// here.
/// </summary>
internal sealed unsafe class PdfBuilder : IDisposable
{
    private readonly Dictionary<string, nint> fonts = [];
    private nint document;
    private nint page;
    private int pageCount;
    private double pageHeight;

    public PdfBuilder()
    {
        lock (Pdfium.Gate)
        {
            Pdfium.Start();
            document = Pdfium.FPDF_CreateNewDocument();
        }
    }

    public void Dispose()
    {
        lock (Pdfium.Gate)
        {
            ClosePage();
            foreach (var font in fonts.Values) Pdfium.FPDFFont_Close(font);
            fonts.Clear();
            if (document != 0) Pdfium.FPDF_CloseDocument(document);
            document = 0;
        }
    }

    /// <summary>Call holding the lock.</summary>
    private void ClosePage()
    {
        if (page == 0) return;
        Pdfium.FPDFPage_GenerateContent(page);
        Pdfium.FPDF_ClosePage(page);
        page = 0;
    }

    /// <summary>Begin a page of a size in points. What is added next goes on it.</summary>
    public void BeginPage(double width, double height)
    {
        lock (Pdfium.Gate)
        {
            ClosePage();
            page = Pdfium.FPDFPage_New(document, pageCount++, width, height);
            pageHeight = height;
        }
    }

    private static uint Part(byte value) => value;

    private void Insert(nint pageObject)
    {
        if (pageObject != 0 && page != 0) Pdfium.FPDFPage_InsertObject(page, pageObject);
    }

    /// <summary>
    /// A line of text in one of the fonts every PDF reader has
    /// ("Helvetica", "Helvetica-Bold", "Courier"), its baseline starting at
    /// a place. For letters those fonts have: the Latin ones.
    /// </summary>
    public void Text(string text, double x, double baseline, double size, Color color, string font = "Helvetica")
    {
        if (text.Length == 0) return;
        lock (Pdfium.Gate)
        {
            if (page == 0) return;
            var made = Pdfium.FPDFPageObj_NewTextObj(document, font, (float)size);
            if (made == 0) return;
            Pdfium.FPDFText_SetText(made, text);
            Pdfium.FPDFPageObj_SetFillColor(made, Part(color.R), Part(color.G), Part(color.B), Part(color.A));
            Pdfium.FPDFPageObj_Transform(made, 1, 0, 0, 1, x, pageHeight - baseline);
            Insert(made);
        }
    }

    /// <summary>
    /// A run of glyphs of a font file, as text is drawn on the screen: each
    /// glyph at its own place along a baseline. The font goes into the PDF
    /// with it, and what the glyphs say is kept as text, so that a reader
    /// can select it and find it. True when the run was written.
    /// </summary>
    /// <param name="fontFile">The font's file, as its bytes.</param>
    /// <param name="fontKey">A name for that file: the same file is put in once.</param>
    /// <param name="glyphs">Each glyph of the font, and how far along the baseline it starts.</param>
    public bool Glyphs(
        byte[] fontFile, string fontKey, IReadOnlyList<(ushort Glyph, double Offset)> glyphs, double x, double baseline, double size,
        Color color)
    {
        if (glyphs.Count == 0) return false;
        lock (Pdfium.Gate)
        {
            if (page == 0) return false;
            if (!fonts.TryGetValue(fontKey, out var font))
            {
                // A TrueType font, addressed by glyph: 2 is the library's
                // name for that kind, and "cid" has it keep every glyph.
                fixed (byte* data = fontFile) font = Pdfium.FPDFText_LoadFont(document, data, (uint)fontFile.Length, 2, 1);
                fonts[fontKey] = font;
            }
            if (font == 0) return false;
            // Each glyph is its own piece of text, at its own place: what a
            // screen spaces by hand a PDF would otherwise space by the
            // font's own widths.
            foreach (var (glyph, offset) in glyphs)
            {
                var made = Pdfium.FPDFPageObj_CreateTextObj(document, font, (float)size);
                if (made == 0) return false;
                uint code = glyph;
                Pdfium.FPDFText_SetCharcodes(made, &code, 1);
                Pdfium.FPDFPageObj_SetFillColor(made, Part(color.R), Part(color.G), Part(color.B), Part(color.A));
                Pdfium.FPDFPageObj_Transform(made, 1, 0, 0, 1, x + offset, pageHeight - baseline);
                Insert(made);
            }
            return true;
        }
    }

    /// <summary>
    /// A run of glyphs of a font as one piece of text that is not drawn: it
    /// is there to be selected and found, under the outlines of the same
    /// letters, which are what is seen. One piece and not a piece a glyph,
    /// because a reader works out which way a page's text runs from where
    /// its pieces of one glyph lie, and on a page of short titles far apart
    /// (a mind map) takes them to run downwards, a letter to a line.
    /// False when it could not be written so, and nothing was.
    /// </summary>
    public bool HiddenText(byte[] fontFile, string fontKey, IReadOnlyList<ushort> glyphs, double x, double baseline, double size)
    {
        if (glyphs.Count == 0) return false;
        lock (Pdfium.Gate)
        {
            if (page == 0) return false;
            if (!fonts.TryGetValue(fontKey, out var font))
            {
                fixed (byte* data = fontFile) font = Pdfium.FPDFText_LoadFont(document, data, (uint)fontFile.Length, 2, 1);
                fonts[fontKey] = font;
            }
            if (font == 0) return false;
            var made = Pdfium.FPDFPageObj_CreateTextObj(document, font, (float)size);
            if (made == 0) return false;
            var codes = new uint[glyphs.Count];
            for (var index = 0; index < codes.Length; index++) codes[index] = glyphs[index];
            bool hidden;
            fixed (uint* first = codes)
            {
                Pdfium.FPDFText_SetCharcodes(made, first, (nuint)codes.Length);
            }
            try { hidden = Pdfium.FPDFTextObj_SetTextRenderMode(made, 3) != 0; }
            catch (EntryPointNotFoundException) { hidden = false; }
            if (!hidden)
            {
                // Drawn, it would be seen twice.
                Pdfium.FPDFPageObj_Destroy(made);
                return false;
            }
            Pdfium.FPDFPageObj_Transform(made, 1, 0, 0, 1, x, pageHeight - baseline);
            Insert(made);
            return true;
        }
    }

    /// <summary>A shape: an outline as a geometry, filled, stroked, or both.</summary>
    public void Shape(Geometry geometry, Color? fill, Color? stroke, double strokeWidth = 1)
    {
        if (fill is null && stroke is null) return;
        var flat = geometry.GetFlattenedPathGeometry(0.05, ToleranceType.Absolute);
        lock (Pdfium.Gate)
        {
            if (page == 0) return;
            nint path = 0;
            foreach (var figure in flat.Figures)
            {
                var start = figure.StartPoint;
                if (path == 0) path = Pdfium.FPDFPageObj_CreateNewPath((float)start.X, (float)(pageHeight - start.Y));
                else Pdfium.FPDFPath_MoveTo(path, (float)start.X, (float)(pageHeight - start.Y));
                foreach (var segment in figure.Segments)
                {
                    var points = segment switch
                    {
                        LineSegment one => [one.Point],
                        PolyLineSegment several => several.Points,
                        _ => (IEnumerable<Point>)[],
                    };
                    foreach (var point in points) Pdfium.FPDFPath_LineTo(path, (float)point.X, (float)(pageHeight - point.Y));
                }
                if (figure.IsClosed) Pdfium.FPDFPath_Close(path);
            }
            if (path == 0) return;
            if (fill is { } inside) Pdfium.FPDFPageObj_SetFillColor(path, Part(inside.R), Part(inside.G), Part(inside.B), Part(inside.A));
            if (stroke is { } line)
            {
                Pdfium.FPDFPageObj_SetStrokeColor(path, Part(line.R), Part(line.G), Part(line.B), Part(line.A));
                Pdfium.FPDFPageObj_SetStrokeWidth(path, (float)strokeWidth);
                // Round ends and corners, as the screen draws a pen's line.
                Pdfium.FPDFPageObj_SetLineCap(path, 1);
                Pdfium.FPDFPageObj_SetLineJoin(path, 1);
            }
            // 1 is "fill by the odd and even rule", 2 "by winding".
            var rule = fill is null ? 0 : flat.FillRule == FillRule.EvenOdd ? 1 : 2;
            Pdfium.FPDFPath_SetDrawMode(path, rule, stroke is null ? 0 : 1);
            Insert(path);
        }
    }

    /// <summary>A picture, in a frame.</summary>
    public void Picture(BitmapSource picture, Rect frame)
    {
        if (frame.Width <= 0 || frame.Height <= 0) return;
        var pixels = new FormatConvertedBitmap(picture, PixelFormats.Bgra32, null, 0);
        var width = pixels.PixelWidth;
        var height = pixels.PixelHeight;
        if (width <= 0 || height <= 0) return;
        var stride = width * 4;
        var bytes = new byte[stride * height];
        pixels.CopyPixels(bytes, stride, 0);
        lock (Pdfium.Gate)
        {
            if (page == 0) return;
            var made = Pdfium.FPDFPageObj_NewImageObj(document);
            if (made == 0) return;
            fixed (byte* first = bytes)
            {
                var bitmap = Pdfium.FPDFBitmap_CreateEx(width, height, Pdfium.BitmapBgra, first, stride);
                if (bitmap == 0) return;
                Pdfium.FPDFImageObj_SetBitmap(null, 0, made, bitmap);
                Pdfium.FPDFBitmap_Destroy(bitmap);
            }
            // A picture is one unit square until it is given its frame.
            Pdfium.FPDFImageObj_SetMatrix(made, frame.Width, 0, 0, frame.Height, frame.Left, pageHeight - frame.Bottom);
            Insert(made);
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int WriteBlock(Pdfium.FileWrite* write, void* data, uint size)
    {
        try
        {
            if (GCHandle.FromIntPtr((nint)write->Param).Target is not Stream stream) return 0;
            stream.Write(new ReadOnlySpan<byte>(data, (int)size));
            return 1;
        }
        catch (Exception error) when (error is IOException or ObjectDisposedException or NotSupportedException)
        {
            return 0;
        }
    }

    /// <summary>Write the PDF out. False when it could not be written.</summary>
    public bool Save(Stream stream)
    {
        var handle = GCHandle.Alloc(stream);
        try
        {
            lock (Pdfium.Gate)
            {
                ClosePage();
                if (document == 0) return false;
                var write = new Pdfium.FileWrite { Version = 1, WriteBlock = &WriteBlock, Param = (void*)GCHandle.ToIntPtr(handle) };
                return Pdfium.FPDF_SaveAsCopy(document, &write, 0) != 0;
            }
        }
        finally
        {
            handle.Free();
        }
    }

    public bool Save(string path)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Create, System.IO.FileAccess.Write, FileShare.None);
            return Save(stream);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>
    /// A PDF of plain text, for the checks and the tests: a page for each
    /// list of lines, the size of a sheet of paper, in a font every reader
    /// has. The Mac's <c>SamplePDF</c>.
    /// </summary>
    public static bool WriteSample(string path, IEnumerable<IEnumerable<string>> pages)
    {
        using var builder = new PdfBuilder();
        foreach (var lines in pages)
        {
            builder.BeginPage(612, 792);
            var baseline = 96.0;
            foreach (var line in lines)
            {
                builder.Text(line, 72, baseline, 14, Colors.Black);
                baseline += 22;
            }
        }
        return builder.Save(path);
    }
}
