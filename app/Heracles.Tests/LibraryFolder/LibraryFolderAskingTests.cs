using System.Diagnostics;
using System.Globalization;
using Heracles.LibraryFolder;
using static Heracles.Tests.LibraryFolder.Folders;

namespace Heracles.Tests.LibraryFolder;

/// <summary>
/// Choosing a folder, the question asked when it holds another library,
/// its answers, stopping, and what is said. The Mac's
/// LibraryFolderAskingTests.swift.
/// </summary>
public sealed class LibraryFolderAskingTests
{
    private static readonly TimeSpan AnHour = TimeSpan.FromHours(1);

    /// <summary>Where a PC of a test keeps its choice: a file of the test's own.</summary>
    private sealed class OwnSetting(TestPlace place)
    {
        public LibraryFolderSetting Setting { get; } =
            new(Path.Combine(place.Root, $"setting-{Guid.NewGuid()}", LibraryFolderSetting.FileName));

        /// <summary>The path kept as the chosen folder, or null when none is.</summary>
        public string? ChosenPath => Setting.Folder;
    }

    /// <summary>
    /// The same PC, choosing with a setting of the test's own, its core's
    /// calls made through <paramref name="core"/>, and rounds that start by
    /// themselves after these delays. The folder is not watched.
    /// </summary>
    private static TestPC Choosing(
        TestPC pc, OwnSetting setting, FolderCore? core = null, TimeSpan? afterAChange = null, TimeSpan? every = null)
    {
        var device = pc.Device;
        var sync = pc.Place.Keep(new LibraryFolderSync(
            pc.Model, () => device, null, setting.Setting, pc.Outside, core, afterAChange ?? AnHour, every ?? AnHour));
        sync.WatchesFolder = false;
        pc.Model.LibraryFolder = sync;
        return pc with { Sync = sync };
    }

    /// <summary>
    /// A PC that has chosen no folder yet, whose choice is kept in a file
    /// of the test's own. Its rounds are started by the test alone: the
    /// timers are an hour long and the folder is not watched.
    /// </summary>
    private static TestPC ChoosingPC(TestPlace place, string hardware, string name, OwnSetting setting) =>
        Choosing(place.PC(new Device(hardware, name), null), setting);

    /// <summary>
    /// A PC in a trial run: the folder it uses is the one the environment
    /// names, as the policy reads it, and it keeps no choice anywhere.
    /// </summary>
    private static TestPC TrialPC(TestPlace place, string hardware, string name, string given, Func<Store, FolderCore>? core = null)
    {
        var pc = place.PC(new Device(hardware, name), null);
        string? Environment(string variable) => variable switch
        {
            "HERACLES_DATA_DIR" => place.Root,
            "HERACLES_LIBRARY_FOLDER" => given,
            _ => null,
        };
        var folder = LibraryFolderPolicy.Folder(Environment, Path.Combine(place.Root, "Chosen before"));
        var device = pc.Device;
        var sync = place.Keep(new LibraryFolderSync(
            pc.Model, () => device, folder, null, pc.Outside, core?.Invoke(pc.Store), AnHour, AnHour, trial: true));
        sync.WatchesFolder = false;
        pc.Model.LibraryFolder = sync;
        return pc with { Sync = sync };
    }

    /// <summary>
    /// A core whose look of the folder waits, off the views' thread, until
    /// it is let go. <paramref name="entered"/> is true once a look has begun.
    /// </summary>
    private static FolderCore SlowLook(Store store, Box<bool> entered, Box<bool> letGo)
    {
        var real = FolderCore.Real(store);
        return real with
        {
            Look = (folder, privateDir, seen, readAnyway) =>
            {
                entered.Value = true;
                var waited = Stopwatch.StartNew();
                while (!letGo.Value && waited.Elapsed < TimeSpan.FromSeconds(60)) Thread.Sleep(10);
                return real.Look(folder, privateDir, seen, readAnyway);
            },
        };
    }

    /// <summary>
    /// The titles in a database file that "Use That Library" set aside, as
    /// the core reads them when it is opened as a library of its own.
    /// </summary>
    private static List<string> TitlesInSetAside(string file, TestPlace place)
    {
        var dataDir = place.Folder($"data-set-aside-{Guid.NewGuid()}");
        File.Copy(file, Path.Combine(dataDir, "heracles.db"));
        var store = place.Keep(new Store(dataDir));
        return store.ListNotes().Select(note => note.Title).Order(StringComparer.Ordinal).ToList();
    }

    private static List<string> Backups(TestPC pc)
    {
        var backups = Path.Combine(Path.GetDirectoryName(pc.Model.PrivateFolder!)!, "backups");
        return Directory.Exists(backups) ? Directory.GetFileSystemEntries(backups).Select(path => Path.GetFileName(path)).ToList() : [];
    }

    /// <summary>
    /// A library file of this PC's own library as another PC that took its
    /// id came to hold it: with a page this PC never saw.
    /// </summary>
    private static string StrayOf(TestPlace place, TestPC pc, string pageTitle)
    {
        pc.Store.FolderBegin(pc.Device);
        var mine = place.File("kitchen");
        pc.Store.FolderWriteFile(mine, pc.Device);
        var loft = place.Library("loft");
        var loftDevice = new Device("pc-c", "Loft PC");
        loft.FolderAddTo(mine, loftDevice);
        loft.CreateNote(new NewNote(Kind: NoteKind.Page, Title: pageTitle));
        var strayFile = place.File("stray");
        loft.FolderWriteFile(strayFile, loftDevice);
        return strayFile;
    }

    // Choosing

    [Fact]
    public void ChoosingAnEmptyFolderPutsTheLibraryInIt() => Run(place =>
    {
        var setting = new OwnSetting(place);
        var a = ChoosingPC(place, "pc-a", "Study PC", setting);
        a.Page("Garden plan");
        var folder = place.Folder("Shared");

        var choice = Wait(a.Sync.Choose(folder));

        Assert.Equal(new FolderChoice.Write(folder), choice);
        Assert.Contains("Garden plan", place.Titles(LibraryFile(folder)));
        Assert.Equal(folder, setting.ChosenPath);
        Assert.Null(a.Sync.MadeInside);
        Assert.True(IsUpToDate(a.Sync.State));
        Assert.True(a.Sync.IsWatching);
        Assert.False(a.Sync.IsBusy);
    });

