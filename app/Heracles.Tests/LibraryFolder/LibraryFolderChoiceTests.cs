using Heracles.LibraryFolder;
using Heracles.Model;

namespace Heracles.Tests.LibraryFolder;

/// <summary>
/// Whether a run uses a folder, where the choice is kept, who this PC is,
/// and what is done with a folder that was chosen: one test for each row
/// of the design's table. The Mac's LibraryFolderChoiceTests.swift.
/// </summary>
public sealed class LibraryFolderChoiceTests
{
    private static readonly Device Study = new("pc-a", "Study PC");

    private static Func<string, string?> Environment(params (string Name, string Value)[] variables) =>
        name => variables.FirstOrDefault(variable => variable.Name == name).Value;

    /// <summary>
    /// A library with an id. With notes, a page was made in it; without,
    /// it holds only the notebook it was born with.
    /// </summary>
    private static Store Library(TestPlace place, bool withNotes)
    {
        var store = place.Library("choice");
        if (withNotes) store.CreateNote(new NewNote(Title: "Trip"));
        store.FolderBegin(Study);
        return store;
    }

    /// <summary>Write the library's file and move it into the folder as <c>library.heracles</c>.</summary>
    private static void Put(TestPlace place, Store store, string folder)
    {
        var file = place.File("outgoing");
        store.FolderWriteFile(file, Study);
        CoreApi.FolderPut(file, folder, store.FolderCopyId(Study), null);
    }

    /// <summary>Something in the folder that is not Heracles's.</summary>
    private static void AddOtherThings(string folder) => File.WriteAllText(Path.Combine(folder, "Taxes.pdf"), "receipts");

    private static Look LookAt(TestPlace place, string folder) =>
        CoreApi.FolderLook(folder, place.Folder($"private-{Guid.NewGuid()}"), null, true);

    /// <summary>What this PC, holding <paramref name="mine"/>, decides about the folder.</summary>
    private static FolderChoice Decide(TestPlace place, string folder, Store mine, params string[] formerIds)
    {
        var look = LookAt(place, folder);
        var innerFolder = Path.Combine(folder, "Heracles");
        var inner = Directory.Exists(innerFolder) ? LookAt(place, innerFolder) : null;
        return FolderChoice.Decide(folder, look, inner, mine.FolderLibraryId(), formerIds, mine.FolderNeverUsed());
    }

    private static void With(Action<TestPlace> test)
    {
        using var place = new TestPlace();
        test(place);
    }

    // Whether this run uses a folder

    [Fact]
    public void ATrialOrATestUsesNoFolderWhateverWasChosen()
    {
        var environment = Environment(("HERACLES_DATA_DIR", @"C:\trial"));
        Assert.Null(LibraryFolderPolicy.Folder(environment, @"D:\Shared\Notes"));
    }

    [Fact]
    public void ATrialNamesItsFolderInTheEnvironment()
    {
        var environment = Environment(("HERACLES_DATA_DIR", @"C:\trial"), ("HERACLES_LIBRARY_FOLDER", @"C:\shared"));
        Assert.Equal(@"C:\shared", LibraryFolderPolicy.Folder(environment, @"D:\Shared\Notes"));
    }

    [Fact]
    public void AnOrdinaryRunUsesWhatWasChosen()
    {
        Assert.Equal(@"D:\Shared\Notes", LibraryFolderPolicy.Folder(Environment(), @"D:\Shared\Notes"));
        Assert.Null(LibraryFolderPolicy.Folder(Environment(), null));
        // A variable set to nothing is the same as one not set.
        Assert.Equal(@"D:\Shared\Notes", LibraryFolderPolicy.Folder(Environment(("HERACLES_DATA_DIR", "")), @"D:\Shared\Notes"));
        // And a folder named in the environment is nothing to an ordinary run.
        Assert.Null(LibraryFolderPolicy.Folder(Environment(("HERACLES_LIBRARY_FOLDER", @"C:\shared")), null));
    }

    // The choice, in its file

    [Fact]
    public void TheChoiceIsKeptFromOneRunToTheNext() => With(place =>
    {
        var file = Path.Combine(place.Root, "settings", LibraryFolderSetting.FileName);
        Assert.Null(new LibraryFolderSetting(file).Folder);
        var folder = place.Folder("Notes");

        new LibraryFolderSetting(file).Folder = folder;

        Assert.Equal(folder, new LibraryFolderSetting(file).Folder);
    });

