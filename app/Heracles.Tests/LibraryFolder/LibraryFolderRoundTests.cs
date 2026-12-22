using Heracles.LibraryFolder;
using static Heracles.Tests.LibraryFolder.Folders;

namespace Heracles.Tests.LibraryFolder;

/// <summary>
/// The round: look, take in, write, carry, between two PCs on one
/// throwaway folder. The Mac's LibraryFolderRoundTests.swift, without its
/// tests of iCloud's hidden versions, which Windows has none of.
/// </summary>
public sealed class LibraryFolderRoundTests
{
    private const string UnreachableLine =
        "The folder can't be reached. Your notes are safe on this PC and will be saved to the folder when it is back.";

    private const string Garbage = "what a service leaves while it is still bringing a file down";

    // Day to day

    [Fact]
    public void APageTypedOnOnePCIsInTheFolderAndThenOnTheOther() => Run(place =>
    {
        var (a, b, folder) = place.TwoPCs();
        var page = a.Page("Garden plan", "Beans by the fence");

        Wait(a.Sync.Round());
        Assert.True(File.Exists(LibraryFile(folder)));

        Wait(b.Sync.Round());
        Assert.NotNull(b.Model.Library.Note(page.Id));
        Assert.True(IsUpToDate(a.Sync.State));
        Assert.True(IsUpToDate(b.Sync.State));
        Assert.Null(a.Sync.Attention);
        Assert.StartsWith("Up to date. Last saved to the folder at ", a.Sync.Line);
    });

    [Fact]
    public void ARoundWithNothingToDoWritesNothing() => Run(place =>
    {
        var (a, b, folder) = place.TwoPCs();
        a.Page("Garden plan");
        for (var turn = 0; turn < 2; turn++)
        {
            Wait(a.Sync.Round());
            Wait(b.Sync.Round());
        }
        var before = FileStanding.Of(LibraryFile(folder));

        for (var turn = 0; turn < 2; turn++)
        {
            Wait(a.Sync.Round());
            Wait(b.Sync.Round());
        }

        Assert.Equal(before, FileStanding.Of(LibraryFile(folder)));
    });

    [Fact]
    public void BothPCsChangingThingsEndTheSameAfterAFewRounds() => Run(place =>
    {
        var (a, b, _) = place.TwoPCs();
        a.Page("Garden plan");
        b.Page("Shopping list");

        Wait(a.Sync.Round());
        Wait(b.Sync.Round());
        Wait(a.Sync.Round());
        Wait(b.Sync.Round());

        var onA = a.Titles();
        Assert.Equal(onA, b.Titles());
        Assert.Contains("Garden plan", onA);
        Assert.Contains("Shopping list", onA);
    });

    [Fact]
    public void APictureArrivesAndIsCounted() => Run(place =>
    {
        var (a, b, folder) = place.TwoPCs();
        var picture = a.Store.StoreImage("what stands in for a picture of the bean rows"u8.ToArray(), "image/png");
        var content =
            """{"type":"doc","content":[{"type":"image","attrs":{"blockId":"i1","src":"SRC","alt":"The bean rows","title":null}}]}"""
                .Replace("SRC", picture.Url);
        a.Store.CreateNote(new NewNote(Kind: NoteKind.Page, Title: "Garden plan", Content: content));
        Wait(a.Sync.Round());
        Assert.Equal(0, b.Sync.Arrivals);
        // In the folder it is a file named by its bytes, in a folder named by two letters of that.
        Assert.True(File.Exists(Path.Combine(folder, "images", picture.Hash[..2], picture.Hash)));
        var heard = 0;
        using var listening = b.Model.WhenFilesArrive(() => heard++);

        Wait(b.Sync.Round());

        Assert.Equal(1, b.Sync.Arrivals);
        Assert.Equal(1, heard);
        Assert.True(b.Store.ImagePath(picture.Hash) is { } path && File.Exists(path));
        // Nothing new has come since: nobody is told twice.
        Wait(b.Sync.Round());
        Assert.Equal(1, heard);
    });

    // Typing at the moment of a join