    [Fact]
    public void ChoosingAFolderOfOtherThingsMakesAHeraclesFolder() => Run(place =>
    {
        var setting = new OwnSetting(place);
        var a = ChoosingPC(place, "pc-a", "Study PC", setting);
        a.Page("Garden plan");
        var folder = place.Folder("Documents");
        var notes = Path.Combine(folder, "notes.txt");
        File.WriteAllText(notes, "a list of seeds");
        var inner = Path.Combine(folder, "Heracles");

        var choice = Wait(a.Sync.Choose(folder));

        Assert.Equal(new FolderChoice.Write(inner), choice);
        Assert.Equal(inner, a.Sync.MadeInside);
        Assert.Equal("a list of seeds", File.ReadAllText(notes));
        Assert.False(File.Exists(LibraryFile(folder)));
        Assert.Contains("Garden plan", place.Titles(LibraryFile(inner)));
        Assert.Equal(inner, setting.ChosenPath);
    });

    [Fact]
    public void ASecondPCNeverUsedSimplyTakesTheLibrary() => Run(place =>
    {
        var settingB = new OwnSetting(place);
        var a = ChoosingPC(place, "pc-a", "Study PC", new OwnSetting(place));
        var b = ChoosingPC(place, "pc-b", "Kitchen PC", settingB);
        a.Page("Garden plan");
        var folder = place.Folder("Shared");
        Wait(a.Sync.Choose(folder));

        var choice = Wait(b.Sync.Choose(folder));

        Assert.Equal(new FolderChoice.TakeTheirs(folder), choice);
        Assert.Null(b.Sync.Pending);
        Assert.Contains("Garden plan", b.Titles());
        Assert.Equal(folder, settingB.ChosenPath);
        // Nothing of the person's was set aside, so the window says nothing of it.
        Assert.Null(b.Sync.SetAside);
        Assert.Contains(Backups(b), name => name.StartsWith("set-aside-", StringComparison.Ordinal));
    });

    [Fact]
    public void ASecondPCWithNotesIsAsked() => Run(place =>
    {
        var settingB = new OwnSetting(place);
        var a = ChoosingPC(place, "pc-a", "Study PC", new OwnSetting(place));
        var b = ChoosingPC(place, "pc-b", "Kitchen PC", settingB);
        a.Page("Garden plan");
        b.Page("Shopping list");
        var folder = place.Folder("Shared");
        Wait(a.Sync.Choose(folder));
        var bytes = File.ReadAllBytes(LibraryFile(folder));

        var choice = Wait(b.Sync.Choose(folder));

        Assert.Equal(new FolderChoice.Ask(folder), choice);
        Assert.NotNull(b.Sync.Pending);
        Assert.True(b.Sync.IsAsking);
        Assert.Equal(bytes, File.ReadAllBytes(LibraryFile(folder)));
        Assert.Null(settingB.ChosenPath);
        Assert.DoesNotContain("Garden plan", b.Titles());

        Wait(b.Sync.Answer(FolderAnswer.AddMine));

        Assert.Null(b.Sync.Pending);
        var onB = b.Titles();
        Assert.Contains("Garden plan", onB);
        Assert.Contains("Shopping list", onB);
        Assert.Equal(folder, settingB.ChosenPath);
        Wait(a.Sync.Round());
        Assert.Contains("Shopping list", a.Titles());
    });

    [Fact]
    public void UsingThatLibrarySetsThisPCsNotesAsideAndSaysWhere() => Run(place =>
    {
        var settingB = new OwnSetting(place);
        var a = ChoosingPC(place, "pc-a", "Study PC", new OwnSetting(place));
        var b = ChoosingPC(place, "pc-b", "Kitchen PC", settingB);
        a.Page("Garden plan");
        b.Page("Shopping list");
        var folder = place.Folder("Shared");
        Wait(a.Sync.Choose(folder));
        Assert.Equal(new FolderChoice.Ask(folder), Wait(b.Sync.Choose(folder)));

        Wait(b.Sync.Answer(FolderAnswer.UseThat));

        var setAside = b.Sync.SetAside;
        Assert.NotNull(setAside);
        Assert.True(File.Exists(setAside));
        var onB = b.Titles();
        Assert.Contains("Garden plan", onB);
        Assert.DoesNotContain("Shopping list", onB);
        Assert.Equal(folder, settingB.ChosenPath);
        // What was set aside is this PC's library, as the core reads it.
        Assert.Contains("Shopping list", TitlesInSetAside(setAside, place));
    });

    // Text typed into the first notebook

    [Fact]
    public void APCWhoseOnlyNotebookHasTextInItIsAsked() => Run(place =>
    {
        var settingB = new OwnSetting(place);
        var a = ChoosingPC(place, "pc-a", "Study PC", new OwnSetting(place));
        var b = ChoosingPC(place, "pc-b", "Kitchen PC", settingB);
        a.Page("Garden plan");
        var folder = place.Folder("Shared");
        Wait(a.Sync.Choose(folder));
        var bytes = File.ReadAllBytes(LibraryFile(folder));
        // B's first notebook, and nothing else, holds what was typed there.
        var notebook = TypeIntoTheFirstNotebook(b.Model, "Call the plumber on Tuesday");
        Assert.False(b.Store.FolderNeverUsed());

        var choice = Wait(b.Sync.Choose(folder));

        Assert.Equal(new FolderChoice.Ask(folder), choice);
        Assert.NotNull(b.Sync.Pending);
        Assert.Null(settingB.ChosenPath);
        Assert.Equal(bytes, File.ReadAllBytes(LibraryFile(folder)));
        Assert.Contains("Call the plumber on Tuesday", b.Text(notebook));
        Assert.DoesNotContain("Garden plan", b.Titles());
    });

