using System.Windows;
using System.Windows.Controls;
using Heracles.Editor;
using Heracles.Emojis;
using static Heracles.Tests.Editor.EditorTestSupport;

namespace Heracles.Tests.Editor;

/// <summary>The panels the editor asked to have shown, in place of showing them.</summary>
internal sealed class PanelsShown
{
    public List<FrameworkElement> All { get; } = [];

    /// <summary>How many times a panel was told to go away.</summary>
    public int Closed { get; set; }

    public EmojiPicker Picker => Assert.IsType<EmojiPicker>(All[^1]);
}

internal static class EditorEmojiHarness
{
    /// <summary>Have the editor hand its panels over in place of showing them.</summary>
    public static PanelsShown CatchPanels(this EditorHarness harness)
    {
        var shown = new PanelsShown();
        harness.Editor.ShowPanel = (panel, _, _) =>
        {
            shown.All.Add(panel);
            return () => shown.Closed++;
        };
        // What is chosen here is not for anyone's list of what they chose lately.
        harness.Editor.EmojiMemory = new EmojiMemory(null);
        return shown;
    }

    /// <summary>Choose an entry of the menu on a block's text. False when it is not offered.</summary>
    public static bool ChooseFromTextMenu(this EditorHarness harness, string title)
    {
        if (harness.Editor.TextMenu().FirstOrDefault(item => item.Title == title) is not { Run: { } run }) return false;
        run();
        return true;
    }

    public static string[] TextMenuTitles(this EditorHarness harness) => [.. harness.Editor.TextMenu().Select(item => item.Title)];
}

// The Mac's EditorEmojiTests. A right-click is not made here: Windows' own
// text box puts the caret where the click was before the menu opens, unless
// the click was inside what was selected, and the editor reads the selection
// as the menu opens. What is tested is everything from there on. The click
// itself is made with a real mouse, in tools\e2e\check-input.ps1.

public sealed class EditorEmojiTests
{
    private const string Insert = "Insert Emoji…";

    [Fact]
    public void TheMenuOnTextOffersAnEmojiWithOrWithoutASelection() => Sta.Run(() =>
    {
        var harness = new EditorHarness(P("a", "Hello world"));
        harness.Caret("a", 5);
        Assert.Equal([Insert, "Copy Link to Block"], harness.TextMenuTitles());

        harness.Editor.Select(EditorSelection.Text("a", 0, 5));
        // After the marks, which are for the words selected.
        Assert.Equal(
            ["Add Link…", "Bold", "Italic", "Underline", "Strikethrough", "Code", Insert, "Copy Link to Block"],
            harness.TextMenuTitles());
    });

    [Fact]
    public void ItIsOfferedInCodeTooAndNotInANoteThatCannotBeChanged() => Sta.Run(() =>
    {
        var harness = new EditorHarness(P("a", "Hello"), Code("c", "let x"));
        harness.Caret("c", 2);
        // Links and marks are not for code. An emoji is.
        Assert.Equal([Insert], harness.TextMenuTitles());
        harness.Editor.Select(EditorSelection.Text("c", 0, 3));
        Assert.Equal([Insert], harness.TextMenuTitles());

        harness.Caret("a", 2);
        harness.Editor.IsEditable = false;
        harness.Caret("a", 2);
        Assert.Empty(harness.TextMenuTitles());
    });

    [Fact]
    public void AnEmojiIsTypedWhereItIsPut() => Sta.Run(() =>
    {
        var harness = new EditorHarness(P("a", "Hello world"), P("b", "Next"));
        harness.Caret("b", 0);
        harness.Editor.InsertEmoji("🎉", "a", 5, 5);

        Assert.Equal("p#a Hello🎉 world\np#b Next", harness.Outline);
        // The caret is after it, in that block, with the keyboard.
        Assert.Equal("a|7", harness.Selection);
        Assert.Same(harness.Page.TextBoxFor("a"), harness.Focused);
        Assert.Equal(1, harness.Host.Changes);
        harness.Type("!");
        Assert.Equal("p#a Hello🎉! world\np#b Next", harness.Outline);
    });