    [Fact]
    public void AnOpenEditorHandsOverBeforeTheJoin() => Run(place =>
    {
        var (a, b, _) = place.TwoPCs();
        var page = a.Page("Garden plan", "Beans by the fence");
        Wait(a.Sync.Round());
        Wait(b.Sync.Round());
        a.Store.SaveDocument(page.Id, Paragraph("Beans by the shed"), null);
        Wait(a.Sync.Round());

        using var coordinator = b.Editor(page.Id);
        TestPC.Type(coordinator, " and peas");

        Wait(b.Sync.Round());

        var notes = b.Store.ListNotes();
        Assert.Contains(notes, note => note.Title == "Garden plan (from Study PC)");
        var texts = notes.Where(note => note.Title.StartsWith("Garden plan", StringComparison.Ordinal))
            .Select(note => b.Text(note.Id) ?? "").ToList();
        Assert.Contains(texts, text => text.Contains("Beans by the shed"));
        Assert.Contains(texts, text => text.Contains("and peas"));
    });

    [Fact]
    public void AnOpenEditorSavesItsTypingBeforeTheJoin() => Run(place =>
    {
        var (a, b0, _) = place.TwoPCs();
        var page = a.Page("Garden plan", "Beans by the fence");
        Wait(a.Sync.Round());
        // What the store holds of the page each time the round joins.
        var heldAtTheJoin = new Box<string?>(null);
        var store = b0.Store;
        var real = FolderCore.Real(store);
        var b = b0.With(real with
        {
            Join = (path, device) =>
            {
                heldAtTheJoin.Value = store.GetDocument(page.Id)?.Content;
                return real.Join(path, device);
            },
        });
        Wait(b.Sync.Round());
        a.Store.SaveDocument(page.Id, Paragraph("Beans by the shed"), null);
        Wait(a.Sync.Round());

        using var coordinator = b.Editor(page.Id);
        TestPC.Type(coordinator, " and peas");
        Assert.DoesNotContain("and peas", b.Text(page.Id) ?? "");
        heldAtTheJoin.Value = null;

        Wait(b.Sync.Round());

        Assert.Contains("and peas", heldAtTheJoin.Value ?? "");
    });

    // A folder that goes away, and files that are not what they say

    [Fact]
    public void AFolderThatIsGoneIsSaidSoAndCaughtUpWithLater() => Run(place =>
    {
        var (a, _, folder) = place.TwoPCs();
        Wait(a.Sync.Round());
        var away = Path.Combine(place.Root, "Library moved");
        Directory.Move(folder, away);

        var first = a.Clock.Value;
        Wait(a.Sync.Round());
        Assert.Equal(new FolderState.Unreachable(first), a.Sync.State);
        Assert.Equal(UnreachableLine, a.Sync.Attention);

        var page = a.Page("Written while away");
        a.Clock.Value = first.AddSeconds(60);
        Wait(a.Sync.Round());
        Assert.Equal(new FolderState.Unreachable(first), a.Sync.State);
        Assert.NotNull(a.Model.Library.Note(page.Id));
        // The folder that went away is never made again by a round.
        Assert.False(Directory.Exists(folder));

        Directory.Move(away, folder);
        Wait(a.Sync.Round());
        Assert.True(IsUpToDate(a.Sync.State));
        Assert.Contains("Written while away", place.Titles(LibraryFile(folder)));
    });

    [Fact]
    public void ANewerFileStopsTheSharingAndChangesNothing() => Run(place =>
    {
        var (a, _, folder) = place.TwoPCs();
        var page = a.Page("Garden plan");
        Wait(a.Sync.Round());
        var file = LibraryFile(folder);
        MakeNewer(file);
        var bytes = File.ReadAllBytes(file);
        // Something this PC would otherwise write.
        a.Page("Shopping list");

        Wait(a.Sync.Round());
        Wait(a.Sync.Round());

        Assert.Equal(new FolderState.Newer(), a.Sync.State);
        Assert.Equal(bytes, File.ReadAllBytes(file));
        Assert.NotNull(a.Model.Library.Note(page.Id));
        Assert.Contains("newer version of Heracles", a.Sync.Attention);
    });