    [Fact]
    public void AddingKeepsTheTextTypedIntoTheFirstNotebook() => Run(place =>
    {
        var settingB = new OwnSetting(place);
        var a = ChoosingPC(place, "pc-a", "Study PC", new OwnSetting(place));
        var b = ChoosingPC(place, "pc-b", "Kitchen PC", settingB);
        a.Page("Garden plan");
        var folder = place.Folder("Shared");
        Wait(a.Sync.Choose(folder));
        var notebook = TypeIntoTheFirstNotebook(b.Model, "Call the plumber on Tuesday");
        Assert.Equal(new FolderChoice.Ask(folder), Wait(b.Sync.Choose(folder)));

        var answered = Wait(b.Sync.Answer(FolderAnswer.AddMine));

        Assert.Equal(new FolderAnswered.Done(), answered);
        Assert.Null(b.Sync.Pending);
        Assert.Null(b.Sync.SetAside);
        Assert.Contains("Call the plumber on Tuesday", b.Text(notebook));
        Assert.Contains("Garden plan", b.Titles());
        Assert.Equal(folder, settingB.ChosenPath);
        Wait(a.Sync.Round());
        Assert.Contains("Call the plumber on Tuesday", a.Text(notebook));
        Assert.Contains("Garden plan", a.Titles());
    });

    [Fact]
    public void AnAnswerToAddIsNeverCarriedOutAsAReplacement() => Run(place =>
    {
        var settingB = new OwnSetting(place);
        var a = ChoosingPC(place, "pc-a", "Study PC", new OwnSetting(place));
        var b = ChoosingPC(place, "pc-b", "Kitchen PC", settingB);
        a.Page("Garden plan");
        var folder = place.Folder("Shared");
        Wait(a.Sync.Choose(folder));
        // The question waits, though by now the table would have B, never
        // used, simply take the folder's library.
        b.Sync.Pending = new LibraryFolderSync.PendingChoice(folder, null);
        Assert.True(b.Store.FolderNeverUsed());

        var answered = Wait(b.Sync.Answer(FolderAnswer.AddMine));

        Assert.Equal(new FolderAnswered.Done(), answered);
        Assert.Null(b.Sync.Pending);
        Assert.Null(b.Sync.SetAside);
        Assert.Contains("Garden plan", b.Titles());
        Assert.Equal(folder, settingB.ChosenPath);
        // "Use That Library" sets this PC's library aside before it replaces it; adding sets nothing aside.
        Assert.DoesNotContain(Backups(b), name => name.StartsWith("set-aside-", StringComparison.Ordinal));
    });

    [Fact]
    public void CancellingLeavesEverythingAsItWas() => Run(place =>
    {
        var settingB = new OwnSetting(place);
        var a = ChoosingPC(place, "pc-a", "Study PC", new OwnSetting(place));
        var b = ChoosingPC(place, "pc-b", "Kitchen PC", settingB);
        a.Page("Garden plan");
        b.Page("Shopping list");
        var folder = place.Folder("Shared");
        Wait(a.Sync.Choose(folder));
        var bytes = File.ReadAllBytes(LibraryFile(folder));
        var titles = b.Titles();
        Assert.Equal(new FolderChoice.Ask(folder), Wait(b.Sync.Choose(folder)));

        Wait(b.Sync.Answer(FolderAnswer.Cancel));

        Assert.Null(b.Sync.Pending);
        Assert.Null(b.Sync.Folder);
        Assert.Equal(new FolderState.Off(), b.Sync.State);
        Assert.Null(settingB.ChosenPath);
        Assert.Equal(titles, b.Titles());
        Assert.Equal(bytes, File.ReadAllBytes(LibraryFile(folder)));
    });

    [Fact]
    public void TwoPCsPointedAtAnEmptyFolderBeforeEitherSawTheOther() => Run(place =>
    {
        var a = ChoosingPC(place, "pc-a", "Study PC", new OwnSetting(place));
        var b = ChoosingPC(place, "pc-b", "Kitchen PC", new OwnSetting(place));
        a.Page("Garden plan");
        b.Page("Shopping list");
        var folder = place.Folder("Shared");
        Wait(a.Sync.Choose(folder));

        // B wrote its own library to the folder before it saw A's, and the
        // service kept B's file.
        b.Store.FolderBegin(b.Device);
        var written = place.File("kitchen");
        b.Store.FolderWriteFile(written, b.Device);
        File.Move(written, LibraryFile(folder), overwrite: true);
        var bytes = File.ReadAllBytes(LibraryFile(folder));

        Wait(a.Sync.Round());

        Assert.IsType<FolderState.Different>(a.Sync.State);
        Assert.NotNull(a.Sync.Attention);
        Assert.Equal(bytes, File.ReadAllBytes(LibraryFile(folder)));

        Wait(a.Sync.Answer(FolderAnswer.AddMine));
        Assert.Equal(new FolderChoice.Join(folder), Wait(b.Sync.Choose(folder)));
        Wait(a.Sync.Round());

        var onA = a.Titles();
        var onB = b.Titles();
        Assert.Contains("Garden plan", onA);
        Assert.Contains("Shopping list", onA);
        Assert.Contains("Garden plan", onB);
        Assert.Contains("Shopping list", onB);
        Assert.NotNull(a.Store.FolderLibraryId());
        Assert.Equal(a.Store.FolderLibraryId(), b.Store.FolderLibraryId());
    });

    [Fact]
    public void ALibraryNeverUsedInTheFolderIsWrittenOverWithoutAsking() => Run(place =>
    {
        var settingA = new OwnSetting(place);
        var a = ChoosingPC(place, "pc-a", "Study PC", settingA);
        var b = ChoosingPC(place, "pc-b", "Kitchen PC", new OwnSetting(place));
        var folder = place.Folder("Shared");
        // A PC never used put its library in the folder first.
        Wait(b.Sync.Choose(folder));
        Assert.True(place.Inspect(LibraryFile(folder)).NeverUsed);
        a.Page("Garden plan");

        var choice = Wait(a.Sync.Choose(folder));

        Assert.Equal(new FolderChoice.WriteOver(folder), choice);
        Assert.Null(a.Sync.Pending);
        Assert.Equal(a.Store.FolderLibraryId(), place.Inspect(LibraryFile(folder)).LibraryId);
        Assert.Contains("Garden plan", place.Titles(LibraryFile(folder)));
        Assert.Equal(folder, settingA.ChosenPath);
    });

