using System.Windows;
using Heracles.MindMap;
using Heracles.Whiteboard;

namespace Heracles.Tests.MindMap;

// The limits, a group whose topics are all moved, a topic of another
// reading of the map, and every edit at random.
public sealed partial class MindMapEditingTests
{
    // Limits

    [Fact]
    public void NothingGoesDeeperThanAHundred()
    {
        var counter = Maps.Counter();
        var chain = new List<string> { "'id': 't0', 'structure': 'right'" };
        for (var index = 1; index <= 100; index++) chain.Add($"'id': 't{index}', 'parent': 't{index - 1}'");
        chain.AddRange(["'id': 'u', 'parent': 't99'", "'id': 'f', 'x': 0, 'y': 0", "'id': 'f1', 'parent': 'f'"]);
        var map = Maps.Read(Maps.Json(chain));
        Assert.Equal(100, map.DepthOf("t100"));
        var before = map.Copy();

        Assert.Null(map.AddChild("t100", counter));
        Assert.Null(map.AddParent("t100", counter));
        Assert.False(map.Move(["f"], Child("t99")));
        map.Indent("u");
        Assert.Empty(map.Graft(map.Fragment(["f"]), Child("t99"), counter));
        Assert.Equal(before, map);

        // At the limit itself it is allowed.
        Assert.True(map.Move(["f1"], Child("t99")));
        Assert.Equal(100, map.DepthOf("f1"));
    }

    [Fact]
    public void ASummaryThatWouldGoWithItsTopicsPastTheLimitStopsTheMove()
    {
        var chain = new List<string> { "'id': 't0', 'structure': 'right'" };
        for (var index = 1; index <= 99; index++) chain.Add($"'id': 't{index}', 'parent': 't{index - 1}'");
        chain.AddRange(["'id': 'f', 'x': 0, 'y': 0", "'id': 'x', 'parent': 'f'", "'id': 'sx', 'parent': 'f', 'summary': ['x']", "'id': 'sx1', 'parent': 'sx'"]);
        var map = Maps.Read(Maps.Json(chain));
        var before = map.Copy();
        // "x" alone would lie at 100, but the summary's own child at 101.
        Assert.False(map.Move(["x"], Child("t99")));
        Assert.Equal(before, map);
    }

    // A group whose topics are all moved

    [Fact]
    public void ABoundaryRoundOneTopicStaysWhenItIsShifted()
    {
        var map = Maps.Read(Maps.Json(Row, [Boundary("g", "b")]));
        map.Shift("b", 1);
        Assert.Equal(["a", "c2", "b", "d"], map.ChildrenOf("c"));
        Assert.Equal([new MapBoundary("g", ["b"])], map.Boundaries);
        map.Shift("b", -2);
        Assert.Equal([new MapBoundary("g", ["b"])], map.Boundaries);
    }

    [Fact]
    public void ABoundaryRoundOneTopicGoesWithItToAnotherParent()
    {
        var map = Maps.Read(Maps.Json(Row, [Boundary("g", "b")]));
        Assert.True(map.Move(["b"], Child("d")));
        Assert.Equal(["b"], map.ChildrenOf("d"));
        Assert.Equal([new MapBoundary("g", ["b"])], map.Boundaries);
    }

    [Fact]
    public void ASummaryOfTwoGoesWithThemAndItsTopicIsReparented()
    {
        var map = Maps.Read(RowWith("'id': 's', 'parent': 'c', 'summary': ['a', 'b']", "'id': 's1', 'parent': 's'"));
        Assert.True(map.Move(["a", "b"], Child("d")));
        Assert.Equal(["c2", "d"], map.ChildrenOf("c"));
        Assert.Empty(map.SummariesOf("c"));
        Assert.Equal(["a", "b"], map.ChildrenOf("d"));
        Assert.Equal(["s"], map.SummariesOf("d"));
        Assert.Equal("d", map.Topic("s")!.Parent);
        Assert.Equal(Maps.Of("a", "b"), map.Summary("s")!.Value);
        Assert.Equal(["s1"], map.ChildrenOf("s"));
    }

    [Fact]
    public void MovingAllOfAGroupToFloatDropsTheBoundaryAndLeavesTheSummarysTopicBehindAsOrdinary()
    {
        var map = Maps.Read(Maps.Json(
            [.. Row, "'id': 's', 'parent': 'c', 'summary': ['a', 'b']", "'id': 's1', 'parent': 's'"], [Boundary("g", "a", "b")]));
        Assert.True(map.Move(["a", "b"], Floating(10, 10)));
        Assert.Equal(["a", "b"], map.Floating);
        Assert.Empty(map.Boundaries);
        Assert.Null(map.Summary("s"));
        Assert.Equal("c", map.Topic("s")!.Parent);
        Assert.Equal(["s", "c2", "d"], map.ChildrenOf("c"));
        Assert.Equal(["s1"], map.ChildrenOf("s"));
    }

