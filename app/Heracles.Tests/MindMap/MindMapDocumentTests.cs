using System.Collections.Immutable;
using System.Windows;
using Heracles.Editor;
using Heracles.MindMap;
using Heracles.Whiteboard;

namespace Heracles.Tests.MindMap;

/// <summary>Maps for tests, written shortly.</summary>
internal static class Maps
{
    /// <summary>The map in the design's "In the library", with a paragraph for its note.</summary>
    public const string Example = """
        {"type": "doc", "content": [
          {"type": "mindMap",   "attrs": {"theme": "classic"}},
          {"type": "mindTopic", "attrs": {"id": "a", "structure": "map"},
           "content": [{"type": "mindTitle", "content": [{"type": "text", "text": "Trip"}]}]},
          {"type": "mindTopic", "attrs": {"id": "b", "parent": "a", "side": "right", "color": "blue"},
           "content": [{"type": "mindTitle", "content": [{"type": "text", "text": "Friday"}]},
                       {"type": "mindLabel", "content": [{"type": "text", "text": "booked"}]},
                       {"type": "image", "attrs": {"src": "heracles-image://local/ferry.png", "alt": null, "title": null}},
                       {"type": "mindNote", "content": [
                         {"type": "paragraph", "attrs": {"blockId": "p1"}, "content": [{"type": "text", "text": "Ferry 07:40"}]}]}]},
          {"type": "mindTopic", "attrs": {"id": "c", "parent": "b", "check": "done", "markers": ["⭐"],
                                          "href": "https://example.com/car", "folded": true},
           "content": [{"type": "mindTitle", "content": [{"type": "text", "text": "Book the car"}]}]},
          {"type": "mindTopic", "attrs": {"id": "s", "parent": "a", "summary": ["b"]},
           "content": [{"type": "mindTitle", "content": [{"type": "text", "text": "Before we go"}]}]},
          {"type": "mindTopic", "attrs": {"id": "f", "x": 320, "y": -140},
           "content": [{"type": "mindTitle", "content": [{"type": "text", "text": "Ideas"}]}]},
          {"type": "mindBoundary", "attrs": {"id": "g", "topics": ["b"], "color": "gray"},
           "content": [{"type": "mindTitle", "content": [{"type": "text", "text": "Booked"}]}]},
          {"type": "mindRelation", "attrs": {"id": "r", "from": "c", "to": "f"},
           "content": [{"type": "mindTitle", "content": [{"type": "text", "text": "depends on"}]}]}
        ]}
        """;

    /// <summary>Text written with single quotes where JSON has double ones.</summary>
    public static string Q(string text) => text.Replace('\'', '"');

    /// <summary>
    /// A document of topics, each given as its attributes, and other nodes
    /// after. Both are written with single quotes.
    /// </summary>
    public static string Json(IEnumerable<string> topics, IEnumerable<string>? others = null)
    {
        var nodes = topics.Select(attrs => "{\"type\": \"mindTopic\", \"attrs\": {" + Q(attrs) + "}}").Concat((others ?? []).Select(Q));
        return "{\"type\": \"doc\", \"content\": [" + string.Join(",", nodes) + "]}";
    }

    public static string Boundary(string id, string topics, string more = "") =>
        "{'type': 'mindBoundary', 'attrs': {'id': '" + id + "', 'topics': [" + topics + "]" + more + "}}";

    public static string Relation(string id, string from, string to) =>
        "{'type': 'mindRelation', 'attrs': {'id': '" + id + "', 'from': '" + from + "', 'to': '" + to + "'}}";

    /// <summary>Ids made by counting: n1, n2 and so on.</summary>
    public static Func<string> Counter(string prefix = "n")
    {
        var count = 0;
        return () => prefix + ++count;
    }

