using System.Windows;
using System.Windows.Media;
using Heracles.Emojis;
using Heracles.Tests.Editor;

namespace Heracles.Tests;

/// <summary>Emoji made up for a test, and a few spelled out by number.</summary>
internal static class TestEmoji
{
    /// <summary>The selector that asks for a character to be drawn as a picture. By number: it cannot be seen in a file.</summary>
    public static readonly string Selector = ((char)0xFE0F).ToString();

    public static readonly string BareHeart = ((char)0x2764).ToString();

    public static readonly string Heart = BareHeart + Selector;

    public static readonly string[] WaveTones = ["👋🏻", "👋🏼", "👋🏽", "👋🏾", "👋🏿"];

    public static CoreEmoji Made(string text, string name = "", string[]? tones = null, string[]? mixed = null) =>
        new(text, name, [], "1.0", tones ?? [], mixed ?? []);

    public static readonly CoreEmoji Wave = Made("👋", "waving hand", WaveTones);

    public static readonly CoreEmoji Grin = Made("😀", "grinning face");

    public static readonly CoreEmoji Shake = Made("🤝", "handshake", ["🤝🏻", "🤝🏼", "🤝🏽", "🤝🏾", "🤝🏿"], ["🫱🏻‍🫲🏼", "🫱🏻‍🫲🏽"]);

    public static EmojiCatalog Catalog(EmojiGroup[] groups, params string[] without) =>
        new(groups, text => !without.Contains(text));

    public static EmojiGroup Group(string name, params CoreEmoji[] emoji) => new(name, emoji);

    public static string[] Names() => [.. CoreApi.EmojiLibrary().Select(group => group.Name)];

    /// <summary>A catalog of all of Unicode's list, as if this PC could draw every one.</summary>
    public static EmojiCatalog All() => new(_ => true);
}

public sealed class EmojiGlyphsTests
{
    [Fact]
    public void TheSystemDrawsEmojiOfEveryShape() => Sta.Run(() =>
    {
        // One character, one with the selector that asks for a picture, a
        // keycap, a skin tone, a family joined from four (which Windows draws
        // wider than one emoji), two people in two tones, which the font
        // draws as two glyphs in the room of one, and two flags, which the
        // font has no pictures for and the library that draws emoji has.
        string[] drawn = ["😀", TestEmoji.Heart, "🇫🇷", "#" + TestEmoji.Selector + ((char)0x20E3), "👋🏽", "👨‍👩‍👧‍👦", "🧑🏻‍🤝‍🧑🏼", "🏴󠁧󠁢󠁷󠁬󠁳󠁿"];
        foreach (var text in drawn) Assert.True(EmojiGlyphs.SystemDraws(text), text);
    });

    [Fact]
    public void WhatIsNotOneEmojiIsNotDrawnAsOne() => Sta.Run(() =>
    {
        // A letter, two emoji, a face with a skin tone it does not take, a
        // join nobody defined, a flag for no country, a character nobody
        // assigned, one kept for private use, nothing, and the selector alone.
        string[] not =
        [
            "a", "😀😀", "😀🏽", "🧑‍🦄", "🇺🇿🇿", ((char)0xE000).ToString(), char.ConvertFromUtf32(0x1FAFF), "", TestEmoji.Selector,
        ];
        foreach (var text in not)
        {
            Assert.False(EmojiGlyphs.SystemDraws(text), string.Join(" ", text.EnumerateRunes().Select(rune => rune.Value.ToString("X"))));
        }
    });

    [Fact]
    public void TheLayoutOfTheFontIsThereToBeRead() => Sta.Run(() =>
    {
        // How wide the font lays an emoji out is read from a part of the
        // library that is not public. Without it only missing glyphs are
        // told, and an emoji drawn as nothing would be offered.
        Assert.True(EmojiGlyphs.ReadsLayout);
    });

    // The arithmetic, on layouts written here: a glyph and how far it moves
    // the pen. One emoji is 2812 wide, glyph 0 is "no such glyph", and 389
    // stands for the joiner the font leaves in a sequence it does not know.
    private static bool OnePicture(params (int Glyph, int Advance)[] plan) =>
        EmojiGlyphs.IsOnePicture([.. plan.Select(glyph => ((ushort)glyph.Glyph, glyph.Advance))], joiner: 389, cell: 2812);

