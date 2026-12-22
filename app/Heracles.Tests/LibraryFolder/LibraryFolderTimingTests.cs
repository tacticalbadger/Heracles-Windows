using System.Diagnostics;
using Heracles.LibraryFolder;
using static Heracles.Tests.LibraryFolder.Folders;

namespace Heracles.Tests.LibraryFolder;

/// <summary>
/// What starts a round by itself, and the last round before quitting. The
/// Mac's LibraryFolderTimingTests.swift. These wait for real time to pass,
/// timed by a stopwatch, and for Windows to say that a folder changed.
/// </summary>
public sealed class LibraryFolderTimingTests
{
    private static readonly TimeSpan AnHour = TimeSpan.FromHours(1);

    /// <summary>Long enough for the watcher's one second of gathering, and a little more.</summary>
    private const double Quiet = 2;

    /// <summary>
    /// Long, because every test that waits takes its turn on the one
    /// thread the views have. It ends as soon as the thing is so.
    /// </summary>
    private static bool Eventually(Func<bool> condition) => Until(condition, 60);

    /// <summary>The same PC, with a round that starts by itself after these delays.</summary>
    private static TestPC Timed(TestPC pc, TimeSpan? afterAChange = null, TimeSpan? every = null, FolderCore? core = null)
    {
        var device = pc.Device;
        var sync = pc.Place.Keep(new LibraryFolderSync(
            pc.Model, () => device, pc.Sync.Folder, outside: pc.Outside, core: core,
            afterAChange: afterAChange ?? TimeSpan.FromMilliseconds(50), every: every ?? TimeSpan.FromMilliseconds(200)));
        pc.Model.LibraryFolder = sync;
        return pc with { Sync = sync };
    }

    /// <summary>What <see cref="FolderHolds"/> last read, and the standing of the file it read.</summary>
    private (FileStanding Standing, string Title, bool Holds)? lastRead;

    /// <summary>
    /// Whether the folder's library file holds a note of that title, as a
    /// copy of it read through the core says. Asked often, so the file is
    /// read only when it has changed since the last read: until then the
    /// answer is the last one.
    /// </summary>
    private bool FolderHolds(string title, TestPlace place, string folder)
    {
        var file = LibraryFile(folder);
        FileStanding standing;
        try { standing = FileStanding.Of(file); }
        catch (IOException) { return false; }
        if (lastRead is { } last && last.Standing == standing && last.Title == title) return last.Holds;
        bool holds;
        try { holds = place.Titles(file).Contains(title); }
        // Replaced while it was being read: asked again a moment later.
        catch (Exception error) when (error is IOException or UniffiException) { return false; }
        lastRead = (standing, title, holds);
        return holds;
    }

    /// <summary>
    /// The text of a note's document in a library file, as a new library
    /// that takes it holds it. The file is copied first.
    /// </summary>
    private static string? TextIn(TestPlace place, string noteId, string file)
    {
        try
        {
            var copy = place.File("reading");
            File.Copy(file, copy);
            var store = place.Library("reader");
            store.FolderAddTo(copy, new Device("pc-d", "Reader"));
            return store.GetDocument(noteId)?.Content;
        }
        catch (Exception error) when (error is IOException or UniffiException) { return null; }
    }

    // A change made here

    [Fact]
    public void AChangeIsInTheFolderAMomentAfterItIsMade() => Run(place =>
    {
        var (a0, _, folder) = place.TwoPCs();
        var a = Timed(a0);
        a.Sync.Start();

        a.Page("Garden plan");

        Assert.True(Eventually(() => FolderHolds("Garden plan", place, folder)));
        a.Sync.StopWatching();
    });

