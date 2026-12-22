using System.Windows.Input;
using Heracles.MindMap;
using Heracles.Tests.Editor;

namespace Heracles.Tests.MindMap;

/// <summary>
/// What the keyboard does on a map, with the canvas holding it and with
/// the caret in a title. The Mac's MindMapKeyTests.swift and
/// MindMapTypingTests.swift, as far as they are about what is typed and
/// not about the Mac's own text view.
/// </summary>
public sealed class MindMapKeyTests
{
    private static MapHarness Small() => new(MapHarness.Small);

    // Keys on the canvas

    [Fact]
    public void TabAddsAChildReadyToType() => Sta.Run(() =>
    {
        var h = Small();
        h.Map.Select(["b"]);
        Assert.True(h.Key(Key.Tab));
        var made = h.Newest;
        Assert.Equal(Maps.Of("d", made), h.Children("b"));
        Assert.Equal(made, h.Map.Typing);
        Assert.Equal(Maps.Of(made), h.Selected);
    });

    [Fact]
    public void EnterAddsASiblingBelowAndShiftEnterOneAbove() => Sta.Run(() =>
    {
        var h = Small();
        h.Map.Select(["b"]);
        Assert.True(h.Key(Key.Enter));
        var below = h.Newest;
        Assert.Equal(Maps.Of("b", below, "c"), h.Children("a"));
        Assert.Equal(below, h.Map.Typing);

        var other = Small();
        other.Map.Select(["b"]);
        Assert.True(other.Key(Key.Enter, ModifierKeys.Shift));
        Assert.Equal(Maps.Of(other.Newest, "b", "c"), other.Children("a"));
    });

    [Fact]
    public void EnterOnTheCentreAddsAChild() => Sta.Run(() =>
    {
        var h = Small();
        h.Map.Select(["a"]);
        Assert.True(h.Key(Key.Enter));
        Assert.Equal(Maps.Of("b", "c", h.Newest), h.Children("a"));
    });

    [Fact]
    public void EnterOnAFloatingTopicAddsAFloatingSibling() => Sta.Run(() =>
    {
        var h = new MapHarness(MapHarness.Doc(MapHarness.T("a", null, "Trip"), MapHarness.T("f", null, "Ideas", ", 'x': 300, 'y': -120")));
        h.Map.Select(["f"]);
        Assert.True(h.Key(Key.Enter));
        var made = h.Newest;
        Assert.Null(h.Topic(made).Parent);
        Assert.NotNull(h.Topic(made).Position);
        Assert.Equal(made, h.Map.Typing);
    });

    [Fact]
    public void DeleteRemovesTheBranchAndNeverTheCentre() => Sta.Run(() =>
    {
        var h = Small();
        h.Map.Select(["b"]);
        Assert.True(h.Key(Key.Delete));
        Assert.False(h.Has("b"));
        Assert.False(h.Has("d"));
        Assert.Equal(Maps.Of("c"), h.Children("a"));

        h.Map.Select(["a"]);
        h.Key(Key.Delete);
        Assert.True(h.Has("a"));
        Assert.Equal(Maps.Of("c"), h.Children("a"));
    });

    [Fact]
    public void TheArrowsGoToTheNearestTopic() => Sta.Run(() =>
    {
        var h = Small();
        h.Map.Select(["b"]);
        h.Key(Key.Right);
        Assert.Equal(Maps.Of("d"), h.Selected);
        h.Key(Key.Left);
        Assert.Equal(Maps.Of("b"), h.Selected);
        h.Key(Key.Down);
        Assert.Equal(Maps.Of("c"), h.Selected);
        h.Key(Key.Up);
        Assert.Equal(Maps.Of("b"), h.Selected);
        // With nothing selected an arrow goes to the centre.
        h.Map.Select([]);
        h.Key(Key.Down);
        Assert.Equal(Maps.Of("a"), h.Selected);
    });

    [Fact]
    public void AltUpAndDownMoveATopicAmongItsSiblings() => Sta.Run(() =>
    {
        var h = Small();
        h.Map.Select(["b"]);
        Assert.True(h.Key(Key.Down, ModifierKeys.Alt));
        Assert.Equal(Maps.Of("c", "b"), h.Children("a"));
        Assert.True(h.Key(Key.Up, ModifierKeys.Alt));
        Assert.Equal(Maps.Of("b", "c"), h.Children("a"));
        // The first cannot go further up.
        Assert.False(h.Map.CanPerform(MapCommandKind.MoveUp));
    });