    [Fact]
    public void OneGlyphAsWideAsAnEmojiIsOnePicture()
    {
        Assert.True(OnePicture((2317, 2812)));
    }

    [Fact]
    public void TwoGlyphsOneOverTheOtherAreOnePicture()
    {
        // Two people in two skin tones: the first moves the pen nowhere.
        Assert.True(OnePicture((3885, 0), (3903, 2812)));
    }

    [Fact]
    public void AFamilyDrawnWiderThanOneEmojiIsStillOnePicture()
    {
        // Windows draws a family as its people, moved together.
        Assert.True(OnePicture((1283, 1405), (1464, 3683), (1271, 0), (1259, 0)));
        Assert.True(OnePicture((1284, 2090), (1259, 0)));
    }

    [Fact]
    public void PartsSideBySideAreNotOnePicture()
    {
        // A face and a skin tone it does not take, each in its own room.
        Assert.False(OnePicture((2317, 2812), (1082, 2812)));
        Assert.False(OnePicture((2317, 2812), (2317, 2812), (2317, 2812)));
    }

    [Fact]
    public void WhatTheFontDoesNotKnowIsNoPicture()
    {
        Assert.False(OnePicture((0, 2812)));
        Assert.False(OnePicture((2317, 2812), (0, 0)));
        // The joiner left standing between the parts.
        Assert.False(OnePicture((3335, 2812), (389, 0), (3140, 2812)));
        Assert.False(OnePicture());
    }

    [Fact]
    public void WhatIsLaidOutInNoRoomIsNoPicture()
    {
        // A kiss between a woman and a man, as the library that draws emoji
        // lays it out on Windows 11: the pen ends where it began, and
        // nothing is drawn. So does anything much narrower than an emoji: a
        // letter.
        Assert.False(OnePicture((1961, 0), (4132, -2812), (1950, 2812)));
        Assert.False(OnePicture((68, 1042)));
    }

    [Fact]
    public void ThePictureOfAnEmojiIsAsTallAsItIsWideOrNearly() => Sta.Run(() =>
    {
        var picture = Assert.IsAssignableFrom<ImageSource>(EmojiGlyphs.Picture("😀"));
        Assert.InRange(picture.Width / picture.Height, 0.7, 1.3);
        // The same one again is the same object: drawing one costs a moment.
        Assert.Same(picture, EmojiGlyphs.Picture("😀"));
        Assert.Null(EmojiGlyphs.Picture(""));
    });
}

public sealed class EmojiCatalogTests
{
    [Fact]
    public void WhatTheSystemCannotDrawIsLeftOut()
    {
        var found = TestEmoji.Catalog(
            [TestEmoji.Group("Faces", TestEmoji.Grin, TestEmoji.Made("🫫", "cracking face")), TestEmoji.Group("New", TestEmoji.Made("🫹"))],
            "🫫", "🫹");

        Assert.Equal(["Faces"], found.Groups.Select(group => group.Name));
        Assert.Equal(["😀"], found.Groups[0].Emoji.Select(emoji => emoji.Text));
    }

    [Fact]
    public void AnEmojiWhoseTonesCannotAllBeDrawnIsOfferedWithoutThem()
    {
        // Five tones or none: a menu of tones with one missing would say
        // something the panel cannot do.
        var found = TestEmoji.Catalog([TestEmoji.Group("Hands", TestEmoji.Wave)], "👋🏽");

        Assert.Equal("👋", found.Groups[0].Emoji[0].Text);
        Assert.Empty(found.Groups[0].Emoji[0].Tones);
    }

    [Fact]
    public void APairingThatCannotBeDrawnIsLeftOut()
    {
        var found = TestEmoji.Catalog([TestEmoji.Group("Hands", TestEmoji.Shake)], "🫱🏻‍🫲🏽");

        Assert.Equal(5, found.Groups[0].Emoji[0].Tones.Length);
        Assert.Equal(["🫱🏻‍🫲🏼"], found.Groups[0].Emoji[0].MixedTones);
    }

