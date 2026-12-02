using System.Windows.Controls;
using System.Windows.Media;

namespace Heracles.Workspaces;

/// <summary>
/// Lies over a pane's note and takes a pane or a tab let go there. It is in
/// the pointer's way only while one is being dragged in this window
/// (<see cref="IsTaking"/>): a pane with this in the way takes no clicks.
///
/// It is over the note, and so in front of everything in the note that takes
/// drags of its own: a board's columns, an editor's blocks. Where the pointer
/// leads is asked of <see cref="PaneDropZones"/>, and what becomes of the drag
/// is the window's business (<see cref="Workspace"/>). The three things a
/// drag does here are plain methods, so a test can do them with no mouse.
/// </summary>
internal sealed class PaneDropView : Border
{
    private readonly Workspace workspace;
    private readonly string leafId;

    /// <summary>The place this view last had shown, to take back when the drag leaves it.</summary>
    private PaneDropPlace? shown;

    public PaneDropView(Workspace workspace, string leafId)
    {
        this.workspace = workspace;
        this.leafId = leafId;
        // Nothing is drawn, and all of it is in the way: a border with no
        // background at all lets the pointer through.
        Background = Brushes.Transparent;
        AllowDrop = true;
        IsHitTestVisible = false;

        DragEnter += (_, e) => Over(e);
        DragOver += (_, e) => Over(e);
        DragLeave += (_, e) =>
        {
            Leave();
            e.Handled = true;
        };
        Drop += (_, e) =>
        {
            LetGo(e.GetPosition(this));
            e.Handled = true;
        };
    }

    /// <summary>Whether it is in the pointer's way. Only for as long as a drag lasts.</summary>
    public bool IsTaking
    {
        get => IsHitTestVisible;
        set
        {
            IsHitTestVisible = value;
            if (!value) shown = null;
        }
    }

    private void Over(DragEventArgs e)
    {
        e.Effects = Hover(e.GetPosition(this)) ? DragDropEffects.Move : DragDropEffects.None;
        e.Handled = true;
    }

    /// <summary>Where a point leads in this pane, measured from the view's top left.</summary>
    internal PaneDropPlace PlaceAt(Point point) =>
        PaneDropZones.Place(point, RenderSize, leafId, side => workspace.Tree.Groups(leafId, side));

    /// <summary>The pointer is at a point: whether what is dragged may land where that leads, which is then shown.</summary>
    internal bool Hover(Point point)
    {
        var place = PlaceAt(point);
        if (!workspace.HoverPaneDrag(place))
        {
            shown = null;
            return false;
        }
        shown = place;
        return true;
    }

    /// <summary>The pointer has left: what this view had shown is taken back.</summary>
    internal void Leave()
    {
        if (shown is { } place) workspace.LeavePaneDrop(place);
        shown = null;
    }

    /// <summary>It was let go at a point. Returns whether it landed.</summary>
    internal bool LetGo(Point point)
    {
        shown = null;
        return workspace.DropPaneDrag(PlaceAt(point));
    }
}

/// <summary>
/// The tint over a pane or a group of panes that shows where what is dragged
/// would land: the half it would take, or all of a pane it would join. It
/// takes no clicks and no drags: what is under it has to be found through it.
/// </summary>
internal sealed class PaneDropTint : Border
{
    /// <summary>How far in from the edges of what it covers the tint is drawn.</summary>
    public const double Inset = 3;

    public PaneDropTint()
    {
        CornerRadius = new CornerRadius(6);
        Background = Ui.Accent(0.18);
        BorderBrush = Ui.Accent(1);
        BorderThickness = new Thickness(2);
        IsHitTestVisible = false;
        Visibility = Visibility.Collapsed;
    }

    /// <summary>Where it is drawn, in the layer it lies in. Null while nothing is tinted.</summary>
    public Rect? Frame { get; private set; }

    /// <summary>Draw it over a part of the layer, or over nothing.</summary>
    public void Show(Rect? part)
    {
        if (part is { } rect && rect.Width > 2 * Inset && rect.Height > 2 * Inset)
        {
            rect.Inflate(-Inset, -Inset);
            Frame = rect;
            Canvas.SetLeft(this, rect.X);
            Canvas.SetTop(this, rect.Y);
            Width = rect.Width;
            Height = rect.Height;
            Visibility = Visibility.Visible;
        }
        else
        {
            Frame = null;
            Visibility = Visibility.Collapsed;
        }
    }
}

/// <summary>What a pane is picked up by, at the start of its row of tabs.</summary>
internal static class PaneGrip
{
    /// <summary>
    /// Arrows four ways, from the system's icon font. Written as a number:
    /// the character is one an editor does not show (see the notes).
    /// </summary>
    public static readonly string Glyph = ((char)0xE7C2).ToString();

    public const string Tip = "Drag to move this pane";

    public const string Name = "Move Pane";
}
