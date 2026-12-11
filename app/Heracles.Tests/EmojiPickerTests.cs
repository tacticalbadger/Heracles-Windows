using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using Heracles.Emojis;
using Heracles.Tests.Editor;

namespace Heracles.Tests;

/// <summary>
/// The panel, laid out as its popup would lay it out, in no window, over
/// every emoji in Unicode's list. Made and used inside <see cref="Sta.Run"/>.
/// </summary>
internal sealed class PickerHarness
{
    public EmojiMemory Memory { get; } = new(null);

    public List<string?> Chosen { get; } = [];

    public int Cancelled { get; private set; }

    public EmojiPicker Picker { get; }

    public PickerHarness(
        EmojiPurpose purpose = EmojiPurpose.Text, string? current = null, bool canRemove = false, string[]? recent = null, int tone = 0)
    {
        foreach (var text in (recent ?? []).Reverse()) Memory.Note(text);
        Memory.Tone = tone;
        Picker = new EmojiPicker(purpose, Chosen.Add, current, canRemove, TestEmoji.All(), Memory) { Cancelled = () => Cancelled++ };
        Layout();
    }

    public void Layout()
    {
        Views.Layout(Picker, EmojiPicker.PanelSize.Width, EmojiPicker.PanelSize.Height);
        Views.Pump();
        Picker.UpdateLayout();
    }

    public EmojiGridView Grid => Picker.Grid;

    public string[] Titles => [.. Picker.Sections.Select(section => section.Title)];

    /// <summary>Type into the search field, as the keyboard does.</summary>
    public void Type(string text)
    {
        Picker.SearchField.Text = text;
        Layout();
    }

    public EmojiPath? PathOf(string text)
    {
        for (var section = 0; section < Picker.Sections.Count; section++)
        {
            var tiles = Picker.Sections[section].Tiles;
            for (var item = 0; item < tiles.Count; item++)
            {
                if (tiles[item].Text == text) return new EmojiPath(section, item);
            }
        }
        return null;
    }

    /// <summary>Where a picture is among the pictures, brought into sight first.</summary>
    public Rect FrameOf(string text)
    {
        if (PathOf(text) is not { } path) return Rect.Empty;
        Picker.Reveal(path);
        Layout();
        return Grid.FrameOf(path);
    }

    public static Point Middle(Rect frame) => new(frame.Left + frame.Width / 2, frame.Top + frame.Height / 2);

    public void Click(string text)
    {
        var at = Middle(FrameOf(text));
        Grid.Press(at);
        Grid.Release(at);
    }

    public static void Click(ButtonBase button) => button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
}

public sealed class EmojiPickerTests
{
    private static readonly string[] Groups = TestEmoji.Names();

    [Fact]
    public void ThePanelShowsEveryGroupEightPicturesToARow() => Sta.Run(() =>
    {
        var harness = new PickerHarness();

        Assert.Equal(Groups, harness.Titles);
        Assert.Equal(9, harness.Grid.Sections.Count);
        Assert.Equal(CoreApi.EmojiLibrary()[0].Emoji.Length, harness.Grid.Sections[0].Tiles.Count);
        // The first eight share a row, and the ninth starts the next.
        var first = harness.Grid.FrameOf(new EmojiPath(0, 0));
        var eighth = harness.Grid.FrameOf(new EmojiPath(0, 7));
        var ninth = harness.Grid.FrameOf(new EmojiPath(0, 8));
        Assert.True(first.Top == eighth.Top && eighth.Left > first.Left);
        Assert.True(ninth.Top > first.Top && ninth.Left == first.Left);
        Assert.Equal(EmojiPicker.PanelSize, harness.Picker.RenderSize);
        // Wide enough for the eight, beside the bar that scrolls them.
        Assert.True(harness.Picker.Scroll.ViewportWidth >= EmojiPicker.Columns * EmojiPicker.Side, $"{harness.Picker.Scroll.ViewportWidth}");
    });