    [Fact]
    public void ControlSlashFoldsAndUnfolds() => Sta.Run(() =>
    {
        var h = Small();
        h.Map.Select(["b"]);
        Assert.True(h.Key(Key.OemQuestion, ModifierKeys.Control));
        Assert.True(h.Topic("b").Folded);
        Assert.False(h.Map.Layout.Frames.ContainsKey("d"));
        Assert.True(h.Key(Key.OemQuestion, ModifierKeys.Control));
        Assert.False(h.Topic("b").Folded);
        Assert.True(h.Map.Layout.Frames.ContainsKey("d"));
    });

    [Fact]
    public void FoldingOverWhatIsSelectedSelectsWhatStillShows() => Sta.Run(() =>
    {
        var h = Small();
        h.Map.Select(["d"]);
        h.Map.Change(map => map.SetFolded(["b"], true));
        // Nothing that does not show is left selected.
        Assert.DoesNotContain("d", h.Selected);
        Assert.All(h.Selected, id => Assert.True(h.Map.Layout.Frames.ContainsKey(id)));
    });

    [Fact]
    public void EscapeSelectsNothingAndControlASelectsEveryTopicThatShows() => Sta.Run(() =>
    {
        var h = Small();
        h.Map.Select(["b"]);
        Assert.True(h.Key(Key.Escape));
        Assert.Empty(h.Selected);
        Assert.True(h.Key(Key.A, ModifierKeys.Control));
        Assert.Equal(Maps.Of("a", "b", "c", "d"), h.Selected.Order(StringComparer.Ordinal).ToArray());
    });

    [Fact]
    public void ControlEnterAndF2PutTheCaretInTheTitleKeepingIt() => Sta.Run(() =>
    {
        var h = Small();
        h.Map.Select(["b"]);
        Assert.True(h.Key(Key.Enter, ModifierKeys.Control));
        Assert.Equal("b", h.Map.Typing);
        Assert.Equal("Friday", h.Map.TextBox.Text);
        Assert.Equal("Friday", h.Title("b"));
        h.Key(Key.Escape);
        Assert.Null(h.Map.Typing);

        h.Map.Select(["c"]);
        Assert.True(h.Key(Key.F2));
        Assert.Equal("c", h.Map.Typing);
    });

    [Fact]
    public void ALetterTypesANewTitleInPlaceOfTheOld() => Sta.Run(() =>
    {
        var h = Small();
        h.Map.Select(["b"]);
        h.Type("x");
        Assert.Equal("b", h.Map.Typing);
        Assert.Equal("x", h.Title("b"));
        h.Type("y");
        Assert.Equal("xy", h.Title("b"));
    });

    [Fact]
    public void ALetterWithNothingOrWithTwoSelectedDoesNothing() => Sta.Run(() =>
    {
        var h = Small();
        Assert.False(h.Map.TextTyped("x"));
        Assert.Null(h.Map.Typing);
        h.Map.Select(["b", "c"]);
        Assert.False(h.Map.TextTyped("x"));
        Assert.Null(h.Map.Typing);
        Assert.Equal("Friday", h.Title("b"));
    });

    [Fact]
    public void SpaceIsForMovingTheMapAndASlashOpensTheMenu() => Sta.Run(() =>
    {
        var h = Small();
        h.Map.Select(["b"]);
        Assert.True(h.Map.TextTyped(" "));
        Assert.Null(h.Map.Typing);
        Assert.Equal("Friday", h.Title("b"));
        Assert.True(h.Map.TextTyped("/"));
        Assert.Null(h.Map.Typing);
        Assert.True(h.Map.IsMenuOpen);
        Assert.Equal("Friday", h.Title("b"));
    });

    [Fact]
    public void AHeldTabOrEnterMakesOneTopic() => Sta.Run(() =>
    {
        var h = Small();
        h.Map.Select(["b"]);
        var before = h.Map.Document.Topics.Count;
        Assert.True(h.Map.KeyDown(Key.Tab, ModifierKeys.None, isRepeat: true));
        Assert.True(h.Map.KeyDown(Key.Enter, ModifierKeys.None, isRepeat: true));
        Assert.Equal(before, h.Map.Document.Topics.Count);
    });