    [Fact]
    public void AnUnreadableFileFoundBeforeSleepGetsItsTenMinutesAfterWaking() => Run(place =>
    {
        var (a, _, folder) = place.TwoPCs();
        var file = LibraryFile(folder);
        File.WriteAllText(file, Garbage);
        Wait(a.Sync.Round());

        // The PC slept for an hour, and woke.
        a.Clock.Value = TestPlace.Start.AddMinutes(60);
        a.Sync.Woke();
        Wait(a.Sync.Round());

        Assert.Equal(Garbage, File.ReadAllText(file));
        Assert.DoesNotContain(Directory.GetFiles(folder), name => Path.GetFileName(name).StartsWith("library (unreadable", StringComparison.Ordinal));
        a.Clock.Value = TestPlace.Start.AddMinutes(71);
        Wait(a.Sync.Round());
        Assert.Equal(new FolderState.Unreadable(), a.Sync.State);
    });

    [Fact]
    public void AnUnreadableFileIsSetAsideOnlyAfterTenMinutes() => Run(place =>
    {
        var (a, _, folder) = place.TwoPCs();
        var file = LibraryFile(folder);
        File.WriteAllText(file, Garbage);
        List<string> SetAside() => Directory.GetFiles(folder).Select(path => Path.GetFileName(path))
            .Where(name => name.StartsWith("library (unreadable", StringComparison.Ordinal)).ToList();

        Wait(a.Sync.Round());
        Assert.Empty(SetAside());
        Assert.Equal(Garbage, File.ReadAllText(file));
        // While it waits, the state stays what it was.
        Assert.Equal(new FolderState.Off(), a.Sync.State);

        a.Clock.Value = TestPlace.Start.AddMinutes(9);
        Wait(a.Sync.Round());
        Assert.Empty(SetAside());
        Assert.Equal(Garbage, File.ReadAllText(file));

        a.Clock.Value = TestPlace.Start.AddMinutes(11);
        Wait(a.Sync.Round());
        var name = $"library (unreadable {a.Clock.Value.ToLocalTime():yyyy-MM-dd}).heracles";
        Assert.Equal([name], SetAside());
        Assert.Equal(Garbage, File.ReadAllText(Path.Combine(folder, name)));
        Assert.Equal(LibraryFileState.Good, place.Inspect(file).State);
        Assert.Equal(new FolderState.Unreadable(), a.Sync.State);
        Assert.Contains("It has been set aside", a.Sync.Attention);
    });

    [Fact]
    public void ALibraryOfAnotherIdIsNotJoinedAndNotWrittenOver() => Run(place =>
    {
        var (a, _, folder) = place.TwoPCs();
        a.Page("Garden plan");
        var other = place.AnotherLibrary("Loft plans");
        var file = LibraryFile(folder);
        File.Copy(other.File, file);
        var bytes = File.ReadAllBytes(file);
        var notes = a.Store.ListNotes();

        Wait(a.Sync.Round());
        Wait(a.Sync.Round());

        var found = Assert.IsType<FolderState.Different>(a.Sync.State);
        Assert.Equal(other.Id, found.File.LibraryId);
        Assert.Equal(bytes, File.ReadAllBytes(file));
        Assert.Equal(notes, a.Store.ListNotes());
        Assert.True(a.Sync.IsAsking);
        Assert.Equal("This folder already holds a Heracles library.", a.Sync.Attention);
    });

    [Fact]
    public void AJoinThatFailsWritesNothing() => Run(place =>
    {
        var (a, b0, folder) = place.TwoPCs();
        Wait(a.Sync.Round());
        var b = b0.With(FolderCore.Real(b0.Store) with
        {
            Join = (_, _) => throw new CoreException.Join("FOREIGN KEY constraint failed"),
        });
        b.Page("Shopping list");
        var file = LibraryFile(folder);
        var bytes = File.ReadAllBytes(file);

        Wait(b.Sync.Round());
        Wait(b.Sync.Round());

        Assert.Equal(new FolderState.NotJoined("FOREIGN KEY constraint failed"), b.Sync.State);
        Assert.Equal(bytes, File.ReadAllBytes(file));
        Assert.Equal("The folder's library couldn't be taken in. Nothing was changed on this PC or in the folder.", b.Sync.Attention);
    });

    // Conflict copies the service makes