    [Fact]
    public void AFolderThatIsGoneIsStillNamed() => With(place =>
    {
        var file = Path.Combine(place.Root, LibraryFolderSetting.FileName);
        var folder = place.Folder("Notes");
        new LibraryFolderSetting(file).Folder = folder;
        Directory.Delete(folder);

        Assert.Equal(folder, new LibraryFolderSetting(file).Folder);
    });

    [Fact]
    public void ClearingItForgetsTheFolder() => With(place =>
    {
        var file = Path.Combine(place.Root, LibraryFolderSetting.FileName);
        var setting = new LibraryFolderSetting(file);
        setting.Folder = place.Folder("Notes");
        Assert.True(File.Exists(file));

        setting.Folder = null;

        Assert.Null(setting.Folder);
        Assert.False(File.Exists(file));
        // Cleared twice, it is still cleared, and nothing is thrown.
        setting.Folder = null;
    });

    [Fact]
    public void AFileThatCannotBeReadIsAsIfNothingWasChosen() => With(place =>
    {
        var file = Path.Combine(place.Root, LibraryFolderSetting.FileName);
        File.WriteAllText(file, "{ not what the app wrote");
        Assert.Null(new LibraryFolderSetting(file).Folder);
        File.WriteAllText(file, """{"path":""}""");
        Assert.Null(new LibraryFolderSetting(file).Folder);
    });

    [Fact]
    public void TheChoiceIsThisPCsAndIsKeptBesideTheLog()
    {
        var locations = AppPaths.Resolve(Environment(), @"C:\A", @"C:\L");
        Assert.Equal(@"C:\L\Heracles\library-folder.json", locations.LibraryFolderPath);
        // A trial run's would be its own, and it reads none: see the policy.
        var trial = AppPaths.Resolve(Environment(("HERACLES_DATA_DIR", @"D:\x")), @"C:\A", @"C:\L");
        Assert.Equal(@"D:\x\library-folder.json", trial.LibraryFolderPath);
    }

    // The Device of this PC

    [Fact]
    public void TheDeviceComesFromTheEnvironmentInATrial()
    {
        var device = ThisPC.Device(Environment(("HERACLES_DATA_DIR", @"C:\trial"), ("HERACLES_DEVICE", "pc-a|Study PC")));
        Assert.Equal(new Device("pc-a", "Study PC"), device);
        // With no name after the bar, the PC has the name of one with none.
        var unnamed = ThisPC.Device(Environment(("HERACLES_DATA_DIR", @"C:\trial"), ("HERACLES_DEVICE", "pc-a")));
        Assert.Equal(new Device("pc-a", "This PC"), unnamed);
    }

    [Fact]
    public void AnOrdinaryRunIsAlwaysThisPCWhateverTheEnvironmentNames()
    {
        var device = ThisPC.Device(Environment(("HERACLES_DEVICE", "pc-a|Study PC")));
        Assert.NotEqual(new Device("pc-a", "Study PC"), device);
        // The hardware id is never shown, even when this fails.
        Assert.True(device.Hardware.Length > 0, "this PC has an id");
    }

    [Fact]
    public void WithoutOneItHasAnIdAndAName()
    {
        var device = ThisPC.Device(Environment());
        Assert.True(device.Hardware.Length > 0, "this PC has an id");
        Assert.NotEmpty(device.Name);
        // Asked twice, it is the same PC.
        Assert.Equal(device, ThisPC.Device(Environment()));
    }

    [Fact]
    public void WithNoFolderThePCIsNeverReadAndWithOneItIsReadOffTheViewsThread() => Folders.Run(place =>
    {
        var pc = place.PC(Study, null);
        var views = System.Environment.CurrentManagedThreadId;
        // Whether each making of the Device was on the views' thread.
        var made = new Box<List<bool>>([]);
        var sync = place.Keep(new LibraryFolderSync(
            pc.Model,
            () =>
            {
                made.Change(list => [.. list, System.Environment.CurrentManagedThreadId == views]);
                return Study;
            },
            null, outside: pc.Outside));

        // Launch, and the round quitting runs, with no folder.
        Assert.Null(sync.Launch());
        Folders.Wait(sync.Round());
        Assert.Empty(made.Value);

        // Chosen, the folder is used, and the rounds read the PC once.
        Folders.Wait(sync.Choose(place.Folder("Shared")));
        Folders.Wait(sync.Round());
        Folders.Wait(sync.Round());
        sync.StopWatching();
        Assert.Equal([false], made.Value);
    });