    /// <summary>The topics' ids in the order a document holds them.</summary>
    public static List<string> WrittenTopicIds(string json) =>
    [
        .. (JsonValue.Parse(json)?["content"]?.ArrayValue ?? [])
            .Where(node => node["type"]?.StringValue == "mindTopic")
            .Select(node => node["attrs"]?["id"]?.StringValue).OfType<string>(),
    ];

    /// <summary>A map read, which must come back equal when it is written and read again.</summary>
    public static MindMapDocument Read(string json, Func<string>? counter = null)
    {
        var map = MindMapDocument.FromJson(json, counter ?? Counter());
        Assert.NotNull(map);
        Assert.Equal(map, MindMapDocument.FromJson(map.Json));
        return map;
    }

    /// <summary>Some things in a row, to compare with a list of another kind.</summary>
    public static T[] Of<T>(params T[] items) => items;

    public static ImmutableArray<JsonValue> Inline(string text) => MindMapDocument.Inline(text);

    public static ImmutableArray<string>? Summary(this MindMapDocument map, string id) => map.Topic(id)?.Summary;
}

/// <summary>A mind map, read and written: the Mac's MindMapDocumentTests.swift.</summary>
public sealed class MindMapDocumentTests
{
    [Fact]
    public void ANewMapIsOneCentre()
    {
        var map = new MindMapDocument(Maps.Counter());
        Assert.Equal("""{"content":[{"attrs":{"id":"n1"},"type":"mindTopic"}],"type":"doc"}""", map.Json);
        Assert.Equal("n1", map.RootId);
        Assert.Empty(map.Floating);
        Assert.Equal(MapLookName.Classic, map.Look);
        Assert.Equal(map, MindMapDocument.FromJson(map.Json));
        var id = MindMapDocument.RandomId();
        Assert.Equal(id.ToLowerInvariant(), id);
        Assert.NotEqual(id, MindMapDocument.RandomId());
    }

    [Fact]
    public void TheSpecsExampleIsReadAndWrittenBackTheSame()
    {
        var map = Maps.Read(Maps.Example);
        // The look "classic" is the default, which is not written.
        var whole = JsonValue.Parse(Maps.Example)!;
        var expected = JsonValue.ObjectOf(("type", JsonValue.Of("doc")), ("content", JsonValue.ArrayOf(whole["content"]!.ArrayValue!.Skip(1))));
        Assert.Equal(expected, JsonValue.Parse(map.Json));

        // With another look the whole document comes back as it was.
        var inked = Maps.Example.Replace("\"theme\": \"classic\"", "\"theme\": \"ink\"");
        var ink = Maps.Read(inked);
        Assert.Equal(MapLookName.Ink, ink.Look);
        Assert.Equal(JsonValue.Parse(inked), JsonValue.Parse(ink.Json));

        Assert.Equal("a", map.RootId);
        Assert.Equal(["f"], map.Floating);
        var b = map.Topic("b")!;
        Assert.Equal("a", b.Parent);
        Assert.Equal(MapSide.Right, b.Side);
        Assert.Equal(BoardColor.Blue, b.Color);
        Assert.Equal(Maps.Of("booked"), b.Labels);
        Assert.Equal("heracles-image://local/ferry.png", b.Image?["attrs"]?["src"]?.StringValue);
        Assert.Single(b.Note);
        var c = map.Topic("c")!;
        Assert.Equal(MapCheck.Done, c.Check);
        Assert.Equal(Maps.Of("⭐"), c.Markers);
        Assert.Equal("https://example.com/car", c.Href);
        Assert.True(c.Folded);
        Assert.Equal(Maps.Of("b"), map.Summary("s")!.Value);
        Assert.Equal(new Point(320, -140), map.Topic("f")!.Position);
        Assert.Equal(MapStructure.Map, map.Topic("a")!.Structure);
        Assert.Equal([new MapBoundary("g", ["b"]) { Title = Maps.Inline("Booked"), Color = BoardColor.Gray }], map.Boundaries);
        Assert.Equal([new MapRelation("r", "c", "f") { Title = Maps.Inline("depends on") }], map.Relations);
    }

