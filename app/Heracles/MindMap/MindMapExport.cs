using System.Windows.Media;
using System.Windows.Media.Imaging;
using Heracles.Pdf;
using Heracles.Whiteboard;

namespace Heracles.MindMap;

/// <summary>
/// What a map is exported as, from the File menu. Markdown is not here: a
/// map goes out as Markdown by the same item a page does.
/// </summary>
internal enum MapExport
{
    Pdf,
    Png,
    Opml,
}

internal static class MapExports
{
    public static string FileExtension(this MapExport kind) => kind switch
    {
        MapExport.Pdf => "pdf",
        MapExport.Png => "png",
        _ => "opml",
    };

    /// <summary>The save dialog's title.</summary>
    public static string Title(this MapExport kind) => kind switch
    {
        MapExport.Pdf => "Export Mind Map as PDF",
        MapExport.Png => "Export Mind Map as PNG",
        _ => "Export Mind Map as OPML",
    };

    public static string Filter(this MapExport kind) => kind switch
    {
        MapExport.Pdf => "PDF|*.pdf",
        MapExport.Png => "PNG picture|*.png",
        _ => "OPML outline|*.opml",
    };

    /// <summary>The command of the map's that asks for it.</summary>
    public static MapCommandKind Command(this MapExport kind) => kind switch
    {
        MapExport.Pdf => MapCommandKind.ExportPdf,
        MapExport.Png => MapCommandKind.ExportPng,
        _ => MapCommandKind.ExportOpml,
    };
}

// A map written out: the whole map as a map, as it looks, with a margin
// round it, whatever the pane shows. It is laid out and drawn apart from
// the pane, straight into a drawing, so that the pane's layout, selection,
// place and zoom are never changed and nothing flickers. A picture is that
// drawing painted, and a PDF is that drawing written out piece by piece,
// its titles as text, as a whiteboard's is.
internal sealed partial class MindMapController
{
    /// <summary>
    /// The whole map laid out as a map, and the page that holds it: its
    /// bounds and the margin. Folded branches stay folded.
    /// </summary>
    private (MapLayout Layout, Dictionary<string, TopicBox> Boxes, Rect Page)? ExportLayout(double margin)
    {
        var made = MakeLayout(null, null);
        // A topic is measured by its picture: one that came only now is
        // laid out again at its size. One that has not come is the grey
        // stand-in, as on the screen.
        if (AskForPictures(made.Pictures)) made = MakeLayout(null, null);
        if (made.Layout.Bounds is not { IsEmpty: false, Width: > 0, Height: > 0 } bounds) return null;
        var left = Math.Floor(bounds.Left - margin);
        var top = Math.Floor(bounds.Top - margin);
        var page = new Rect(left, top, Math.Ceiling(bounds.Right + margin) - left, Math.Ceiling(bounds.Bottom + margin) - top);
        return (made.Layout, made.Boxes, page);
    }

    /// <summary>
    /// The map as one drawing, in the layout's own measure, in the colours
    /// of the light or of the dark, with nothing of the screen's on it.
    /// </summary>
    internal DrawingGroup Picture(MapLayout layout, IReadOnlyDictionary<string, TopicBox> boxes, MapColours colours)
    {
        var picture = new DrawingGroup();
        // Titles are set in the measurer's colours: those of what is being
        // drawn, for as long as it is drawn.
        var shown = Measurer.Colours;
        Measurer.Colours = colours;
        try
        {
            using var context = picture.Open();
            new MapDrawing(this, layout, boxes, colours).DrawMap(context);
        }
        finally
        {
            Measurer.Colours = shown;
        }
        return picture;
    }

    /// <summary>
    /// The map as one page of PDF. Its titles are text. It has no paper of
    /// its own, for it is to be printed, and so it is drawn in the light's
    /// colours whatever the window's: dark text on whatever it is printed on.
    /// </summary>
    public byte[]? PdfData(double margin = 40)
    {
        if (ExportLayout(margin) is not var (layout, boxes, page)) return null;
        var picture = Picture(layout, boxes, MapColours.Light);
        try
        {
            using var builder = new PdfBuilder();
            builder.BeginPage(page.Width, page.Height);
            // Its titles are short and far apart: each is kept whole, to be read as it is written.
            new PdfDrawing(builder) { RunsStayWhole = true }.Write(picture, new Matrix(1, 0, 0, 1, -page.X, -page.Y), 1, null);
            using var written = new MemoryStream();
            return builder.Save(written) ? written.ToArray() : null;
        }
        catch (Exception error) when (error is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
        {
            // The library that writes PDFs is beside the program. Without it there is none.
            Log.Info("mind map: the PDF writer could not be loaded: " + error.GetType().Name);
            return null;
        }
    }

    /// <summary>
    /// The map as a picture, <paramref name="scale"/> pixels to a unit,
    /// and smaller than that if it would be more than
    /// <paramref name="limit"/> pixels on a side. It is on the canvas's
    /// paper, in the canvas's colours, as a whiteboard's picture is.
    /// </summary>
    public byte[]? PngData(double margin = 40, double scale = 2, double limit = 8000)
    {
        if (ExportLayout(margin) is not var (layout, boxes, page)) return null;
        scale = Math.Min(scale, limit / Math.Max(page.Width, page.Height));
        var width = Math.Max((int)Math.Round(page.Width * scale), 1);
        var height = Math.Max((int)Math.Round(page.Height * scale), 1);
        var picture = Picture(layout, boxes, Colours);
        var painted = new DrawingVisual();
        using (var context = painted.RenderOpen())
        {
            context.PushTransform(new ScaleTransform(scale, scale));
            context.DrawRectangle(MapColours.Brush(Colours.Paper), null, new Rect(0, 0, page.Width, page.Height));
            context.PushTransform(new TranslateTransform(-page.X, -page.Y));
            context.DrawDrawing(picture);
        }
        var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(painted);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var written = new MemoryStream();
        encoder.Save(written);
        return written.ToArray();
    }
}
