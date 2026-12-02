using System.Reflection;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using Heracles.Model;
using Heracles.Tests.Editor;
using Heracles.Workspaces;

namespace Heracles.Tests;

/// <summary>A drag over one window's panes, from its beginning to its end.</summary>
public sealed class PaneDragTests : IDisposable
{
    private readonly TestLibrary library = new();
    private readonly AppModel model;
    private readonly Workspace workspace;
    private readonly string first;
    private readonly string second;

    /// <summary>
    /// Two panes side by side, `a` in the first and `b` in the second. The
    /// tree takes any name for a note.
    /// </summary>
    public PaneDragTests()
    {
        model = new AppModel(library.Store);
        workspace = new Workspace(model);
        workspace.Tree = workspace.Tree.Open("a");
        first = workspace.Tree.FocusedLeafId;
        workspace.Tree = workspace.Tree.Split(first, SplitTarget.Right, "b", out second);
    }

    public void Dispose()
    {
        model.Dispose();
        library.Dispose();
    }

    private PaneDropPlace Below => new PaneDropPlace.Beside(workspace.Tree.Root.Id, SplitTarget.Down);

    private bool IsStacked => workspace.Tree.Root is PaneSplit { Axis: SplitAxis.Vertical };

    private string[][] Tabs => [.. workspace.Tree.Leaves.Select(leaf => leaf.Tabs.ToArray())];

    [Fact]
    public void ADragBeginsHoversAndLands()
    {
        Assert.Null(workspace.PaneDrag);
        workspace.BeginPaneDrag(new PaneDrag.Pane(second));
        Assert.Equal(new PaneDrag.Pane(second), workspace.PaneDrag);
        Assert.Null(workspace.PaneDropPlace);

        var place = Below;
        Assert.True(workspace.HoverPaneDrag(place));
        Assert.Equal(place, workspace.PaneDropPlace);
        Assert.Equal([first, second], workspace.Tree.Leaves.Select(leaf => leaf.Id)); // nothing moves until it is let go

        Assert.True(workspace.DropPaneDrag(place));
        Assert.True(IsStacked);
        Assert.Equal(second, workspace.Tree.FocusedLeafId);
        Assert.Null(workspace.PaneDrag);
        Assert.Null(workspace.PaneDropPlace);
    }

    [Fact]
    public void APlaceItCannotLandIsNotShown()
    {
        workspace.BeginPaneDrag(new PaneDrag.Pane(second));
        Assert.True(workspace.HoverPaneDrag(Below));
        Assert.False(workspace.HoverPaneDrag(new PaneDropPlace.Beside(second, SplitTarget.Left)));
        Assert.Null(workspace.PaneDropPlace); // and what was shown before is not left showing
    }

    [Fact]
    public void LeavingClearsOnlyItsOwnPlace()
    {
        workspace.BeginPaneDrag(new PaneDrag.Pane(second));
        var place = Below;
        workspace.HoverPaneDrag(place);
        workspace.LeavePaneDrop(new PaneDropPlace.Tabs(first));
        Assert.Equal(place, workspace.PaneDropPlace); // another place was entered before this one was left
        workspace.LeavePaneDrop(place);
        Assert.Null(workspace.PaneDropPlace);
    }

    [Fact]
    public void WithNoDragInFlightNothingHoversOrLands()
    {
        var before = workspace.Tree.ToJson();
        Assert.False(workspace.HoverPaneDrag(Below));
        Assert.Null(workspace.PaneDropPlace);
        Assert.False(workspace.DropPaneDrag(Below));
        Assert.Equal(before, workspace.Tree.ToJson());
    }

    [Fact]
    public void ARefusedDropStillEndsTheDrag()
    {
        workspace.BeginPaneDrag(new PaneDrag.Pane(second));
        var before = workspace.Tree.ToJson();
        Assert.False(workspace.DropPaneDrag(new PaneDropPlace.Beside(second, SplitTarget.Right)));
        Assert.Equal(before, workspace.Tree.ToJson());
        Assert.Null(workspace.PaneDrag);
    }

    [Fact]
    public void ADragLetGoElsewhereIsEndedAndNothingMoved()
    {
        workspace.BeginPaneDrag(new PaneDrag.Tab(first, "a"));
        workspace.HoverPaneDrag(new PaneDropPlace.Tabs(second));

        workspace.EndPaneDrag();

        Assert.Null(workspace.PaneDrag);
        Assert.Null(workspace.PaneDropPlace);
        Assert.Equal([["a"], ["b"]], Tabs);
    }