    [Fact]
    public void AChangeMadeOnAnotherThreadAsAJoinEndsStillStartsARound() => Run(place =>
    {
        var (a0, b, folder) = place.TwoPCs();
        // The folder holds a page of B's, which A's first round joins.
        b.Page("Shopping list");
        Wait(b.Sync.Round());
        // As a PDF is imported, off the views' thread: a page made just
        // after the join's own write, whose word arrives while the round
        // is still not counting the join's changes.
        var made = new Box<bool>(false);
        var real = FolderCore.Real(a0.Store);
        var store = a0.Store;
        // No tick: only the round that follows the change can write it.
        var a = Timed(a0, every: AnHour, core: real with
        {
            Join = (path, device) =>
            {
                var report = real.Join(path, device);
                if (!made.Value)
                {
                    made.Value = true;
                    Task.Run(() => store.CreateNote(new NewNote(Kind: NoteKind.Page, Title: "Garden plan"))).Wait();
                }
                return report;
            },
        });
        a.Sync.Start();

        var there = Eventually(() => FolderHolds("Garden plan", place, folder));
        Assert.True(made.Value);
        Assert.True(there);
        a.Sync.StopWatching();
    });

    [Fact]
    public void TypingThatGoesOnIsSavedOnceAfterItStops() => Run(place =>
    {
        var (a0, _, folder) = place.TwoPCs();
        var page = a0.Page("Garden plan", "Beans");
        var puts = new Box<int>(0);
        var real = FolderCore.Real(a0.Store);
        // A pause of half a second ends the typing here, so that a slow
        // run, whose saves come late, still types without a pause.
        var a = Timed(a0, TimeSpan.FromMilliseconds(500), AnHour, real with
        {
            Put = (file, into, copyId, expect) =>
            {
                var mark = real.Put(file, into, copyId, expect);
                if (mark is not null) puts.Change(count => count + 1);
                return mark;
            },
        });
        a.Sync.Start();
        Assert.True(Eventually(() => a.Sync.RoundsRun >= 1 && IsUpToDate(a.Sync.State)));
        var before = puts.Value;
        var roundsBefore = a.Sync.RoundsRun;

        var text = "Beans";
        foreach (var letter in " by the fen")
        {
            text += letter;
            a.Store.SaveDocument(page.Id, Paragraph(text), null);
            Turn(0.01);
        }
        // No round began, and nothing was put, while the saves went on.
        Assert.Equal(roundsBefore, a.Sync.RoundsRun);
        Assert.Equal(before, puts.Value);
        var saved = Eventually(() =>
            puts.Value > before && IsUpToDate(a.Sync.State) && (TextIn(place, page.Id, LibraryFile(folder))?.Contains(text) ?? false));

        Assert.True(saved);
        Assert.InRange(puts.Value - before, 1, 2);
        a.Sync.StopWatching();
    });

    // A change in the folder

    [Fact]
    public void AChangeInTheFolderIsTakenInWithoutBeingAskedFor() => Run(place =>
    {
        var (a, b0, _) = place.TwoPCs();
        // No tick: only the watcher can bring the page.
        var b = Timed(b0, every: AnHour);
        b.Sync.Start();
        Assert.True(Eventually(() => b.Sync.RoundsRun >= 1 && IsUpToDate(b.Sync.State)));

        var page = a.Page("Garden plan");
        Wait(a.Sync.Round());

        Assert.True(Eventually(() => b.Model.Library.Note(page.Id) is not null));
        b.Sync.StopWatching();
    });

    [Fact]
    public void AFilePutThereJustAfterThisPCsOwnIsTakenIn() => Run(place =>
    {
        var (a, page) = WritingAtOnce(place, (mine, _) => mine);

        Assert.True(Eventually(() => a.Model.Library.Note(page.Id) is not null));
        a.Sync.StopWatching();
    });

    [Fact]
    public void AFilePutThereJustAfterThisPCsOwnIsTakenInWhenThePutGaveItsMark() => Run(place =>
    {
        // The put read the mark of what was there after the other PC's
        // file had taken the place of this one's.
        var (a, page) = WritingAtOnce(place, (_, theirs) => theirs);

        Assert.True(Eventually(() => a.Model.Library.Note(page.Id) is not null));
        a.Sync.StopWatching();
    });

