using System.Runtime.InteropServices;

namespace Heracles.Pdf;

/// <summary>
/// PDFium, the library that reads and draws PDFs here: the one Chromium
/// has. Windows has nothing of its own that gives a PDF's text or says
/// where on a page a word is, and the Mac's reader (PDFKit) is the Mac's.
///
/// These are its own functions, declared as its headers have them, and
/// nothing more. <see cref="PdfFile"/> is what the app uses.
///
/// The library is not safe to call from two threads at once. Every call is
/// made holding <see cref="Gate"/>.
/// </summary>
internal static unsafe partial class Pdfium
{
    private const string Library = "pdfium";

    /// <summary>Held around every call into the library.</summary>
    public static readonly object Gate = new();

    private static bool started;

    /// <summary>Start the library, once. Call holding <see cref="Gate"/>.</summary>
    public static void Start()
    {
        if (started) return;
        FPDF_InitLibrary();
        started = true;
    }

    // Why a document did not open.
    public const uint ErrorPassword = 4;

    // What a link does.
    public const uint ActionGoTo = 1;
    public const uint ActionUri = 3;

    // How a bitmap's pixels are stored: blue, green, red and alpha, a byte each.
    public const int BitmapBgra = 4;

    // What is drawn with a page: its annotations too, as a reader shows it.
    public const int RenderAnnotations = 0x01;

    // What an owner may forbid. Bit 5 of the permissions: copying text out.
    public const uint PermitCopy = 0x10;

