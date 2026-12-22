using System.Windows;

namespace Heracles.Tests;

/// <summary>
/// What is in view of a canvas: the Mac's CanvasViewportTests.swift, as far
/// as a canvas with no scroll view has them.
/// </summary>
public sealed class CanvasViewportTests
{
    /// <summary>A viewport in a pane 800 by 600, with this on its canvas.</summary>
    private static (CanvasViewport Viewport, Func<int> Moves) Make(Rect? content = null, Size? pane = null)
    {
        var moves = 0;
        var viewport = new CanvasViewport { PaneSize = () => pane ?? new Size(800, 600), ContentBounds = () => content };
        viewport.Moved = () => moves++;
        return (viewport, () => moves);
    }

    private static bool Near(double a, double b) => Math.Abs(a - b) < 0.001;

    [Fact]
    public void ItFitsWhatIsOnItNoCloserThanTrueSize()
    {
        // Something small: shown at its true size, in the middle.
        var (small, _) = Make(new Rect(100, 100, 200, 100));
        small.ZoomToFit();
        Assert.Equal(1, small.Zoom);
        Assert.True(Near(small.Visible.X + small.Visible.Width / 2, 200) && Near(small.Visible.Y + small.Visible.Height / 2, 150));

        // Something big: made small enough to show whole, with its margin.
        var (big, _) = Make(new Rect(0, 0, 3920, 1000));
        big.ZoomToFit();
        Assert.True(Near(big.Zoom, 0.2));
        Assert.True(big.Visible.Contains(new Rect(-40, -40, 4000, 1080)));

        // Nothing: the origin in the middle, at true size.
        var (empty, _) = Make();
        empty.ZoomTo(2, null);
        empty.ZoomToFit();
        Assert.Equal(1, empty.Zoom);
        Assert.Equal(new Point(-400, -300), empty.Origin);
    }

    [Fact]
    public void ZoomKeepsThePointUnderItStill()
    {
        var (viewport, _) = Make();
        viewport.Center(new Point(500, 400));
        var anchor = new Point(620, 430);
        var before = viewport.InPane(anchor);
        viewport.ZoomTo(2.5, anchor);
        Assert.Equal(2.5, viewport.Zoom);
        var after = viewport.InPane(anchor);
        Assert.True(Near(before.X, after.X) && Near(before.Y, after.Y));
        // With no point given, the middle of what is in view stays.
        var middle = new Point(viewport.Visible.X + viewport.Visible.Width / 2, viewport.Visible.Y + viewport.Visible.Height / 2);
        viewport.ZoomOut();
        Assert.True(Near(viewport.Zoom, 2));
        Assert.True(Near(viewport.Visible.X + viewport.Visible.Width / 2, middle.X) && Near(viewport.Visible.Y + viewport.Visible.Height / 2, middle.Y));
        // Never closer than four times, or further than a tenth.
        viewport.ZoomTo(100, null);
        Assert.Equal(CanvasViewport.MostZoom, viewport.Zoom);
        viewport.ZoomTo(0.001, null);
        Assert.Equal(CanvasViewport.LeastZoom, viewport.Zoom);
        // The wheel goes a tenth at a time.
        viewport.ActualSize();
        viewport.ScrollZoom(0.1, anchor);
        Assert.True(Near(viewport.Zoom, 1.1));
    }

    [Fact]
    public void ShowScrollsOnlyAsFarAsItMust()
    {
        var (viewport, moves) = Make();
        viewport.Keep(new Point(0, 0), new Point(0, 0));
        var count = moves();
        // In view already: nothing moves.
        viewport.Show(new Rect(100, 100, 50, 50));
        Assert.Equal(new Point(0, 0), viewport.Origin);
        Assert.Equal(count, moves());
        // Past the right and the bottom: just far enough to bring it in.
        viewport.Show(new Rect(900, 700, 50, 50));
        Assert.Equal(new Point(150, 150), viewport.Origin);
        // Before the left and the top: its top left at the pane's.
        viewport.Show(new Rect(20, 30, 50, 50));
        Assert.Equal(new Point(20, 30), viewport.Origin);
        // Bigger than the view: its top left is brought in.
        viewport.Show(new Rect(1000, 1000, 2000, 2000));
        Assert.Equal(new Point(1000, 1000), viewport.Origin);
    }