    [Fact]
    public void AConflictCopyIsJoinedAndGoesToTheRecycleBin() => Run(place =>
    {
        var (a, b, folder) = place.TwoPCs();
        Wait(a.Sync.Round());
        var page = b.Page("Shopping list");
        var made = place.File("kitchen");
        b.Store.FolderWriteFile(made, b.Device);
        // As OneDrive names the copy it keeps when two PCs wrote at once.
        var conflict = Path.Combine(folder, "library-Kitchen PC.heracles");
        File.Copy(made, conflict);
        var other = place.AnotherLibrary("Loft plans");
        var otherCopy = Path.Combine(folder, "library-Loft PC.heracles");
        File.Copy(other.File, otherCopy);

        Wait(a.Sync.Round());

        Assert.NotNull(a.Model.Library.Note(page.Id));
        Assert.Equal(["library-Kitchen PC.heracles"], a.Trashed.Value.Select(path => Path.GetFileName(path)));
        Assert.True(File.Exists(otherCopy));
        Assert.DoesNotContain("Loft plans", a.Titles());
        Assert.Contains("Shopping list", place.Titles(LibraryFile(folder)));
    });

    [Fact]
    public void AConflictCopyThatCannotBeLetGoOfIsLeftAndTheRoundGoesOn() => Run(place =>
    {
        // A folder on a disk with no Recycle Bin: the copy stays where it is.
        var (a0, b, folder) = place.TwoPCs();
        var store = a0.Store;
        var refusing = new FolderOutside(() => a0.Clock.Value, _ => throw new IOException("There is no Recycle Bin on that disk."));
        var sync = place.Keep(new LibraryFolderSync(a0.Model, () => a0.Device, folder, outside: refusing));
        Wait(sync.Round());
        var page = b.Page("Shopping list");
        var made = place.File("kitchen");
        b.Store.FolderWriteFile(made, b.Device);
        var conflict = Path.Combine(folder, "library-Kitchen PC.heracles");
        File.Copy(made, conflict);

        Wait(sync.Round());

        Assert.NotNull(store.GetNote(page.Id));
        Assert.True(File.Exists(conflict), "the copy is left where it is");
        Assert.True(IsUpToDate(sync.State));
        Assert.Contains("Shopping list", place.Titles(LibraryFile(folder)));
        // Joined again the next round, it changes nothing, and the file is not written again.
        var before = FileStanding.Of(LibraryFile(folder));
        Wait(sync.Round());
        Assert.Equal(before, FileStanding.Of(LibraryFile(folder)));
    });

    // The write step

    [Fact]
    public void AChangeTheStampFindsNothingForDoesNotRewriteTheFile() => Run(place =>
    {
        var (a, _, folder) = place.TwoPCs();
        Wait(a.Sync.Round());
        Wait(a.Sync.Round());
        var number = FolderFiles.FileNumber(LibraryFile(folder));
        var bytes = File.ReadAllBytes(LibraryFile(folder));
        // The feed's word of a change that stores nothing that travels, as
        // a refresh of the GitHub board is.
        a.Sync.Changes.OnChanges([]);
        Assert.True(a.Sync.Changes.Any);

        Wait(a.Sync.Round());

        Assert.True(IsUpToDate(a.Sync.State));
        Assert.Equal(number, FolderFiles.FileNumber(LibraryFile(folder)));
        Assert.Equal(bytes, File.ReadAllBytes(LibraryFile(folder)));
    });

    [Fact]
    public void TheWriteStepTurnsBackWhenTheFileChangedUnderIt() => Run(place =>
    {
        var (a0, b, folder) = place.TwoPCs();
        a0.Page("Garden plan");
        var shopping = b.Page("Shopping list");
        var once = new Box<bool>(false);
        var kitchen = b.Store;
        var kitchenDevice = b.Device;
        var kitchenCopy = b.Store.FolderCopyId(b.Device);
        var kitchenFile = place.File("kitchen");
        var real = FolderCore.Real(a0.Store);
        var a = a0.With(real with
        {
            Put = (file, into, copyId, expect) =>
            {
                if (!once.Value)
                {
                    once.Value = true;
                    // B replaces the folder's file just before A's goes in.
                    kitchen.FolderWriteFile(kitchenFile, kitchenDevice);
                    CoreApi.FolderPut(kitchenFile, into, kitchenCopy, expect);
                }
                return real.Put(file, into, copyId, expect);
            },
        });

        Wait(a.Sync.Round());

        Assert.True(IsUpToDate(a.Sync.State));
        Assert.NotNull(a.Model.Library.Note(shopping.Id));
        var titles = place.Titles(LibraryFile(folder));
        Assert.Contains("Garden plan", titles);
        Assert.Contains("Shopping list", titles);
    });

