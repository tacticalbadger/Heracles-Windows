using System.Text.Json;
using System.Windows;
using Heracles.Workspaces;

namespace Heracles.Tests;

/// <summary>What the tree of panes does with a pane or a tab let go somewhere in it.</summary>
public sealed class PaneDropTests
{
    /// <summary>
    /// The tree as text: a leaf is its tabs with the active one starred, a
    /// split is its children in brackets, `h` side by side or `v` stacked.
    /// </summary>
    private static string Shape(PaneNode node) => node switch
    {
        PaneLeaf leaf => "(" + string.Join(" ", leaf.Tabs.Select(tab => tab == leaf.ActiveTab ? tab + "*" : tab)) + ")",
        PaneSplit split => (split.Axis == SplitAxis.Horizontal ? "h" : "v") + "[" + string.Join(" ", split.Children.Select(Shape)) + "]",
        _ => "?",
    };

    private static void Near(double[] expected, IEnumerable<double> actual)
    {
        var got = actual.ToArray();
        Assert.Equal(expected.Length, got.Length);
        for (var index = 0; index < expected.Length; index++) Assert.Equal(expected[index], got[index], 6);
    }

    private static IEnumerable<double> Ratios(PaneNode node) => node is PaneSplit split ? split.Ratios : [];

    private static PaneDrag Pane(string leafId) => new PaneDrag.Pane(leafId);

    private static PaneDrag Tab(string leafId, string noteId) => new PaneDrag.Tab(leafId, noteId);

    private static PaneDropPlace Beside(string nodeId, SplitTarget side) => new PaneDropPlace.Beside(nodeId, side);

    private static PaneDropPlace Tabs(string leafId, int? index = null) => new PaneDropPlace.Tabs(leafId, index);

    /// <summary>A drop that is taken: the tree afterwards.</summary>
    private static PaneTree Drop(PaneTree tree, PaneDrag drag, PaneDropPlace place)
    {
        Assert.True(tree.Accepts(drag, place));
        var next = tree.Dropped(drag, place);
        Assert.NotNull(next);
        return next;
    }

    /// <summary>Three panes, each with the note it is named for: `h[(a*) h[(b*) (c*)]]`.</summary>
    private static (PaneTree Tree, string A, string B, string C) ThreeInARow()
    {
        var tree = new PaneTree().Open("a");
        var a = tree.FocusedLeafId;
        tree = tree.Split(a, SplitTarget.Right, "b", out var b);
        tree = tree.Split(b, SplitTarget.Right, "c", out var c);
        return (tree, a, b, c);
    }

    /// <summary>Two side by side over one: `v[h[(a*) (b*)] (c*)]`. Row is the split that holds the two.</summary>
    private static (PaneTree Tree, string A, string B, string C, string Row) TwoOverOne()
    {
        var made = ThreeInARow();
        var tree = Drop(made.Tree, Pane(made.C), Beside(made.Tree.Root.Id, SplitTarget.Down));
        return (tree, made.A, made.B, made.C, Assert.IsType<PaneSplit>(tree.Root).Children[0].Id);
    }

    /// <summary>Two panes side by side, each with the tabs named, the first of each row showing in the first pane and the last in the second.</summary>
    private static (PaneTree Tree, string One, string Two) TwoPanes(string[] first, string[] second)
    {
        var tree = first.Aggregate(new PaneTree(), (made, note) => made.Open(note));
        var one = tree.FocusedLeafId;
        tree = tree.Activate(first[0], one).Split(one, SplitTarget.Right, second[0], out var two);
        tree = second.Skip(1).Aggregate(tree, (made, note) => made.Open(note, two));
        return (tree, one, two);
    }

    [Fact]
    public void APaneGoesAcrossTheBottomOfTwoSideBySide()
    {
        var (tree, _, _, c) = ThreeInARow();
        Assert.Equal("h[(a*) h[(b*) (c*)]]", Shape(tree.Root));

        tree = Drop(tree, Pane(c), Beside(tree.Root.Id, SplitTarget.Down));

        Assert.Equal("v[h[(a*) (b*)] (c*)]", Shape(tree.Root));
        Near([0.5, 0.5], Ratios(tree.Root));
        Assert.Equal(c, tree.FocusedLeafId); // what was dragged has the focus
        Assert.Equal(new[] { "c" }, tree.Leaf(c)?.Tabs.ToArray()); // and is the pane it was
    }

