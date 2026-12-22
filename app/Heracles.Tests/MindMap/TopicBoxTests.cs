using System.Windows;
using Heracles.Editor;
using Heracles.MindMap;
using Heracles.Tests.Editor;

namespace Heracles.Tests.MindMap;

/// <summary>A topic's parts, measured: the Mac's TopicBoxTests.swift.</summary>
public sealed class TopicBoxTests
{
    /// <summary>A topic with a title of plain text, a line break as a hard break.</summary>
    private static MapTopic Titled(string text, string id = "t") => new(id) { Title = MindMapDocument.Inline(text) };

    private static double LineHeight(TopicLevel level, MapLookName look = MapLookName.Classic) =>
        MapLook.LineHeight(MapLook.Named(look).StyleFor(level).Font);

    /// <summary>Two rectangles that share more than an edge.</summary>
    private static bool Overlap(Rect one, Rect other)
    {
        var shared = Rect.Intersect(one, other);
        return !shared.IsEmpty && shared.Width > 0 && shared.Height > 0;
    }

    private static readonly TopicLevel[] Levels = [TopicLevel.Centre, TopicLevel.Main, TopicLevel.Other, TopicLevel.Row];

    [Fact]
    public void ABareTopicIsItsTextAndItsPadding() => Sta.Run(() =>
    {
        var measurer = new TopicMeasurer();
        foreach (var (level, padding) in ((TopicLevel, Size)[])[(TopicLevel.Centre, new Size(18, 12)), (TopicLevel.Main, new Size(12, 7)), (TopicLevel.Other, new Size(6, 4))])
        {
            var box = measurer.Box(Titled("Trip"), level, MapLookName.Classic);
            Assert.True(box.Text.TopLeft == new Point(padding.Width, padding.Height), $"{level}");
            Assert.True(box.Size.Width == box.Text.Width + 2 * padding.Width, $"{level}");
            Assert.True(box.Size.Height == box.Text.Height + 2 * padding.Height, $"{level}");
            Assert.True(box.Text.Height == LineHeight(level), $"one line: {level}");
            Assert.True(box.Picture is null && box.Checkbox is null && box.Markers.IsEmpty && box.Labels.IsEmpty, $"{level}");
            Assert.True(box.NoteSign is null && box.LinkSign is null, $"{level}");
        }
        var classic = MapLook.Named(MapLookName.Classic);
        Assert.Equal(20, classic.StyleFor(TopicLevel.Centre).Font.Size);
        Assert.Equal(15, classic.StyleFor(TopicLevel.Main).Font.Size);
        Assert.Equal(13, classic.StyleFor(TopicLevel.Other).Font.Size);
        Assert.Equal(14, classic.StyleFor(TopicLevel.Row).Font.Size);
    });

    [Fact]
    public void PartsAreLaidOutInOrder() => Sta.Run(() =>
    {
        var measurer = new TopicMeasurer();
        var topic = Titled("Book the car") with
        {
            Image = JsonValue.Parse("""{"type":"image","attrs":{"src":"heracles-image://local/a","alt":null,"title":null}}"""),
            Check = MapCheck.Todo,
            Markers = ["\U0001F97E", "\u2B50\uFE0F"],
            Note = [JsonValue.Parse("""{"type":"paragraph","content":[{"type":"text","text":"Ring first"}]}""")!],
            Href = "https://example.com",
            Labels = ["Saturday", "Coast", "Long walk", "Bring water"],
        };
        foreach (var level in Levels)
        {
            var box = measurer.Box(topic, level, MapLookName.Boxes);
            Rect picture = box.Picture!.Value, checkbox = box.Checkbox!.Value, note = box.NoteSign!.Value, link = box.LinkSign!.Value;
            Assert.True(picture.Size == new Size(120, 90), $"a picture not yet loaded: {level}");
            Assert.True(checkbox.Size == new Size(14, 14), $"{level}");
            Assert.True(note.Size == new Size(12, 12) && link.Size == new Size(12, 12), $"{level}");
            Assert.True(box.Markers.Length == 2 && box.Labels.Length == 4, $"{level}");

            // On one line, left to right, 4 apart.
            List<Rect> line = [checkbox, .. box.Markers, box.Text, note, link];
            for (var at = 0; at + 1 < line.Count; at++) Assert.True(Math.Abs(line[at + 1].Left - line[at].Right - 4) < 0.001, $"{level}");
            foreach (var part in line) Assert.True(part.Top >= picture.Bottom + 4 - 0.001, $"beneath the picture: {level}");
            var lineBottom = line.Max(part => part.Bottom);
            foreach (var label in box.Labels) Assert.True(label.Top >= lineBottom + 4 - 0.001, $"labels beneath: {level}");

            List<Rect> all = [picture, .. line, .. box.Labels];
            var inside = new Rect(box.Size);
            for (var index = 0; index < all.Count; index++)
            {
                Assert.True(inside.Contains(all[index]), $"inside the topic: {level} {index}");
                for (var other = index + 1; other < all.Count; other++) Assert.False(Overlap(all[index], all[other]), $"{level} {index}");
            }
        }
        // A picture once loaded is scaled to fit 240 by 180, keeping its proportions.
        measurer.SetPictureSize(new Size(1200, 400), "heracles-image://local/a");
        Assert.Equal(new Size(240, 80), measurer.Box(topic, TopicLevel.Other, MapLookName.Classic).Picture!.Value.Size);
    });