    private static readonly string[] OutOfOrder =
        ["'id': 'c'", "'id': 'x', 'parent': 'a'", "'id': 'a', 'parent': 'c'", "'id': 'y', 'parent': 'a'", "'id': 'z', 'parent': 'c'"];

    [Fact]
    public void ChildrenAreInDocumentOrderWhateverOrderTheirParentsCome()
    {
        var map = Maps.Read(Maps.Json(OutOfOrder));
        Assert.Equal(["a", "z"], map.ChildrenOf("c"));
        Assert.Equal(["x", "y"], map.ChildrenOf("a"));
        Assert.Equal("a", map.Topic("x")!.Parent);
    }

    [Fact]
    public void ATopicIsWrittenBeforeItsChildren()
    {
        var map = Maps.Read(Maps.Json(OutOfOrder));
        Assert.Equal(["c", "a", "x", "y", "z"], Maps.WrittenTopicIds(map.Json));
    }

    [Fact]
    public void WhatIsNotKnownIsKept()
    {
        const string json = """
            {"type": "doc", "content": [
              {"type": "mindFuture", "attrs": {"id": "u", "glow": 2}},
              {"type": "mindMap", "attrs": {"orbit": "slow"}},
              {"type": "mindTopic", "attrs": {"id": "c", "glow": true},
               "content": [{"type": "mindTitle", "content": [{"type": "text", "text": "Centre"}]},
                           {"type": "mindExtra", "attrs": {"level": 3}}]}
            ]}
            """;
        var map = Maps.Read(json);
        var written = JsonValue.Parse(map.Json)!["content"]!.ArrayValue!;
        Assert.Equal(3, written.Count);
        Assert.Equal("mindMap", written[0]["type"]?.StringValue);
        // The classic look is not written.
        Assert.Equal(JsonValue.ObjectOf(("orbit", JsonValue.Of("slow"))), written[0]["attrs"]);
        Assert.Equal(JsonValue.Parse("""{"type": "mindFuture", "attrs": {"id": "u", "glow": 2}}"""), written[^1]);
        var centre = written[1];
        Assert.Equal(JsonValue.ObjectOf(("id", JsonValue.Of("c")), ("glow", JsonValue.Of(true))), centre["attrs"]);
        var children = centre["content"]!.ArrayValue!;
        Assert.Equal(["mindTitle", "mindExtra"], children.Select(child => child["type"]?.StringValue));
        Assert.Equal(JsonValue.Parse("""{"type": "mindExtra", "attrs": {"level": 3}}"""), children[1]);
    }