    [Fact]
    public void ItReplacesWhatWasSelectedAndIsOneStepToUndo() => Sta.Run(() =>
    {
        var harness = new EditorHarness(P("a", "Hello world"));
        harness.Caret("a", 11);
        harness.Type("!");
        harness.Editor.InsertEmoji("👨‍👩‍👧‍👦", "a", 6, 11);
        Assert.Equal("p#a Hello 👨‍👩‍👧‍👦!", harness.Outline);

        harness.Type("?");
        harness.Editor.Undo();
        Assert.Equal("p#a Hello 👨‍👩‍👧‍👦!", harness.Outline);
        harness.Editor.Undo();
        Assert.Equal("p#a Hello world!", harness.Outline);
        Assert.Equal("a|6-11", harness.Selection);
    });

    [Fact]
    public void ItTakesTheStyleOfTheTextItIsPutIn() => Sta.Run(() =>
    {
        var harness = new EditorHarness(P("a", "Hello world"));
        harness.Editor.Select(EditorSelection.Text("a", 0, 5));
        harness.Editor.Toggle(TextMark.Bold);
        harness.Editor.InsertEmoji("🎉", "a", 3, 3);

        Assert.Equal("[b:Hel🎉lo][ world]", Shape(harness.Editor.Document.Blocks[0].Text));
    });

    [Fact]
    public void InCodeItIsTypedAsItIs() => Sta.Run(() =>
    {
        var harness = new EditorHarness(Code("c", "let x"));
        harness.Editor.InsertEmoji("🎉", "c", 3, 3);

        Assert.Equal("code#c let🎉 x", harness.Outline);
        Assert.Equal("c|5", harness.Selection);
    });

    [Fact]
    public void NothingIsTypedIntoANoteThatCannotBeChangedOrABlockThatIsGone() => Sta.Run(() =>
    {
        var harness = new EditorHarness(P("a", "Hello"), Divider("d"));
        harness.Editor.InsertEmoji("🎉", "zzz", 0, 0);
        // Nor into a block that has no text.
        harness.Editor.InsertEmoji("🎉", "d", 0, 0);
        harness.Editor.InsertEmoji("", "a", 0, 0);
        harness.Editor.IsEditable = false;
        harness.Editor.InsertEmoji("🎉", "a", 0, 0);

        Assert.Equal("p#a Hello\ndivider#d", harness.Outline);
        Assert.Equal(0, harness.Host.Changes);
    });

    [Fact]
    public void APlaceBeyondTheTextIsItsEnd() => Sta.Run(() =>
    {
        var harness = new EditorHarness(P("a", "Hello"));
        harness.Editor.InsertEmoji("🎉", "a", 40, 44);

        Assert.Equal("p#a Hello🎉", harness.Outline);
    });

    [Fact]
    public void ChoosingItFromTheMenuAsksWhichAndTypesTheAnswer() => Sta.Run(() =>
    {
        var harness = new EditorHarness(P("a", "Hello world"));
        var shown = harness.CatchPanels();
        harness.Caret("a", 5);
        Assert.True(harness.ChooseFromTextMenu(Insert));

        var picker = shown.Picker;
        Assert.Equal(EmojiPurpose.Text, picker.Purpose);
        Assert.Equal("p#a Hello world", harness.Outline);
        picker.Choose("🎉");
        Assert.Equal("p#a Hello🎉 world", harness.Outline);
        Assert.Equal("a|7", harness.Selection);
        // The panel is taken away, and what was chosen is remembered.
        Assert.Equal(1, shown.Closed);
        Assert.Equal(["🎉"], harness.Editor.EmojiMemory.Recent);
    });

    [Fact]
    public void ItGoesOverWhatWasSelectedWhenTheMenuOpened() => Sta.Run(() =>
    {
        // A right-click inside what was selected leaves it selected, and the
        // emoji replaces it, as typing would.
        var harness = new EditorHarness(P("a", "Hello world"));
        var shown = harness.CatchPanels();
        harness.Editor.Select(EditorSelection.Text("a", 6, 11));
        Assert.True(harness.ChooseFromTextMenu(Insert));
        Assert.Equal("a|6-11", harness.Selection);
        shown.Picker.Choose("🌍");

        Assert.Equal("p#a Hello 🌍", harness.Outline);
    });

