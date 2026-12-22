using System.Windows.Media;
using System.Windows.Media.Imaging;
using Heracles.Pdf;

namespace Heracles.Whiteboard;

/// <summary>What a board is exported as.</summary>
internal enum BoardExport
{
    Pdf,
    Png,
}

internal static class BoardExports
{
    public static string FileExtension(this BoardExport kind) => kind == BoardExport.Pdf ? "pdf" : "png";

    public static string Title(this BoardExport kind) => kind == BoardExport.Pdf ? "Export Whiteboard as PDF" : "Export Whiteboard as PNG";

    public static string Filter(this BoardExport kind) => kind == BoardExport.Pdf ? "PDF|*.pdf" : "PNG picture|*.png";
}

// A board written out: everything on it with a margin round it, as it
// looks, without what is only the screen's (the selection, the dots).
//
// The Mac asks its canvas for itself as a PDF or as a bitmap. Here the
// board is first taken down as a drawing: what every view on it has drawn,
// each in its place. A picture is that drawing painted, and a PDF is that
// drawing written out piece by piece, its text as text.
internal sealed partial class WhiteboardController
{
    /// <summary>
    /// What is exported: everything on the board and a margin. Null for a
    /// board with nothing on it.
    /// </summary>
    private Rect? ExportRect(double margin)
    {
        if (Document.Bounds(Layout) is not { } bounds) return null;
        var left = Math.Floor(bounds.Left - margin);
        var top = Math.Floor(bounds.Top - margin);
        return new Rect(left, top, Math.Ceiling(bounds.Right + margin) - left, Math.Ceiling(bounds.Bottom + margin) - top);
    }

    private Color Paper => BoardPalette.Paper(BoardPalette.IsDark(Surface));

    /// <summary>
    /// Everything on the board as one drawing, in the board's measure, with
    /// nothing of the screen's on it.
    /// </summary>
    internal DrawingGroup Picture()
    {
        Surface.UpdateLayout();
        var picture = new DrawingGroup();
        using (var context = picture.Open())
        {
            foreach (var view in Surface.Canvas.Things) Take(view, context);
        }
        return picture;
    }

    /// <summary>Draw what a view and everything in it has drawn, where it stands in its parent.</summary>
    private static void Take(Visual visual, DrawingContext context)
    {
        if (visual is UIElement { Visibility: not Visibility.Visible }) return;
        var pushed = 1;
        var offset = VisualTreeHelper.GetOffset(visual);
        context.PushTransform(new TranslateTransform(offset.X, offset.Y));
        if (VisualTreeHelper.GetTransform(visual) is { } transform)
        {
            context.PushTransform(transform);
            pushed++;
        }
        var opacity = VisualTreeHelper.GetOpacity(visual);
        if (opacity < 1)
        {
            context.PushOpacity(opacity);
            pushed++;
        }
        if (VisualTreeHelper.GetClip(visual) is { } clip)
        {
            context.PushClip(clip);
            pushed++;
        }
        if (VisualTreeHelper.GetDrawing(visual) is { } drawn) context.DrawDrawing(drawn);
        var children = VisualTreeHelper.GetChildrenCount(visual);
        for (var index = 0; index < children; index++)
        {
            if (VisualTreeHelper.GetChild(visual, index) is Visual child) Take(child, context);
        }
        for (; pushed > 0; pushed--) context.Pop();
    }