    [Fact]
    public void KeepPutsAPointWhereItIsAsked()
    {
        var (viewport, _) = Make();
        viewport.ZoomTo(2, null);
        viewport.Keep(new Point(300, 200), new Point(100, 50));
        var where = viewport.InPane(new Point(300, 200));
        Assert.True(Near(where.X, 100) && Near(where.Y, 50));
        Assert.Equal(new Point(300, 200), viewport.OnCanvas(new Point(100, 50)));
    }

    [Fact]
    public void WithZoomOffItStaysAtTrueSize()
    {
        var (viewport, _) = Make(new Rect(0, 0, 4000, 4000));
        viewport.ZoomTo(2, null);
        viewport.AllowsZoom = false;
        Assert.Equal(1, viewport.Zoom);
        viewport.ZoomIn();
        viewport.ScrollZoom(0.5, new Point(10, 10));
        viewport.ZoomTo(3, null);
        Assert.Equal(1, viewport.Zoom);
        // Fitting only moves to the top left of what is there, with its margin.
        viewport.ZoomToFit();
        Assert.Equal(1, viewport.Zoom);
        Assert.Equal(new Point(-40, -40), viewport.Origin);
        // And where the reader was is put back at true size.
        viewport.Restore(new CanvasPlace(new Point(5, 6), 3));
        Assert.Equal(new CanvasPlace(new Point(5, 6), 1), viewport.Place);
        viewport.AllowsZoom = true;
        viewport.ZoomIn();
        Assert.Equal(CanvasViewport.ZoomStep, viewport.Zoom);
    }

    [Fact]
    public void AListMovesOnlyUpAndDownAsFarAsItsRows()
    {
        // Rows from (0, 0) to 2,000 down, in a pane 600 tall, 24 in from its top left.
        var (viewport, _) = Make(new Rect(0, 0, 300, 2000));
        viewport.AllowsZoom = false;
        viewport.ListInset = new Size(24, 24);
        Assert.Equal(new Point(-24, -24), viewport.Origin);
        // Never sideways, and not above the first row.
        viewport.Pan(new Vector(500, -900));
        Assert.Equal(new Point(-24, -24), viewport.Origin);
        viewport.Pan(new Vector(0, 300));
        Assert.Equal(new Point(-24, 276), viewport.Origin);
        // No further than the last row, and the inset under it.
        viewport.Pan(new Vector(0, 90_000));
        Assert.Equal(new Point(-24, 2024 - 600), viewport.Origin);
        // Rows shorter than the pane do not move at all.
        var (few, _) = Make(new Rect(0, 0, 300, 100));
        few.ListInset = new Size(24, 24);
        few.Pan(new Vector(0, 50));
        Assert.Equal(new Point(-24, -24), few.Origin);
        // The endless canvas again: it goes anywhere.
        viewport.ListInset = null;
        viewport.Pan(new Vector(500, 0));
        Assert.Equal(476, viewport.Origin.X);
    }

    [Fact]
    public void ACanvasIsPlacedOnceItsPaneHasASize()
    {
        Size pane = default;
        Rect? content = new Rect(0, 0, 4000, 3000);
        var moves = 0;
        var viewport = new CanvasViewport { PaneSize = () => pane, ContentBounds = () => content, Moved = () => moves++ };
        viewport.PlaceFresh();
        // Not before the pane has a size.
        Assert.True(viewport.IsWaitingToBePlaced);
        Assert.Equal(0, moves);
        pane = new Size(800, 600);
        viewport.PlaceIfPossible();
        Assert.False(viewport.IsWaitingToBePlaced);
        Assert.True(viewport.Zoom < 1 && viewport.Visible.Contains(content.Value));
        // Once: a later call leaves the reader where they are.
        viewport.Pan(new Vector(100, 0));
        var where = viewport.Place;
        viewport.PlaceIfPossible();
        Assert.Equal(where, viewport.Place);
        // Back where the reader was.
        viewport.Restore(new CanvasPlace(new Point(7, 8), 2));
        Assert.Equal(new CanvasPlace(new Point(7, 8), 2), viewport.Place);
    }

    [Fact]
    public void MovedIsToldOfAMoveAndOfAZoom()
    {
        var (viewport, moves) = Make();
        viewport.Pan(new Vector(10, 0));
        Assert.Equal(1, moves());
        viewport.ZoomIn();
        Assert.Equal(2, moves());
        viewport.Center(new Point(0, 0));
        Assert.Equal(3, moves());
        // A move that moves nothing is not told.
        viewport.Pan(new Vector(0, 0));
        Assert.Equal(3, moves());
    }
}