    // What to do with a folder that was chosen, one test for each row

    [Fact]
    public void AnEmptyFolderIsWrittenTo() => With(place =>
    {
        var mine = Library(place, withNotes: true);
        var folder = place.Folder("Notes");
        Assert.Equal(new FolderChoice.Write(folder), Decide(place, folder, mine));
    });

    [Fact]
    public void AFolderHoldingThisLibraryIsJoined() => With(place =>
    {
        var mine = Library(place, withNotes: true);
        var folder = place.Folder("Notes");
        Put(place, mine, folder);
        Assert.Equal(new FolderChoice.Join(folder), Decide(place, folder, mine));
    });

    [Fact]
    public void AFolderHoldingALibraryThisPCHadBeforeIsJoined() => With(place =>
    {
        var mine = Library(place, withNotes: true);
        var before = Library(place, withNotes: true);
        var folder = place.Folder("Notes");
        Put(place, before, folder);
        var formerId = before.FolderLibraryId() ?? "";
        Assert.NotEmpty(formerId);
        Assert.Equal(new FolderChoice.Ask(folder), Decide(place, folder, mine));
        Assert.Equal(new FolderChoice.Join(folder), Decide(place, folder, mine, formerId));
    });

    [Fact]
    public void APCNeverUsedTakesTheFoldersLibrary() => With(place =>
    {
        var mine = Library(place, withNotes: false);
        var theirs = Library(place, withNotes: true);
        var folder = place.Folder("Notes");
        Put(place, theirs, folder);
        Assert.Equal(new FolderChoice.TakeTheirs(folder), Decide(place, folder, mine));
    });

    [Fact]
    public void ALibraryNeverUsedInTheFolderIsWrittenOver() => With(place =>
    {
        var mine = Library(place, withNotes: true);
        var theirs = Library(place, withNotes: false);
        var folder = place.Folder("Notes");
        Put(place, theirs, folder);
        Assert.Equal(new FolderChoice.WriteOver(folder), Decide(place, folder, mine));
    });

    [Fact]
    public void ALibraryInTheFolderWhoseNotebookHasTextIsNotWrittenOver() => With(place =>
    {
        var mine = Library(place, withNotes: true);
        var theirs = Library(place, withNotes: false);
        using (var model = new AppModel(theirs, action => action()))
        {
            Folders.TypeIntoTheFirstNotebook(model, "Call the plumber on Tuesday");
        }
        Assert.False(theirs.FolderNeverUsed());
        var folder = place.Folder("Notes");
        Put(place, theirs, folder);
        Assert.False(LookAt(place, folder).File?.NeverUsed);
        Assert.Equal(new FolderChoice.Ask(folder), Decide(place, folder, mine));
    });

    [Fact]
    public void TwoLibrariesWithNotesAreAskedAbout() => With(place =>
    {
        var mine = Library(place, withNotes: true);
        var theirs = Library(place, withNotes: true);
        var folder = place.Folder("Notes");
        Put(place, theirs, folder);
        Assert.Equal(new FolderChoice.Ask(folder), Decide(place, folder, mine));
    });

    [Fact]
    public void BothNeverUsedTakesTheFolders() => With(place =>
    {
        var mine = Library(place, withNotes: false);
        var theirs = Library(place, withNotes: false);
        var folder = place.Folder("Notes");
        Put(place, theirs, folder);
        Assert.Equal(new FolderChoice.TakeTheirs(folder), Decide(place, folder, mine));
    });

    [Fact]
    public void AFolderOfOtherThingsGetsAHeraclesFolder() => With(place =>
    {
        var mine = Library(place, withNotes: true);
        var folder = place.Folder("Documents");
        AddOtherThings(folder);
        Assert.Equal(new FolderChoice.Write(Path.Combine(folder, "Heracles")), Decide(place, folder, mine));
    });

    [Fact]
    public void AFolderWithOnlyWhatWindowsKeepsOutOfSightIsWrittenToItself() => With(place =>
    {
        // A folder with an icon of its own holds a desktop.ini, hidden: it
        // is as good as empty, and gets no Heracles folder inside it.
        var mine = Library(place, withNotes: true);
        var folder = place.Folder("Notes");
        var hidden = Path.Combine(folder, "desktop.ini");
        File.WriteAllText(hidden, "[.ShellClassInfo]");
        File.SetAttributes(hidden, FileAttributes.Hidden | FileAttributes.System);
        Assert.Equal(new FolderChoice.Write(folder), Decide(place, folder, mine));
    });