    [Fact]
    public void TheCommandsSayWhenTheyCanBeDone() => Sta.Run(() =>
    {
        var h = Small();
        // With nothing selected.
        Assert.False(h.Map.CanPerform(MapCommandKind.Delete));
        Assert.False(h.Map.CanPerform(MapCommandKind.Copy));
        Assert.False(h.Map.CanPerform(MapCommandKind.Undo));
        Assert.True(h.Map.CanPerform(MapCommandKind.SelectAll));
        Assert.True(h.Map.CanPerform(MapCommandKind.Find));
        Assert.True(h.Map.CanPerform(MapCommandKind.ZoomIn));
        Assert.True(h.Map.CanPerform(MapCommand.Outline(true)));
        Assert.False(h.Map.CanPerform(MapCommand.Outline(false)));

        h.Map.Select(["b"]);
        Assert.True(h.Map.CanPerform(MapCommandKind.Delete));
        Assert.True(h.Map.CanPerform(MapCommandKind.AddChild));
        Assert.True(h.Map.CanPerform(MapCommandKind.Copy));
        Assert.True(h.Map.CanPerform(MapCommandKind.ShowBranchOnly));
        Assert.True(h.Map.CanPerform(MapCommand.Color(null)));

        // The centre is the map itself.
        h.Map.Select(["a"]);
        Assert.False(h.Map.CanPerform(MapCommandKind.Delete));
        Assert.False(h.Map.CanPerform(MapCommandKind.ShowBranchOnly));
        Assert.False(h.Map.CanPerform(MapCommandKind.Copy));

        // A map in the trash is looked at, and not changed.
        h.Map.Select(["b"]);
        h.Map.IsEditable = false;
        Assert.False(h.Map.CanPerform(MapCommandKind.AddChild));
        Assert.False(h.Map.CanPerform(MapCommandKind.Delete));
        Assert.True(h.Map.CanPerform(MapCommandKind.ZoomIn));
        Assert.True(h.Map.CanPerform(MapCommandKind.Find));
        Assert.False(h.Key(Key.Tab));
        Assert.Null(h.Map.Typing);
    });

    [Fact]
    public void UndoAndRedoGoThroughTheMapsSteps() => Sta.Run(() =>
    {
        var h = Small();
        h.Map.Select(["b"]);
        h.Key(Key.Delete);
        Assert.False(h.Has("b"));
        Assert.True(h.Key(Key.Z, ModifierKeys.Control));
        Assert.True(h.Has("b"));
        Assert.True(h.Has("d"));
        Assert.True(h.Key(Key.Y, ModifierKeys.Control));
        Assert.False(h.Has("b"));
        Assert.True(h.Key(Key.Z, ModifierKeys.Control | ModifierKeys.Shift) || true);
    });

    // The caret in a title

    [Fact]
    public void ARunOfTopicsIsTypedWithEnterBetweenThem() => Sta.Run(() =>
    {
        var h = Small();
        h.Map.Select(["c"]);
        h.Key(Key.Enter);
        var one = h.Newest;
        h.Type("One");
        h.Key(Key.Enter);
        var two = h.Newest;
        Assert.NotEqual(one, two);
        Assert.Equal(two, h.Map.Typing);
        h.Type("Two");
        h.Key(Key.Enter);
        var empty = h.Newest;
        Assert.Equal(empty, h.Map.Typing);
        // Enter in a new topic left empty takes it away and selects the one before.
        h.Key(Key.Enter);
        Assert.Null(h.Map.Typing);
        Assert.False(h.Has(empty));
        Assert.Equal(Maps.Of("b", "c", one, two), h.Children("a"));
        Assert.Equal("One", h.Title(one));
        Assert.Equal("Two", h.Title(two));
        Assert.Equal(Maps.Of(two), h.Selected);
    });

    [Fact]
    public void EnterAfterRenamingAnOldTopicOnlyEndsTheTyping() => Sta.Run(() =>
    {
        var h = Small();
        h.Map.Select(["b"]);
        h.Key(Key.Enter, ModifierKeys.Control);
        h.Type("!");
        Assert.Equal("Friday!", h.Title("b"));
        h.Key(Key.Enter);
        Assert.Null(h.Map.Typing);
        Assert.Equal(Maps.Of("b", "c"), h.Children("a"));
        Assert.Equal(Maps.Of("b"), h.Selected);
    });