    [Fact]
    public void AMapWrittenBySomethingElseIsMadeWhole()
    {
        // No topic without a parent: a centre is made, and what hangs from
        // nothing hangs from it.
        var orphans = Maps.Read(Maps.Json(["'id': 'a', 'parent': 'zz'", "'id': 'b', 'parent': 'a'"]));
        Assert.Equal("n1", orphans.RootId);
        Assert.Equal(["a"], orphans.ChildrenOf("n1"));
        Assert.Equal(["b"], orphans.ChildrenOf("a"));
        Assert.Empty(orphans.Topic("n1")!.Title);

        // A topic with no parent that is not the centre floats, and a
        // summary with no parent is an ordinary floating topic.
        var floats = Maps.Read(Maps.Json(["'id': 's', 'summary': ['c']", "'id': 'c'", "'id': 'f', 'x': 4, 'y': 5"]));
        Assert.Equal("c", floats.RootId);
        Assert.Equal(["s", "f"], floats.Floating);
        Assert.Null(floats.Summary("s"));
        Assert.Null(floats.Topic("s")!.Position);
        Assert.Equal(new Point(4, 5), floats.Topic("f")!.Position);

        // A parent that is not there.
        var ghost = Maps.Read(Maps.Json(["'id': 'c'", "'id': 'a', 'parent': 'ghost'"]));
        Assert.Equal("c", ghost.Topic("a")!.Parent);
        Assert.Equal(["a"], ghost.ChildrenOf("c"));

        // A ring: its first topic hangs from the centre, the others keep
        // their parents. A topic that is its own parent hangs from the
        // centre.
        var ring = Maps.Read(Maps.Json(["'id': 'c'", "'id': 'a', 'parent': 'b'", "'id': 'b', 'parent': 'a'", "'id': 'd', 'parent': 'd'"]));
        Assert.Equal("c", ring.Topic("a")!.Parent);
        Assert.Equal("a", ring.Topic("b")!.Parent);
        Assert.Equal("c", ring.Topic("d")!.Parent);
        Assert.Equal(["a", "d"], ring.ChildrenOf("c"));

        // Two things with one id, or one with none: the later one is renamed.
        var twice = Maps.Read(Maps.Json(["'id': 'c'", "'id': 'a', 'parent': 'c'", "'id': 'a', 'parent': 'c'"]));
        Assert.Equal(["a", "n1"], twice.ChildrenOf("c"));
        var nameless = Maps.Read(Maps.Json(["'id': 'c'", "'parent': 'c'"]));
        Assert.Equal(["n1"], nameless.ChildrenOf("c"));
        var relationTwice = Maps.Read(Maps.Json(["'id': 'c'", "'id': 'a', 'parent': 'c'"], [Maps.Relation("a", "a", "c")]));
        Assert.Equal(["n1"], relationTwice.Relations.Select(relation => relation.Id));

        // A topic more than 100 deep hangs from its ancestor at depth 99,
        // after that ancestor's own children, in order.
        var chain = new List<string> { "'id': 't0'" };
        for (var index = 1; index <= 102; index++) chain.Add($"'id': 't{index}', 'parent': 't{index - 1}'");
        var deep = Maps.Read(Maps.Json(chain));
        Assert.Equal(100, deep.DepthOf("t100"));
        Assert.Equal(["t100", "t101", "t102"], deep.ChildrenOf("t99"));
        Assert.Equal("t99", deep.Topic("t102")!.Parent);

        // A boundary keeps the siblings on the side of the first it names
        // that is there, and takes in those between them.
        string[] sides =
        [
            "'id': 'c'", "'id': 'a', 'parent': 'c', 'side': 'left'", "'id': 'b', 'parent': 'c', 'side': 'right'",
            "'id': 'b2', 'parent': 'c', 'side': 'right'", "'id': 'a2', 'parent': 'c', 'side': 'left'",
            "'id': 'b3', 'parent': 'c', 'side': 'right'", "'id': 'x', 'parent': 'a'",
        ];
        var framed = Maps.Read(Maps.Json(sides,
        [
            Maps.Boundary("g1", "'ghost', 'b', 'x', 'b3', 'a'", ", 'color': 'teal'"),
            Maps.Boundary("g2", "'ghost', 'c'"),
            Maps.Boundary("g3", "'x'", ", 'color': 'nonsense'"),
        ]));
        Assert.Equal(
            [new MapBoundary("g1", ["b", "b2", "b3"]) { Color = BoardColor.Teal }, new MapBoundary("g3", ["x"]) { Color = BoardColor.Gray }],
            framed.Boundaries);

        // A summary keeps the children of its own parent on the side of
        // the first of them; with none left it is an ordinary topic, where
        // it was.
        var summed = Maps.Read(Maps.Json(
        [
            .. sides,
            "'id': 's', 'parent': 'c', 'summary': ['x', 'b3', 'a', 'b']",
            "'id': 's2', 'parent': 'a', 'summary': ['b']",
            "'id': 's3', 'parent': 'c', 'summary': ['s']",
        ]));
        Assert.Equal(Maps.Of("b", "b2", "b3"), summed.Summary("s")!.Value);
        Assert.Null(summed.Summary("s2"));
        Assert.Equal("a", summed.Topic("s2")!.Parent);
        Assert.Equal(["x", "s2"], summed.ChildrenOf("a"));
        // A summary's topic is no sibling to sum up.
        Assert.Null(summed.Summary("s3"));
        Assert.Equal(["s"], summed.SummariesOf("c"));

        // A relationship with an end that is not there, or both ends one
        // topic, is gone.
        var related = Maps.Read(Maps.Json(["'id': 'c'", "'id': 'a', 'parent': 'c'"],
            [Maps.Relation("r1", "a", "ghost"), Maps.Relation("r2", "a", "a"), Maps.Relation("r3", "a", "c")]));
        Assert.Equal(["r3"], related.Relations.Select(relation => relation.Id));
    }