    /// <summary>
    /// A writes a page of its own, and B's library file, holding a page A
    /// lacks, takes the place of A's the moment A's is put, within the
    /// round. <paramref name="saying"/> picks the mark A's put returns: of
    /// A's file, or of B's. A watches the folder, with no tick. Returns A,
    /// started, and B's page.
    /// </summary>
    private static (TestPC A, Note Page) WritingAtOnce(TestPlace place, Func<FileMark?, FileMark?, FileMark?> saying)
    {
        var (a0, b, _) = place.TwoPCs();
        var theirs = b.Page("Shopping list");
        var kitchen = place.File("kitchen");
        b.Store.FolderWriteFile(kitchen, b.Device);
        var copyB = b.Store.FolderCopyId(b.Device);
        var done = new Box<bool>(false);
        var real = FolderCore.Real(a0.Store);
        var a = Timed(a0, every: AnHour, core: real with
        {
            Put = (file, into, copyId, expect) =>
            {
                var mine = real.Put(file, into, copyId, expect);
                if (done.Value) return mine;
                done.Value = true;
                var replaced = CoreApi.FolderPut(kitchen, into, copyB, mine);
                return saying(mine, replaced);
            },
        });
        a.Page("Garden plan");
        a.Sync.Start();
        Assert.True(Eventually(() => done.Value));
        return (a, theirs);
    }

    [Fact]
    public void TheTickCatchesWhatTheWatcherMissed() => Run(place =>
    {
        var (a, b0, _) = place.TwoPCs();
        var b = Timed(b0);
        b.Sync.WatchesFolder = false;
        b.Sync.Start();
        // B's first round is over before A writes: A is not started, and
        // would not write again over a file B put there meanwhile.
        Assert.True(Eventually(() => b.Sync.RoundsRun >= 1 && IsUpToDate(b.Sync.State)));

        var page = a.Page("Garden plan");
        Wait(a.Sync.Round());

        Assert.True(Eventually(() => b.Model.Library.Note(page.Id) is not null));
        b.Sync.StopWatching();
    });

    [Fact]
    public void LeavingTheAppSavesAtOnce() => Run(place =>
    {
        var (a0, _, folder) = place.TwoPCs();
        var a = Timed(a0, AnHour, AnHour);
        a.Sync.Start();
        Assert.True(Eventually(() => a.Sync.RoundsRun >= 1 && IsUpToDate(a.Sync.State)));

        a.Page("Garden plan");
        // What the app says when it is left for another program.
        a.Sync.Ask();

        Assert.True(Eventually(() => FolderHolds("Garden plan", place, folder)));
        a.Sync.StopWatching();
    });

    // A round does not start another

    [Fact]
    public void WhatTheRoundItselfTookInDoesNotStartAnother() => Run(place =>
    {
        var (a, b0, folder) = place.TwoPCs();
        var b = Timed(b0, every: AnHour);
        b.Sync.Start();
        Assert.True(Eventually(() => b.Sync.RoundsRun >= 1 && IsUpToDate(b.Sync.State)));

        var page = a.Page("Garden plan");
        Wait(a.Sync.Round());
        Assert.True(Eventually(() => b.Model.Library.Note(page.Id) is not null && IsUpToDate(b.Sync.State)));
        var standing = FileStanding.Of(LibraryFile(folder));
        var rounds = b.Sync.RoundsRun;

        Turn(Quiet);

        Assert.Equal(standing, FileStanding.Of(LibraryFile(folder)));
        Assert.Equal(rounds, b.Sync.RoundsRun);
        b.Sync.StopWatching();
    });