    [Fact]
    public void AStrayOfThisPCsFormerLibraryIsJoinedAndRecycledByTheAnswer() => Run(place =>
    {
        var a = ChoosingPC(place, "pc-a", "Study PC", new OwnSetting(place));
        var b = ChoosingPC(place, "pc-b", "Kitchen PC", new OwnSetting(place));
        a.Page("Garden plan");
        b.Page("Shopping list");
        var folder = place.Folder("Shared");
        Wait(a.Sync.Choose(folder));

        // A copy of B's library, which once shared a folder with it, holds a
        // page B never saw. A service left its file in this folder.
        var stray = Path.Combine(folder, "library (Kitchen PC).heracles");
        File.Copy(StrayOf(place, b, "Packing list"), stray);

        Assert.Equal(new FolderChoice.Ask(folder), Wait(b.Sync.Choose(folder)));
        Wait(b.Sync.Answer(FolderAnswer.AddMine));

        var onB = b.Titles();
        Assert.Contains("Packing list", onB);
        Assert.Contains("Garden plan", onB);
        Assert.Contains("Shopping list", onB);
        Assert.Contains("library (Kitchen PC).heracles", b.Trashed.Value.Select(path => Path.GetFileName(path)));
        Assert.False(File.Exists(stray));
        Assert.Contains("Packing list", place.Titles(LibraryFile(folder)));
    });

    // Stopping

    [Fact]
    public void StoppingLeavesTheFolderAlone() => Run(place =>
    {
        var setting = new OwnSetting(place);
        // Rounds that would start by themselves soon after a change, and
        // often besides, while the folder is in use.
        var a = Choosing(
            place.PC(new Device("pc-a", "Study PC"), null), setting,
            afterAChange: TimeSpan.FromMilliseconds(50), every: TimeSpan.FromMilliseconds(200));
        a.Page("Garden plan");
        var folder = place.Folder("Shared");
        Wait(a.Sync.Choose(folder));
        var bytes = File.ReadAllBytes(LibraryFile(folder));
        var libraryId = a.Store.FolderLibraryId();

        a.Sync.Stop();

        Assert.Equal(new FolderState.Off(), a.Sync.State);
        Assert.Null(a.Sync.Folder);
        Assert.Null(setting.ChosenPath);
        Assert.Equal(libraryId, a.Store.FolderLibraryId());
        // A round that was asked for as the folder was chosen has ended by now.
        Wait(a.Sync.UntilNoRoundRuns());
        var rounds = a.Sync.RoundsRun;
        a.Page("Shopping list");
        // Nothing should start a round: a short wait, for something that must not happen.
        Turn(1);
        Assert.Equal(rounds, a.Sync.RoundsRun);
        Wait(a.Sync.Round());
        Assert.Equal(new FolderState.Off(), a.Sync.State);
        Assert.Equal(bytes, File.ReadAllBytes(LibraryFile(folder)));
    });

    [Fact]
    public void StoppingDuringARoundLeavesTheFolderAlone() => Run(place =>
    {
        var (a, b0, folder) = place.TwoPCs();
        Wait(a.Sync.Round());
        a.Page("Seed order");
        Wait(a.Sync.Round());
        var bytes = File.ReadAllBytes(LibraryFile(folder));
        b0.Page("Shopping list");
        var entered = new Box<bool>(false);
        var letGo = new Box<bool>(false);
        var calls = new Box<(int Joins, int Puts, int Carries)>((0, 0, 0));
        var slow = SlowLook(b0.Store, entered, letGo);
        var b = b0.With(slow with
        {
            Join = (path, device) =>
            {
                calls.Change(count => (count.Joins + 1, count.Puts, count.Carries));
                return slow.Join(path, device);
            },
            Put = (file, into, copyId, expect) =>
            {
                calls.Change(count => (count.Joins, count.Puts + 1, count.Carries));
                return slow.Put(file, into, copyId, expect);
            },
            Carry = into =>
            {
                calls.Change(count => (count.Joins, count.Puts, count.Carries + 1));
                return slow.Carry(into);
            },
        });
        var titles = b.Titles();

        var round = b.Sync.Round();
        Assert.True(Until(() => entered.Value));
        b.Sync.Stop();
        letGo.Value = true;
        Wait(round);

        Assert.Equal(bytes, File.ReadAllBytes(LibraryFile(folder)));
        Assert.Equal((0, 0, 0), calls.Value);
        Assert.Equal(titles, b.Titles());
        Assert.Equal(new FolderState.Off(), b.Sync.State);
        Assert.Null(b.Sync.Folder);
    });

    // When something fails

    [Fact]
    public void AFolderThatCannotBeLookedAtIsNotUsed() => Run(place =>
    {
        var setting = new OwnSetting(place);
        var a0 = place.PC(new Device("pc-a", "Study PC"), null);
        var unreachable = place.Folder("Unplugged");
        var real = FolderCore.Real(a0.Store);
        var a = Choosing(a0, setting, real with
        {
            Look = (folder, privateDir, seen, readAnyway) =>
                Path.GetFileName(folder) == "Unplugged"
                    ? throw new CoreException.Io("The disk was unplugged.")
                    : real.Look(folder, privateDir, seen, readAnyway),
        });
        a.Page("Garden plan");
        var inUse = place.Folder("Shared");
        Wait(a.Sync.Choose(inUse));
        var bytes = File.ReadAllBytes(LibraryFile(inUse));
        var titles = a.Titles();
        var state = a.Sync.State;

        var choice = Wait(a.Sync.Choose(unreachable));

        Assert.Equal(new FolderChoice.CannotBeReached(unreachable), choice);
        Assert.Equal(inUse, setting.ChosenPath);
        Assert.Equal(inUse, a.Sync.Folder);
        Assert.Equal(state, a.Sync.State);
        Assert.True(a.Sync.IsWatching);
        Assert.Null(a.Sync.Pending);
        Assert.False(File.Exists(LibraryFile(unreachable)));
        Assert.Equal(bytes, File.ReadAllBytes(LibraryFile(inUse)));
        Assert.Equal(titles, a.Titles());
    });