    [Fact]
    public void MovingOnlySomeOfAGroupStillTakesThemOutOfIt()
    {
        var map = Maps.Read(Maps.Json([.. Row, "'id': 's', 'parent': 'c', 'summary': ['a', 'b', 'c2']"], [Boundary("g", "a", "b", "c2")]));
        Assert.True(map.Move(["a", "b"], Child("d")));
        Assert.Equal([new MapBoundary("g", ["c2"])], map.Boundaries);
        Assert.Equal(Maps.Of("c2"), map.Summary("s")!.Value);
        Assert.Equal("c", map.Topic("s")!.Parent);
    }

    [Fact]
    public void IndentingTheOnlyTopicOfABoundaryKeepsItsBoundary()
    {
        var map = Maps.Read(Maps.Json(Row, [Boundary("g", "b")]));
        map.Indent("b");
        Assert.Equal(["b"], map.ChildrenOf("a"));
        Assert.Equal([new MapBoundary("g", ["b"])], map.Boundaries);
    }

    // A topic of another reading of the map

    [Fact]
    public void ATopicJustMadeInOneReadingIsMadeAgainInAnother()
    {
        // A map on two sides, so that a main topic has a side and a colour.
        var json = Maps.Json(
        [
            "'id': 'c'", "'id': 'a', 'parent': 'c'", "'id': 'a1', 'parent': 'a'", "'id': 'a2', 'parent': 'a'",
            "'id': 'b', 'parent': 'c'", "'id': 'd', 'parent': 'c'", "'id': 'f', 'x': 300, 'y': 200",
        ]);
        var start = Maps.Read(json);
        static string Made() => "new";
        // Each way a topic is made, in one reading of the map.
        (string Name, Func<MindMapDocument, string?> Make)[] ways =
        [
            ("a child", map => map.AddChild("a", Made)),
            ("a sibling above", map => map.AddSibling("a1", Made, above: true)),
            ("a main topic", map => map.AddSibling("b", Made)),
            ("a floating topic", map => map.AddFloating(new Point(40, 400), Made)),
            ("a sibling of a floating topic", map => map.AddSibling("f", Made)),
            ("a parent over a topic", map => map.AddParent("a2", Made)),
            ("a summary", map => map.AddSummary(["a1", "a2"], Made)),
        ];
        foreach (var (name, make) in ways)
        {
            var mine = start.Copy();
            Assert.True(make(mine) == "new", name);
            // A checkbox and a colour alone are nothing, and go with it.
            mine.Update(["new"], topic => topic with { Check = MapCheck.Todo, Color = BoardColor.Teal });

            // Another reading that is the same map: with the topic made
            // again in it, it is this one, to the last attribute.
            var same = start.Copy();
            Assert.True(same.Adopt("new", mine), name);
            Assert.True(same.Equals(mine), $"{name}: where it was, with what it carries");
            Assert.True(same.Equals(MindMapDocument.FromJson(same.Json)), $"{name}: and the map is whole");

            // Another reading that was changed elsewhere meanwhile: the
            // topic is made in it where it was, and the change stays.
            var theirs = start.Copy();
            theirs.Update(["d"], topic => topic with { Color = BoardColor.Pink });
            theirs.AddChild("b", () => "elsewhere");
            Assert.True(theirs.Adopt("new", mine), name);
            MapTopic ours = mine.Topics["new"], carried = theirs.Topics["new"];
            Assert.True(carried.Parent == ours.Parent, name);
            Assert.True(
                carried.Summary is { } left ? ours.Summary is { } right && left.SequenceEqual(right) : ours.Summary is null, name);
            Assert.True(
                theirs.ChildOrder.TryGetValue("new", out var under)
                    ? mine.ChildOrder.TryGetValue("new", out var ourUnder) && under.SequenceEqual(ourUnder)
                    : !mine.ChildOrder.ContainsKey("new"),
                name);
            Assert.True(carried.Check == MapCheck.Todo && carried.Color == BoardColor.Teal, name);
            Assert.True(theirs.Topics["d"].Color == BoardColor.Pink && theirs.Topics.ContainsKey("elsewhere"), $"{name}: what was changed elsewhere stays");
            if (ours.Parent is { } parent)
            {
                Assert.True(theirs.ChildrenOf(parent).IndexOf("new") == mine.ChildrenOf(parent).IndexOf("new"), name);
            }
            else
            {
                Assert.True(carried.Position == ours.Position, name);
            }
            Assert.True(theirs.Equals(MindMapDocument.FromJson(theirs.Json)), $"{name}: and the map is whole");
        }

        // Its place gone from the other reading, it is not made there, and
        // nothing of that reading is changed.
        var made = start.Copy();
        made.AddChild("a1", Made);
        var gone = start.Copy();
        gone.Remove(["a"]);
        var before = gone.Copy();
        Assert.False(gone.Adopt("new", made));
        Assert.Equal(before, gone);
        // Nor a second time, where it already is.
        var twice = made.Copy();
        Assert.False(twice.Adopt("new", made));
        Assert.Equal(made, twice);
    }