    [Fact]
    public void AnEmojiIsShownInTheToneChosen()
    {
        var found = TestEmoji.Catalog([TestEmoji.Group("All", TestEmoji.Wave, TestEmoji.Grin)]);

        Assert.Equal("👋", found.Shown(TestEmoji.Wave, 0));
        Assert.Equal("👋🏻", found.Shown(TestEmoji.Wave, 1));
        Assert.Equal("👋🏿", found.Shown(TestEmoji.Wave, 5));
        // A face has no skin, and a tone there is no such thing as is none.
        Assert.Equal("😀", found.Shown(TestEmoji.Grin, 3));
        Assert.Equal("👋", found.Shown(TestEmoji.Wave, 6));
        Assert.Equal("👋", found.Shown(TestEmoji.Wave, -1));
    }

    [Fact]
    public void AnEmojiInAnyOfItsFormsFindsItsChoice()
    {
        var heart = TestEmoji.Made(TestEmoji.Heart, "red heart");
        var found = TestEmoji.Catalog([TestEmoji.Group("All", TestEmoji.Wave, TestEmoji.Shake, heart)]);

        Assert.Equal("👋", found.Choice("👋🏽")?.Text);
        Assert.Equal("🤝", found.Choice("🫱🏻‍🫲🏼")?.Text);
        // With or without the selector that asks for a picture.
        Assert.Equal("red heart", found.Choice(TestEmoji.BareHeart)?.Name);
        Assert.Equal("red heart", found.Choice(TestEmoji.Heart)?.Name);
        Assert.Null(found.Choice("🦄"));
    }

    [Fact]
    public void APictureKnowsEveryToneOfItself()
    {
        var found = TestEmoji.Catalog([TestEmoji.Group("All", TestEmoji.Wave, TestEmoji.Shake, TestEmoji.Grin)]);

        Assert.Equal(
            new EmojiTile("🤝🏼", "handshake", ["🤝", .. TestEmoji.Shake.Tones, .. TestEmoji.Shake.MixedTones]),
            found.Tile(TestEmoji.Shake, 2));
        Assert.Equal(new EmojiTile("😀", "grinning face", []), found.Tile(TestEmoji.Grin, 2));
    }

    [Fact]
    public void TwoPicturesAreTheSameWhenTheyShowAndOfferTheSame()
    {
        Assert.Equal(new EmojiTile("👋", "waving hand", ["👋", "👋🏻"]), new EmojiTile("👋", "waving hand", ["👋", "👋🏻"]));
        Assert.NotEqual(new EmojiTile("👋", "waving hand", ["👋", "👋🏻"]), new EmojiTile("👋", "waving hand", ["👋", "👋🏼"]));
        Assert.NotEqual(new EmojiTile("👋", "waving hand", []), new EmojiTile("👋", "hand", []));
    }

    [Fact]
    public void TheSystemsCatalogIsUnicodesGroupsAndOnlyWhatItDraws() => Sta.Run(() =>
    {
        var system = EmojiCatalog.System;

        Assert.Equal(TestEmoji.Names(), system.Groups.Select(group => group.Name));
        var all = system.Groups.SelectMany(group => group.Emoji).ToList();
        Assert.True(all.Count > 1_800, $"{all.Count} emoji");
        foreach (var emoji in all)
        {
            Assert.True(EmojiGlyphs.SystemDraws(emoji.Text), emoji.Name);
            Assert.True(emoji.Tones.Length is 0 or 5, emoji.Name);
        }
    });

    [Fact]
    public void ASearchFindsOnlyWhatCanBeDrawn()
    {
        var all = TestEmoji.All();
        Assert.Equal("😀", all.Search("grinning face").First().Text);

        var some = new EmojiCatalog(text => text != "😀");
        Assert.DoesNotContain(some.Search("grinning face"), emoji => emoji.Text == "😀");
        Assert.NotEmpty(some.Search("grinning face"));
        Assert.Empty(all.Search("  "));
    }

    [Fact]
    public void AnythingTypedThatIsAnEmojiCanBeChosen()
    {
        var all = TestEmoji.All();

        // One of the list finds itself, once.
        Assert.Equal(["😀"], all.Search("😀").Select(emoji => emoji.Text));
        // A sign that is no emoji in Unicode's list, typed from the
        // system's panel: offered as it was typed.
        Assert.Equal(["★"], all.Search("★").Select(emoji => emoji.Text));
        Assert.Equal(["★"], all.Search(" ★ ").Select(emoji => emoji.Text));
        // A word is something to look for, never an icon.
        Assert.Empty(all.Search("qqqzzz"));
        Assert.DoesNotContain(all.Search("a"), emoji => emoji.Text == "a");
        Assert.All(all.Search("7"), emoji => Assert.NotEqual("7", emoji.Text));
        Assert.Empty(all.Search("★★"));
    }
}