    [Fact]
    public void BeginningAgainReplacesTheDrag()
    {
        workspace.BeginPaneDrag(new PaneDrag.Pane(second));
        workspace.HoverPaneDrag(Below);
        workspace.BeginPaneDrag(new PaneDrag.Tab(first, "a"));
        Assert.Equal(new PaneDrag.Tab(first, "a"), workspace.PaneDrag);
        Assert.Null(workspace.PaneDropPlace);
    }

    [Fact]
    public void ATabOfAnotherWindowIsNotThisOnesToMove()
    {
        // Nothing of this window's is being dragged: whatever is over its panes is not taken.
        Assert.False(workspace.HoverPaneDrag(new PaneDropPlace.Tabs(second)));
        Assert.False(workspace.DropPaneDrag(new PaneDropPlace.Tabs(second)));

        // And a drag that names a pane this window does not have lands nowhere in it.
        workspace.BeginPaneDrag(new PaneDrag.Tab("elsewhere", "a"));
        Assert.False(workspace.HoverPaneDrag(new PaneDropPlace.Tabs(second)));
        Assert.False(workspace.DropPaneDrag(new PaneDropPlace.Tabs(second)));
        Assert.Equal([["a"], ["b"]], Tabs);
    }

    [Fact]
    public void TheWindowHearsOfADragOnlyWhenWhatItShowsChanges()
    {
        var heard = 0;
        workspace.PaneDragChanged += () => heard++;

        workspace.EndPaneDrag();
        Assert.Equal(0, heard); // ending what never began is nothing

        workspace.BeginPaneDrag(new PaneDrag.Pane(second));
        Assert.Equal(1, heard);
        var place = Below;
        workspace.HoverPaneDrag(place);
        workspace.HoverPaneDrag(place); // the pointer moved within one place
        Assert.Equal(2, heard);
        workspace.LeavePaneDrop(new PaneDropPlace.Tabs(first)); // not the place that is shown
        Assert.Equal(2, heard);
        workspace.EndPaneDrag();
        workspace.EndPaneDrag();
        Assert.Equal(3, heard);
    }

    [Fact]
    public void ADropTellsTheWindowTheDragIsOverBeforeThePanesChange()
    {
        // The panes are covered for as long as a drag is in flight, and they
        // are drawn again when the tree changes: by then nothing may be covered.
        bool? inFlightWhenThePanesChanged = null;
        workspace.TreeChanged += () => inFlightWhenThePanesChanged = workspace.PaneDrag is not null;
        workspace.BeginPaneDrag(new PaneDrag.Pane(second));

        Assert.True(workspace.DropPaneDrag(Below));

        Assert.False(inFlightWhenThePanesChanged);
    }
}

/// <summary>
/// The views of a drag, laid out by hand with no window and no mouse: what
/// lies over a pane's note to take a drop, the grip a pane is picked up by,
/// and the tint. A real drag is `tools\e2e\check-input.ps1`'s to make.
/// </summary>
public sealed class PaneDropViewTests
{
    private sealed class Fixture : IDisposable
    {
        public TestLibrary Library { get; } = new();

        public AppModel Model { get; }

        public Workspace Workspace { get; }

        public Fixture()
        {
            Model = new AppModel(Library.Store, action => action());
            Workspace = new Workspace(Model);
        }

        public PaneTree Tree
        {
            get => Workspace.Tree;
            set => Workspace.Tree = value;
        }

        /// <summary>A real note, so that a pane has a tab and a note to show.</summary>
        public Note Note(NoteKind kind, string title)
        {
            var note = Model.CreateNote(kind, Model.Library.Notebooks[0].Note.Id, title);
            Assert.NotNull(note);
            return note;
        }

        /// <summary>The window's panes, a thousand by six hundred, drawn again whenever they change.</summary>
        public PaneHost Host()
        {
            var host = new PaneHost(Model, Workspace);
            Workspace.TreeChanged += () =>
            {
                host.Render();
                Views.Layout(host, 1000, 600);
            };
            Views.Layout(host, 1000, 600);
            return host;
        }

        public void Dispose()
        {
            Model.Dispose();
            Library.Dispose();
        }
    }

    private static PaneDropPlace Beside(string nodeId, SplitTarget side) => new PaneDropPlace.Beside(nodeId, side);