    [Fact]
    public void APaneBesideAPaneInARowJoinsTheRow()
    {
        var tree = new PaneTree().Open("a");
        var a = tree.FocusedLeafId;
        tree = tree.Split(a, SplitTarget.Right, "b", out var b).Split(b, SplitTarget.Down, "c", out var c);
        Assert.Equal("h[(a*) v[(b*) (c*)]]", Shape(tree.Root));

        tree = Drop(tree, Pane(c), Beside(a, SplitTarget.Left));

        Assert.Equal("h[(c*) (a*) (b*)]", Shape(tree.Root));
        Near([0.25, 0.25, 0.5], Ratios(tree.Root)); // it takes half of the pane it went beside
    }

    [Fact]
    public void APaneBesideAPaneAcrossTheRowMakesASplit()
    {
        var tree = new PaneTree().Open("a");
        var a = tree.FocusedLeafId;
        tree = tree.Split(a, SplitTarget.Right, "b", out var b).Split(b, SplitTarget.Down, "c", out var c);
        tree = Drop(tree, Pane(c), Beside(a, SplitTarget.Left));

        tree = Drop(tree, Pane(b), Beside(a, SplitTarget.Down));
        Assert.Equal("h[(c*) v[(a*) (b*)]]", Shape(tree.Root));
        Near([0.5, 0.5], Ratios(tree.Root)); // the room it left is shared out

        tree = Drop(tree, Pane(c), Beside(a, SplitTarget.Up));
        Assert.Equal("v[(c*) (a*) (b*)]", Shape(tree.Root)); // a row left with one thing in it is that thing
    }

    [Fact]
    public void APaneMovedAlongItsOwnRowKeepsEveryPanesRoom()
    {
        var tree = new PaneTree().Open("a");
        var a = tree.FocusedLeafId;
        tree = tree.Split(a, SplitTarget.Right, "b", out var b).Open("c", b);
        tree = Drop(tree, Tab(b, "c"), Beside(b, SplitTarget.Right));
        Assert.Equal("h[(a*) (b*) (c*)]", Shape(tree.Root));
        var c = tree.FocusedLeafId;
        tree = tree.SetRatios(tree.Root.Id, [0.2, 0.3, 0.5]);

        tree = Drop(tree, Pane(a), Beside(c, SplitTarget.Right));
        Assert.Equal("h[(b*) (c*) (a*)]", Shape(tree.Root));
        Near([0.3, 0.5, 0.2], Ratios(tree.Root)); // it changed places, and nothing changed size

        tree = Drop(tree, Pane(c), Beside(b, SplitTarget.Left));
        Assert.Equal("h[(c*) (b*) (a*)]", Shape(tree.Root));
        Near([0.5, 0.3, 0.2], Ratios(tree.Root));

        // Out of the row, the room it had is shared out as before.
        tree = Drop(tree, Pane(a), Beside(b, SplitTarget.Down));
        Assert.Equal("h[(c*) v[(b*) (a*)]]", Shape(tree.Root));
        Near([0.625, 0.375], Ratios(tree.Root));
    }

    [Fact]
    public void APaneDroppedInAPaneJoinsItsTabs()
    {
        var (tree, one, two) = TwoPanes(["a", "x"], ["b", "y"]);
        Assert.Equal("h[(a* x) (b y*)]", Shape(tree.Root));
        tree = Drop(tree, Pane(two), Tabs(one));
        Assert.Equal("(a x b y*)", Shape(tree.Root));
        Assert.Equal(one, tree.FocusedLeafId);

        (tree, one, two) = TwoPanes(["a", "x"], ["b", "y"]);
        tree = Drop(tree, Pane(two), Tabs(one, 1));
        Assert.Equal("(a b y* x)", Shape(tree.Root));

        (tree, one, two) = TwoPanes(["a", "x"], ["x", "b"]);
        tree = Drop(tree, Pane(two), Tabs(one));
        Assert.Equal("(a x b*)", Shape(tree.Root)); // a note both had is there once
    }