    [Fact]
    public void ATopicsLinesStartAtItsLeadingEdgeAndOnlyTheCentresAreCentred() => Sta.Run(() =>
    {
        var measurer = new TopicMeasurer();
        measurer.SetPictureSize(new Size(200, 100), "heracles-image://local/wide");
        var topic = Titled("a2") with
        {
            Labels = ["home", "a much longer label"],
            Image = JsonValue.Parse("""{"type":"image","attrs":{"src":"heracles-image://local/wide"}}"""),
        };
        foreach (var level in (TopicLevel[])[TopicLevel.Main, TopicLevel.Other, TopicLevel.Row])
        {
            var box = measurer.Box(topic, level, MapLookName.Classic);
            var padding = MapLook.PaddingFor(level).Width;
            Assert.True(box.Text.Left == padding, $"{level}: the title starts at the padding");
            Assert.True(box.Labels.Min(label => label.Left) == padding, $"{level}: so does each row of labels");
            Assert.True(Math.Abs(box.Picture!.Value.MidX() - box.Size.Width / 2) < 0.5, $"{level}: the picture is centred");
        }
        var centre = measurer.Box(topic, TopicLevel.Centre, MapLookName.Classic);
        // The centre's title is centred.
        Assert.True(Math.Abs(centre.Text.MidX() - centre.Size.Width / 2) < 0.5);
        Assert.True(centre.Text.Left > MapLook.PaddingFor(TopicLevel.Centre).Width);
    });

    [Fact]
    public void ATitleWrapsAtThreeHundredAndTheCentresAtThreeSixty() => Sta.Run(() =>
    {
        var measurer = new TopicMeasurer();
        var longer = Titled(string.Join(" ", Enumerable.Repeat("Ferry to the island at dawn", 8)));
        var other = measurer.Box(longer, TopicLevel.Other, MapLookName.Classic);
        Assert.True(other.Text.Width <= 300 && other.Text.Width > 250);
        // Wrapped onto more lines.
        Assert.True(other.Text.Height > 2 * LineHeight(TopicLevel.Other));
        var centre = measurer.Box(longer, TopicLevel.Centre, MapLookName.Classic);
        Assert.True(centre.Text.Width <= 360 && centre.Text.Width > 300);
        Assert.True(centre.Text.Height > 2 * LineHeight(TopicLevel.Centre));
        // The outline gives its own width.
        var row = measurer.Box(longer, TopicLevel.Row, MapLookName.Classic, widest: 500);
        Assert.True(row.Text.Width <= 500 && row.Text.Width > 400);
        // A short one is as wide as it is.
        Assert.True(measurer.Box(Titled("Trip"), TopicLevel.Other, MapLookName.Classic).Text.Width < 60);
    });

    [Fact]
    public void ATopicWithNoTitleIsAsBigAsItsPlaceholder() => Sta.Run(() =>
    {
        var measurer = new TopicMeasurer();
        var empty = new MapTopic("e");
        Assert.Equal("Topic", measurer.Title(empty, TopicLevel.Other, MapLookName.Classic, false).Words);
        Assert.Equal("Central topic", measurer.Title(empty, TopicLevel.Centre, MapLookName.Classic, true).Words);
        Assert.Equal(measurer.Box(Titled("Topic"), TopicLevel.Other, MapLookName.Classic), measurer.Box(empty, TopicLevel.Other, MapLookName.Classic));
        Assert.Equal(
            measurer.Box(Titled("Central topic"), TopicLevel.Centre, MapLookName.Classic, isRoot: true),
            measurer.Box(empty, TopicLevel.Centre, MapLookName.Classic, isRoot: true));
    });