    /// <summary>
    /// The board as a picture, <paramref name="scale"/> pixels to a unit,
    /// and smaller than that if it would be more than
    /// <paramref name="limit"/> pixels on a side.
    /// </summary>
    public byte[]? PngData(double margin = 40, double scale = 2, double limit = 8000)
    {
        if (ExportRect(margin) is not { } rect) return null;
        scale = Math.Min(scale, limit / Math.Max(rect.Width, rect.Height));
        var width = Math.Max((int)Math.Round(rect.Width * scale), 1);
        var height = Math.Max((int)Math.Round(rect.Height * scale), 1);
        var picture = Picture();
        var painted = new DrawingVisual();
        using (var context = painted.RenderOpen())
        {
            context.PushTransform(new ScaleTransform(scale, scale));
            context.DrawRectangle(BoardPalette.Frozen(Paper), null, new Rect(0, 0, rect.Width, rect.Height));
            context.PushTransform(new TranslateTransform(-rect.X, -rect.Y));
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

    /// <summary>The board as one page of PDF. Its text is text.</summary>
    public byte[]? PdfData(double margin = 40)
    {
        if (ExportRect(margin) is not { } rect) return null;
        var picture = Picture();
        try
        {
            using var builder = new PdfBuilder();
            builder.BeginPage(rect.Width, rect.Height);
            builder.Shape(new RectangleGeometry(new Rect(0, 0, rect.Width, rect.Height)), Paper, null);
            new PdfDrawing(builder).Write(picture, new Matrix(1, 0, 0, 1, -rect.X, -rect.Y), 1, null);
            using var written = new MemoryStream();
            return builder.Save(written) ? written.ToArray() : null;
        }
        catch (Exception error) when (error is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
        {
            // The library that writes PDFs is beside the program. Without it there is none.
            Log.Info("whiteboard: the PDF writer could not be loaded: " + error.GetType().Name);
            return null;
        }
    }
}

/// <summary>
/// Writes a drawing into a PDF piece by piece: an outline as an outline, a
/// picture as a picture, and text as text, in its own font, so that a
/// reader can select it and find it.
/// </summary>
internal sealed class PdfDrawing(PdfBuilder builder)
{
    /// <summary>
    /// A font's file is put into the PDF whole. One bigger than this (the
    /// emoji's, a collection of an East Asian script's) is not: its text is
    /// written as the outlines of its letters.
    /// </summary>
    public const long LargestFont = 4 * 1024 * 1024;

    private readonly Dictionary<string, byte[]?> fonts = [];

    /// <summary>How many runs of text were written as text, and how many as outlines.</summary>
    public int RunsAsText { get; private set; }

    public int RunsAsOutlines { get; private set; }

    /// <summary>
    /// Write each run of text as the outlines of its letters, with the
    /// run under them as one piece of text that is not drawn: for a page of
    /// short pieces of text far apart, which a reader would otherwise read
    /// a letter to a line. A mind map asks for it.
    /// </summary>
    public bool RunsStayWhole { get; init; }

    /// <param name="placing">Takes a place in the drawing to a place on the page.</param>
    /// <param name="clip">What is wholly outside this, on the page, is left out.</param>
    public void Write(Drawing drawing, Matrix placing, double opacity, Rect? clip)
    {
        switch (drawing)
        {
            case DrawingGroup group:
            {
                var inner = group.Transform is { } transform ? transform.Value * placing : placing;
                var within = clip;
                if (group.ClipGeometry is { } clipped)
                {
                    var bounds = clipped.Bounds;
                    bounds.Transform(inner);
                    within = within is { } had ? Rect.Intersect(had, bounds) : bounds;
                    if (within is { IsEmpty: true }) return;
                }
                foreach (var child in group.Children) Write(child, inner, opacity * group.Opacity, within);
                break;
            }
            case GeometryDrawing shape when shape.Geometry is { } geometry:
            {
                if (Outside(geometry.GetRenderBounds(shape.Pen), placing, clip)) return;
                var fill = ColourOf(shape.Brush, opacity);
                var stroke = shape.Pen is { Thickness: > 0 } pen ? ColourOf(pen.Brush, opacity) : null;
                builder.Shape(Placed(geometry, placing), fill, stroke, (shape.Pen?.Thickness ?? 0) * Scale(placing));
                break;
            }
            case GlyphRunDrawing text when text.GlyphRun is { } run:
                if (Outside(run.ComputeAlignmentBox(), new Matrix(1, 0, 0, 1, run.BaselineOrigin.X, run.BaselineOrigin.Y) * placing, clip)) return;
                WriteText(run, ColourOf(text.ForegroundBrush, opacity) ?? Colors.Black, placing);
                break;
            case ImageDrawing image when image.ImageSource is BitmapSource bitmap:
            {
                if (Outside(image.Rect, placing, clip)) return;
                var frame = image.Rect;
                frame.Transform(placing);
                builder.Picture(bitmap, frame);
                break;
            }
            case ImageDrawing image when image.ImageSource is DrawingImage { Drawing: { } inside }:
            {
                // A drawing shown as a picture: fitted to the picture's frame.
                var bounds = inside.Bounds;
                if (bounds.IsEmpty || bounds.Width <= 0 || bounds.Height <= 0 || Outside(image.Rect, placing, clip)) return;
                var fit = new Matrix(1, 0, 0, 1, -bounds.X, -bounds.Y);
                fit.Scale(image.Rect.Width / bounds.Width, image.Rect.Height / bounds.Height);
                fit.Translate(image.Rect.X, image.Rect.Y);
                Write(inside, fit * placing, opacity, clip);
                break;
            }
        }
    }

    private static bool Outside(Rect bounds, Matrix placing, Rect? clip)
    {
        if (clip is not { } within || bounds.IsEmpty) return false;
        bounds.Transform(placing);
        return !bounds.IntersectsWith(within);
    }

    /// <summary>How much bigger a length is on the page than in the drawing.</summary>
    private static double Scale(Matrix placing) => Math.Sqrt(Math.Abs(placing.Determinant));

    private static Geometry Placed(Geometry geometry, Matrix placing)
    {
        var placed = geometry.Clone();
        placed.Transform = new MatrixTransform((geometry.Transform?.Value ?? Matrix.Identity) * placing);
        return placed;
    }

    /// <summary>The one colour a brush is, thinned. Null for no brush, and for one that is not a colour.</summary>
    private static Color? ColourOf(Brush? brush, double opacity)
    {
        Color colour;
        switch (brush)
        {
            case SolidColorBrush solid:
                colour = solid.Color;
                break;
            case GradientBrush { GradientStops.Count: > 0 } gradient:
                colour = gradient.GradientStops[0].Color;
                break;
            default:
                return null;
        }
        var alpha = colour.A * brush.Opacity * opacity;
        if (alpha < 0.5) return null;
        return Color.FromArgb((byte)Math.Clamp(Math.Round(alpha), 0, 255), colour.R, colour.G, colour.B);
    }

    private byte[]? FontOf(GlyphTypeface face)
    {
        Uri address;
        try { address = face.FontUri; }
        catch (Exception error) when (error is InvalidOperationException or NotSupportedException or IOException) { return null; }
        var key = address.ToString();
        if (fonts.TryGetValue(key, out var known)) return known;
        byte[]? bytes = null;
        try
        {
            if (address.IsFile && !address.LocalPath.EndsWith(".ttc", StringComparison.OrdinalIgnoreCase)
                && new FileInfo(address.LocalPath) is { Exists: true, Length: <= LargestFont })
            {
                bytes = File.ReadAllBytes(address.LocalPath);
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            // A font that cannot be read is drawn as outlines.
        }
        fonts[key] = bytes;
        return bytes;
    }

    private void WriteText(GlyphRun run, Color colour, Matrix placing)
    {
        // Text that stands upright, left to right, at one size both ways,
        // is written as text. Anything else as the outlines of its letters.
        var upright = Math.Abs(placing.M12) < 1e-6 && Math.Abs(placing.M21) < 1e-6 && placing.M11 > 0
            && Math.Abs(placing.M11 - placing.M22) < 1e-6 && !run.IsSideways && (run.BidiLevel & 1) == 0;
        var raised = run.GlyphOffsets is { Count: > 0 } offsets && offsets.Any(offset => Math.Abs(offset.Y) > 0.01);
        if (upright && !raised && FontOf(run.GlyphTypeface) is { } font)
        {
            var scale = placing.M11;
            var origin = placing.Transform(run.BaselineOrigin);
            if (RunsStayWhole
                && builder.HiddenText(
                    font, run.GlyphTypeface.FontUri.ToString(), [.. run.GlyphIndices], origin.X, origin.Y, run.FontRenderingEmSize * scale))
            {
                RunsAsText++;
                builder.Shape(Placed(run.BuildGeometry(), placing), colour, null);
                return;
            }
            var glyphs = new List<(ushort Glyph, double Offset)>(run.GlyphIndices.Count);
            double along = 0;
            for (var index = 0; index < run.GlyphIndices.Count; index++)
            {
                var shift = run.GlyphOffsets is { Count: > 0 } moved && index < moved.Count ? moved[index].X : 0;
                glyphs.Add((run.GlyphIndices[index], (along + shift) * scale));
                if (index < run.AdvanceWidths.Count) along += run.AdvanceWidths[index];
            }
            if (builder.Glyphs(font, run.GlyphTypeface.FontUri.ToString(), glyphs, origin.X, origin.Y, run.FontRenderingEmSize * scale, colour))
            {
                RunsAsText++;
                return;
            }
        }
        RunsAsOutlines++;
        builder.Shape(Placed(run.BuildGeometry(), placing), colour, null);
    }
}