    [Fact]
    public void ARoundAskedForDuringARoundRunsOnceAfter() => Run(place =>
    {
        var (a0, _, _) = place.TwoPCs();
        a0.Page("Garden plan");
        var writes = new Box<int>(0);
        // Looks begun, looks under way, and the most ever under way at once.
        var looks = new Box<(int Begun, int Now, int Most)>((0, 0, 0));
        var real = FolderCore.Real(a0.Store);
        var a = a0.With(real with
        {
            WriteFile = (path, device) =>
            {
                writes.Change(count => count + 1);
                return real.WriteFile(path, device);
            },
            Look = (folder, privateDir, seen, readAnyway) =>
            {
                looks.Change(count => (count.Begun + 1, count.Now + 1, Math.Max(count.Most, count.Now + 1)));
                try
                {
                    // Long enough for a second look, if one could start, to overlap.
                    Thread.Sleep(50);
                    return real.Look(folder, privateDir, seen, readAnyway);
                }
                finally
                {
                    looks.Change(count => (count.Begun, count.Now - 1, count.Most));
                }
            },
        });

        var rounds = Enumerable.Range(0, 3).Select(_ => a.Sync.Round()).ToArray();
        Wait(Task.WhenAll(rounds));

        Assert.InRange(writes.Value, 1, 2);
        Assert.Equal(2, looks.Value.Begun);
        Assert.Equal(1, looks.Value.Most);
        Assert.Equal(2, a.Sync.RoundsRun);
    });

    [Fact]
    public void AWriteLeftToTheNextRoundLeavesTheStateAsItWas() => Run(place =>
    {
        var (a0, _, _) = place.TwoPCs();
        var real = FolderCore.Real(a0.Store);
        var refusing = new Box<bool>(false);
        var puts = new Box<int>(0);
        var a = a0.With(real with
        {
            Put = (file, folder, copyId, expect) =>
            {
                puts.Change(count => count + 1);
                // As if the folder's file changed under every write.
                return refusing.Value ? null : real.Put(file, folder, copyId, expect);
            },
        });
        Wait(a.Sync.Round());
        var first = a.Clock.Value;
        Assert.Equal(new FolderState.UpToDate(first), a.Sync.State);

        a.Page("Garden plan");
        refusing.Value = true;
        puts.Value = 0;
        a.Clock.Value = first.AddSeconds(60);
        Wait(a.Sync.Round());

        Assert.Equal(new FolderState.UpToDate(first), a.Sync.State);
        // It turned back three times, and left the writing to the next round.
        Assert.Equal(LibraryFolderSync.TurnsBack + 1, puts.Value);
        Assert.True(a.Sync.OwesTheFolder);
    });

    [Fact]
    public void AFolderThatFailsUnderTheWriteKeepsTheFirstTime() => Run(place =>
    {
        var (a0, _, _) = place.TwoPCs();
        var a = a0.With(FolderCore.Real(a0.Store) with
        {
            Put = (_, _, _, _) => throw new CoreException.Io("The disk is full."),
        });
        a.Page("Garden plan");
        var first = a.Clock.Value;

        Wait(a.Sync.Round());
        Assert.Equal(new FolderState.Unreachable(first), a.Sync.State);
        a.Page("Shopping list");
        a.Clock.Value = first.AddSeconds(60);
        Wait(a.Sync.Round());

        Assert.Equal(new FolderState.Unreachable(first), a.Sync.State);
    });