    [Fact]
    public void AWriteOverThatFailsKeepsNothing() => Run(place =>
    {
        var settingA = new OwnSetting(place);
        var a0 = place.PC(new Device("pc-a", "Study PC"), null);
        var b = ChoosingPC(place, "pc-b", "Kitchen PC", new OwnSetting(place));
        var a = Choosing(a0, settingA, FolderCore.Real(a0.Store) with
        {
            Put = (_, _, _, _) => throw new CoreException.Io("The folder is read-only."),
        });
        var folder = place.Folder("Shared");
        Wait(b.Sync.Choose(folder));
        var bytes = File.ReadAllBytes(LibraryFile(folder));
        a.Page("Garden plan");

        var choice = Wait(a.Sync.Choose(folder));

        Assert.Equal(new FolderChoice.CannotBeReached(folder), choice);
        Assert.Null(settingA.ChosenPath);
        Assert.Null(a.Sync.Folder);
        Assert.Equal(new FolderState.Off(), a.Sync.State);
        Assert.Null(a.Sync.Pending);
        Assert.Equal(bytes, File.ReadAllBytes(LibraryFile(folder)));
    });

    [Fact]
    public void AWriteOverRefusedIsChosenAgainFromAFreshLook() => Run(place =>
    {
        var settingA = new OwnSetting(place);
        var a0 = place.PC(new Device("pc-a", "Study PC"), null);
        var b = ChoosingPC(place, "pc-b", "Kitchen PC", new OwnSetting(place));
        var folder = place.Folder("Shared");
        // Between the look and the put, a third PC's library with notes
        // takes the place of the one never used.
        var (loft, _) = place.AnotherLibrary("Packing list");
        var replaced = new Box<bool>(false);
        var carries = new Box<int>(0);
        var real = FolderCore.Real(a0.Store);
        var a = Choosing(a0, settingA, real with
        {
            Put = (file, into, copyId, expect) =>
            {
                if (!replaced.Value)
                {
                    replaced.Value = true;
                    var arriving = Path.Combine(into, $".arriving-{Guid.NewGuid()}");
                    File.Copy(loft, arriving);
                    File.Move(arriving, Path.Combine(into, "library.heracles"), overwrite: true);
                }
                return real.Put(file, into, copyId, expect);
            },
            Carry = into =>
            {
                carries.Change(count => count + 1);
                return real.Carry(into);
            },
        });
        Wait(b.Sync.Choose(folder));
        a.Page("Garden plan");

        var choice = Wait(a.Sync.Choose(folder));

        Assert.Equal(new FolderChoice.Ask(folder), choice);
        Assert.NotNull(a.Sync.Pending);
        Assert.Null(settingA.ChosenPath);
        var inFolder = place.Titles(LibraryFile(folder));
        Assert.Contains("Packing list", inFolder);
        Assert.DoesNotContain("Garden plan", inFolder);
        // Nothing of this PC's was carried into a folder it did not get.
        Assert.Equal(0, carries.Value);
    });

    [Fact]
    public void APCThatGainsANoteWhileChoosingIsAskedInstead() => Run(place =>
    {
        var settingB = new OwnSetting(place);
        var a = ChoosingPC(place, "pc-a", "Study PC", new OwnSetting(place));
        var b = ChoosingPC(place, "pc-b", "Kitchen PC", settingB);
        a.Page("Garden plan");
        var folder = place.Folder("Shared");
        Wait(a.Sync.Choose(folder));
        var bytes = File.ReadAllBytes(LibraryFile(folder));
        // B holds nothing yet, but an open editor saves a page when asked
        // to hand over: typing that makes a library used at the last moment.
        var store = b.Store;
        using var editor = b.Model.RegisterSaver(() => store.CreateNote(new NewNote(Kind: NoteKind.Page, Title: "Seed order")));

        var choice = Wait(b.Sync.Choose(folder));

        Assert.Equal(new FolderChoice.Ask(folder), choice);
        Assert.NotNull(b.Sync.Pending);
        Assert.Contains("Seed order", b.Titles());
        Assert.Null(settingB.ChosenPath);
        Assert.Equal(bytes, File.ReadAllBytes(LibraryFile(folder)));
    });

    [Fact]
    public void AnAnswerThatFailsLeavesTheQuestionWaiting() => Run(place =>
    {
        var settingB = new OwnSetting(place);
        var a = ChoosingPC(place, "pc-a", "Study PC", new OwnSetting(place));
        var b0 = place.PC(new Device("pc-b", "Kitchen PC"), null);
        // Once spoilt, the private copy of the folder's file is not a library:
        // the core's call to take it in fails.
        var spoilt = new Box<bool>(false);
        var garbage = place.File("garbage");
        File.WriteAllText(garbage, "not a library");
        var real = FolderCore.Real(b0.Store);
        var b = Choosing(b0, settingB, real with
        {
            Look = (folder, privateDir, seen, readAnyway) =>
            {
                var found = real.Look(folder, privateDir, seen, readAnyway);
                return spoilt.Value && found.Copy is not null ? found with { Copy = garbage } : found;
            },
        });
        a.Page("Garden plan");
        b.Page("Shopping list");
        var folder = place.Folder("Shared");
        Wait(a.Sync.Choose(folder));
        var bytes = File.ReadAllBytes(LibraryFile(folder));
        var titles = b.Titles();
        Assert.Equal(new FolderChoice.Ask(folder), Wait(b.Sync.Choose(folder)));
        spoilt.Value = true;

        foreach (var answer in new[] { FolderAnswer.AddMine, FolderAnswer.UseThat })
        {
            var answered = Wait(b.Sync.Answer(answer));

            Assert.Equal(new FolderAnswered.Failed(), answered);
            Assert.NotNull(b.Sync.Pending);
            Assert.Equal(new FolderState.Off(), b.Sync.State);
            Assert.Null(b.Sync.Folder);
            Assert.Null(b.Sync.SetAside);
            Assert.Null(settingB.ChosenPath);
            Assert.Equal(titles, b.Titles());
            Assert.Equal(bytes, File.ReadAllBytes(LibraryFile(folder)));
        }
    });

    [Fact]
    public void AnAnswerToAFolderThatChangedFollowsTheTableAgain() => Run(place =>
    {
        var settingB = new OwnSetting(place);
        var a = ChoosingPC(place, "pc-a", "Study PC", new OwnSetting(place));
        var b = ChoosingPC(place, "pc-b", "Kitchen PC", settingB);
        a.Page("Garden plan");
        b.Page("Shopping list");
        var folder = place.Folder("Shared");
        Wait(a.Sync.Choose(folder));
        Assert.Equal(new FolderChoice.Ask(folder), Wait(b.Sync.Choose(folder)));
        // Meanwhile a library never used took the place of A's.
        var loft = place.Library("loft");
        var loftDevice = new Device("pc-c", "Loft PC");
        loft.FolderBegin(loftDevice);
        var unused = place.File("loft");
        loft.FolderWriteFile(unused, loftDevice);
        File.Move(unused, LibraryFile(folder), overwrite: true);

        var answered = Wait(b.Sync.Answer(FolderAnswer.UseThat));

        Assert.Equal(new FolderAnswered.Chose(new FolderChoice.WriteOver(folder)), answered);
        Assert.Null(b.Sync.Pending);
        Assert.Null(b.Sync.SetAside);
        Assert.Contains("Shopping list", b.Titles());
        Assert.Equal(b.Store.FolderLibraryId(), place.Inspect(LibraryFile(folder)).LibraryId);
        Assert.Equal(folder, settingB.ChosenPath);
    });