    [Fact]
    public void AWideBranchIsMovedAndCopiedQuickly()
    {
        var topics = new List<string> { "'id': 'c', 'structure': 'right'", "'id': 'a', 'parent': 'c'", "'id': 'b', 'parent': 'c'" };
        for (var index = 0; index < 10_000; index++) topics.Add($"'id': 't{index}', 'parent': 'a'");
        var map = Maps.Read(Maps.Json(topics));
        var all = map.ChildrenOf("a").ToHashSet();
        Assert.True(map.Move(all, Child("b")));
        Assert.Equal(10_000, map.ChildrenOf("b").Count);
        Assert.Equal("t0", map.ChildrenOf("b")[0]);
        Assert.Equal("t9999", map.ChildrenOf("b")[^1]);
        var copy = map.Fragment(all);
        var ids = map.Graft(copy, Child("a"), Maps.Counter());
        Assert.Equal(10_000, ids.Count);
        Assert.Equal(ids, map.ChildrenOf("a"));
    }

    // Every edit

    [Fact]
    public void EveryEditLeavesTheMapWhole()
    {
        for (var seed = 1; seed <= 30; seed++)
        {
            var random = new Random(seed);
            var counter = Maps.Counter();
            var map = MindMapDocument.FromJson(Maps.Example)!;
            // Reading keeps "folded" as written, so a topic stored folded
            // with nothing under it is let be.
            var storedFolded = map.Topics.Values.Where(topic => topic.Folded).Select(topic => topic.Id).ToHashSet();
            for (var step = 0; step < 40; step++)
            {
                var edit = RandomEdit(map, random, counter);
                var back = MindMapDocument.FromJson(map.Json);
                Assert.True(map.Equals(back), $"seed {seed}, step {step}: {edit}");
                Assert.False(map.Topic(map.RootId)!.Folded, $"seed {seed}, step {step}: {edit}: the centre is folded");
                var foldedLeaves = map.Topics.Values.Where(topic =>
                    topic.Folded && !map.ChildOrder.ContainsKey(topic.Id) && !storedFolded.Contains(topic.Id));
                Assert.False(foldedLeaves.Any(), $"seed {seed}, step {step}: {edit}: folded with nothing under it");
            }
        }
    }