    [Fact]
    public void AChainFiveThousandDeepIsReadWithoutACrash()
    {
        var chain = new List<string> { "'id': 't0'" };
        for (var index = 1; index < 5000; index++) chain.Add($"'id': 't{index}', 'parent': 't{index - 1}'");
        var map = Maps.Read(Maps.Json(chain));
        Assert.Equal(5000, map.AllTopics.Count);
        Assert.Equal(100, map.AllTopics.Max(map.DepthOf));
        Assert.Equal(4900, map.ChildrenOf("t99").Count);
    }

    [Fact]
    public void NumbersAreHeldWithinReach()
    {
        var map = Maps.Read(Maps.Json(["'id': 'c'", "'id': 'f', 'x': 1e300, 'y': 'ten'", "'id': 'g', 'x': -1e300, 'y': 0.3"]));
        Assert.Equal(new Point(10_000_000, 0), map.Topic("f")!.Position);
        Assert.Equal(new Point(-10_000_000, 0.5), map.Topic("g")!.Position);
        Assert.Null(MindMapDocument.FromJson("""{"type": "doc", "content": [{"type": "mindTopic", "attrs": {"id": "c", "x": NaN}}]}"""));
        Assert.Null(MindMapDocument.FromJson("""{"type": "paragraph"}"""));
        Assert.Null(MindMapDocument.FromJson("not json"));
        var empty = Maps.Read("""{"type": "doc"}""");
        Assert.Single(empty.AllTopics);
    }

