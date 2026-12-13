namespace Heracles.Editor;

/// <summary>How wide a table's columns are. Plain arithmetic, with no view in it.</summary>
internal static class TableGeometry
{
    /// <summary>
    /// The narrowest and the widest a column that sizes itself asks for.
    /// Past the widest, its text wraps.
    /// </summary>
    public const double Minimum = 80;
    public const double Maximum = 320;

    /// <summary>The narrowest a column can be dragged to.</summary>
    public const double LeastStored = 40;

    /// <summary>
    /// The width of each column, in whole units.
    ///
    /// A column with a stored width has it. Each of the others asks for
    /// what its longest cell needs on one line (<paramref name="natural"/>),
    /// held between the minimum and the maximum, and they share out in
    /// proportion any room that is left of <paramref name="available"/>. A
    /// table that needs more than the room there is keeps its widths, and
    /// is wider than the room.
    ///
    /// There are as many columns as <paramref name="natural"/> has entries.
    /// </summary>
    public static double[] ColumnWidths(IReadOnlyList<double?> stored, IReadOnlyList<double> natural, double available)
    {
        var sizesItself = new List<int>();
        var widths = new double[natural.Count];
        for (var index = 0; index < natural.Count; index++)
        {
            if (index < stored.Count && stored[index] is { } kept)
            {
                widths[index] = Round(Math.Max(kept, LeastStored));
                continue;
            }
            sizesItself.Add(index);
            widths[index] = Round(Math.Min(Math.Max(natural[index], Minimum), Maximum));
        }
        var left = Math.Floor(available) - widths.Sum();
        if (left <= 0 || sizesItself.Count == 0) return widths;
        var last = sizesItself[^1];
        var asked = sizesItself.Sum(index => widths[index]);
        var given = 0.0;
        foreach (var index in sizesItself)
        {
            // The last takes what rounding left over, so they add up.
            var share = index == last ? left - given : Math.Floor(left * widths[index] / asked);
            widths[index] += share;
            given += share;
        }
        return widths;
    }

    /// <summary>To the nearest whole, a half going away from nothing, as the Mac rounds.</summary>
    private static double Round(double value) => Math.Round(value, MidpointRounding.AwayFromZero);

    /// <summary>
    /// The index of the last edge at or before a place, among the starts of
    /// rows or of columns. A place before the first or past the last is in
    /// the first or the last.
    /// </summary>
    public static int IndexAt(double place, IReadOnlyList<double> edges)
    {
        var count = edges.Count - 1;
        if (count <= 0) return 0;
        var low = 0;
        var high = count - 1;
        while (low < high)
        {
            var middle = (low + high + 1) / 2;
            if (edges[middle] <= place) low = middle;
            else high = middle - 1;
        }
        return low;
    }
}