    [Fact]
    public void ANotesIconHasWhatWasSuggestedBeforeAndWhatWasChosenLately() => Sta.Run(() =>
    {
        Assert.Equal(["Suggested", .. Groups], new PickerHarness(EmojiPurpose.NoteIcon).Titles);
        Assert.Equal(["Recent", "Suggested", .. Groups], new PickerHarness(EmojiPurpose.NoteIcon, recent: ["🦊"]).Titles);
        Assert.Equal(["Recent", .. Groups], new PickerHarness(EmojiPurpose.Text, recent: ["🦊"]).Titles);
    });

    [Fact]
    public void OnlyThePicturesInSightAreMade() => Sta.Run(() =>
    {
        // Nearly two thousand pictures, and a panel that shows eighty.
        var harness = new PickerHarness();
        var all = harness.Picker.Sections.Sum(section => section.Tiles.Count);
        Assert.True(all > 1_800, $"{all}");
        Assert.InRange(harness.Grid.MadeCount, 40, 200);
        Assert.NotNull(harness.Grid.ViewFor(new EmojiPath(0, 0)));

        // The last of the flags: made once it is in sight, and the first face let go.
        var flags = harness.Picker.Sections.Count - 1;
        var last = new EmojiPath(flags, harness.Picker.Sections[flags].Tiles.Count - 1);
        Assert.Null(harness.Grid.ViewFor(last));
        harness.Picker.Reveal(last);
        harness.Layout();
        Assert.NotNull(harness.Grid.ViewFor(last));
        Assert.Null(harness.Grid.ViewFor(new EmojiPath(0, 0)));
        Assert.InRange(harness.Grid.MadeCount, 40, 200);
    });

    [Fact]
    public void WhatIsTypedIsLookedForAndTheFirstFoundIsMarked() => Sta.Run(() =>
    {
        var harness = new PickerHarness();
        harness.Type("red heart");

        Assert.Single(harness.Picker.Sections);
        Assert.Equal(TestEmoji.Heart, harness.Picker.Sections[0].Tiles[0].Text);
        Assert.Single(harness.Grid.Sections);
        Assert.Equal(new EmojiPath(0, 0), harness.Grid.Selected);
        Assert.Equal("red heart", harness.Picker.NameLabel.Text);

        // Taking the letters away brings everything back.
        harness.Type("");
        Assert.Equal(Groups, harness.Titles);
        Assert.Null(harness.Grid.Selected);
        Assert.Equal("Choose an emoji", harness.Picker.NameLabel.Text);
    });

    [Fact]
    public void ReturnTakesTheFirstFound() => Sta.Run(() =>
    {
        var harness = new PickerHarness();
        harness.Type("red heart");

        Assert.True(harness.Picker.FieldKey(Key.Enter));
        Assert.Equal([TestEmoji.Heart], harness.Chosen);
        Assert.Equal([TestEmoji.Heart], harness.Memory.Recent);
    });

    [Fact]
    public void ReturnWithNothingFoundChoosesNothing() => Sta.Run(() =>
    {
        var harness = new PickerHarness();
        Assert.True(harness.Picker.FieldKey(Key.Enter));
        harness.Type("qqqzzz");
        Assert.Equal(["No emoji found"], harness.Titles);
        Assert.True(harness.Picker.FieldKey(Key.Enter));

        Assert.Empty(harness.Chosen);
        Assert.Empty(harness.Memory.Recent);
    });

    [Fact]
    public void AClickOnAPictureChoosesIt() => Sta.Run(() =>
    {
        var harness = new PickerHarness();
        harness.Click("🦊");

        Assert.Equal(["🦊"], harness.Chosen);
        Assert.Equal(["🦊"], harness.Memory.Recent);
    });