    [Fact]
    public void TheTreeAnswers()
    {
        var json = Maps.Json(
        [
            "'id': 'c', 'color': 'red'",
            "'id': 'a', 'parent': 'c', 'side': 'left', 'color': 'blue', 'structure': 'right'",
            "'id': 'b', 'parent': 'c'",
            "'id': 'd', 'parent': 'c'",
            "'id': 'a1', 'parent': 'a', 'structure': 'org'",
            "'id': 'a2', 'parent': 'a', 'folded': true",
            "'id': 'a21', 'parent': 'a2'",
            "'id': 's', 'parent': 'c', 'summary': ['b', 'd']",
            "'id': 'f', 'x': 10, 'y': 20",
            "'id': 'f1', 'parent': 'f'",
        ]);
        var map = Maps.Read(json);
        map.Topics["b"] = map.Topics["b"] with
        {
            Title =
            [
                JsonValue.ObjectOf(("type", JsonValue.Of("text")), ("text", JsonValue.Of("Fri"))),
                JsonValue.ObjectOf(("type", JsonValue.Of("hardBreak"))),
                JsonValue.ObjectOf(("type", JsonValue.Of("text")), ("text", JsonValue.Of("day"))),
            ],
        };
        Assert.Equal(map, MindMapDocument.FromJson(map.Json));

        Assert.Equal("a1", map.Topic("a1")?.Id);
        Assert.Null(map.Topic("nobody"));
        Assert.Equal(["a", "b", "d"], map.ChildrenOf("c"));
        Assert.Equal(["a1", "a2"], map.ChildrenOf("a"));
        Assert.Empty(map.ChildrenOf("a21"));
        Assert.Equal(["s"], map.SummariesOf("c"));
        Assert.Empty(map.SummariesOf("a"));
        Assert.Equal(["a2", "a", "c"], map.AncestorsOf("a21"));
        Assert.Equal(["f"], map.AncestorsOf("f1"));
        Assert.Empty(map.AncestorsOf("c"));
        Assert.Equal(3, map.DepthOf("a21"));
        Assert.Equal(0, map.DepthOf("c"));
        Assert.Equal(0, map.DepthOf("f"));
        Assert.Equal(1, map.DepthOf("f1"));
        Assert.Equal(["a", "a1", "a2", "a21", "b", "d", "s"], map.DescendantsOf("c"));
        Assert.Equal(["a1", "a2", "a21"], map.DescendantsOf("a"));
        Assert.Equal(["f1"], map.DescendantsOf("f"));
        Assert.True(map.IsVisible("a2"));
        Assert.False(map.IsVisible("a21"));
        Assert.True(map.IsVisible("c"));
        Assert.Equal(["a", "b", "f1"], map.RootsOf(new HashSet<string> { "a21", "a", "f1", "b" }));
        Assert.Equal(["c", "a", "a1", "a2", "a21", "b", "d", "s", "f", "f1"], map.AllTopics);
        Assert.Equal(["f"], map.Floating);
        Assert.Equal("Fri day", map.PlainTitle("b"));
        Assert.Equal("", map.PlainTitle("d"));
        Assert.True(map.IsMain("a"));
        Assert.True(map.IsMain("s"));
        Assert.False(map.IsMain("a1"));
        Assert.False(map.IsMain("c"));
        Assert.False(map.IsMain("f1"));
        // "a" is on the left by its own; "b" goes right while the right has
        // no more than the left; so does "d". A summary is on its run's side.
        Assert.Equal(MapSide.Left, map.SideOf("a"));
        Assert.Equal(MapSide.Right, map.SideOf("b"));
        Assert.Equal(MapSide.Right, map.SideOf("d"));
        Assert.Equal(MapSide.Right, map.SideOf("s"));
        Assert.Null(map.SideOf("a1"));
        Assert.Null(map.SideOf("c"));
        Assert.Null(map.SideOf("f"));
        Assert.Equal(["b", "d"], map.RunOf("b"));
        Assert.Equal(["a"], map.RunOf("a"));
        Assert.Equal(["a1", "a2"], map.RunOf("a1"));
        Assert.Equal(["f1"], map.RunOf("f1"));
        Assert.Equal(["c"], map.RunOf("c"));
        Assert.Equal(MapStructure.Map, map.StructureOf("c"));
        Assert.Equal(MapStructure.Right, map.StructureOf("a"));
        Assert.Equal(MapStructure.Org, map.StructureOf("a1"));
        Assert.Equal(MapStructure.Right, map.StructureOf("a21"));
        Assert.Equal(MapStructure.Map, map.StructureOf("b"));
        Assert.Equal(MapStructure.Right, map.StructureOf("f"));
        Assert.Equal(MapStructure.Right, map.StructureOf("f1"));
        Assert.Equal(BoardColor.Red, map.ColorOf("c"));
        Assert.Equal(BoardColor.Blue, map.ColorOf("a"));
        Assert.Equal(BoardColor.Blue, map.ColorOf("a21"));
        Assert.Equal(BoardColor.Red, map.ColorOf("b"));
        Assert.Null(map.ColorOf("f1"));

        // With the centre on one side, no child has a side and a run is all
        // of its parent's children.
        var right = map.Copy();
        right.Topics["c"] = right.Topics["c"] with { Structure = MapStructure.Right };
        Assert.Null(right.SideOf("a"));
        Assert.Equal(["a", "b", "d"], right.RunOf("b"));
        // The map it was copied from is as it was.
        Assert.Equal(MapSide.Left, map.SideOf("a"));

        Assert.Equal("one two", MindMapDocument.PlainText(MindMapDocument.Inline("one\ntwo")));
        Assert.Empty(MindMapDocument.Inline(""));
        Assert.Equal(
            Maps.Of(JsonValue.ObjectOf(("type", JsonValue.Of("text")), ("text", JsonValue.Of("a"))), JsonValue.ObjectOf(("type", JsonValue.Of("hardBreak")))),
            MindMapDocument.Inline("a\n"));
    }