    [Fact]
    public void WhatTheRoundItselfWroteDoesNotStartAnother() => Run(place =>
    {
        var (a0, _, folder) = place.TwoPCs();
        var a = Timed(a0, every: AnHour);
        a.Sync.Start();
        Assert.True(Eventually(() => a.Sync.RoundsRun >= 1 && IsUpToDate(a.Sync.State)));

        a.Page("Garden plan");
        Assert.True(Eventually(() => a.Sync.RoundsRun >= 2 && FolderHolds("Garden plan", place, folder) && IsUpToDate(a.Sync.State)));
        var rounds = a.Sync.RoundsRun;

        // Long enough for the watcher to say what it saw of the write:
        // the folder stands as the round left it, and no round follows.
        Turn(Quiet);

        Assert.Equal(rounds, a.Sync.RoundsRun);
        a.Sync.StopWatching();
    });

    [Fact]
    public void StoppingWatchingStopsEverything() => Run(place =>
    {
        var (a0, _, folder) = place.TwoPCs();
        // No tick: no round can be under way when the watching stops.
        var a = Timed(a0, every: AnHour);
        a.Sync.Start();
        Assert.True(Eventually(() => a.Sync.RoundsRun >= 1 && IsUpToDate(a.Sync.State)));
        Wait(a.Sync.UntilNoRoundRuns());

        a.Sync.StopWatching();
        var rounds = a.Sync.RoundsRun;
        a.Page("Garden plan");
        File.WriteAllText(Path.Combine(folder, "notes.txt"), "a file another program put there");
        a.Sync.Ask();
        Turn(Quiet);

        Assert.Equal(rounds, a.Sync.RoundsRun);
    });

    // Quitting

    [Fact]
    public void QuittingSavesWhatWasJustTyped() => Run(place =>
    {
        var (a0, _, folder) = place.TwoPCs();
        var a = Timed(a0, AnHour, AnHour);
        a.Page("Garden plan");

        // What the app does as it quits, once the editors have handed over.
        Assert.True(Wait(a.Sync.LastRound()));

        Assert.True(FolderHolds("Garden plan", place, folder));
        Assert.False(a.Sync.IsWatching);
    });

    [Fact]
    public void QuittingDoesNotWaitLongerThanItsLimit() => Run(place =>
    {
        var (a0, b, folder) = place.TwoPCs();
        // The folder holds a page of B's that A has not taken in.
        var theirs = b.Page("Shopping list");
        var written = place.File("kitchen");
        b.Store.FolderWriteFile(written, b.Device);
        CoreApi.FolderPut(written, folder, b.Store.FolderCopyId(b.Device), null);

        var looked = new Box<bool>(false);
        var calls = new Box<(int Joins, int Puts)>((0, 0));
        var real = FolderCore.Real(a0.Store);
        var a = Timed(a0, core: real with
        {
            Look = (into, privateDir, seen, readAnyway) =>
            {
                // A folder on a service that does not answer.
                Thread.Sleep(3000);
                try { return real.Look(into, privateDir, seen, readAnyway); }
                finally { looked.Value = true; }
            },
            Join = (path, device) =>
            {
                calls.Change(count => (count.Joins + 1, count.Puts));
                return real.Join(path, device);
            },
            Put = (file, into, copyId, expect) =>
            {
                calls.Change(count => (count.Joins, count.Puts + 1));
                return real.Put(file, into, copyId, expect);
            },
        });
        var page = a.Page("Garden plan");
        var state = a.Sync.State;
        var began = Stopwatch.StartNew();

        var finished = Wait(a.Sync.LastRound(TimeSpan.FromMilliseconds(200)));

        Assert.False(finished);
        Assert.True(began.Elapsed < TimeSpan.FromSeconds(2), $"quitting waited {began.Elapsed.TotalSeconds:0.0} s");
        var rounds = a.Sync.RoundsRun;
        Assert.True(Eventually(() => looked.Value));
        // What is left of the round, once the folder answers, does nothing.
        Turn(0.5);
        Assert.Equal(state, a.Sync.State);
        Assert.Equal(rounds, a.Sync.RoundsRun);
        Assert.Equal((0, 0), calls.Value);
        Assert.Null(a.Model.Library.Note(theirs.Id));
        Assert.Equal("Garden plan", a.Store.GetNote(page.Id)?.Title);
    });