    [StructLayout(LayoutKind.Sequential)]
    public struct FileAccess
    {
        public uint Length;
        public delegate* unmanaged[Cdecl]<void*, uint, byte*, uint, int> GetBlock;
        public void* Param;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct FileWrite
    {
        public int Version;
        public delegate* unmanaged[Cdecl]<FileWrite*, void*, uint, int> WriteBlock;

        /// <summary>Not the library's: the handle of whatever is written to, for the callback to find.</summary>
        public void* Param;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct SizeF
    {
        public float Width;
        public float Height;
    }

    // The library, and documents

    [LibraryImport(Library)]
    private static partial void FPDF_InitLibrary();

    [LibraryImport(Library, StringMarshalling = StringMarshalling.Utf8)]
    public static partial nint FPDF_LoadCustomDocument(FileAccess* access, string? password);

    [LibraryImport(Library)]
    public static partial void FPDF_CloseDocument(nint document);

    [LibraryImport(Library)]
    public static partial uint FPDF_GetLastError();

    [LibraryImport(Library)]
    public static partial int FPDF_GetPageCount(nint document);

    [LibraryImport(Library)]
    public static partial uint FPDF_GetDocPermissions(nint document);

    [LibraryImport(Library)]
    public static partial int FPDF_GetPageSizeByIndexF(nint document, int index, SizeF* size);

    // Pages

    [LibraryImport(Library)]
    public static partial nint FPDF_LoadPage(nint document, int index);

    [LibraryImport(Library)]
    public static partial void FPDF_ClosePage(nint page);

    [LibraryImport(Library)]
    public static partial nint FPDFBitmap_CreateEx(int width, int height, int format, void* firstScan, int stride);

    [LibraryImport(Library)]
    public static partial int FPDFBitmap_FillRect(nint bitmap, int left, int top, int width, int height, uint color);

    [LibraryImport(Library)]
    public static partial void FPDFBitmap_Destroy(nint bitmap);

    [LibraryImport(Library)]
    public static partial void FPDF_RenderPageBitmap(nint bitmap, nint page, int startX, int startY, int sizeX, int sizeY, int rotate, int flags);

    [LibraryImport(Library)]
    public static partial int FPDF_DeviceToPage(
        nint page, int startX, int startY, int sizeX, int sizeY, int rotate, int deviceX, int deviceY, double* pageX, double* pageY);

    [LibraryImport(Library)]
    public static partial int FPDF_PageToDevice(
        nint page, int startX, int startY, int sizeX, int sizeY, int rotate, double pageX, double pageY, int* deviceX, int* deviceY);

    // Text

    [LibraryImport(Library)]
    public static partial nint FPDFText_LoadPage(nint page);

    [LibraryImport(Library)]
    public static partial void FPDFText_ClosePage(nint textPage);

    [LibraryImport(Library)]
    public static partial int FPDFText_CountChars(nint textPage);

    [LibraryImport(Library)]
    public static partial int FPDFText_GetText(nint textPage, int start, int count, char* result);

    [LibraryImport(Library)]
    public static partial int FPDFText_CountRects(nint textPage, int start, int count);

    [LibraryImport(Library)]
    public static partial int FPDFText_GetRect(nint textPage, int index, double* left, double* top, double* right, double* bottom);

    [LibraryImport(Library)]
    public static partial int FPDFText_GetCharIndexAtPos(nint textPage, double x, double y, double xTolerance, double yTolerance);

    [LibraryImport(Library, StringMarshalling = StringMarshalling.Utf16)]
    public static partial nint FPDFText_FindStart(nint textPage, string what, uint flags, int start);

    [LibraryImport(Library)]
    public static partial int FPDFText_FindNext(nint search);

    [LibraryImport(Library)]
    public static partial int FPDFText_GetSchResultIndex(nint search);

    [LibraryImport(Library)]
    public static partial int FPDFText_GetSchCount(nint search);

    [LibraryImport(Library)]
    public static partial void FPDFText_FindClose(nint search);

    // Links

    [LibraryImport(Library)]
    public static partial nint FPDFLink_GetLinkAtPoint(nint page, double x, double y);

    [LibraryImport(Library)]
    public static partial nint FPDFLink_GetAction(nint link);

    [LibraryImport(Library)]
    public static partial nint FPDFLink_GetDest(nint document, nint link);

    [LibraryImport(Library)]
    public static partial uint FPDFAction_GetType(nint action);

    [LibraryImport(Library)]
    public static partial nint FPDFAction_GetDest(nint document, nint action);

    [LibraryImport(Library)]
    public static partial uint FPDFAction_GetURIPath(nint document, nint action, void* buffer, uint length);

    [LibraryImport(Library)]
    public static partial int FPDFDest_GetDestPageIndex(nint document, nint destination);

    // Making a PDF: a whiteboard written out as one, and the PDFs the tests read.

    [LibraryImport(Library)]
    public static partial nint FPDF_CreateNewDocument();

    [LibraryImport(Library)]
    public static partial nint FPDFPage_New(nint document, int index, double width, double height);

    [LibraryImport(Library)]
    public static partial int FPDFPage_InsertObject(nint page, nint pageObject);

    [LibraryImport(Library)]
    public static partial int FPDFPage_GenerateContent(nint page);

    [LibraryImport(Library, StringMarshalling = StringMarshalling.Utf8)]
    public static partial nint FPDFPageObj_NewTextObj(nint document, string font, float size);

    [LibraryImport(Library)]
    public static partial nint FPDFText_LoadFont(nint document, byte* data, uint size, int fontType, int cid);

    [LibraryImport(Library)]
    public static partial void FPDFFont_Close(nint font);

    [LibraryImport(Library)]
    public static partial nint FPDFPageObj_CreateTextObj(nint document, nint font, float size);

    [LibraryImport(Library, StringMarshalling = StringMarshalling.Utf16)]
    public static partial int FPDFText_SetText(nint textObject, string text);

    [LibraryImport(Library)]
    public static partial int FPDFText_SetCharcodes(nint textObject, uint* codes, nuint count);

    /// <summary>How a piece of text is drawn: 0 filled, 3 not at all, and still there to be read.</summary>
    [LibraryImport(Library)]
    public static partial int FPDFTextObj_SetTextRenderMode(nint textObject, int renderMode);

    [LibraryImport(Library)]
    public static partial void FPDFPageObj_Destroy(nint pageObject);

    [LibraryImport(Library)]
    public static partial void FPDFPageObj_Transform(nint pageObject, double a, double b, double c, double d, double e, double f);

    [LibraryImport(Library)]
    public static partial nint FPDFPageObj_CreateNewPath(float x, float y);

    [LibraryImport(Library)]
    public static partial int FPDFPath_MoveTo(nint path, float x, float y);

    [LibraryImport(Library)]
    public static partial int FPDFPath_LineTo(nint path, float x, float y);

    [LibraryImport(Library)]
    public static partial int FPDFPath_BezierTo(nint path, float x1, float y1, float x2, float y2, float x3, float y3);

    [LibraryImport(Library)]
    public static partial int FPDFPath_Close(nint path);

    [LibraryImport(Library)]
    public static partial int FPDFPath_SetDrawMode(nint path, int fillMode, int stroke);

    [LibraryImport(Library)]
    public static partial int FPDFPageObj_SetFillColor(nint pageObject, uint red, uint green, uint blue, uint alpha);

    [LibraryImport(Library)]
    public static partial int FPDFPageObj_SetStrokeColor(nint pageObject, uint red, uint green, uint blue, uint alpha);

    [LibraryImport(Library)]
    public static partial int FPDFPageObj_SetStrokeWidth(nint pageObject, float width);

    [LibraryImport(Library)]
    public static partial int FPDFPageObj_SetLineCap(nint pageObject, int cap);

    [LibraryImport(Library)]
    public static partial int FPDFPageObj_SetLineJoin(nint pageObject, int join);

    [LibraryImport(Library)]
    public static partial nint FPDFPageObj_NewImageObj(nint document);

    [LibraryImport(Library)]
    public static partial int FPDFImageObj_SetBitmap(nint* pages, int count, nint imageObject, nint bitmap);

    [LibraryImport(Library)]
    public static partial int FPDFImageObj_SetMatrix(nint imageObject, double a, double b, double c, double d, double e, double f);

    [LibraryImport(Library)]
    public static partial int FPDF_SaveAsCopy(nint document, FileWrite* write, uint flags);
}