    [Fact]
    public void ClosingTheWindowWhileChoosingForgetsTheQuestion() => Run(place =>
    {
        var settingB = new OwnSetting(place);
        var a = ChoosingPC(place, "pc-a", "Study PC", new OwnSetting(place));
        var b0 = place.PC(new Device("pc-b", "Kitchen PC"), null);
        var entered = new Box<bool>(false);
        var letGo = new Box<bool>(false);
        var b = Choosing(b0, settingB, SlowLook(b0.Store, entered, letGo));
        a.Page("Garden plan");
        b.Page("Shopping list");
        var folder = place.Folder("Shared");
        Wait(a.Sync.Choose(folder));
        var bytes = File.ReadAllBytes(LibraryFile(folder));
        b.Sync.SheetOpened();

        var choosing = b.Sync.Choose(folder);
        Assert.True(Until(() => entered.Value));
        // While the look runs the window says so, and its buttons are off.
        Assert.True(b.Sync.IsLooking);
        Assert.True(b.Sync.IsBusy);
        Assert.False(b.Sync.CanChoose);
        b.Sync.SheetClosed();
        letGo.Value = true;
        var choice = Wait(choosing);

        Assert.Equal(new FolderChoice.Ask(folder), choice);
        Assert.Null(b.Sync.Pending);
        Assert.False(b.Sync.IsAsking);
        Assert.False(b.Sync.IsLooking);
        Assert.Equal(new FolderState.Off(), b.Sync.State);
        Assert.Null(settingB.ChosenPath);
        Assert.Equal(bytes, File.ReadAllBytes(LibraryFile(folder)));
    });

    [Fact]
    public void ASecondChoiceWhileOneRunsStartsNothing() => Run(place =>
    {
        var setting = new OwnSetting(place);
        var a0 = place.PC(new Device("pc-a", "Study PC"), null);
        var entered = new Box<bool>(false);
        var letGo = new Box<bool>(false);
        var a = Choosing(a0, setting, SlowLook(a0.Store, entered, letGo));
        a.Page("Garden plan");
        var folder = place.Folder("Shared");
        var other = place.Folder("Elsewhere");

        var first = a.Sync.Choose(folder);
        Assert.True(Until(() => entered.Value));
        // A second folder dialog's choice, made while the first is carried out.
        var second = Wait(a.Sync.Choose(other));

        Assert.Null(second);
        letGo.Value = true;
        Assert.Equal(new FolderChoice.Write(folder), Wait(first));
        Assert.Equal(folder, setting.ChosenPath);
        Assert.Empty(Directory.GetFileSystemEntries(other));
    });

    [Fact]
    public void ATrialRunChoosesNoOtherFolderAndDoesNotStop() => Run(place =>
    {
        var given = place.Folder("Given");
        var a = TrialPC(place, "pc-a", "Study PC", given);
        a.Page("Garden plan");
        Wait(a.Sync.Launch()!);
        Assert.True(IsUpToDate(a.Sync.State));
        var bytes = File.ReadAllBytes(LibraryFile(given));
        var state = a.Sync.State;
        var other = place.Folder("Elsewhere");

        var choice = Wait(a.Sync.Choose(other));
        a.Sync.Stop();

        Assert.Equal(new FolderChoice.CannotBeReached(other), choice);
        Assert.Equal(given, a.Sync.Folder);
        Assert.Equal(state, a.Sync.State);
        Assert.True(a.Sync.IsWatching);
        Assert.False(a.Sync.CanChoose);
        Assert.Empty(Directory.GetFileSystemEntries(other));
        Assert.Equal(bytes, File.ReadAllBytes(LibraryFile(given)));
    });

    [Fact]
    public void ASecondTrialCopyNeverUsedTakesTheFirstCopysLibraryAtLaunch() => Run(place =>
    {
        var given = place.Folder("Given");
        var a = TrialPC(place, "pc-a", "Study PC", given);
        var b = TrialPC(place, "pc-b", "Kitchen PC", given);
        a.Page("Garden plan");
        Wait(a.Sync.Launch()!);

        Wait(b.Sync.Launch()!);

        Assert.Null(b.Sync.Pending);
        Assert.Contains("Garden plan", b.Titles());
        Assert.Equal(given, b.Sync.Folder);
        Assert.Equal(a.Store.FolderLibraryId(), b.Store.FolderLibraryId());
    });

    [Fact]
    public void ATrialCopyWithNotesIsAskedAtLaunchAndItsDriverAnswers() => Run(place =>
    {
        var given = place.Folder("Given");
        var a = TrialPC(place, "pc-a", "Study PC", given);
        var b = TrialPC(place, "pc-b", "Kitchen PC", given);
        a.Page("Garden plan");
        b.Page("Shopping list");
        Wait(a.Sync.Launch()!);

        Wait(b.Sync.Launch()!);

        Assert.NotNull(b.Sync.Pending);
        Assert.Equal(LibraryLocationWindow.Question, b.Sync.Line);
        Assert.Equal(LibraryLocationWindow.Question, b.Sync.Attention);
        Assert.Equal(new FolderAnswered.Done(), Wait(b.Sync.Answer(FolderAnswer.AddMine)));
        var onB = b.Titles();
        Assert.Contains("Garden plan", onB);
        Assert.Contains("Shopping list", onB);
    });

    // Round 2