public sealed class EmojiSectionsTests
{
    private readonly EmojiCatalog all = TestEmoji.All();

    [Fact]
    public void ANotesIconIsChosenFromWhatWasSuggestedBeforeAndEveryGroup()
    {
        var sections = all.Sections(EmojiPurpose.NoteIcon, [], 0);

        Assert.Equal(["Suggested", .. TestEmoji.Names()], sections.Select(section => section.Title));
        // The 48 the old panel offered, in its order.
        Assert.Equal(48, sections[0].Tiles.Count);
        Assert.Equal(["📝", "📓", "📔"], sections[0].Tiles.Take(3).Select(tile => tile.Text));
        Assert.Equal("memo", sections[0].Tiles[0].Name);
        Assert.Equal(new EmojiTile("😀", "grinning face", []), sections[1].Tiles[0]);
    }

    [Fact]
    public void ACalloutHasItsOwnSuggestionsAndTextHasNone()
    {
        var callout = all.Sections(EmojiPurpose.CalloutIcon, [], 0)[0];

        Assert.Equal(["💡", "📌", "⚠" + TestEmoji.Selector, "❗"], callout.Tiles.Take(4).Select(tile => tile.Text));
        Assert.Equal(12, callout.Tiles.Count);
        Assert.Equal(TestEmoji.Names(), all.Sections(EmojiPurpose.Text, [], 0).Select(section => section.Title));
    }

    [Fact]
    public void EverythingSuggestedIsAnEmojiOfTheListAsTheListSpellsIt()
    {
        // A suggestion written without the selector that asks for a picture
        // would be stored that way, and drawn as a sign in one colour.
        foreach (var purpose in new[] { EmojiPurpose.NoteIcon, EmojiPurpose.CalloutIcon })
        {
            foreach (var text in purpose.Suggested())
            {
                Assert.Equal(text, all.Choice(text)?.Text);
            }
        }
        Assert.Empty(EmojiPurpose.Text.Suggested());
    }

    [Fact]
    public void WhatWasChosenLatelyComesFirstAsItWasChosen()
    {
        var sections = all.Sections(EmojiPurpose.Text, ["👋🏽", "😀", "★"], 5);

        Assert.Equal("Recent", sections[0].Title);
        // A tone chosen once is kept, whatever the tone is set to now. A
        // sign that is in no list is shown too, without a name.
        Assert.Equal(["👋🏽", "😀", "★"], sections[0].Tiles.Select(tile => tile.Text));
        Assert.Equal(["waving hand", "grinning face", ""], sections[0].Tiles.Select(tile => tile.Name));
    }

    [Fact]
    public void EveryGroupIsShownInTheToneChosen()
    {
        var people = all.Sections(EmojiPurpose.Text, [], 3).First(section => section.Title == "People & Body");
        Assert.Equal(new EmojiTile("👋🏽", "waving hand", ["👋", "👋🏻", "👋🏼", "👋🏽", "👋🏾", "👋🏿"]), people.Tiles[0]);

        // Also where it was suggested: the runner among a note's icons.
        var suggested = all.Sections(EmojiPurpose.NoteIcon, [], 3)[0];
        Assert.Contains(suggested.Tiles, tile => tile.Text == "🏃🏽");
    }

    [Fact]
    public void WhatIsFoundIsOneSectionThatSaysHowMuch()
    {
        var found = all.Found("red heart", 0);

        Assert.Equal(EmojiSectionKind.Found, found.Kind);
        Assert.Equal(TestEmoji.Heart, found.Tiles[0].Text);
        Assert.Equal($"{found.Tiles.Count} found", found.Title);
        Assert.Equal("No emoji found", all.Found("qqqzzz", 0).Title);
        Assert.Empty(all.Found("qqqzzz", 0).Tiles);
        Assert.Equal("👋🏼", all.Found("waving hand", 2).Tiles[0].Text);
    }