    [Fact]
    public void AClickThatEndsSomewhereElseChoosesNothing() => Sta.Run(() =>
    {
        var harness = new PickerHarness();
        var grin = harness.FrameOf("😀");
        // On a heading.
        var heading = new Point(grin.Left + 5, grin.Top - 12);
        Assert.Null(harness.Grid.PathAt(heading));
        harness.Grid.Press(heading);
        harness.Grid.Release(heading);
        // Down on one picture and up on another.
        harness.Grid.Press(PickerHarness.Middle(grin));
        harness.Grid.Release(new Point(grin.Left + grin.Width * 2.5, grin.Top + grin.Height / 2));
        // Beside the last picture of a row that is not full, and under the last row.
        var flags = harness.Picker.Sections.Count - 1;
        var last = harness.Grid.FrameOf(new EmojiPath(flags, harness.Picker.Sections[flags].Tiles.Count - 1));
        Assert.Null(harness.Grid.PathAt(new Point(last.Left + last.Width / 2, last.Bottom + 20)));

        Assert.Empty(harness.Chosen);
    });

    [Fact]
    public void TheToneChosenIsRememberedAndEveryHandTakesIt() => Sta.Run(() =>
    {
        var harness = new PickerHarness(EmojiPurpose.NoteIcon);
        Assert.Equal(6, harness.Picker.ToneBox.Items.Count);
        Assert.NotNull(harness.PathOf("👋"));

        harness.Picker.ToneBox.SelectedIndex = 3;
        harness.Layout();
        Assert.Equal(3, harness.Memory.Tone);
        Assert.Null(harness.PathOf("👋"));
        harness.Click("👋🏽");
        Assert.Equal(["👋🏽"], harness.Chosen);

        // The next panel opens in the same tone.
        var next = new PickerHarness(tone: 3);
        Assert.Equal(3, next.Picker.ToneBox.SelectedIndex);
        Assert.NotNull(next.PathOf("👋🏽"));
    });

    [Fact]
    public void APictureOffersEveryToneOfItselfWhateverTheToneIs() => Sta.Run(() =>
    {
        var harness = new PickerHarness(tone: 2);
        var shake = PickerHarness.Middle(harness.FrameOf("🤝🏼"));

        // A click with the other button: the pictures are the hand's own.
        Assert.True(harness.Grid.OtherPress(shake));
        harness.Layout();
        var tones = Assert.Single(harness.Picker.Sections);
        Assert.Equal("handshake: skin tones", tones.Title);
        // None, the five, and the twenty pairings.
        Assert.Equal(26, tones.Tiles.Count);
        Assert.Equal(["🤝", "🤝🏻", "🤝🏼"], tones.Tiles.Take(3).Select(tile => tile.Text));
        Assert.Equal("🫱🏻‍🫲🏼", tones.Tiles[6].Text);
        Assert.True(harness.Picker.ShowsTones);
        harness.Click("🫱🏻‍🫲🏼");
        Assert.Equal(["🫱🏻‍🫲🏼"], harness.Chosen);

        // A face has no tones to offer.
        var plain = new PickerHarness(tone: 2);
        Assert.False(plain.Grid.OtherPress(PickerHarness.Middle(plain.FrameOf("😀"))));
        Assert.Equal(Groups, plain.Titles);
        Assert.False(plain.Picker.ShowsTones);
    });

    [Fact]
    public void TheWayBackFromTheTonesOfAPictureIsEscapeOrTheButton() => Sta.Run(() =>
    {
        var harness = new PickerHarness();
        Assert.Equal(Visibility.Collapsed, harness.Picker.BackButton.Visibility);
        Assert.True(harness.Grid.OtherPress(PickerHarness.Middle(harness.FrameOf("👋"))));
        harness.Layout();
        Assert.Equal(Visibility.Visible, harness.Picker.BackButton.Visibility);

        // Escape goes back to every emoji first, and only then takes the panel away.
        Assert.True(harness.Picker.Escape());
        harness.Layout();
        Assert.Equal(Groups, harness.Titles);
        Assert.Equal(0, harness.Cancelled);
        Assert.True(harness.Picker.Escape());
        Assert.Equal(1, harness.Cancelled);

        Assert.True(harness.Grid.OtherPress(PickerHarness.Middle(harness.FrameOf("👋"))));
        PickerHarness.Click(harness.Picker.BackButton);
        harness.Layout();
        Assert.Equal(Groups, harness.Titles);
        // And so does a word typed: it is looked for among them all.
        Assert.True(harness.Grid.OtherPress(PickerHarness.Middle(harness.FrameOf("👋"))));
        harness.Type("fox");
        Assert.False(harness.Picker.ShowsTones);
        Assert.Equal("🦊", harness.Picker.Sections[0].Tiles[0].Text);
    });