    [Fact]
    public void APaneWithNoTabsDroppedInAPaneOnlyCloses()
    {
        var tree = new PaneTree().Open("a").Open("b");
        var one = tree.FocusedLeafId;
        tree = tree.Activate("a", one).Split(one, SplitTarget.Right, null, out var empty);
        Assert.Equal("h[(a* b) ()]", Shape(tree.Root));

        tree = Drop(tree, Pane(empty), Tabs(one));

        Assert.Equal("(a* b)", Shape(tree.Root)); // and the tab that was showing still is
        Assert.Equal(one, tree.FocusedLeafId);
    }

    [Fact]
    public void ATabBesideAPaneGetsAPaneOfItsOwn()
    {
        var tree = new PaneTree().Open("a").Open("b");
        var pane = tree.FocusedLeafId;

        tree = Drop(tree, Tab(pane, "b"), Beside(pane, SplitTarget.Right));

        Assert.Equal("h[(a*) (b*)]", Shape(tree.Root));
        Assert.NotEqual(pane, tree.FocusedLeafId);
        Assert.Equal("b", tree.ActiveNoteId); // the new pane has the focus
    }

    [Fact]
    public void ATabThatWasItsPanesLastClosesThePane()
    {
        var tree = new PaneTree().Open("a");
        var first = tree.FocusedLeafId;
        tree = tree.Split(first, SplitTarget.Right, "b", out var second);

        tree = Drop(tree, Tab(second, "b"), Beside(first, SplitTarget.Up));

        Assert.Equal("v[(b*) (a*)]", Shape(tree.Root));
        Assert.Null(tree.Leaf(second));
        Assert.Equal("b", tree.ActiveNoteId);
    }

    [Fact]
    public void ATabAmongTabsIsMovedAsBefore()
    {
        var tree = new PaneTree().Open("a").Open("b").Open("c");
        var first = tree.FocusedLeafId;
        tree = tree.Split(first, SplitTarget.Right, "x", out var second);

        tree = Drop(tree, Tab(first, "c"), Tabs(first, 0));
        Assert.Equal("h[(c* a b) (x*)]", Shape(tree.Root));

        tree = Drop(tree, Tab(first, "a"), Tabs(second));
        Assert.Equal("h[(c* b) (x a*)]", Shape(tree.Root));
        Assert.Equal(second, tree.FocusedLeafId);
    }

    [Fact]
    public void APaneBesideAGroupThatHoldsIt()
    {
        var made = TwoOverOne();
        var tree = made.Tree;
        Assert.Equal("v[h[(a*) (b*)] (c*)]", Shape(tree.Root));
        tree = Drop(tree, Pane(made.B), Beside(made.Row, SplitTarget.Left));
        Assert.Equal("v[h[(b*) (a*)] (c*)]", Shape(tree.Root));

        // The split it is put beside is gone once it has left it.
        tree = new PaneTree().Open("a");
        var a = tree.FocusedLeafId;
        tree = tree.Split(a, SplitTarget.Right, "b", out _);
        tree = Drop(tree, Pane(a), Beside(tree.Root.Id, SplitTarget.Down));
        Assert.Equal("v[(b*) (a*)]", Shape(tree.Root));
        Assert.Equal(new[] { "a" }, tree.Leaf(a)?.Tabs.ToArray());
    }