    private static IEnumerable<DependencyObject> Under(DependencyObject root)
    {
        yield return root;
        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(root); index++)
        {
            foreach (var below in Under(VisualTreeHelper.GetChild(root, index))) yield return below;
        }
    }

    private static T Find<T>(DependencyObject root, string id) where T : DependencyObject =>
        Under(root).OfType<T>().Single(element => AutomationProperties.GetAutomationId(element) == id);

    /// <summary>
    /// The view in front at a point in the panes: what a click or a drag
    /// there is given to. Found as the framework finds it
    /// (<see cref="UIElement.InputHitTest"/>): the frontmost thing drawn
    /// there, passing over whatever is hidden or lets the pointer through.
    /// The framework's own asks also whether a view is on a screen, and
    /// these are in no window, so it would find nothing at all.
    /// </summary>
    private static DependencyObject? Front(PaneHost host, Point point)
    {
        DependencyObject? front = null;
        VisualTreeHelper.HitTest(
            host,
            at => at is UIElement { Visibility: not Visibility.Visible } or UIElement { IsHitTestVisible: false }
                ? HitTestFilterBehavior.ContinueSkipSelfAndChildren
                : HitTestFilterBehavior.Continue,
            hit =>
            {
                front = hit.VisualHit;
                return HitTestResultBehavior.Stop;
            },
            new PointHitTestParameters(point));
        return front;
    }

    /// <summary>The view in front at a point, and everything it is in.</summary>
    private static IEnumerable<DependencyObject> At(PaneHost host, Point point)
    {
        for (var at = Front(host, point); at is not null; at = VisualTreeHelper.GetParent(at)) yield return at;
    }

    private static Point MiddleOf(FrameworkElement element, UIElement within) =>
        element.TranslatePoint(new Point(element.ActualWidth / 2, element.ActualHeight / 2), within);

    private static void Near(Rect expected, Rect? actual)
    {
        Assert.NotNull(actual);
        Assert.Equal(expected.X, actual.Value.X, 2);
        Assert.Equal(expected.Y, actual.Value.Y, 2);
        Assert.Equal(expected.Width, actual.Value.Width, 2);
        Assert.Equal(expected.Height, actual.Value.Height, 2);
    }

    /// <summary>
    /// What Windows tells a view about a drag over it. Nothing public makes
    /// one, so this makes it the way the framework does.
    /// </summary>
    private static DragEventArgs Drag(RoutedEvent what, IDataObject data, UIElement over, Point at)
    {
        var make = typeof(DragEventArgs).GetConstructors(BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)
            .Single(constructor => constructor.GetParameters().Length == 5);
        var args = (DragEventArgs)make.Invoke([data, DragDropKeyStates.LeftMouseButton, DragDropEffects.Move, over, at]);
        args.RoutedEvent = what;
        return args;
    }

    // What lies over a pane's note, by itself: a thousand by six hundred, for the first pane.

    private static (PaneDropView View, string First) OverOnePane(Fixture fixture)
    {
        fixture.Tree = fixture.Tree.Open("a").Open("b");
        var first = fixture.Tree.FocusedLeafId;
        var view = new PaneDropView(fixture.Workspace, first);
        Views.Layout(view, 1000, 600);
        return (view, first);
    }

    [Fact]
    public void ItIsInNobodysWayUntilSomethingIsDragged() => Sta.Run(() =>
    {
        using var fixture = new Fixture();
        var (view, _) = OverOnePane(fixture);

        Assert.Equal(new Size(1000, 600), view.RenderSize);
        Assert.True(view.AllowDrop);
        Assert.NotNull(view.Background); // with none at all the pointer goes through it, taking or not
        Assert.False(view.IsTaking);
        Assert.False(view.IsHitTestVisible);
        view.IsTaking = true;
        Assert.True(view.IsHitTestVisible);
    });

    [Fact]
    public void ADragOverTheRightEdgeMayLandAndIsShown() => Sta.Run(() =>
    {
        using var fixture = new Fixture();
        var (view, first) = OverOnePane(fixture);
        fixture.Workspace.BeginPaneDrag(new PaneDrag.Tab(first, "b"));

        Assert.True(view.Hover(new Point(950, 300)));
        Assert.Equal(Beside(first, SplitTarget.Right), fixture.Workspace.PaneDropPlace);
        Assert.True(view.Hover(new Point(500, 20)));
        Assert.Equal(Beside(first, SplitTarget.Up), fixture.Workspace.PaneDropPlace); // the place follows the pointer
    });

    [Fact]
    public void LettingGoThereSplitsThePane() => Sta.Run(() =>
    {
        using var fixture = new Fixture();
        var (view, first) = OverOnePane(fixture);
        fixture.Workspace.BeginPaneDrag(new PaneDrag.Tab(first, "b"));
        view.Hover(new Point(950, 300));

        Assert.True(view.LetGo(new Point(950, 300)));

        Assert.Equal([["a"], ["b"]], fixture.Tree.Leaves.Select(leaf => leaf.Tabs.ToArray()));
        Assert.Equal("b", fixture.Tree.ActiveNoteId);
        Assert.Null(fixture.Workspace.PaneDrag); // and the drag is over
        Assert.Null(fixture.Workspace.PaneDropPlace);
    });

    [Fact]
    public void ADragThatCannotLandIsRefused() => Sta.Run(() =>
    {
        using var fixture = new Fixture();
        var (view, first) = OverOnePane(fixture);
        fixture.Workspace.BeginPaneDrag(new PaneDrag.Pane(first));

        Assert.False(view.Hover(new Point(20, 300)));
        Assert.Null(fixture.Workspace.PaneDropPlace);
        Assert.False(view.LetGo(new Point(20, 300)));
        Assert.Single(fixture.Tree.Leaves);
    });

    [Fact]
    public void TheMiddleOfItsOwnPaneRefusesATabThatIsAlreadyThere() => Sta.Run(() =>
    {
        using var fixture = new Fixture();
        var (view, first) = OverOnePane(fixture);

        fixture.Workspace.BeginPaneDrag(new PaneDrag.Tab(first, "b"));
        Assert.False(view.Hover(new Point(500, 300))); // b is the last tab already
        fixture.Workspace.BeginPaneDrag(new PaneDrag.Tab(first, "a"));
        Assert.True(view.Hover(new Point(500, 300))); // a would go to the end
        Assert.Equal(new PaneDropPlace.Tabs(first), fixture.Workspace.PaneDropPlace);
    });

    [Fact]
    public void LeavingTheViewClearsWhatItShowed() => Sta.Run(() =>
    {
        using var fixture = new Fixture();
        var (view, first) = OverOnePane(fixture);
        fixture.Workspace.BeginPaneDrag(new PaneDrag.Tab(first, "b"));

        view.Hover(new Point(950, 300));
        view.Leave();
        Assert.Null(fixture.Workspace.PaneDropPlace);

        // What another view showed since is not this one's to clear.
        view.Hover(new Point(950, 300));
        fixture.Workspace.HoverPaneDrag(Beside(first, SplitTarget.Down));
        view.Leave();
        Assert.Equal(Beside(first, SplitTarget.Down), fixture.Workspace.PaneDropPlace);
    });

    [Fact]
    public void WithNoDragInFlightItTakesNothing() => Sta.Run(() =>
    {
        using var fixture = new Fixture();
        var (view, _) = OverOnePane(fixture);

        Assert.False(view.Hover(new Point(950, 300)));
        Assert.False(view.LetGo(new Point(950, 300)));
        Assert.Single(fixture.Tree.Leaves);
        Assert.Null(fixture.Workspace.PaneDropPlace);
    });

    [Fact]
    public void TheBottomBandLeadsBelowTheGroup() => Sta.Run(() =>
    {
        using var fixture = new Fixture();
        var (view, first) = OverOnePane(fixture);
        fixture.Tree = fixture.Tree.Split(first, SplitTarget.Right, "c", out var second);
        fixture.Tree = fixture.Tree.Split(second, SplitTarget.Right, "d", out var third);
        var root = fixture.Tree.Root.Id;
        fixture.Workspace.BeginPaneDrag(new PaneDrag.Pane(third));

        Assert.True(view.Hover(new Point(500, 598)));
        Assert.Equal(Beside(root, SplitTarget.Down), fixture.Workspace.PaneDropPlace); // the last of the edge is the whole row's
        Assert.True(view.Hover(new Point(500, 500)));
        Assert.Equal(Beside(first, SplitTarget.Down), fixture.Workspace.PaneDropPlace); // further in, this pane's own

        Assert.True(view.LetGo(new Point(500, 598)));
        var stacked = Assert.IsType<PaneSplit>(fixture.Tree.Root);
        Assert.Equal(SplitAxis.Vertical, stacked.Axis);
        Assert.Equal(2, stacked.Children.Length);
        Assert.Equal(third, stacked.Children[1].Id); // the dragged pane is the bottom row
        Assert.Equal([["a", "b"], ["c"], ["d"]], fixture.Tree.Leaves.Select(leaf => leaf.Tabs.ToArray()));
    });

    [Fact]
    public void APaneThatHasGoneLeadsNowhereNew() => Sta.Run(() =>
    {
        using var fixture = new Fixture();
        var (_, first) = OverOnePane(fixture);
        fixture.Tree = fixture.Tree.Split(first, SplitTarget.Right, "c", out var second);
        var left = new PaneDropView(fixture.Workspace, "gone");
        Views.Layout(left, 1000, 600);
        fixture.Workspace.BeginPaneDrag(new PaneDrag.Pane(second));

        Assert.False(left.Hover(new Point(20, 300)));
        Assert.False(left.LetGo(new Point(20, 300)));
        Assert.Equal(2, fixture.Tree.Leaves.Count);
    });

    [Fact]
    public void WhatWindowsSaysOfADragReachesIt() => Sta.Run(() =>
    {
        using var fixture = new Fixture();
        var (view, first) = OverOnePane(fixture);
        var drag = new PaneDrag.Tab(first, "b");
        view.IsTaking = true;

        // Nothing of this window's is being dragged: whatever this is, it may not land.
        var stray = Drag(DragDrop.DragOverEvent, drag.Data(), view, new Point(950, 300));
        view.RaiseEvent(stray);
        Assert.True(stray.Handled);
        Assert.Equal(DragDropEffects.None, stray.Effects);

        fixture.Workspace.BeginPaneDrag(drag);
        var over = Drag(DragDrop.DragOverEvent, drag.Data(), view, new Point(950, 300));
        view.RaiseEvent(over);
        Assert.True(over.Handled);
        Assert.Equal(DragDropEffects.Move, over.Effects);
        Assert.Equal(Beside(first, SplitTarget.Right), fixture.Workspace.PaneDropPlace);

        var left = Drag(DragDrop.DragLeaveEvent, drag.Data(), view, new Point(1010, 300));
        view.RaiseEvent(left);
        Assert.True(left.Handled);
        Assert.Null(fixture.Workspace.PaneDropPlace);

        var entered = Drag(DragDrop.DragEnterEvent, drag.Data(), view, new Point(500, 590));
        view.RaiseEvent(entered);
        Assert.Equal(DragDropEffects.Move, entered.Effects);
        Assert.Equal(Beside(first, SplitTarget.Down), fixture.Workspace.PaneDropPlace);

        var dropped = Drag(DragDrop.DropEvent, drag.Data(), view, new Point(500, 590));
        view.RaiseEvent(dropped);
        Assert.True(dropped.Handled);
        Assert.Equal([["a"], ["b"]], fixture.Tree.Leaves.Select(leaf => leaf.Tabs.ToArray()));
        Assert.True(fixture.Tree.Root is PaneSplit { Axis: SplitAxis.Vertical });
        Assert.Null(fixture.Workspace.PaneDrag);
    });

    // The panes of a window, with real notes in them.

    [Fact]
    public void APaneAloneHasNoGripAndOneAmongOthersAlwaysHasItsRowOfTabs() => Sta.Run(() =>
    {
        using var fixture = new Fixture();
        var note = fixture.Note(NoteKind.Page, "Trip");
        var host = fixture.Host();
        var first = fixture.Tree.FocusedLeafId;

        Assert.False(host.ViewFor(first)!.ShowsTabRow); // nothing open: no row
        Assert.False(host.ViewFor(first)!.ShowsGrip);

        fixture.Tree = fixture.Tree.Open(note.Id);
        Assert.True(host.ViewFor(first)!.ShowsTabRow);
        Assert.False(host.ViewFor(first)!.ShowsGrip); // one pane has nowhere to go

        // A second pane with nothing in it: both have the grip, and the empty one has a row for it.
        fixture.Tree = fixture.Tree.Split(first, SplitTarget.Right, null, out var second);
        Assert.True(host.ViewFor(first)!.ShowsGrip);
        Assert.True(host.ViewFor(second)!.ShowsGrip);
        Assert.True(host.ViewFor(second)!.ShowsTabRow);
        var grip = Find<Landmark>(host, "PaneGrip:" + second);
        Assert.Equal(PaneGrip.Name, AutomationProperties.GetName(grip));
        Assert.True(grip.ActualWidth > 0 && grip.ActualHeight > 0);
        Assert.Contains(grip, At(host, MiddleOf(grip, host))); // and it is what the pointer finds there

        fixture.Tree = fixture.Tree.CloseLeaf(second);
        Assert.False(host.ViewFor(first)!.ShowsGrip);
        host.Close();
    });

    [Fact]
    public void TheGripsSymbolIsInTheSystemsIconFont() => Sta.Run(() =>
    {
        // Segoe Fluent Icons on Windows 11, Segoe MDL2 Assets before it: one of them must draw it.
        var drawn = new[] { "Segoe Fluent Icons", "Segoe MDL2 Assets" }.Any(name =>
            new Typeface(new FontFamily(name), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal).TryGetGlyphTypeface(out var face)
            && face.CharacterToGlyphMap.ContainsKey(PaneGrip.Glyph[0]));
        Assert.True(drawn);
        Assert.Equal(1, PaneGrip.Glyph.Length);
    });

    [Fact]
    public void WhileSomethingIsDraggedEveryNoteIsCoveredAndNeverAfter() => Sta.Run(() =>
    {
        using var fixture = new Fixture();
        var page = fixture.Note(NoteKind.Page, "Trip");
        var list = fixture.Note(NoteKind.TodoList, "Packing");
        var host = fixture.Host();
        var first = fixture.Tree.FocusedLeafId;
        fixture.Tree = fixture.Tree.Open(page.Id);
        fixture.Tree = fixture.Tree.Split(first, SplitTarget.Right, list.Id, out var second);
        fixture.Tree = fixture.Tree.Split(second, SplitTarget.Down, null, out var third);
        string[] panes = [first, second, third];
        PaneDropView Cover(string pane) => host.ViewFor(pane)!.Drops;

        // A point in each pane's note: a page, a board, and a pane with nothing open.
        var inNote = panes.ToDictionary(pane => pane, pane => MiddleOf(Cover(pane), host));
        Assert.All(panes, pane => Assert.True(Cover(pane).ActualWidth > 100 && Cover(pane).ActualHeight > 100));
        Assert.All(panes, pane => Assert.False(host.ViewFor(pane)!.IsTakingDrops));
        Assert.All(panes, pane => Assert.DoesNotContain(Cover(pane), At(host, inNote[pane]))); // the note itself is found
        Assert.All(panes, pane => Assert.NotEmpty(At(host, inNote[pane])));

        fixture.Workspace.BeginPaneDrag(new PaneDrag.Pane(third));
        Assert.All(panes, pane => Assert.True(host.ViewFor(pane)!.IsTakingDrops));
        // In front of everything else there that would take a drag, a board's columns included.
        Assert.All(panes, pane => Assert.Same(Cover(pane), Front(host, inNote[pane])));
        // A row of tabs is not covered: it takes what is let go on it by itself.
        var tab = Find<Button>(host, $"Tab:{first}:{page.Id}");
        Assert.DoesNotContain(At(host, MiddleOf(tab, host)), at => at is PaneDropView);
        Assert.Contains(tab, At(host, MiddleOf(tab, host)));

        // Let go nowhere: the drag is over, and nothing is left over a note.
        fixture.Workspace.EndPaneDrag();
        Assert.All(panes, pane => Assert.False(host.ViewFor(pane)!.IsTakingDrops));
        Assert.All(panes, pane => Assert.DoesNotContain(Cover(pane), At(host, inNote[pane])));

        // Let go on a pane: the same, for every pane there is afterwards.
        fixture.Workspace.BeginPaneDrag(new PaneDrag.Pane(third));
        Assert.True(Cover(first).LetGo(new Point(10, Cover(first).ActualHeight / 2)));
        Assert.Equal([third, first, second], fixture.Tree.Leaves.Select(leaf => leaf.Id));
        Assert.All(panes, pane => Assert.False(host.ViewFor(pane)!.IsTakingDrops));
        Assert.All(panes, pane => Assert.DoesNotContain(At(host, MiddleOf(Cover(pane), host)), at => at is PaneDropView));
        host.Close();
    });

    [Fact]
    public void TheHalfItWouldTakeIsTinted() => Sta.Run(() =>
    {
        using var fixture = new Fixture();
        var host = fixture.Host();
        // Three side by side, of a thousand across: a has half of what the
        // dividers leave, b and c half each of the other half.
        fixture.Tree = fixture.Tree.Open("a");
        var a = fixture.Tree.FocusedLeafId;
        fixture.Tree = fixture.Tree.Split(a, SplitTarget.Right, "b", out var b);
        fixture.Tree = fixture.Tree.Split(b, SplitTarget.Right, "c", out var c);
        var root = fixture.Tree.Root.Id;
        Assert.Null(host.TintFrame);

        fixture.Workspace.BeginPaneDrag(new PaneDrag.Pane(c));
        Assert.Null(host.TintFrame); // held, and over nothing yet

        // Below all three: the lower half of everything.
        Assert.True(fixture.Workspace.HoverPaneDrag(Beside(root, SplitTarget.Down)));
        Near(new Rect(3, 303, 994, 294), host.TintFrame);

        // To the right of a: the right half of that pane, its row of tabs included.
        Assert.True(fixture.Workspace.HoverPaneDrag(Beside(a, SplitTarget.Right)));
        Near(new Rect(251.75, 3, 242.75, 594), host.TintFrame);

        // Into b: all of it.
        Assert.True(fixture.Workspace.HoverPaneDrag(new PaneDropPlace.Tabs(b)));
        Near(new Rect(505.5, 3, 240.25, 594), host.TintFrame);

        // Where it may not land, nothing is tinted.
        Assert.False(fixture.Workspace.HoverPaneDrag(Beside(c, SplitTarget.Left)));
        Assert.Null(host.TintFrame);

        // The tint is in nobody's way: under it, the pane's own cover is still what is found.
        Assert.True(fixture.Workspace.HoverPaneDrag(new PaneDropPlace.Tabs(b)));
        var cover = host.ViewFor(b)!.Drops;
        Assert.Same(cover, Front(host, MiddleOf(cover, host)));

        fixture.Workspace.EndPaneDrag();
        Assert.Null(host.TintFrame);
        host.Close();
    });

    [Fact]
    public void LetGoOverANoteItLandsWhereThePointerLedAndThePaneIsThePaneItWas() => Sta.Run(() =>
    {
        using var fixture = new Fixture();
        var notes = new[] { "Trip", "Budget", "Plans" }.Select(title => fixture.Note(NoteKind.Page, title)).ToArray();
        var host = fixture.Host();
        var a = fixture.Tree.FocusedLeafId;
        fixture.Tree = fixture.Tree.Open(notes[0].Id);
        fixture.Tree = fixture.Tree.Split(a, SplitTarget.Right, notes[1].Id, out var b);
        fixture.Tree = fixture.Tree.Split(b, SplitTarget.Right, notes[2].Id, out var c);
        var moved = host.ViewFor(c)!;
        Assert.True(moved.ActualWidth < 300);

        // The pane on the right is picked up, and let go on the last of a's lower edge.
        fixture.Workspace.BeginPaneDrag(new PaneDrag.Pane(c));
        var cover = host.ViewFor(a)!.Drops;
        var edge = new Point(cover.ActualWidth / 2, cover.ActualHeight - 2);
        Assert.True(cover.Hover(edge));
        Assert.Equal(Beside(fixture.Tree.Root.Id, SplitTarget.Down), fixture.Workspace.PaneDropPlace);
        Assert.True(cover.LetGo(edge));

        // Two side by side over one as wide as both.
        var stacked = Assert.IsType<PaneSplit>(fixture.Tree.Root);
        Assert.Equal(SplitAxis.Vertical, stacked.Axis);
        Assert.Equal(c, stacked.Children[1].Id);
        Assert.Equal([a, b], Assert.IsType<PaneSplit>(stacked.Children[0]).Children.Select(child => child.Id));
        Assert.Same(moved, host.ViewFor(c)); // the view it had, with whatever was being typed in it
        Assert.Equal(1000, moved.ActualWidth, 1);
        Assert.Equal(host.ViewFor(a)!.ActualWidth + host.ViewFor(b)!.ActualWidth + 5, moved.ActualWidth, 1);
        Assert.True(moved.TranslatePoint(new Point(0, 0), host).Y > 290);
        Assert.Equal(c, fixture.Tree.FocusedLeafId);
        Assert.Null(host.TintFrame);
        host.Close();
    });

    [Fact]
    public void ARowOfTabsTakesWhatIsLetGoOnIt() => Sta.Run(() =>
    {
        using var fixture = new Fixture();
        var notes = new[] { "Trip", "Budget", "Plans" }.Select(title => fixture.Note(NoteKind.Page, title)).ToArray();
        var host = fixture.Host();
        var a = fixture.Tree.FocusedLeafId;
        fixture.Tree = fixture.Tree.Open(notes[0].Id).Open(notes[1].Id);
        fixture.Tree = fixture.Tree.Split(a, SplitTarget.Right, notes[2].Id, out var b);
        var onTrip = Find<Button>(host, $"Tab:{a}:{notes[0].Id}");
        var pane = new PaneDrag.Pane(b);

        // A tab of another window's, over this row: not taken.
        var stray = Drag(DragDrop.DragOverEvent, new PaneDrag.Tab("elsewhere", "x").Data(), onTrip, new Point(4, 4));
        onTrip.RaiseEvent(stray);
        Assert.True(stray.Handled);
        Assert.Equal(DragDropEffects.None, stray.Effects);

        // The pane on the right, held over the first tab of the left pane: it would join the tabs there.
        fixture.Workspace.BeginPaneDrag(pane);
        var over = Drag(DragDrop.DragOverEvent, pane.Data(), onTrip, new Point(4, 4));
        onTrip.RaiseEvent(over);
        Assert.Equal(DragDropEffects.Move, over.Effects);
        Assert.Equal(new PaneDropPlace.Tabs(a, 0), fixture.Workspace.PaneDropPlace);
        Near(new Rect(3, 3, host.ViewFor(a)!.ActualWidth - 6, 594), host.TintFrame); // the whole pane is tinted

        // Off the tab, nothing is shown.
        onTrip.RaiseEvent(Drag(DragDrop.DragLeaveEvent, pane.Data(), onTrip, new Point(4, 4)));
        Assert.Null(fixture.Workspace.PaneDropPlace);

        // Over the grip, which is in the row: the end of the row.
        var grip = Find<Landmark>(host, "PaneGrip:" + a);
        var atEnd = Drag(DragDrop.DragOverEvent, pane.Data(), grip, new Point(4, 4));
        grip.RaiseEvent(atEnd);
        Assert.Equal(DragDropEffects.Move, atEnd.Effects);
        Assert.Equal(new PaneDropPlace.Tabs(a), fixture.Workspace.PaneDropPlace);

        // Let go on the first tab: its tabs go before that tab, and its pane closes.
        onTrip.RaiseEvent(Drag(DragDrop.DropEvent, pane.Data(), onTrip, new Point(4, 4)));
        var only = Assert.Single(fixture.Tree.Leaves);
        Assert.Equal(a, only.Id);
        Assert.Equal(new[] { notes[2].Id, notes[0].Id, notes[1].Id }, only.Tabs.ToArray());
        Assert.Equal(notes[2].Id, only.ActiveTab);
        Assert.Null(fixture.Workspace.PaneDrag);
        Assert.False(host.ViewFor(a)!.IsTakingDrops);
        Assert.False(host.ViewFor(a)!.ShowsGrip); // one pane again
        host.Close();
    });

    [Fact]
    public void ATabsMenuSplitsOnAllFourSides() => Sta.Run(() =>
    {
        using var fixture = new Fixture();
        var note = fixture.Note(NoteKind.Page, "Trip");
        var host = fixture.Host();
        var first = fixture.Tree.FocusedLeafId;
        fixture.Tree = fixture.Tree.Open(note.Id);

        // The menu of the tab, as it is now: the row of tabs is drawn again with every change.
        MenuItem[] Menu()
        {
            var tab = Find<Button>(host, $"Tab:{first}:{note.Id}");
            var holder = At(host, MiddleOf(tab, host)).OfType<Border>().First(border => border.ContextMenu is not null);
            return [.. holder.ContextMenu!.Items.OfType<MenuItem>()];
        }
        void Choose(string title) => Menu().Single(item => (string)item.Header == title).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));

        Assert.Equal(
            ["Split Right", "Split Down", "Split Left", "Split Up", "Close Tab", "Close Other Tabs"],
            Menu().Select(item => (string)item.Header));

        Choose("Split Left");
        var row = Assert.IsType<PaneSplit>(fixture.Tree.Root);
        Assert.Equal(SplitAxis.Horizontal, row.Axis);
        Assert.Equal(first, row.Children[1].Id); // the new pane is on the left, with the note in it
        Assert.Equal(new[] { note.Id }, fixture.Tree.Leaf(row.Children[0].Id)?.Tabs.ToArray());
        Assert.Equal(row.Children[0].Id, fixture.Tree.FocusedLeafId);

        Choose("Split Up");
        var stacked = Assert.IsType<PaneSplit>(Assert.IsType<PaneSplit>(fixture.Tree.Root).Children[1]);
        Assert.Equal(SplitAxis.Vertical, stacked.Axis);
        Assert.Equal(first, stacked.Children[1].Id); // and the next one above it
        Assert.Equal(3, fixture.Tree.Leaves.Count);
        Assert.Contains("Close Pane", Menu().Select(item => (string)item.Header)); // among others, a pane can be closed
        host.Close();
    });
}