    [Fact]
    public void RemoveIsOfferedOnlyForAnIconThatIsThere() => Sta.Run(() =>
    {
        Assert.Equal(Visibility.Collapsed, new PickerHarness(EmojiPurpose.NoteIcon).Picker.RemoveButton.Visibility);
        Assert.Equal(Visibility.Collapsed, new PickerHarness(EmojiPurpose.Text, current: "😀", canRemove: false).Picker.RemoveButton.Visibility);

        var harness = new PickerHarness(EmojiPurpose.NoteIcon, current: "📝", canRemove: true);
        Assert.Equal(Visibility.Visible, harness.Picker.RemoveButton.Visibility);
        PickerHarness.Click(harness.Picker.RemoveButton);
        Assert.Equal([null], harness.Chosen);
        // Taking an icon away is not choosing one.
        Assert.Empty(harness.Memory.Recent);
    });

    [Fact]
    public void TheIconANoteHasIsMarkedInWhateverToneItIs() => Sta.Run(() =>
    {
        var harness = new PickerHarness(EmojiPurpose.NoteIcon, current: "🏃🏽");

        Assert.True(harness.Picker.IsCurrent(new EmojiTile("🏃", "", [])));
        Assert.True(harness.Picker.IsCurrent(new EmojiTile("🏃🏽", "", [])));
        Assert.False(harness.Picker.IsCurrent(new EmojiTile("📝", "", [])));
        Assert.False(new PickerHarness(EmojiPurpose.Text).Picker.IsCurrent(new EmojiTile("🏃", "", [])));
        // And drawn so: the runner among what is suggested.
        var runner = Assert.IsType<EmojiPath>(harness.PathOf("🏃"));
        Assert.True(harness.Grid.ViewFor(runner)?.IsCurrent);
        Assert.False(harness.Grid.ViewFor(new EmojiPath(0, 0))?.IsCurrent);
    });

    [Fact]
    public void DownGoesIntoThePicturesWhereReturnAndSpaceChoose() => Sta.Run(() =>
    {
        var harness = new PickerHarness();
        Assert.False(harness.Picker.KeyboardIsInPictures);

        Assert.True(harness.Picker.FieldKey(Key.Down));
        Assert.True(harness.Picker.KeyboardIsInPictures);
        Assert.Equal(new EmojiPath(0, 0), harness.Grid.Selected);
        Assert.Equal("grinning face", harness.Picker.NameLabel.Text);
        Assert.True(harness.Grid.KeyPressed(Key.Enter));
        Assert.True(harness.Grid.KeyPressed(Key.Space));
        Assert.Equal(["😀", "😀"], harness.Chosen);
    });

    [Fact]
    public void UpFromTheFirstRowGoesBackToTheField() => Sta.Run(() =>
    {
        var harness = new PickerHarness();
        harness.Picker.FieldKey(Key.Down);
        Assert.True(harness.Grid.KeyPressed(Key.Up));

        Assert.False(harness.Picker.KeyboardIsInPictures);
        Assert.Null(harness.Grid.Selected);
        Assert.Equal("Choose an emoji", harness.Picker.NameLabel.Text);
    });