    [Fact]
    public void WhatWouldChangeNothingIsRefused()
    {
        var tree = new PaneTree().Open("a");
        var a = tree.FocusedLeafId;

        void Refused(PaneDrag drag, PaneDropPlace place)
        {
            Assert.False(tree.Accepts(drag, place));
            Assert.Null(tree.Dropped(drag, place));
        }

        Refused(Pane(a), Beside(a, SplitTarget.Left)); // the only pane, beside itself
        Refused(Tab(a, "a"), Beside(a, SplitTarget.Right)); // a pane's only tab, beside its pane
        Refused(Tab(a, "a"), Tabs(a, 0)); // a tab where it is

        tree = tree.Split(a, SplitTarget.Right, "b", out var b);
        foreach (var side in Enum.GetValues<SplitTarget>()) Refused(Pane(a), Beside(a, side)); // a pane beside itself
        Refused(Pane(a), Tabs(a)); // a pane in itself
        Refused(Pane(a), Beside(b, SplitTarget.Left)); // a pane where it already is
        Refused(Pane(b), Beside(tree.Root.Id, SplitTarget.Right)); // the last of a row, at the row's end
    }

    [Fact]
    public void ADropThatNamesWhatIsNotThereIsRefused()
    {
        var (tree, a, _, _) = ThreeInARow();
        var before = tree.ToJson();
        (PaneDrag Drag, PaneDropPlace Place)[] drops =
        [
            (Pane("gone"), Beside(a, SplitTarget.Left)),
            (Pane("gone"), Tabs(a)),
            (Pane(a), Beside("gone", SplitTarget.Left)),
            (Pane(a), Tabs("gone")),
            (Tab(a, "gone"), Beside(a, SplitTarget.Down)),
            (Tab("gone", "a"), Beside(a, SplitTarget.Down)),
            (Tab(a, "a"), Beside("gone", SplitTarget.Down)),
            (Tab(a, "a"), Tabs("gone")),
        ];
        foreach (var (drag, place) in drops)
        {
            Assert.False(tree.Accepts(drag, place));
            Assert.Null(tree.Dropped(drag, place));
            Assert.Equal(before, tree.ToJson()); // nothing is lost to a drop that cannot be
        }
    }

    [Fact]
    public void ADropLeavesTheTreeItWasMadeOnAsItWas()
    {
        var (tree, _, _, c) = ThreeInARow();
        var before = tree.ToJson();

        Drop(tree, Pane(c), Beside(tree.Root.Id, SplitTarget.Down));

        Assert.Equal(before, tree.ToJson());
    }

    [Fact]
    public void TheGroupsAPaneIsAtTheEdgeOf()
    {
        var (tree, a, b, c, row) = TwoOverOne();
        var root = tree.Root.Id;
        Assert.Equal([a, row], tree.Groups(a, SplitTarget.Down)); // below the two side by side
        Assert.Equal([a, root], tree.Groups(a, SplitTarget.Left)); // the row runs that way: its end is the pane's own
        Assert.Equal([a, row], tree.Groups(a, SplitTarget.Up));
        Assert.Equal([a], tree.Groups(a, SplitTarget.Right)); // b is in the way
        Assert.Equal([b], tree.Groups(b, SplitTarget.Left));
        Assert.Equal([b, root], tree.Groups(b, SplitTarget.Right));
        Assert.Equal([c], tree.Groups(c, SplitTarget.Down));
        Assert.Equal([c], tree.Groups(c, SplitTarget.Up)); // the two are in the way
        Assert.Equal([c, root], tree.Groups(c, SplitTarget.Right));
        Assert.Empty(tree.Groups("gone", SplitTarget.Left));
        Assert.Empty(tree.Groups(row, SplitTarget.Left)); // a split is not a pane

        var alone = new PaneTree();
        foreach (var side in Enum.GetValues<SplitTarget>()) Assert.Equal([alone.FocusedLeafId], alone.Groups(alone.FocusedLeafId, side));
    }