    /// <summary>
    /// Something done to a map, chosen at random among every edit, with ids
    /// that are sometimes wrong. Returns what it did.
    /// </summary>
    private static string RandomEdit(MindMapDocument map, Random random, Func<string> counter)
    {
        List<string> names = [.. map.AllTopics, .. Ids(map.Boundaries), .. Ids(map.Relations), "ghost"];
        string Any() => names[random.Next(names.Count)];
        bool Coin() => random.Next(2) == 0;
        HashSet<string> Some()
        {
            if (random.Next(8) == 0) return [];
            var set = new HashSet<string> { Any() };
            for (var more = random.Next(4); more > 0; more--) set.Add(Any());
            return set;
        }
        MapSide? Side() => random.Next(3) switch { 0 => MapSide.Left, 1 => MapSide.Right, _ => null };
        Point Somewhere()
        {
            double[] values = [0, 0.3, -48, 1e9, 12.25];
            return new Point(values[random.Next(values.Length)], values[random.Next(values.Length)]);
        }
        // A place, sometimes inside what is moved.
        MapPlace Place(IEnumerable<string> ids)
        {
            if (random.Next(6) == 0) return new MapPlace.Floating(Somewhere());
            var parent = Any();
            var inside = ids.SelectMany(map.DescendantsOf).ToList();
            if (Coin() && inside.Count > 0) parent = inside[random.Next(inside.Count)];
            int? at = Coin() ? null : random.Next(-1, 6);
            return new MapPlace.Child(parent, at, Side());
        }
        static string Sorted(IEnumerable<string> ids) => string.Join(",", ids.Order(StringComparer.Ordinal));

        switch (random.Next(23))
        {
            case 0 or 1:
            {
                var parent = Any();
                map.AddChild(parent, counter, Coin() ? null : random.Next(5), Side());
                return $"addChild {parent}";
            }
            case 2 or 3:
            {
                var id = Any();
                map.AddSibling(id, counter, Coin());
                return $"addSibling {id}";
            }
            case 4:
            {
                var id = Any();
                map.AddParent(id, counter);
                return $"addParent {id}";
            }
            case 5:
                map.AddFloating(Somewhere(), counter);
                return "addFloating";
            case 6:
            {
                var ids = Some();
                map.Remove(ids);
                return $"remove {Sorted(ids)}";
            }
            case 7:
            {
                var ids = Some();
                map.RemoveKeepingChildren(ids);
                return $"removeKeepingChildren {Sorted(ids)}";
            }
            case 8 or 9:
            {
                var ids = Some();
                var to = Place(ids);
                var roots = map.RootsOf(ids.Where(id => id != map.RootId).ToHashSet()).ToHashSet();
                var wholly = map.Boundaries.Where(boundary => !boundary.Topics.IsEmpty && boundary.Topics.All(roots.Contains)).ToList();
                var summed = map.Topics.Values
                    .Where(topic => topic.Summary is { Length: > 0 } summary && !roots.Contains(topic.Id) && summary.All(roots.Contains)).ToList();
                var moved = map.Move(ids, to);
                if (moved && to is MapPlace.Child)
                {
                    foreach (var boundary in wholly)
                    {
                        var after = map.Boundaries.FirstOrDefault(each => each.Id == boundary.Id);
                        Assert.True(after is not null && boundary.Topics.All(after.Topics.Contains), "a boundary goes with its topics when all of them are moved");
                    }
                    foreach (var summary in summed)
                    {
                        Assert.True(
                            map.Topic(summary.Id)?.Summary is { } after && summary.Summary!.Value.All(after.Contains),
                            "a summary goes with its topics when all of them are moved");
                    }
                }
                return $"move {Sorted(ids)} to {to}";
            }
            case 10:
            {
                var id = Any();
                int[] steps = [-2, -1, 1, 2];
                var step = steps[random.Next(steps.Length)];
                map.Shift(id, step);
                return $"shift {id} {step}";
            }
            case 11:
            {
                var id = Any();
                map.Indent(id);
                return $"indent {id}";
            }
            case 12:
            {
                var id = Any();
                map.Outdent(id);
                return $"outdent {id}";
            }
            case 13:
            {
                var ids = Some();
                var folded = Coin();
                map.SetFolded(ids, folded);
                return $"setFolded {Sorted(ids)} {folded}";
            }
            case 14:
                if (Coin()) map.FoldAll();
                else map.UnfoldAll();
                return "fold or unfold all";
            case 15:
            {
                var id = Any();
                map.SetTitle(id, MindMapDocument.Inline("t\nx"));
                return $"setTitle {id}";
            }
            case 16:
            {
                var ids = Some();
                var structures = Enum.GetValues<MapStructure>();
                var structure = structures[random.Next(structures.Length)];
                var newSide = Side();
                var where = Somewhere();
                var folded = Coin();
                map.Update(ids, topic => topic with
                {
                    Id = "stolen", Parent = "ghost", Summary = ["ghost"], Structure = structure, Side = newSide, Position = where,
                    Folded = folded, Labels = ["one", "", "one", "two\nlines"], Href = "", Color = BoardColor.Pink,
                });
                return $"update {Sorted(ids)}";
            }
            case 17:
            {
                string from = Any(), to = Any();
                map.AddRelation(from, to, counter);
                return $"addRelation {from} {to}";
            }
            case 18:
            {
                var ids = Some();
                map.AddBoundary(ids, counter);
                return $"addBoundary {Sorted(ids)}";
            }
            case 19:
            {
                var ids = Some();
                map.AddSummary(ids, counter);
                return $"addSummary {Sorted(ids)}";
            }
            case 22:
            {
                // Two new topics with a boundary and a summary of both, put
                // on the centre in one go: the groups still hold both.
                var parent = Any();
                if (map.AddChild(parent, counter) is not { } x || map.AddChild(parent, counter) is not { } y) return $"group under {parent}: no room";
                var boundary = map.AddBoundary([x, y], counter);
                var summary = map.AddSummary([x, y], counter);
                int? at = Coin() ? null : random.Next(-1, 4);
                var moved = map.Move([x, y], new MapPlace.Child(map.RootId, at));
                if (moved && boundary is not null)
                {
                    var held = map.Boundaries.FirstOrDefault(each => each.Id == boundary)?.Topics ?? [];
                    Assert.True(held.Contains(x) && held.Contains(y), "the boundary still holds both");
                }
                if (moved && summary is not null)
                {
                    var held = map.Topic(summary)?.Summary ?? [];
                    Assert.True(held.Contains(x) && held.Contains(y), "the summary still sums up both");
                }
                return $"group under {parent} moved to the centre";
            }
            default:
            {
                var ids = Some();
                var copy = map.Fragment(ids);
                var to = Place([]);
                map.Graft(copy, to, counter);
                return $"graft {Sorted(ids)} at {to}";
            }
        }
    }
}