    [Fact]
    public void AnExistingHeraclesFolderIsJudgedByTheSameTable() => With(place =>
    {
        var mine = Library(place, withNotes: true);
        var folder = place.Folder("Documents");
        AddOtherThings(folder);
        var inner = place.Folder(@"Documents\Heracles");
        Put(place, mine, inner);
        Assert.Equal(new FolderChoice.Join(inner), Decide(place, folder, mine));

        var theirs = Library(place, withNotes: true);
        var other = place.Folder("Desktop");
        AddOtherThings(other);
        var otherInner = place.Folder(@"Desktop\Heracles");
        Put(place, theirs, otherInner);
        Assert.Equal(new FolderChoice.Ask(otherInner), Decide(place, other, mine));
    });

    [Fact]
    public void AHeraclesFolderOfOtherThingsAsksForAnEmptyOne() => With(place =>
    {
        var mine = Library(place, withNotes: true);
        var folder = place.Folder("Documents");
        AddOtherThings(folder);
        AddOtherThings(place.Folder(@"Documents\Heracles"));
        Assert.Equal(new FolderChoice.NeedsAnEmptyFolder(), Decide(place, folder, mine));
    });

    [Fact]
    public void AFolderOfOtherThingsWithALibraryThatCannotBeReadIsStillJoined() => With(place =>
    {
        var mine = Library(place, withNotes: true);
        const string garbage = "what a service leaves while it is still bringing a file down";

        var folder = place.Folder("Documents");
        File.WriteAllText(Path.Combine(folder, "notes.txt"), "a list");
        File.WriteAllText(Path.Combine(folder, "library.heracles"), garbage);
        Assert.Equal(new FolderChoice.Join(folder), Decide(place, folder, mine));

        var other = place.Folder("Desktop");
        File.WriteAllText(Path.Combine(other, "notes.txt"), "a list");
        var inner = place.Folder(@"Desktop\Heracles");
        File.WriteAllText(Path.Combine(inner, "notes.txt"), "a list");
        File.WriteAllText(Path.Combine(inner, "library.heracles"), garbage);
        Assert.Equal(new FolderChoice.Join(inner), Decide(place, other, mine));
    });

    [Fact]
    public void ANewerLibraryFileIsJoined() => With(place =>
    {
        var mine = Library(place, withNotes: true);
        var theirs = Library(place, withNotes: true);
        var folder = place.Folder("Notes");
        Put(place, theirs, folder);
        Folders.MakeNewer(Folders.LibraryFile(folder));
        Assert.Equal(LibraryFileState.Newer, LookAt(place, folder).File?.State);
        Assert.Equal(new FolderChoice.Join(folder), Decide(place, folder, mine));
    });

    // What a round asks of Windows

    [Fact]
    public void AFilesNumberIsTheOneTheCoreGivesAndStaysWithTheFile() => With(place =>
    {
        var mine = Library(place, withNotes: true);
        var folder = place.Folder("Notes");
        Put(place, mine, folder);
        var file = Folders.LibraryFile(folder);
        var number = FolderFiles.FileNumber(file);
        Assert.NotNull(number);
        Assert.NotEqual(0UL, number);
        // The round compares the two: they must be one number.
        Assert.Equal(LookAt(place, folder).Mark?.Number, number);

        // Another file of the same bytes put in its place has another.
        var copy = Path.Combine(place.Root, "copy.heracles");
        File.Copy(file, copy);
        File.Move(copy, file, overwrite: true);
        Assert.NotEqual(number, FolderFiles.FileNumber(file));
        Assert.Null(FolderFiles.FileNumber(Path.Combine(folder, "nothing-here.heracles")));
    });

    [Fact]
    public void TwoSpellingsOfOneFolderAreOnePlace() => With(place =>
    {
        var folder = place.Folder("Notes");
        Assert.True(FolderFiles.SamePlace(folder, folder + Path.DirectorySeparatorChar));
        Assert.True(FolderFiles.SamePlace(folder, folder.ToUpperInvariant()));
        Assert.True(FolderFiles.SamePlace(null, null));
        Assert.False(FolderFiles.SamePlace(folder, null));
        Assert.False(FolderFiles.SamePlace(folder, Path.Combine(folder, "Heracles")));
        // A disk's own top keeps its separator: without it, it is another place.
        Assert.Equal(@"C:\", FolderFiles.Whole(@"C:\"));
    });
}