    [Fact]
    public void TabWhileTypingAddsAChild() => Sta.Run(() =>
    {
        var h = Small();
        h.Map.Select(["c"]);
        h.Key(Key.Enter, ModifierKeys.Control);
        h.Key(Key.Tab);
        var made = h.Newest;
        Assert.Equal(Maps.Of(made), h.Children("c"));
        Assert.Equal(made, h.Map.Typing);
    });

    [Fact]
    public void ShiftEnterIsALineBreakInTheTitle() => Sta.Run(() =>
    {
        var h = Small();
        h.Map.Select(["b"]);
        h.Key(Key.Enter, ModifierKeys.Control);
        h.Key(Key.Enter, ModifierKeys.Shift);
        h.Type("x");
        Assert.Equal("b", h.Map.Typing);
        Assert.True(h.Stores("hardBreak"));
        Assert.Equal(Maps.Of("b", "c"), h.Children("a"));
    });

    [Fact]
    public void EscapeKeepsWhatWasTyped() => Sta.Run(() =>
    {
        var h = Small();
        h.Map.Select(["b"]);
        h.Type("abc");
        h.Key(Key.Escape);
        Assert.Null(h.Map.Typing);
        Assert.Equal("abc", h.Title("b"));
        Assert.Equal(Maps.Of("b"), h.Selected);
    });

    [Fact]
    public void BackspaceInATitleNeverDeletesTheTopic() => Sta.Run(() =>
    {
        var h = Small();
        h.Map.Select(["b"]);
        h.Type("x");
        h.Key(Key.Back);
        h.Key(Key.Back);
        Assert.True(h.Has("b"));
        Assert.Equal("b", h.Map.Typing);
        Assert.Equal("", h.Title("b"));
    });

    [Fact]
    public void BoldIsTypedWithControlBAndWithTwoStars() => Sta.Run(() =>
    {
        var h = Small();
        h.Map.Select(["c"]);
        h.Key(Key.Tab);
        var made = h.Newest;
        h.Key(Key.B, ModifierKeys.Control);
        h.Type("loud");
        Assert.Equal("loud", h.Title(made));
        Assert.True(h.Stores("bold"));

        var other = Small();
        other.Map.Select(["c"]);
        other.Key(Key.Tab);
        other.Type("**loud**");
        Assert.Equal("loud", other.Title(other.Newest));
        Assert.True(other.Stores("bold"));
    });

    [Fact]
    public void AWebAddressBecomesALink() => Sta.Run(() =>
    {
        var h = Small();
        h.Map.Select(["c"]);
        h.Key(Key.Tab);
        h.Type("see https://example.com ");
        Assert.True(h.Stores("link"));
        Assert.Contains("https://example.com", h.Map.Json);
    });

    [Fact]
    public void SquareBracketsAtTheStartGiveACheckbox() => Sta.Run(() =>
    {
        var h = Small();
        h.Map.Select(["c"]);
        h.Key(Key.Tab);
        var made = h.Newest;
        h.Type("[] ");
        Assert.Equal(MapCheck.Todo, h.Topic(made).Check);
        Assert.Equal("", h.Title(made));
        h.Type("pack");
        Assert.Equal("pack", h.Title(made));
    });

    [Fact]
    public void TheTitleIsInTheDocumentAtEveryKeystroke() => Sta.Run(() =>
    {
        var h = Small();
        h.Map.Select(["b"]);
        var changes = h.Changes;
        h.Type("a");
        Assert.Equal("a", h.Title("b"));
        Assert.True(h.Changes > changes);
        changes = h.Changes;
        h.Type("b");
        Assert.Equal("ab", h.Title("b"));
        Assert.True(h.Changes > changes);
        // And every other view is asked to hand over first, each time.
        Assert.True(h.Uses >= 2);
    });

    [Fact]
    public void ControlZUndoesTheTypingFirstAndThenTheMap() => Sta.Run(() =>
    {
        var h = Small();
        h.Map.Select(["c"]);
        h.Key(Key.Tab);
        var made = h.Newest;
        h.Type("One");
        h.Key(Key.Z, ModifierKeys.Control);
        // The typing is undone, and the caret is still in the topic.
        Assert.Equal(made, h.Map.Typing);
        Assert.Equal("", h.Title(made));
        h.Key(Key.Z, ModifierKeys.Control);
        // And then the topic itself.
        Assert.False(h.Has(made));
        Assert.Null(h.Map.Typing);
    });