    [Fact]
    public void TheArrowKeysMoveAmongThePictures() => Sta.Run(() =>
    {
        var harness = new PickerHarness(EmojiPurpose.CalloutIcon);
        // Twelve suggested: a row of eight and a row of four. Then the faces.
        harness.Picker.FieldKey(Key.Down);
        harness.Grid.KeyPressed(Key.Right);
        Assert.Equal(new EmojiPath(0, 1), harness.Grid.Selected);
        harness.Grid.KeyPressed(Key.Left);
        harness.Grid.KeyPressed(Key.Left);
        Assert.Equal(new EmojiPath(0, 0), harness.Grid.Selected);
        harness.Grid.KeyPressed(Key.Down);
        Assert.Equal(new EmojiPath(0, 8), harness.Grid.Selected);
        // Down again: the next heading's first row, in the same column.
        harness.Grid.KeyPressed(Key.Down);
        Assert.Equal(new EmojiPath(1, 0), harness.Grid.Selected);
        harness.Grid.KeyPressed(Key.Up);
        Assert.Equal(new EmojiPath(0, 8), harness.Grid.Selected);
        // From a column the short row does not reach: its last picture.
        harness.Grid.KeyPressed(Key.Up);
        for (var step = 0; step < 6; step++) harness.Grid.KeyPressed(Key.Right);
        Assert.Equal(new EmojiPath(0, 6), harness.Grid.Selected);
        harness.Grid.KeyPressed(Key.Down);
        Assert.Equal(new EmojiPath(0, 11), harness.Grid.Selected);
        // Right off the end of a section is the start of the next.
        harness.Grid.KeyPressed(Key.Right);
        Assert.Equal(new EmojiPath(1, 0), harness.Grid.Selected);
        harness.Grid.KeyPressed(Key.Left);
        Assert.Equal(new EmojiPath(0, 11), harness.Grid.Selected);
        Assert.Equal("bug", harness.Picker.NameLabel.Text);
        Assert.Empty(harness.Chosen);
    });

    [Fact]
    public void ThePictureTheKeyboardIsOnIsKeptInSight() => Sta.Run(() =>
    {
        var harness = new PickerHarness();
        harness.Picker.FieldKey(Key.Down);
        for (var step = 0; step < 30; step++) harness.Grid.KeyPressed(Key.Down);
        harness.Layout();

        var path = Assert.IsType<EmojiPath>(harness.Grid.Selected);
        var frame = harness.Grid.FrameOf(path);
        var top = harness.Picker.Scroll.VerticalOffset;
        Assert.True(frame.Top >= top - 0.5 && frame.Bottom <= top + harness.Picker.Scroll.ViewportHeight + 0.5, $"{frame} at {top}");
        Assert.NotNull(harness.Grid.ViewFor(path));
        Assert.True(harness.Grid.ViewFor(path)!.IsChosen);
    });

    [Fact]
    public void ThePictureUnderThePointerIsNamedAtTheFoot() => Sta.Run(() =>
    {
        var harness = new PickerHarness(EmojiPurpose.NoteIcon);
        Assert.Equal("Choose an icon", harness.Picker.NameLabel.Text);

        var fox = PickerHarness.Middle(harness.FrameOf("🦊"));
        harness.Grid.PointerAt(fox);
        Assert.Equal("fox", harness.Picker.NameLabel.Text);
        Assert.True(harness.Grid.ViewFor(harness.PathOf("🦊")!.Value)?.IsUnderPointer);
        harness.Grid.PointerAt(null);
        Assert.Equal("Choose an icon", harness.Picker.NameLabel.Text);

        // One that comes in skin tones says where they are.
        harness.Grid.PointerAt(PickerHarness.Middle(harness.FrameOf("👋")));
        Assert.Equal("waving hand (right-click for skin tones)", harness.Picker.NameLabel.Text);
    });

    [Fact]
    public void AButtonForEachSectionJumpsToIt() => Sta.Run(() =>
    {
        var harness = new PickerHarness(EmojiPurpose.NoteIcon, recent: ["🦊"]);
        var buttons = harness.Picker.GroupButtons;
        Assert.Equal(harness.Titles, buttons.Select(button => (string)button.ToolTip));
        Assert.Equal(0, harness.Picker.ActiveSection);

        // Travel & Places: neither the first nor the last, so its heading
        // can be put at the very top.
        var travel = Array.IndexOf(harness.Titles, "Travel & Places");
        PickerHarness.Click(buttons[travel]);
        harness.Layout();
        Assert.True(Math.Abs(harness.Picker.Scroll.VerticalOffset - harness.Grid.HeadingTop(travel)) < 1);
        Assert.Equal(travel, harness.Picker.ActiveSection);
        Assert.True(harness.Picker.IsLit(buttons[travel]));
        Assert.False(harness.Picker.IsLit(buttons[0]));
    });

