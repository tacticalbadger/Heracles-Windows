namespace Heracles.Pdf;

/// <summary>
/// Where a PDF's pages lie, one under another, at a zoom: arithmetic, with
/// no view in it.
///
/// A page's size is in points, 72 to the inch. The screen's units are 96 to
/// the inch, so at true size a point is one and a third of them.
/// </summary>
internal sealed class PdfLayout
{
    /// <summary>Room between one page and the next, and round them all.</summary>
    public const double Gap = 12;
    public const double Margin = 16;

    /// <summary>The screen's units to a point, at true size.</summary>
    public const double TrueSize = 96.0 / 72.0;

    /// <summary>From a tenth of the page's size to eight times it.</summary>
    public const double Least = 0.1;
    public const double Most = 8;

    /// <summary>What a step of zooming in multiplies by.</summary>
    public const double Step = 1.25;

    private readonly Size[] pages;
    private readonly double[] tops;

    /// <summary>How far it is zoomed: 1 is true size.</summary>
    public double Scale { get; }

    /// <summary>How wide and how tall the pages are together, with the room round them.</summary>
    public Size Extent { get; }

    /// <param name="pages">Each page's size, in points.</param>
    /// <param name="scale">1 is true size.</param>
    /// <param name="width">How wide what shows them is: pages narrower than it stand in its middle.</param>
    public PdfLayout(IReadOnlyList<Size> pages, double scale, double width)
    {
        this.pages = [.. pages];
        Scale = Held(scale);
        var unit = Scale * TrueSize;
        tops = new double[this.pages.Length];
        var y = Margin;
        var widest = 0.0;
        for (var index = 0; index < this.pages.Length; index++)
        {
            tops[index] = y;
            y += Math.Round(this.pages[index].Height * unit) + Gap;
            widest = Math.Max(widest, Math.Round(this.pages[index].Width * unit));
        }
        var across = Math.Max(widest + Margin * 2, Math.Max(width, 0));
        Extent = new Size(across, this.pages.Length == 0 ? 0 : y - Gap + Margin);
    }

    public int PageCount => pages.Length;

    public static double Held(double scale) => double.IsFinite(scale) ? Math.Clamp(scale, Least, Most) : 1;

    /// <summary>The zoom at which the widest page is as wide as what shows it.</summary>
    public static double FitWidth(IReadOnlyList<Size> pages, double width)
    {
        var widest = pages.Count == 0 ? 0 : pages.Max(page => page.Width);
        if (widest <= 0 || width <= Margin * 2) return 1;
        return Held((width - Margin * 2) / (widest * TrueSize));
    }

    /// <summary>Where a page is drawn. Nothing for a page that is not there.</summary>
    public Rect Frame(int index)
    {
        if (index < 0 || index >= pages.Length) return Rect.Empty;
        var unit = Scale * TrueSize;
        var width = Math.Round(pages[index].Width * unit);
        var height = Math.Round(pages[index].Height * unit);
        return new Rect(Math.Round((Extent.Width - width) / 2), tops[index], width, height);
    }

    /// <summary>
    /// The page at a height: the one drawn there, or where that is between
    /// two, the one above. Before the first is the first, past the last the
    /// last. Less than nothing when there are no pages.
    /// </summary>
    public int PageAt(double y)
    {
        if (pages.Length == 0) return -1;
        var low = 0;
        var high = pages.Length - 1;
        while (low < high)
        {
            var middle = (low + high + 1) / 2;
            if (tops[middle] <= y) low = middle;
            else high = middle - 1;
        }
        return low;
    }

    /// <summary>The pages any of which shows between two heights, first and last.</summary>
    public (int First, int Last) PagesBetween(double top, double bottom)
    {
        if (pages.Length == 0) return (0, -1);
        var first = PageAt(top);
        // The page above a gap ends before the gap does.
        if (Frame(first).Bottom < top && first + 1 < pages.Length) first++;
        return (first, Math.Max(PageAt(bottom), first));
    }

    /// <summary>A place on a page, in points from its top left, from a place among the pages.</summary>
    public Point OnPage(int index, Point shown)
    {
        var frame = Frame(index);
        var unit = Scale * TrueSize;
        return new Point((shown.X - frame.Left) / unit, (shown.Y - frame.Top) / unit);
    }

    /// <summary>A frame on a page, in points, as it lies among the pages.</summary>
    public Rect Shown(int index, Rect onPage)
    {
        var frame = Frame(index);
        var unit = Scale * TrueSize;
        return new Rect(frame.Left + onPage.Left * unit, frame.Top + onPage.Top * unit, onPage.Width * unit, onPage.Height * unit);
    }
}