    [Fact]
    public void ALibraryFileWithNoIdIsJoined() => Run(place =>
    {
        var (a0, b, folder) = place.TwoPCs();
        Wait(a0.Sync.Round());
        // The folder's file as a look finds it, but with no id of its own:
        // one written before files had ids cannot be told from one this PC
        // has not seen, however often it is looked at.
        var real = FolderCore.Real(a0.Store);
        var joins = new Box<int>(0);
        var a = a0.With(real with
        {
            Look = (into, privateDir, seen, readAnyway) =>
            {
                var look = real.Look(into, privateDir, seen, readAnyway);
                return look.File is { } file ? look with { File = file with { FileId = null } } : look;
            },
            Join = (path, device) =>
            {
                joins.Change(count => count + 1);
                return real.Join(path, device);
            },
        });
        var page = b.Page("Shopping list");
        Wait(b.Sync.Round());

        Wait(a.Sync.Round());

        Assert.NotNull(a.Model.Library.Note(page.Id));
        Assert.Equal(1, joins.Value);
    });

    [Fact]
    public void AChangeTheFeedDidNotCountStillReachesTheFolder() => Run(place =>
    {
        var (a, _, folder) = place.TwoPCs();
        Wait(a.Sync.Round());
        // Made while the round's own changes are being ignored, as a write
        // from another thread can be.
        a.Sync.Changes.Ignoring(() => a.Page("Garden plan"));
        Assert.False(a.Sync.Changes.Any);

        Wait(a.Sync.Round());

        Assert.Contains("Garden plan", place.Titles(LibraryFile(folder)));
    });

    [Fact]
    public void WithNoFolderARoundDoesNothing() => Run(place =>
    {
        var pc = place.PC(new Device("pc-a", "Study PC"), null);
        var calls = new Box<int>(0);
        var real = FolderCore.Real(pc.Store);
        T Counted<T>(Func<T> call)
        {
            calls.Change(count => count + 1);
            return call();
        }
        var quiet = pc.With(new FolderCore(
            (folder, privateDir, seen, readAnyway) => Counted(() => real.Look(folder, privateDir, seen, readAnyway)),
            (path, device) => Counted(() => real.Join(path, device)),
            (path, device) => Counted(() => real.WriteFile(path, device)),
            (file, folder, copyId, expect) => Counted(() => real.Put(file, folder, copyId, expect)),
            folder => Counted(() => real.Carry(folder))));

        Wait(quiet.Sync.Round());

        Assert.Equal(new FolderState.Off(), quiet.Sync.State);
        Assert.Null(quiet.Sync.Attention);
        Assert.Equal("The library is kept on this PC only.", quiet.Sync.Line);
        Assert.Equal(0, calls.Value);
    });

    // How the folder stands

    [Fact]
    public void TheFoldersStandingChangesWhenSomethingInItDoes() => Run(place =>
    {
        var (a, _, folder) = place.TwoPCs();
        a.Page("Garden plan");
        Wait(a.Sync.Round());
        var stood = FolderStanding.Of(folder);
        Assert.True(stood == FolderStanding.Of(folder), "looked at twice, it stands the same");

        // A file put among the pictures, as a service brings one.
        var shelf = Directory.CreateDirectory(Path.Combine(folder, "images", "ab")).FullName;
        var withAShelf = FolderStanding.Of(folder);
        Assert.True(stood != withAShelf);
        // A moment later, as it is when a service brings one: Windows dates
        // a folder by a clock that moves in steps of a few thousandths of a
        // second, and two things done within one step have one date.
        Thread.Sleep(50);
        File.WriteAllText(Path.Combine(shelf, "abcdef"), "a picture");
        Assert.True(withAShelf != FolderStanding.Of(folder), "a file put in a folder of pictures changes how it stands");

        // The library file replaced by another of the same bytes.
        var after = FolderStanding.Of(folder);
        var copy = Path.Combine(place.Root, "copy.heracles");
        File.Copy(LibraryFile(folder), copy);
        File.SetLastWriteTimeUtc(copy, File.GetLastWriteTimeUtc(LibraryFile(folder)));
        File.Move(copy, LibraryFile(folder), overwrite: true);
        Assert.True(after != FolderStanding.Of(folder), "another file under the same name, of the same size and date");

        // A folder that is not there stands as nothing, and throws nothing.
        Assert.True(FolderStanding.Of(Path.Combine(place.Root, "nowhere")) == FolderStanding.Of(Path.Combine(place.Root, "nowhere else")));
    });
}