    [Fact]
    public void EverySectionHasAPictureForItsButton() => Sta.Run(() =>
    {
        // Segoe Fluent Icons on Windows 11, Segoe MDL2 Assets before it: one of them must draw each.
        var fonts = new[] { "Segoe Fluent Icons", "Segoe MDL2 Assets" }
            .Select(name => new Typeface(new FontFamily(name), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal))
            .Select(face => face.TryGetGlyphTypeface(out var glyphs) ? glyphs : null)
            .OfType<GlyphTypeface>()
            .ToList();
        var sections = all.Sections(EmojiPurpose.NoteIcon, ["😀"], 0).Append(all.Found("fox", 0)).ToList();
        foreach (var section in sections)
        {
            Assert.Equal(1, section.Symbol.Length);
            Assert.True(fonts.Any(font => font.CharacterToGlyphMap.ContainsKey(section.Symbol[0])), section.Title);
        }
        // No two of what is shown at once share one.
        var shown = all.Sections(EmojiPurpose.NoteIcon, ["😀"], 0).Select(section => section.Symbol).ToList();
        Assert.Equal(shown.Count, shown.Distinct().Count());
    });
}

public sealed class EmojiInTextTests
{
    private static string[] Found(EmojiCatalog catalog, string text) =>
        [.. catalog.Runs(text).Select(run => text.Substring(run.Start, run.Length))];

    private readonly EmojiCatalog all = TestEmoji.All();

    [Fact]
    public void TheEmojiInALineAreFoundWhereTheyAre()
    {
        var text = "Hello 🎉 world 😀!";
        var runs = all.Runs(text).ToList();

        Assert.Equal([(6, 2), (15, 2)], runs);
        Assert.Empty(all.Runs("No pictures here, only 3 words & a # sign."));
        Assert.Empty(all.Runs(""));
    }

    [Fact]
    public void AnEmojiOfManyPartsIsOneEmoji()
    {
        // A skin tone, a family joined from four, a flag, a flag spelled
        // with tags, and a keycap: each is found whole, not as its parts.
        var keycap = "#" + TestEmoji.Selector + ((char)0x20E3);
        Assert.Equal(["👋🏽"], Found(all, "a 👋🏽 b"));
        Assert.Equal(["👨‍👩‍👧‍👦"], Found(all, "👨‍👩‍👧‍👦"));
        Assert.Equal(["🇫🇷", "🏴󠁧󠁢󠁷󠁬󠁳󠁿"], Found(all, "🇫🇷 and 🏴󠁧󠁢󠁷󠁬󠁳󠁿"));
        Assert.Equal([keycap], Found(all, "press " + keycap));
        Assert.Equal(["🫱🏻‍🫲🏼"], Found(all, "🫱🏻‍🫲🏼"));
    }

    [Fact]
    public void EmojiSideBySideAreEachTheirOwn()
    {
        Assert.Equal(["😀", "😀", "🎉"], Found(all, "😀😀🎉"));
        // Two flags are four letters: taken two by two.
        Assert.Equal(["🇫🇷", "🇩🇪"], Found(all, "🇫🇷🇩🇪"));
    }

    [Fact]
    public void AnEmojiIsFoundWithOrWithoutTheSelectorThatAsksForAPicture()
    {
        Assert.Equal([TestEmoji.Heart], Found(all, "I " + TestEmoji.Heart + " it"));
        Assert.Equal([TestEmoji.BareHeart], Found(all, "I " + TestEmoji.BareHeart + " it"));
        // A selector after an emoji that needs none belongs to it.
        Assert.Equal(["😀" + TestEmoji.Selector], Found(all, "😀" + TestEmoji.Selector + "!"));
    }

    [Fact]
    public void WhatThisPcCannotDrawIsLeftAsText()
    {
        var some = new EmojiCatalog(text => text != "🎉" && text != "👋🏽");

        Assert.Equal(["😀"], Found(some, "🎉 and 😀"));
        // The hand lost its tones, so a hand in a tone is no picture: the
        // hand is, and the tone after it is left as it is.
        Assert.Equal(["👋"], Found(some, "👋🏽"));
    }

    [Fact]
    public void WhetherALineMayHoldAnEmojiIsToldCheaply()
    {
        Assert.True(all.MayHold("party 🎉"));
        Assert.True(all.MayHold(TestEmoji.BareHeart));
        Assert.False(all.MayHold("Nothing here: 3 # * and (c) ©"));
        Assert.False(all.MayHold(""));
    }
}