    [Fact]
    public void ARightClickInAnotherBlockPutsItWhereTheClickWas() => Sta.Run(() =>
    {
        var harness = new EditorHarness(P("a", "Hello world"), P("b", "Second line"));
        var shown = harness.CatchPanels();
        harness.Editor.Select(EditorSelection.Text("a", 0, 5));
        // What the right button does on a block that is not being typed in:
        // the caret goes where the click was. Here, at its very start.
        harness.Editor.ActivateAt("b", new Point(EditorTheme.TextPadding + 0.5, 6));
        Assert.Equal("b|0", harness.Selection);
        Assert.True(harness.ChooseFromTextMenu(Insert));
        shown.Picker.Choose("🌍");

        Assert.Equal("p#a Hello world\np#b 🌍Second line", harness.Outline);
    });

    [Fact]
    public void ARightClickOnABlockThatIsNotBeingTypedInIsOwedItsMenu() => Sta.Run(() =>
    {
        // Windows brings a text box's menu up for a click that went down in
        // the box. This one went down on the words as they stand while
        // nobody types in them, and the text box took their place under the
        // pointer: Windows then brings up nothing. So the editor does, when
        // the button is let go. Found by a real mouse: the first right-click
        // on a block only moved the caret, and the second showed the menu.
        var harness = new EditorHarness(P("a", "Hello world"), P("b", "Second line"));
        harness.Caret("a", 3);
        // Nothing owed for a click in the box being typed in: that menu is Windows' to bring up.
        Assert.Null(harness.Page.RightReleased());

        harness.Page.StaticTextRightPressed("b", new Point(EditorTheme.TextPadding + 0.5, 6));
        Assert.Equal("b|0", harness.Selection);
        Assert.Same(harness.Page.TextBoxFor("b"), harness.Page.RightReleased());
        // Once.
        Assert.Null(harness.Page.RightReleased());
        // And what it is owed is that block's menu, for the place the click was.
        Assert.Equal([Insert, "Copy Link to Block"], harness.TextMenuTitles());
    });

    [Fact]
    public void TheMenuOfATextBoxIsFilledWithTheEditorsEntriesAndTheClipboards() => Sta.Run(() =>
    {
        var harness = new EditorHarness(P("a", "Hello world"));
        harness.Caret("a", 5);
        var menu = new ContextMenu();
        harness.Editor.FillTextMenu(harness.Focused!, menu);

        var titles = menu.Items.Cast<object>().Select(item => item is MenuItem entry ? entry.Header as string : "").ToList();
        Assert.Equal([Insert, "Copy Link to Block", "", "Cut", "Copy", "Paste", "Paste as Plain Text"], titles);
    });

    [Fact]
    public void TheFormatMenuPutsItAtTheCaretOrOverTheSelection() => Sta.Run(() =>
    {
        var harness = new EditorHarness(P("a", "Hello world"));
        var shown = harness.CatchPanels();
        harness.Editor.Select(EditorSelection.Text("a", 6, 11));
        harness.Editor.Apply(new EditorFormat.OfEmoji());
        shown.Picker.Choose("🌍");
        Assert.Equal("p#a Hello 🌍", harness.Outline);

        // With whole blocks selected there is no place for one.
        harness.Editor.Select(EditorSelection.Blocks(["a"]));
        harness.Editor.Apply(new EditorFormat.OfEmoji());
        Assert.Single(shown.All);
        // Nor in a note that cannot be changed.
        harness.Caret("a", 2);
        harness.Editor.IsEditable = false;
        harness.Editor.Apply(new EditorFormat.OfEmoji());
        Assert.Single(shown.All);
    });

    [Fact]
    public void EscapeTakesThePanelAwayAndTypesNothing() => Sta.Run(() =>
    {
        var harness = new EditorHarness(P("a", "Hello world"));
        var shown = harness.CatchPanels();
        harness.Caret("a", 5);
        harness.ChooseFromTextMenu(Insert);
        shown.Picker.Escape();

        Assert.Equal(1, shown.Closed);
        Assert.Equal("p#a Hello world", harness.Outline);
        Assert.Equal(0, harness.Host.Changes);
        Assert.Empty(harness.Editor.EmojiMemory.Recent);
    });