    [Fact]
    public void NothingLimitsHowManyPanesOrHowDeep()
    {
        // Twenty panes, each dropped on a side of the one before, turning as it goes.
        var tree = new PaneTree().Open("n0");
        var last = tree.FocusedLeafId;
        var sides = Enum.GetValues<SplitTarget>();
        for (var index = 1; index < 20; index++)
        {
            tree = tree.Open("n" + index, last);
            tree = Drop(tree, Tab(last, "n" + index), Beside(last, sides[index % sides.Length]));
            last = tree.FocusedLeafId;
        }
        Assert.Equal(20, tree.Leaves.Count);
        Assert.Equal(Enumerable.Range(0, 20).Select(index => "n" + index).Order(), tree.Leaves.SelectMany(leaf => leaf.Tabs).Order());

        // And the one in the deepest corner goes across the bottom of them all.
        tree = Drop(tree, Pane(last), Beside(tree.Root.Id, SplitTarget.Down));
        var root = Assert.IsType<PaneSplit>(tree.Root);
        Assert.Equal(SplitAxis.Vertical, root.Axis);
        Assert.Equal(last, root.Children[^1].Id);
        Assert.Equal(20, tree.Leaves.Count);

        // What is saved of it is read back the same.
        Assert.Equal(tree.ToJson(), PaneTree.FromJson(tree.ToJson())?.ToJson());
    }

    [Fact]
    public void ALayoutSavedBeforePanesWereDraggedIsRead()
    {
        // As 0.3.2 wrote it.
        const string saved =
            """{"focused":"l2","root":{"split":{"id":"s","axis":"h","children":[{"leaf":{"id":"l1","tabs":["a"],"active":"a"}},{"leaf":{"id":"l2","tabs":["b"],"active":"b"}}],"ratios":[0.5,0.5]}}}""";
        var tree = PaneTree.FromJson(saved);
        Assert.NotNull(tree);
        Assert.Equal("h[(a*) (b*)]", Shape(tree.Root));
        Assert.Equal("l2", tree.FocusedLeafId);
        Assert.Equal(saved, tree.ToJson()); // and written as it was

        // A layout is saved in the same form after a drag, so 0.3.2 reads what this version writes.
        var moved = Drop(tree, Pane("l2"), Beside("l1", SplitTarget.Up));
        using var written = JsonDocument.Parse(moved.ToJson());
        Assert.Equal(["focused", "root"], written.RootElement.EnumerateObject().Select(member => member.Name));
        var split = written.RootElement.GetProperty("root").GetProperty("split");
        Assert.Equal(["id", "axis", "children", "ratios"], split.EnumerateObject().Select(member => member.Name));
        Assert.Equal("v", split.GetProperty("axis").GetString());
        var leaf = split.GetProperty("children")[0].GetProperty("leaf");
        Assert.Equal(["id", "tabs", "active"], leaf.EnumerateObject().Select(member => member.Name));
        Assert.Equal("l2", leaf.GetProperty("id").GetString()); // the pane is still the pane it was
    }

    [Fact]
    public void ADividerNeverLeavesAPaneLessThanNothing()
    {
        Near([0.88, 0.12], PaneSplit.Resized([0.5, 0.5], 0, 0.6));
        Near([0.12, 0.88], PaneSplit.Resized([0.5, 0.5], 0, -0.6));
        Near([0.6, 0.4], PaneSplit.Resized([0.5, 0.5], 0, 0.1));
        Near([0.2, 0.4, 0.4], PaneSplit.Resized([0.2, 0.3, 0.5], 1, 0.1)); // the rest keep theirs

        var nine = Enumerable.Repeat(1.0 / 9, 9).ToArray();
        foreach (var moved in new[] { 0.5, -0.5 })
        {
            var after = PaneSplit.Resized(nine, 3, moved);
            Assert.All(after, share => Assert.True(share > 0.01)); // nine in a row each have less than the usual least
            Assert.Equal(2.0 / 9, after[3] + after[4], 6);
            Near(Enumerable.Repeat(1.0 / 9, 7).ToArray(), after.Take(3).Concat(after.Skip(5)));
        }

        Near([0.5, 0.5], PaneSplit.Resized([0.5, 0.5], 1, 0.2)); // there is no divider after the last
        Near([0.5, 0.5], PaneSplit.Resized([0.5, 0.5], -1, 0.2));
    }

