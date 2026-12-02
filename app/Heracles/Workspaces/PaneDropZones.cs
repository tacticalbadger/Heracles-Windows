namespace Heracles.Workspaces;

/// <summary>
/// Where a pane or a tab held over a pane would land, from where the pointer
/// is in it. Plain arithmetic, apart from any view.
///
/// The outer three tenths of a pane on each side lead to that side, and the
/// middle leads into the pane. Where the pane's edge is also the edge of a
/// group of panes, a band along that edge leads to the side of the group:
/// one band for each group, the outermost nearest the edge.
/// </summary>
internal static class PaneDropZones
{
    /// <summary>How much of a pane's width or height leads to each side.</summary>
    public const double EdgeShare = 0.3;

    /// <summary>How deep a group's band is, where there is room.</summary>
    public const double GroupBand = 24;

    /// <summary>
    /// <paramref name="point"/> is measured from the pane's top left.
    /// <paramref name="groups"/> answers <see cref="PaneTree.Groups"/> for
    /// this pane.
    /// </summary>
    public static PaneDropPlace Place(Point point, Size size, string leafId, Func<SplitTarget, IReadOnlyList<string>> groups)
    {
        if (size.IsEmpty || size.Width <= 0 || size.Height <= 0) return new PaneDropPlace.Tabs(leafId);
        var across = size.Width * EdgeShare;
        var down = size.Height * EdgeShare;
        // Each side, how far in from it the point is, and how deep its edge is.
        (SplitTarget Side, double Distance, double Depth)[] edges =
        [
            (SplitTarget.Left, point.X, across), (SplitTarget.Right, size.Width - point.X, across),
            (SplitTarget.Up, point.Y, down), (SplitTarget.Down, size.Height - point.Y, down),
        ];
        // In a corner, the side the point is nearest as a share of its edge.
        var within = edges.Where(edge => edge.Distance < edge.Depth).ToList();
        if (within.Count == 0) return new PaneDropPlace.Tabs(leafId);
        var nearest = within.MinBy(edge => edge.Distance / edge.Depth);

        var outermostFirst = groups(nearest.Side).Skip(1).Reverse().ToList();
        if (outermostFirst.Count > 0)
        {
            // The bands together never take more than half the edge, so the
            // pane's own side can always be reached.
            var band = Math.Min(GroupBand, nearest.Depth / (2 * outermostFirst.Count));
            var index = (int)(Math.Max(nearest.Distance, 0) / band);
            if (index < outermostFirst.Count) return new PaneDropPlace.Beside(outermostFirst[index], nearest.Side);
        }
        return new PaneDropPlace.Beside(leafId, nearest.Side);
    }

    /// <summary>
    /// The part of a pane or a split to tint for a place: the half that would
    /// be taken, or all of a pane something would join. Null when the place
    /// is somewhere else.
    /// </summary>
    public static Rect? Tint(PaneDropPlace? place, string nodeId, Size size) => place switch
    {
        PaneDropPlace.Tabs tabs when tabs.LeafId == nodeId => new Rect(size),
        PaneDropPlace.Beside beside when beside.NodeId == nodeId => beside.Side switch
        {
            SplitTarget.Left => new Rect(0, 0, size.Width / 2, size.Height),
            SplitTarget.Right => new Rect(size.Width / 2, 0, size.Width / 2, size.Height),
            SplitTarget.Up => new Rect(0, 0, size.Width, size.Height / 2),
            _ => new Rect(0, size.Height / 2, size.Width, size.Height / 2),
        },
        _ => null,
    };

    /// <summary>The node a place is on: the pane something would join, or what it would go beside.</summary>
    public static string NodeOf(PaneDropPlace place) => place switch
    {
        PaneDropPlace.Tabs tabs => tabs.LeafId,
        PaneDropPlace.Beside beside => beside.NodeId,
        _ => "",
    };
}