    [Fact]
    public void AskingAgainTakesTheFirstPanelAway() => Sta.Run(() =>
    {
        var harness = new EditorHarness(P("a", "Hello world"));
        var shown = harness.CatchPanels();
        harness.Caret("a", 5);
        harness.ChooseFromTextMenu(Insert);
        harness.ChooseFromTextMenu(Insert);

        Assert.Equal(2, shown.All.Count);
        Assert.Equal(1, shown.Closed);
    });

    [Fact]
    public void ACalloutsIconIsChosenFromThePanelToo() => Sta.Run(() =>
    {
        var harness = new EditorHarness(Callout("c", P("a", "Mind the gap")));
        var shown = harness.CatchPanels();
        harness.Editor.ChooseEmoji("c", harness.Page);

        var picker = shown.Picker;
        Assert.Equal(EmojiPurpose.CalloutIcon, picker.Purpose);
        // The icon it has is marked, and a callout is never without one.
        Assert.True(picker.IsCurrent(new EmojiTile("💡", "", [])));
        Assert.Equal(Visibility.Collapsed, picker.RemoveButton.Visibility);
        picker.Choose("🚧");
        Assert.Equal("🚧", harness.Editor.Document.Block("c")?.Emoji);
        Assert.Equal(1, shown.Closed);
        // The next panel the editor opens has it among the last chosen.
        Assert.Equal(["🚧"], harness.Editor.EmojiMemory.Recent);
        harness.Editor.Undo();
        Assert.Equal("💡", harness.Editor.Document.Block("c")?.Emoji);
    });

    [Fact]
    public void ACalloutInANoteThatCannotBeChangedKeepsItsIcon() => Sta.Run(() =>
    {
        var harness = new EditorHarness(Callout("c", P("a", "Mind the gap")));
        var shown = harness.CatchPanels();
        harness.Editor.IsEditable = false;
        harness.Editor.ChooseEmoji("c", harness.Page);
        harness.Editor.ChooseEmoji("missing", harness.Page);

        Assert.Empty(shown.All);
    });

    // In a note's text, as it is drawn

    [Fact]
    public void AnEmojiTheLibraryThatDrawsThemHasNotHeardOfIsStillOnePicture() => Sta.Run(() =>
    {
        // The library finds emoji in text by a list of its own, which ends
        // at Emoji 15.0. The app finds them by the core's list, so that a
        // note draws in colour exactly what the panel offers. Which newer
        // emoji this PC has a picture for depends on its Windows: the first
        // there is, if there is one.
        var known = global::Emoji.Wpf.EmojiData.MatchOne;
        var newer = EmojiCatalog.System.Groups.SelectMany(group => group.Emoji).Select(emoji => emoji.Text).FirstOrDefault(text =>
        {
            var match = known.Match(text);
            return !(match.Success && match.Index == 0 && match.Length == text.Length);
        });
        if (newer is null) return;

        var block = P("a", $"One {newer} two");
        var inlines = EditorTheme.Inlines(block, emoji: true).ToList();
        var emoji = Assert.Single(inlines.OfType<global::Emoji.Wpf.EmojiInline>());
        Assert.Equal(newer, emoji.Text);
        Assert.Equal(3, inlines.Count);
    });

    [Fact]
    public void AnEmojiThisPcCannotDrawIsLeftAsText() => Sta.Run(() =>
    {
        // One character kept for private use stands in for an emoji newer
        // than the system: no picture, so no element that would draw a box.
        var block = P("a", "Odd " + ((char)0xE000) + " one, and 😀");
        var inlines = EditorTheme.Inlines(block, emoji: true).ToList();

        Assert.Equal("😀", Assert.Single(inlines.OfType<global::Emoji.Wpf.EmojiInline>()).Text);
    });

    [Fact]
    public void ANotesIconIsOnePictureWhateverEmojiItIs() => Sta.Run(() =>
    {
        // One emoji this PC draws is its picture. A letter, which an older
        // version let a note have for an icon, is still shown.
        var picture = Assert.IsType<Image>(EmojiGlyphs.Shown("😀", 18));
        Assert.Same(EmojiGlyphs.Picture("😀"), picture.Source);
        Assert.InRange(picture.Height, 20, 28);
        Assert.IsNotType<Image>(EmojiGlyphs.Shown("A", 18));
        Assert.IsNotType<Image>(EmojiGlyphs.Shown("😀😀", 18));
    });
}