    [Fact]
    public void ADraggedDividerGivesTheTwoPanesBesideItWhatTheyMeasure()
    {
        Near([0.75, 0.25], PaneHost.Dragged([0.5, 0.5], [300, 100], 0));
        Near([0.88, 0.12], PaneHost.Dragged([0.5, 0.5], [396, 4], 0)); // not smaller than the least
        Near([0.2, 0.5, 0.3], PaneHost.Dragged([0.2, 0.3, 0.5], [201, 500, 299], 1)); // the others keep what they had, to the last digit

        // Eight in a row: each has an eighth, which is hardly more than the
        // usual least. A divider there still moves.
        var eight = Enumerable.Repeat(0.125, 8).ToArray();
        var sizes = Enumerable.Repeat(100.0, 8).ToArray();
        sizes[2] = 150;
        sizes[3] = 50;
        var after = PaneHost.Dragged(eight, sizes, 2);
        Assert.Equal(0.1875, after[2], 6);
        Assert.Equal(0.0625, after[3], 6);

        // Nothing measured, or not what the split holds: as it was.
        Near([0.5, 0.5], PaneHost.Dragged([0.5, 0.5], [0, 0], 0));
        Near([0.5, 0.5], PaneHost.Dragged([0.5, 0.5], [100, 100, 100], 0));
    }

    [Fact]
    public void ADragIsCarriedUnderANameOfItsOwn()
    {
        var pane = Pane("l");
        Assert.Equal("heracles-pane:l", pane.Text);
        Assert.Equal(pane, PaneDrag.Parse(pane.Text));
        var tab = Tab("l", "n");
        Assert.Equal(new TabDrag("l", "n").Text, tab.Text);
        Assert.Equal(tab, PaneDrag.Parse(tab.Text));
        Assert.Equal("l", tab.LeafId);
        Assert.Null(PaneDrag.Parse("some text"));
        Assert.Null(PaneDrag.Parse(null));
        Assert.Null(PaneDrag.Parse("heracles-pane:")); // a pane has a name

        // What is handed to the system, and read back from it.
        Assert.Equal(pane, PaneDrag.From(pane.Data()));
        Assert.Equal(tab, PaneDrag.From(tab.Data()));
        Assert.True(tab.Data().GetDataPresent(TabDrag.Format)); // a tab goes as it always did
        // Not as text: a text box takes any text let go over it for itself.
        Assert.False(pane.Data().GetDataPresent(DataFormats.UnicodeText));
        Assert.False(pane.Data().GetDataPresent(DataFormats.Text));
        Assert.Null(PaneDrag.From(new DataObject(DataFormats.UnicodeText, pane.Text)));
        // A name and what goes under it must agree.
        Assert.Null(PaneDrag.From(new DataObject(TabDrag.Format, pane.Text)));
        Assert.Null(PaneDrag.From(new DataObject(PaneDrag.PaneFormat, tab.Text)));
    }
}

/// <summary>Where a point in a pane leads something dragged over it, and what is tinted for it.</summary>
public sealed class PaneDropZonesTests
{
    private static readonly Size Usual = new(1000, 600);

    private static PaneDropPlace Tabs() => new PaneDropPlace.Tabs("leaf");

    private static PaneDropPlace Beside(SplitTarget side, string node = "leaf") => new PaneDropPlace.Beside(node, side);

    /// <summary>Where a point leads in a pane that is at the edge of no group.</summary>
    private static PaneDropPlace Place(double x, double y, Size? size = null) =>
        PaneDropZones.Place(new Point(x, y), size ?? Usual, "leaf", _ => ["leaf"]);

    /// <summary>A pane whose bottom edge is the edge of two groups, one in the other.</summary>
    private static PaneDropPlace Stacked(double x, double y, Size size) =>
        PaneDropZones.Place(new Point(x, y), size, "leaf", side => side == SplitTarget.Down ? ["leaf", "inner", "outer"] : ["leaf"]);

    [Fact]
    public void TheMiddleLeadsIntoThePane()
    {
        Assert.Equal(Tabs(), Place(500, 300));
        Assert.Equal(Tabs(), Place(301, 300));
        Assert.Equal(Tabs(), Place(500, 181));
    }