    [Fact]
    public void TheButtonOfTheSectionInSightIsLitAsThePicturesScroll() => Sta.Run(() =>
    {
        var harness = new PickerHarness();
        var animals = Array.IndexOf(harness.Titles, "Animals & Nature");
        harness.Picker.Scroll.ScrollToVerticalOffset(harness.Grid.HeadingTop(animals) + 100);
        harness.Layout();

        Assert.Equal(animals, harness.Picker.ActiveSection);
    });

    [Fact]
    public void WhileSomethingIsLookedForTheButtonsAreOff() => Sta.Run(() =>
    {
        var harness = new PickerHarness();
        Assert.All(harness.Picker.GroupButtons, button => Assert.True(button.IsEnabled));
        harness.Type("fox");
        Assert.All(harness.Picker.GroupButtons, button => Assert.False(button.IsEnabled));
        harness.Type("");
        Assert.All(harness.Picker.GroupButtons, button => Assert.True(button.IsEnabled));
    });

    [Fact]
    public void APictureIsAButtonThatSaysItsName() => Sta.Run(() =>
    {
        var harness = new PickerHarness();
        var view = harness.Grid.ViewFor(harness.PathOf("😀")!.Value)!;
        var peer = UIElementAutomationPeer.CreatePeerForElement(view);

        Assert.Equal(AutomationControlType.Button, peer.GetAutomationControlType());
        Assert.Equal("grinning face", peer.GetName());
        Assert.Equal("Emoji:😀", peer.GetAutomationId());
        var invoke = Assert.IsAssignableFrom<IInvokeProvider>(peer.GetPattern(PatternInterface.Invoke));
        invoke.Invoke();
        Views.Pump();
        Assert.Equal(["😀"], harness.Chosen);
    });

    [Fact]
    public void APictureThatComesInSkinTonesCanBeOpenedByAScreenReader() => Sta.Run(() =>
    {
        // What a right-click does, for whoever has no mouse: "expand".
        var harness = new PickerHarness();
        var wave = harness.PathOf("👋")!.Value;
        harness.Picker.Reveal(wave);
        harness.Layout();
        var peer = UIElementAutomationPeer.CreatePeerForElement(harness.Grid.ViewFor(wave)!);
        var opens = Assert.IsAssignableFrom<IExpandCollapseProvider>(peer.GetPattern(PatternInterface.ExpandCollapse));
        Assert.Equal(System.Windows.Automation.ExpandCollapseState.Collapsed, opens.ExpandCollapseState);
        opens.Expand();
        Views.Pump();
        harness.Layout();

        Assert.True(harness.Picker.ShowsTones);
        Assert.Equal("waving hand: skin tones", harness.Titles[0]);
        // A face has nothing to open.
        var plain = new PickerHarness();
        var face = UIElementAutomationPeer.CreatePeerForElement(plain.Grid.ViewFor(new EmojiPath(0, 0))!);
        Assert.Null(face.GetPattern(PatternInterface.ExpandCollapse));
    });

    [Fact]
    public void EscapeTakesThePanelAwayAndChoosesNothing() => Sta.Run(() =>
    {
        var harness = new PickerHarness();
        Assert.True(harness.Picker.FieldKey(Key.Escape));
        harness.Picker.FieldKey(Key.Down);
        Assert.True(harness.Grid.KeyPressed(Key.Escape));

        Assert.Equal(2, harness.Cancelled);
        Assert.Empty(harness.Chosen);
    });

    [Fact]
    public void ASignThatIsNoEmojiCanBeChosenByTypingIt() => Sta.Run(() =>
    {
        var harness = new PickerHarness(EmojiPurpose.NoteIcon);
        harness.Type("★");
        Assert.Equal("1 found", harness.Titles[0]);
        // It has no name: the foot shows the sign itself.
        Assert.Equal("★", harness.Picker.NameLabel.Text);
        harness.Picker.FieldKey(Key.Enter);

        Assert.Equal(["★"], harness.Chosen);
    });
}