public sealed class EmojiMemoryTests
{
    [Fact]
    public void TheLastChosenComesFirstAndNothingIsThereTwice()
    {
        var memory = new EmojiMemory(null);
        foreach (var chosen in new[] { "😀", "👋", "😀", TestEmoji.Heart }) memory.Note(chosen);

        Assert.Equal([TestEmoji.Heart, "😀", "👋"], memory.Recent);
    }

    [Fact]
    public void OnlyTheLastTwentyFourAreKept()
    {
        var memory = new EmojiMemory(null);
        var many = CoreApi.EmojiLibrary()[0].Emoji.Take(30).Select(emoji => emoji.Text).ToList();
        foreach (var chosen in many) memory.Note(chosen);

        Assert.Equal(many.AsEnumerable().Reverse().Take(24), memory.Recent);
        Assert.Equal(24, EmojiMemory.Limit);
    }

    [Fact]
    public void AToneThereIsNoSuchThingAsIsNoTone()
    {
        var memory = new EmojiMemory(null);
        Assert.Equal(0, memory.Tone);
        memory.Tone = 4;
        Assert.Equal(4, memory.Tone);
        memory.Tone = 9;
        Assert.Equal(0, memory.Tone);
        memory.Tone = -2;
        Assert.Equal(0, memory.Tone);
    }

    [Fact]
    public void WhatIsRememberedIsKeptInTheFileItIsGiven()
    {
        var folder = Path.Combine(Path.GetTempPath(), $"heracles-tests-{Guid.NewGuid()}");
        var path = Path.Combine(folder, "deeper", "emoji.json");
        try
        {
            var memory = new EmojiMemory(path);
            memory.Note("😀");
            memory.Note("👋🏽");
            memory.Tone = 3;

            var again = new EmojiMemory(path);
            Assert.Equal(["👋🏽", "😀"], again.Recent);
            Assert.Equal(3, again.Tone);

            // Something else's idea of a list is not taken for one.
            File.WriteAllText(path, """{"recent":"not a list","tone":12}""");
            Assert.Empty(new EmojiMemory(path).Recent);
            Assert.Equal(0, new EmojiMemory(path).Tone);
            File.WriteAllText(path, "not this at all");
            Assert.Empty(new EmojiMemory(path).Recent);
            // A list with more in it than is ever kept, and things that are no text.
            File.WriteAllText(path, "{\"recent\":[" + string.Join(",", Enumerable.Repeat("\"x\"", 40)) + ",7,null],\"tone\":2}");
            Assert.Equal(24, new EmojiMemory(path).Recent.Count);
            Assert.Equal(2, new EmojiMemory(path).Tone);
        }
        finally
        {
            try { Directory.Delete(folder, recursive: true); }
            catch (IOException) { }
        }
    }

    [Fact]
    public void WithNowhereToKeepItNothingIsWrittenAnywhere()
    {
        // A test, or a picture of the panel: remembered for as long as it is held.
        var memory = new EmojiMemory(null);
        memory.Note("😀");
        memory.Tone = 2;
        Assert.Equal(["😀"], memory.Recent);
        Assert.Empty(new EmojiMemory(null).Recent);
    }

    [Fact]
    public void TheTestsDoNotWriteWhatTheAppRemembers()
    {
        // The app's own is replaced, for a test run, by one that keeps nothing.
        Assert.Null(EmojiMemory.Standard.KeptAt);
    }

    [Fact]
    public void WhatTheAppRemembersIsThisPcsOwnAndATestLibraryKeepsItsOwn()
    {
        // Beside the log, not in the library: it is the person's on this PC,
        // not part of their notes.
        static Func<string, string?> Environment(params (string Name, string Value)[] variables) =>
            name => variables.Where(variable => variable.Name == name).Select(variable => variable.Value).FirstOrDefault();

        Assert.Equal(@"C:\L\Heracles\emoji.json", AppPaths.Resolve(Environment(), @"C:\A", @"C:\L").EmojiPath);
        Assert.Equal(@"D:\x\emoji.json", AppPaths.Resolve(Environment(("HERACLES_DATA_DIR", @"D:\x")), @"C:\A", @"C:\L").EmojiPath);
    }
}