    [Fact]
    public void TheQuestionCanBePutAwayWhileAnAnswerRuns() => Run(place =>
    {
        var settingB = new OwnSetting(place);
        var a = ChoosingPC(place, "pc-a", "Study PC", new OwnSetting(place));
        var b0 = place.PC(new Device("pc-b", "Kitchen PC"), null);
        var entered = new Box<bool>(false);
        var letGo = new Box<bool>(true);
        var b = Choosing(b0, settingB, SlowLook(b0.Store, entered, letGo));
        a.Page("Garden plan");
        b.Page("Shopping list");
        var folder = place.Folder("Shared");
        Wait(a.Sync.Choose(folder));
        Assert.Equal(new FolderChoice.Ask(folder), Wait(b.Sync.Choose(folder)));
        Assert.True(b.Sync.CanAnswer);
        Assert.True(b.Sync.CanCancel);
        b.Sync.SheetOpened();
        entered.Value = false;
        letGo.Value = false;

        var answering = b.Sync.Answer(FolderAnswer.AddMine);
        Assert.True(Until(() => entered.Value));
        // The answers and Cancel are off; the window can still be put away.
        Assert.False(b.Sync.CanAnswer);
        Assert.False(b.Sync.CanCancel);
        b.Sync.SheetClosed();
        letGo.Value = true;
        var answered = Wait(answering);

        // Putting the window away neither stops nor forgets the answer.
        Assert.Equal(new FolderAnswered.Done(), answered);
        Assert.Null(b.Sync.Pending);
        var onB = b.Titles();
        Assert.Contains("Garden plan", onB);
        Assert.Contains("Shopping list", onB);
        Assert.Equal(folder, settingB.ChosenPath);
    });

    [Fact]
    public void AChoiceThatComesToNothingLeavesTheFolderInUseOwedItsChanges() => Run(place =>
    {
        var a0 = place.PC(new Device("pc-a", "Study PC"), null);
        var c = ChoosingPC(place, "pc-c", "Loft PC", new OwnSetting(place));
        var other = place.Folder("Other");
        var real = FolderCore.Real(a0.Store);
        var a = Choosing(a0, new OwnSetting(place), real with
        {
            Put = (file, into, copyId, expect) =>
                Path.GetFileName(into) == "Other"
                    ? throw new CoreException.Io("The folder is read-only.")
                    : real.Put(file, into, copyId, expect),
        });
        // A library never used is in the other folder.
        Wait(c.Sync.Choose(other));
        a.Page("Garden plan");
        var inUse = place.Folder("Shared");
        Wait(a.Sync.Choose(inUse));
        // A note typed just before another folder is chosen.
        a.Page("Seed order");

        Assert.Equal(new FolderChoice.CannotBeReached(other), Wait(a.Sync.Choose(other)));
        Wait(a.Sync.Round());

        Assert.Contains("Seed order", place.Titles(LibraryFile(inUse)));
    });

    [Fact]
    public void ATrialWhoseFolderCannotBeReachedAtLaunchKeepsTrying() => Run(place =>
    {
        var given = place.Folder("Given");
        var a = TrialPC(place, "pc-a", "Study PC", given, store => FolderCore.Real(store) with
        {
            Look = (_, _, _, _) => throw new CoreException.Io("The disk was unplugged."),
        });

        Wait(a.Sync.Launch()!);

        Assert.True(a.Sync.IsWatching);
        Assert.Equal(given, a.Sync.Folder);
        Assert.True(Until(() => a.Sync.State is FolderState.Unreachable, 60));
    });

    [Fact]
    public void ATrialsQuestionIsKeptWhenTheWindowIsClosed() => Run(place =>
    {
        var given = place.Folder("Given");
        var entered = new Box<bool>(false);
        var letGo = new Box<bool>(false);
        var a = TrialPC(place, "pc-a", "Study PC", given);
        var b = TrialPC(place, "pc-b", "Kitchen PC", given, store => SlowLook(store, entered, letGo));
        a.Page("Garden plan");
        b.Page("Shopping list");
        Wait(a.Sync.Launch()!);
        b.Sync.SheetOpened();

        var second = b.Sync.Launch()!;
        Assert.True(Until(() => entered.Value));
        b.Sync.SheetClosed();
        letGo.Value = true;
        Wait(second);

        Assert.NotNull(b.Sync.Pending);
        // Cancel would do nothing in a trial, and is off; the answers work.
        Assert.False(b.Sync.CanCancel);
        Assert.True(b.Sync.CanAnswer);
    });

    [Fact]
    public void AStrayJoinedByAnAnswerIsRecycledOnlyOnceTheFolderHoldsIt() => Run(place =>
    {
        var a = ChoosingPC(place, "pc-a", "Study PC", new OwnSetting(place));
        var b0 = place.PC(new Device("pc-b", "Kitchen PC"), null);
        var failing = new Box<bool>(false);
        var real = FolderCore.Real(b0.Store);
        var b = Choosing(b0, new OwnSetting(place), real with
        {
            Put = (file, into, copyId, expect) =>
                failing.Value ? throw new CoreException.Io("No space left on the folder's disk.") : real.Put(file, into, copyId, expect),
        });
        a.Page("Garden plan");
        b.Page("Shopping list");
        var folder = place.Folder("Shared");
        Wait(a.Sync.Choose(folder));
        // A stray of B's own library, holding a page B never saw.
        var stray = Path.Combine(folder, "library (Kitchen PC).heracles");
        File.Copy(StrayOf(place, b, "Packing list"), stray);
        Assert.Equal(new FolderChoice.Ask(folder), Wait(b.Sync.Choose(folder)));
        failing.Value = true;

        Wait(b.Sync.Answer(FolderAnswer.AddMine));

        Assert.True(File.Exists(stray));
        Assert.Empty(b.Trashed.Value);
        failing.Value = false;
        Wait(b.Sync.Round());
        Assert.Contains("library (Kitchen PC).heracles", b.Trashed.Value.Select(path => Path.GetFileName(path)));
        Assert.False(File.Exists(stray));
        Assert.Contains("Packing list", place.Titles(LibraryFile(folder)));
    });