    [Fact]
    public void ATopicThatStandsForANoteShowsItsName() => Sta.Run(() =>
    {
        var measurer = new TopicMeasurer { NoteNamed = id => id == "note-1" ? ("Trip plan", "\U0001F9ED") : null };
        var topic = new MapTopic("t") { Href = "heracles://note/note-1" };
        var title = measurer.Title(topic, TopicLevel.Other, MapLookName.Classic, false).Words;
        Assert.True(title.Contains("Trip plan") && title.Contains("\U0001F9ED"));
        Assert.Equal(("\U0001F9ED Trip plan", false), measurer.ShownName(topic));

        topic = topic with { Href = "heracles://note/gone" };
        Assert.Equal("Missing note", measurer.Title(topic, TopicLevel.Other, MapLookName.Classic, false).Words);
        Assert.Equal(("Missing note", true), measurer.ShownName(topic));

        // A title of its own wins over the note's name.
        topic = Titled("Ours") with { Href = "heracles://note/note-1" };
        Assert.Equal("Ours", measurer.Title(topic, TopicLevel.Other, MapLookName.Classic, false).Words);
        Assert.Null(measurer.ShownName(topic));
        // And another link is no note.
        var web = new MapTopic("w") { Href = "https://example.com" };
        Assert.Equal("Topic", measurer.Title(web, TopicLevel.Other, MapLookName.Classic, false).Words);
    });

    [Fact]
    public void TitlesThatAreNotAShortWordHaveARealSize() => Sta.Run(() =>
    {
        var measurer = new TopicMeasurer();
        string[] titles = ["", "     ", new string('a', 5_000), "\U0001F9ED", "\u0631\u062D\u0644\u0629 \u0625\u0644\u0649 \u0627\u0644\u062C\u0632\u064A\u0631\u0629", "First line\nSecond line"];
        foreach (var text in titles)
        {
            foreach (var level in Levels)
            {
                var box = measurer.Box(Titled(text), level, MapLookName.Soft);
                var line = LineHeight(level, MapLookName.Soft);
                var what = $"{(text.Length > 8 ? text[..8] : text)} {level}";
                Assert.True(double.IsFinite(box.Size.Width) && double.IsFinite(box.Size.Height), what);
                Assert.True(double.IsFinite(box.Text.Width) && double.IsFinite(box.Text.Height), what);
                Assert.True(box.Text.Width > 0 && box.Text.Height >= line - 0.001, what);
                Assert.True(box.Size.Height >= line, what);
                Assert.True(box.Text.Width <= (level == TopicLevel.Centre ? 360 : 300), what);
            }
        }
        // A line break is a second line.
        Assert.True(measurer.Box(Titled("First line\nSecond line"), TopicLevel.Other, MapLookName.Classic).Text.Height >= 2 * LineHeight(TopicLevel.Other) - 0.001);
    });

    [Fact]
    public void ABoxIsRememberedUntilItsTopicChanges() => Sta.Run(() =>
    {
        var measurer = new TopicMeasurer();
        var topic = Titled("Trip");
        var first = measurer.Box(topic, TopicLevel.Main, MapLookName.Classic);
        var count = measurer.Measured;
        Assert.Equal(first, measurer.Box(topic, TopicLevel.Main, MapLookName.Classic));
        // Asked again, remembered.
        Assert.Equal(count, measurer.Measured);
        // Things that do not show change nothing.
        topic = topic with { Folded = true, Side = MapSide.Left };
        measurer.Box(topic, TopicLevel.Main, MapLookName.Classic);
        Assert.Equal(count, measurer.Measured);
        // A new title is measured, and so is another level.
        topic = topic with { Title = MindMapDocument.Inline("Trip to the coast") };
        measurer.Box(topic, TopicLevel.Main, MapLookName.Classic);
        Assert.Equal(count + 1, measurer.Measured);
        measurer.Box(topic, TopicLevel.Other, MapLookName.Classic);
        Assert.Equal(count + 2, measurer.Measured);
        measurer.Forget();
        measurer.Box(topic, TopicLevel.Main, MapLookName.Classic);
        Assert.Equal(count + 3, measurer.Measured);
    });

    [Fact]
    public void OnlyTheBoxesALayoutAskedForAreKept() => Sta.Run(() =>
    {
        var measurer = new TopicMeasurer();
        measurer.Box(Titled("One"), TopicLevel.Other, MapLookName.Classic);
        measurer.Box(Titled("Two"), TopicLevel.Other, MapLookName.Classic);
        measurer.KeepOnlyBoxesUsedSinceLastTime();
        Assert.Equal(2, measurer.Remembered);
        // The next layout asks for one of them, and one that is new.
        measurer.Box(Titled("Two"), TopicLevel.Other, MapLookName.Classic);
        measurer.Box(Titled("Three"), TopicLevel.Other, MapLookName.Classic);
        measurer.KeepOnlyBoxesUsedSinceLastTime();
        Assert.Equal(2, measurer.Remembered);
        var count = measurer.Measured;
        measurer.Box(Titled("One"), TopicLevel.Other, MapLookName.Classic);
        Assert.Equal(count + 1, measurer.Measured);
    });
}