    // A folder that keeps failing

    [Fact]
    public void AFolderThatKeepsFailingDoesNotStartRoundAfterRound() => Run(place =>
    {
        var (a0, _, folder) = place.TwoPCs();
        var failing = new Box<bool>(true);
        var real = FolderCore.Real(a0.Store);
        // No tick, and no round after a change: only the watcher could start one.
        var a = Timed(a0, AnHour, AnHour, real with
        {
            Put = (file, into, copyId, expect) =>
            {
                if (!failing.Value) return real.Put(file, into, copyId, expect);
                // A full folder: the attempt stirs it, as the core's own
                // partial file does, and then fails.
                var partial = Path.Combine(into, $".heracles-test-{Guid.NewGuid()}.partial");
                File.WriteAllText(partial, "half a library");
                File.Delete(partial);
                throw new CoreException.Io("No space left on the folder's disk.");
            },
        });
        a.Sync.WatcherGathers = TimeSpan.FromMilliseconds(100);
        a.Sync.Start();
        Assert.True(Eventually(() => a.Sync.State is FolderState.Unreachable));

        Turn(Quiet);

        Assert.InRange(a.Sync.RoundsRun, 1, 3);
        // Nor does anything else that happens in the folder meanwhile:
        // while it cannot be reached, trying again is left to the minute's
        // tick and to the app or the PC coming back.
        var rounds = a.Sync.RoundsRun;
        File.WriteAllText(Path.Combine(folder, "notes.txt"), "a file another program put there");
        Turn(Quiet);
        Assert.Equal(rounds, a.Sync.RoundsRun);
        failing.Value = false;
        // The app is brought forward again.
        a.Sync.Ask();
        Assert.True(Eventually(() => IsUpToDate(a.Sync.State)));
        a.Sync.StopWatching();
    });

    // The watcher by itself

    [Fact]
    public void TheWatcherGathersWhatHappensTogetherIntoOneAsking() => Run(place =>
    {
        var folder = place.Folder("Watched");
        var asked = new Box<int>(0);
        using var watcher = new FolderWatcher(() => asked.Change(count => count + 1)) { Together = TimeSpan.FromMilliseconds(300) };
        watcher.Watch(folder);

        // Several things at once, one of them deep inside.
        File.WriteAllText(Path.Combine(folder, "library.heracles"), "a library");
        Directory.CreateDirectory(Path.Combine(folder, "images", "ab"));
        File.WriteAllText(Path.Combine(folder, "images", "ab", "abcdef"), "a picture");

        Assert.True(Until(() => asked.Value >= 1, 30));
        Turn(1);
        Assert.InRange(asked.Value, 1, 2);

        // Stopped, it says nothing more.
        watcher.Stop();
        var before = asked.Value;
        File.WriteAllText(Path.Combine(folder, "another.txt"), "after the watching stopped");
        Turn(1);
        Assert.Equal(before, asked.Value);
    });

    [Fact]
    public void AFolderThatIsNotThereIsWatchedOnceItIs() => Run(place =>
    {
        var folder = Path.Combine(place.Root, "Unplugged");
        var asked = new Box<int>(0);
        using var watcher = new FolderWatcher(() => asked.Change(count => count + 1)) { Together = TimeSpan.FromMilliseconds(100) };
        // Nothing to watch, and nothing thrown.
        watcher.Watch(folder);
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "one.txt"), "not seen: nothing watches yet");
        Turn(0.5);
        Assert.Equal(0, asked.Value);

        // Asked again, as a round asks when it is over, it is watched.
        watcher.Watch(folder);
        File.WriteAllText(Path.Combine(folder, "two.txt"), "seen");
        Assert.True(Until(() => asked.Value >= 1, 30));
    });
}