    [Fact]
    public void CancellingTheQuestionOfAFolderInUseStopsUsingIt() => Run(place =>
    {
        var settingA = new OwnSetting(place);
        var a = ChoosingPC(place, "pc-a", "Study PC", settingA);
        var b = ChoosingPC(place, "pc-b", "Kitchen PC", new OwnSetting(place));
        a.Page("Garden plan");
        b.Page("Shopping list");
        var folder = place.Folder("Shared");
        Wait(a.Sync.Choose(folder));
        // B's own library took the folder's place, as a service may do.
        b.Store.FolderBegin(b.Device);
        var written = place.File("kitchen");
        b.Store.FolderWriteFile(written, b.Device);
        File.Move(written, LibraryFile(folder), overwrite: true);
        var bytes = File.ReadAllBytes(LibraryFile(folder));
        Wait(a.Sync.Round());
        Assert.IsType<FolderState.Different>(a.Sync.State);
        var titles = a.Titles();

        Wait(a.Sync.Answer(FolderAnswer.Cancel));

        Assert.Equal(new FolderState.Off(), a.Sync.State);
        Assert.Null(a.Sync.Folder);
        Assert.Null(settingA.ChosenPath);
        Assert.Equal(titles, a.Titles());
        Assert.Equal(bytes, File.ReadAllBytes(LibraryFile(folder)));
    });

    // What is said

    [Fact]
    public void TheWindowSaysTheStateInTheDesignsWords() => Run(place =>
    {
        var a = place.PC(new Device("pc-a", "Study PC"), null);
        var saved = TestPlace.Start;
        var other = new LibraryFile(LibraryFileState.Good, "another", null, null, false);
        var lines = new (FolderState State, string Line)[]
        {
            (new FolderState.UpToDate(saved), $"Up to date. Last saved to the folder at {saved.ToLocalTime().ToString("t", CultureInfo.CurrentCulture)}."),
            (new FolderState.Saving(), "Saving to the folder…"),
            (new FolderState.TakingIn(), "Taking in changes…"),
            (new FolderState.Unreachable(saved),
                "The folder can't be reached. Your notes are safe on this PC and will be saved to the folder when it is back."),
            (new FolderState.Newer(),
                "The folder's library was written by a newer version of Heracles. Update Heracles on this PC to carry on sharing it."),
            (new FolderState.Different(other), "This folder already holds a Heracles library."),
            (new FolderState.Unreadable(),
                "The library file in the folder couldn't be read. It has been set aside, and this PC's library saved in its place."),
            (new FolderState.NotJoined("no such table"),
                "The folder's library couldn't be taken in. Nothing was changed on this PC or in the folder."),
        };
        foreach (var (state, line) in lines)
        {
            a.Sync.Show(state);
            Assert.Equal(line, a.Sync.Line);
        }
        // What the window says of a choice or an answer not carried out, and of a trial run.
        Assert.Equal("That folder can't be reached. Nothing was changed.", LibraryLocationWindow.CannotBeReached);
        Assert.Equal("That couldn't be done. The folder was left as it was.", LibraryLocationWindow.CouldNotBeDone);
        Assert.Equal("This is a trial run. It uses only the folder it was started with.", LibraryLocationWindow.TrialRun);
        Assert.Equal("Looking at the folder…", LibraryLocationWindow.Looking);
        Assert.Equal(LibraryLocationWindow.CannotBeReached, LibraryLocationWindow.Notice(new FolderChoice.CannotBeReached(@"C:\x")));
        Assert.Equal(LibraryLocationWindow.NeedsAnEmptyFolder, LibraryLocationWindow.Notice(new FolderChoice.NeedsAnEmptyFolder()));
        Assert.Null(LibraryLocationWindow.Notice(new FolderChoice.Write(@"C:\x")));
        Assert.Null(LibraryLocationWindow.Notice(new FolderChoice.Ask(@"C:\x")));
        // The question the window asks, in the design's words.
        Assert.Equal("This folder already holds a Heracles library.", LibraryLocationWindow.Question);
        Assert.Equal(
            "Add This PC's Notes to It keeps both sets of notes in one library. Nothing is lost.", LibraryLocationWindow.AddMineSays);
        Assert.Equal(
            "Use That Library sets this PC's notes aside in a file and replaces them with the folder's.",
            LibraryLocationWindow.UseThatSays);
        Assert.Equal(
            "That folder holds other things, and so does the Heracles folder inside it. Choose an empty folder.",
            LibraryLocationWindow.NeedsAnEmptyFolder);
    });

    [Fact]
    public void WithAFolderChosenAndNothingShownYetTheWindowSaysItIsLooking() => Run(place =>
    {
        var a = place.PC(new Device("pc-a", "Study PC"), place.Folder("Shared"));
        var b = place.PC(new Device("pc-b", "Kitchen PC"), null);

        Assert.Equal(new FolderState.Off(), a.Sync.State);
        Assert.Equal("Looking at the folder…", a.Sync.Line);
        Assert.Null(a.Sync.Attention);
        Assert.Equal("The library is kept on this PC only.", b.Sync.Line);
    });

    [Fact]
    public void TheFootOfTheSidebarSpeaksOnlyWhenSomethingIsWrong() => Run(place =>
    {
        var a = place.PC(new Device("pc-a", "Study PC"), null);
        var now = TestPlace.Start;
        foreach (var quiet in new FolderState[] { new FolderState.Off(), new FolderState.UpToDate(now), new FolderState.Saving(), new FolderState.TakingIn() })
        {
            a.Sync.Show(quiet);
            Assert.Null(a.Sync.Attention);
        }
        var other = new LibraryFile(LibraryFileState.Good, "another", null, null, false);
        foreach (var wrong in new FolderState[]
        {
            new FolderState.Unreachable(now), new FolderState.Newer(), new FolderState.Different(other), new FolderState.Unreadable(),
            new FolderState.NotJoined("x"),
        })
        {
            a.Sync.Show(wrong);
            Assert.Equal(a.Sync.Line, a.Sync.Attention);
        }
    });

    [Fact]
    public void WhatTheWindowShowsIsSaidToChangeWhenItDoes() => Run(place =>
    {
        // The window and the sidebar's line draw themselves again when told.
        var a = ChoosingPC(place, "pc-a", "Study PC", new OwnSetting(place));
        var told = 0;
        a.Sync.Changed += () => told++;

        a.Sync.Show(new FolderState.Saving());
        Assert.Equal(1, told);
        // The same again is no change.
        a.Sync.Show(new FolderState.Saving());
        Assert.Equal(1, told);

        Wait(a.Sync.Choose(place.Folder("Shared")));
        Assert.True(told > 3, "the folder, the busy buttons and the state each said so");
    });
}