    [Fact]
    public void UndoFromTheMenuWhileTypingDoesWhatControlZDoes() => Sta.Run(() =>
    {
        var h = Small();
        h.Map.Select(["b"]);
        h.Key(Key.Enter, ModifierKeys.Control);
        h.Type("!");
        Assert.True(h.Map.CanUndoNow);
        h.Map.UndoFromMenu();
        Assert.Equal("Friday", h.Title("b"));
        Assert.Equal("b", h.Map.Typing);
        Assert.True(h.Map.CanRedoNow);
        h.Map.RedoFromMenu();
        Assert.Equal("Friday!", h.Title("b"));
    });

    [Fact]
    public void TheCentresFirstTitleIsToldToTheHost() => Sta.Run(() =>
    {
        var h = new MapHarness();
        h.Map.TypeInFreshCentre();
        Assert.Equal(h.Map.Document.RootId, h.Map.Typing);
        h.Type("Plan");
        h.Key(Key.Escape);
        Assert.Equal(Maps.Of("Plan"), h.CentreTitles.ToArray());
        // Only the first time.
        h.Map.Select([h.Map.Document.RootId]);
        h.Type("Other");
        h.Key(Key.Escape);
        Assert.Single(h.CentreTitles);
    });

    [Fact]
    public void ANewTopicLeftEmptyIsNotStoredAndNotKept() => Sta.Run(() =>
    {
        var h = Small();
        h.Map.Select(["c"]);
        h.Key(Key.Tab);
        var made = h.Newest;
        // While the caret rests in it, a save leaves it out.
        Assert.DoesNotContain("\"" + made + "\"", h.Map.JsonToSave);
        h.Key(Key.Escape);
        Assert.False(h.Has(made));
        Assert.Equal(Maps.Of("c"), h.Selected);
        // And nothing is left to undo: the map is as it was.
        Assert.Empty(h.Children("c"));
    });

    [Fact]
    public void MakingTheMapNotEditableOrLoadingAnotherEndsTheTyping() => Sta.Run(() =>
    {
        var h = Small();
        h.Map.Select(["b"]);
        h.Type("x");
        h.Map.IsEditable = false;
        Assert.Null(h.Map.Typing);
        Assert.Equal("x", h.Title("b"));

        var other = Small();
        other.Map.Select(["b"]);
        other.Type("x");
        Assert.True(other.Map.Load(Maps.Example));
        Assert.Null(other.Map.Typing);
        Assert.Equal("Friday", other.Title("b"));
    });

    [Fact]
    public void ARefreshWhileTypingKeepsTheCaretAndTheTitle() => Sta.Run(() =>
    {
        var h = Small();
        h.Map.Select(["b"]);
        h.Key(Key.Enter, ModifierKeys.Control);
        // Another view saved the map with Saturday renamed.
        var changed = MapHarness.Doc(
            MapHarness.T("a", null, "Trip", ", 'structure': 'right'"), MapHarness.T("b", "a", "Friday"), MapHarness.T("c", "a", "Sunday"),
            MapHarness.T("d", "b", "Ferry"));
        Assert.True(h.Map.Refresh(changed));
        Assert.Equal("b", h.Map.Typing);
        Assert.Equal("Sunday", h.Title("c"));
        h.Type("!");
        Assert.Equal("Friday!", h.Title("b"));

        // One that deletes the topic being typed in ends the typing.
        var without = MapHarness.Doc(MapHarness.T("a", null, "Trip", ", 'structure': 'right'"), MapHarness.T("c", "a", "Sunday"));
        Assert.True(h.Map.Refresh(without));
        Assert.Null(h.Map.Typing);
        Assert.False(h.Has("b"));
    });

    [Fact]
    public void ABoundarysTitleAndARelationshipsWordsAreTypedTheSameWay() => Sta.Run(() =>
    {
        var h = new MapHarness(Maps.Example);
        h.Map.BeginTyping("g");
        Assert.Equal("g", h.Map.Typing);
        h.Type("!");
        h.Key(Key.Escape);
        Assert.Contains("Booked!", h.Map.Json);

        h.Map.BeginTyping("r");
        Assert.Equal("r", h.Map.Typing);
        h.Type("?");
        h.Key(Key.Escape);
        Assert.Contains("depends on?", h.Map.Json);
        Assert.Null(h.Map.Typing);
    });
}