    [Fact]
    public void MakingWholeAfterAChangeDropsWhatIsGone()
    {
        var json = Maps.Json(
            ["'id': 'c'", "'id': 'a', 'parent': 'c'", "'id': 'b', 'parent': 'c'", "'id': 's', 'parent': 'c', 'summary': ['b']"],
            [Maps.Boundary("g", "'b'"), Maps.Relation("r", "a", "b")]);
        var map = Maps.Read(json);
        map.Topics.Remove("b");
        map.ChildOrder["c"] = ["a", "s"];
        map.MakeWhole();
        Assert.Empty(map.Relations);
        Assert.Empty(map.Boundaries);
        // A summary with none left stops being one.
        Assert.Null(map.Summary("s"));
        Assert.Equal(["a", "s"], map.ChildrenOf("c"));
        Assert.Equal(map, MindMapDocument.FromJson(map.Json));
    }

    [Fact]
    public void AWideMapWithManySummariesIsMadeWholeQuickly()
    {
        var topics = new List<string> { "'id': 'c'" };
        for (var index = 0; index < 10_000; index++) topics.Add($"'id': 't{index}', 'parent': 'c'");
        var summed = new List<string>(topics);
        for (var index = 0; index < 10_000; index++) summed.Add($"'id': 's{index}', 'parent': 'c', 'summary': ['t{index}']");
        var map = Maps.Read(Maps.Json(summed));
        Assert.Equal(10_000, map.ChildrenOf("c").Count);
        Assert.Equal(10_000, map.SummariesOf("c").Count);
        Assert.Equal(Maps.Of("t0"), map.Summary("s0")!.Value);
        Assert.Equal(Maps.Of("t9999"), map.Summary("s9999")!.Value);

        var boundaries = Enumerable.Range(0, 10_000).Select(index => Maps.Boundary($"g{index}", $"'t{index}'"));
        var framed = Maps.Read(Maps.Json(topics, boundaries));
        Assert.Equal(10_000, framed.Boundaries.Count);
        Assert.Equal(Maps.Of("t0"), framed.Boundaries[0].Topics);
        Assert.Equal(Maps.Of("t9999"), framed.Boundaries[^1].Topics);
    }

    [Fact]
    public void MainSidesAnswersForEveryMainTopicAtOnce()
    {
        var map = Maps.Read(Maps.Json(
        [
            "'id': 'c'", "'id': 'a', 'parent': 'c'", "'id': 'b', 'parent': 'c', 'side': 'right'",
            "'id': 'd', 'parent': 'c'", "'id': 'e', 'parent': 'c', 'side': 'left'",
            "'id': 'g', 'parent': 'c'", "'id': 'a1', 'parent': 'a'", "'id': 'f', 'x': 0, 'y': 0",
        ]));
        var sides = map.MainSides;
        Assert.Equal(
            new Dictionary<string, MapSide>
            {
                ["a"] = MapSide.Right, ["b"] = MapSide.Right, ["d"] = MapSide.Left, ["e"] = MapSide.Left, ["g"] = MapSide.Right,
            },
            sides);
        foreach (var id in map.AllTopics) Assert.Equal(sides.TryGetValue(id, out var side) ? side : (MapSide?)null, map.SideOf(id));

        var oneSided = map.Copy();
        oneSided.Topics["c"] = oneSided.Topics["c"] with { Structure = MapStructure.Org };
        Assert.Empty(oneSided.MainSides);
    }
}