    [Fact]
    public void TheOuterThreeTenthsLeadToThatSide()
    {
        Assert.Equal(Beside(SplitTarget.Left), Place(100, 300));
        Assert.Equal(Beside(SplitTarget.Left), Place(299, 300));
        Assert.Equal(Beside(SplitTarget.Right), Place(950, 300));
        Assert.Equal(Beside(SplitTarget.Up), Place(500, 50));
        Assert.Equal(Beside(SplitTarget.Down), Place(500, 590));
    }

    [Fact]
    public void ACornerLeadsToTheSideItIsNearestAsAShareOfThatEdge()
    {
        Assert.Equal(Beside(SplitTarget.Left), Place(100, 100)); // a third of the way in from the left, over half from the top
        Assert.Equal(Beside(SplitTarget.Up), Place(200, 30));
        Assert.Equal(Beside(SplitTarget.Right), Place(900, 500));
        Assert.Equal(Beside(SplitTarget.Down), Place(700, 580));
    }

    [Fact]
    public void APointOutsideThePaneLeadsToTheSideItIsPast()
    {
        Assert.Equal(Beside(SplitTarget.Left), Place(-5, 300));
        Assert.Equal(Beside(SplitTarget.Down), Place(500, 610));
    }

    [Fact]
    public void APaneOfNoSizeLeadsIntoItself()
    {
        Assert.Equal(Tabs(), Place(0, 0, new Size(0, 0)));
        Assert.Equal(Tabs(), Place(0, 0, Size.Empty));
    }

    [Fact]
    public void ABandAtTheEdgeLeadsToTheSideOfAGroup()
    {
        Assert.Equal(Beside(SplitTarget.Down, "outer"), Stacked(500, 599, Usual)); // the outermost is nearest the edge
        Assert.Equal(Beside(SplitTarget.Down, "outer"), Stacked(500, 577, Usual));
        Assert.Equal(Beside(SplitTarget.Down, "inner"), Stacked(500, 570, Usual));
        Assert.Equal(Beside(SplitTarget.Down), Stacked(500, 540, Usual));
        Assert.Equal(Tabs(), Stacked(500, 300, Usual));
        Assert.Equal(Beside(SplitTarget.Right), Stacked(999, 300, Usual)); // the other sides have no group
    }

    [Fact]
    public void TheBandsNeverTakeMoreThanHalfTheEdge()
    {
        // Thirty of edge: the two bands have seven and a half each.
        var low = new Size(1000, 100);
        Assert.Equal(Beside(SplitTarget.Down, "outer"), Stacked(500, 97, low));
        Assert.Equal(Beside(SplitTarget.Down, "inner"), Stacked(500, 90, low));
        Assert.Equal(Beside(SplitTarget.Down), Stacked(500, 80, low));
    }

    [Fact]
    public void APaneNobodyKnowsLeadsBesideItself()
    {
        Assert.Equal(Beside(SplitTarget.Left), PaneDropZones.Place(new Point(10, 300), Usual, "leaf", _ => []));
    }

    [Fact]
    public void WhatIsTinted()
    {
        var size = new Size(400, 300);
        Rect? Tint(PaneDropPlace? place, string on = "n") => PaneDropZones.Tint(place, on, size);

        Assert.Equal(new Rect(0, 0, 200, 300), Tint(Beside(SplitTarget.Left, "n")));
        Assert.Equal(new Rect(200, 0, 200, 300), Tint(Beside(SplitTarget.Right, "n")));
        Assert.Equal(new Rect(0, 0, 400, 150), Tint(Beside(SplitTarget.Up, "n")));
        Assert.Equal(new Rect(0, 150, 400, 150), Tint(Beside(SplitTarget.Down, "n")));
        Assert.Equal(new Rect(0, 0, 400, 300), Tint(new PaneDropPlace.Tabs("n", 2))); // the whole pane
        Assert.Null(Tint(Beside(SplitTarget.Left, "n"), on: "other"));
        Assert.Null(Tint(new PaneDropPlace.Tabs("n"), on: "other"));
        Assert.Null(Tint(null));

        Assert.Equal("n", PaneDropZones.NodeOf(Beside(SplitTarget.Left, "n")));
        Assert.Equal("n", PaneDropZones.NodeOf(new PaneDropPlace.Tabs("n", 1)));
    }
}
