using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Heracles.LibraryFolder;
using static Heracles.Tests.LibraryFolder.Folders;

namespace Heracles.Tests.LibraryFolder;

/// <summary>
/// The window of File ▸ Library Location…: what it says and offers as the
/// folder stands, and what its buttons do. The window is made and never
/// shown: a window on the screen takes the keyboard from whoever is at
/// the PC. The folder dialog is a stand-in that names a folder.
/// </summary>
public sealed class LibraryLocationWindowTests
{
    private static readonly TimeSpan AnHour = TimeSpan.FromHours(1);

    /// <summary>A PC that keeps its choice in a file of the test's own, and whose rounds only the test starts.</summary>
    private static (TestPC PC, LibraryFolderSetting Setting) Choosing(TestPlace place, string hardware, string name)
    {
        var pc = place.PC(new Device(hardware, name), null);
        var setting = new LibraryFolderSetting(Path.Combine(place.Root, $"setting-{Guid.NewGuid()}", LibraryFolderSetting.FileName));
        var device = pc.Device;
        var sync = place.Keep(new LibraryFolderSync(pc.Model, () => device, null, setting, pc.Outside, null, AnHour, AnHour));
        sync.WatchesFolder = false;
        pc.Model.LibraryFolder = sync;
        return (pc with { Sync = sync }, setting);
    }

    private static IEnumerable<FrameworkElement> Everything(DependencyObject root)
    {
        foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
        {
            if (child is FrameworkElement element) yield return element;
            foreach (var deeper in Everything(child)) yield return deeper;
        }
    }

    private static FrameworkElement? Find(Window window, string id) =>
        Everything(window).FirstOrDefault(element => AutomationProperties.GetAutomationId(element) == id);

    private static string? Says(Window window, string id) => Find(window, id) switch
    {
        TextBlock words => words.Text,
        TextBox box => box.Text,
        _ => null,
    };

    private static Button Button(Window window, string id) => Assert.IsType<Button>(Find(window, id));

    private static void Press(Window window, string id)
    {
        var button = Button(window, id);
        Assert.True(button.IsEnabled, $"{id} can be pressed");
        button.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
    }

    /// <summary>The window, choosing whatever folder the test names when asked for one.</summary>
    private static LibraryLocationWindow Window(TestPC pc, Func<string?> folder) =>
        new(pc.Sync) { AskForFolder = _ => folder() };

    [Fact]
    public void WithNoFolderItSaysTheLibraryIsOnThisPCAndOffersToChooseOne() => Run(place =>
    {
        var (a, _) = Choosing(place, "pc-a", "Study PC");
        var window = Window(a, () => null);

        Assert.Equal("Library Location", window.Title);
        Assert.Equal("On this PC only", Says(window, "LibraryLocationPath"));
        Assert.Null(Find(window, "LibraryLocationState"));
        Assert.True(Button(window, "LibraryLocationChoose").IsEnabled);
        Assert.True(Button(window, "LibraryLocationDone").IsEnabled);
        Assert.Null(Find(window, "LibraryLocationShow"));
        Assert.Null(Find(window, "LibraryLocationStop"));
        Assert.Null(Find(window, "LibraryLocationQuestion"));

        // The folder dialog put away with nothing chosen changes nothing.
        Press(window, "LibraryLocationChoose");
        Turn(0.2);
        Assert.Null(a.Sync.Folder);
        Assert.Equal("On this PC only", Says(window, "LibraryLocationPath"));
    });

    [Fact]
    public void ChoosingAnEmptyFolderShowsItAndThatItIsUpToDateAndStoppingForgetsIt() => Run(place =>
    {
        var (a, setting) = Choosing(place, "pc-a", "Study PC");
        a.Page("Garden plan");
        var folder = place.Folder("Shared");
        var window = Window(a, () => folder);

        Press(window, "LibraryLocationChoose");
        Assert.True(Until(() => !a.Sync.IsBusy && IsUpToDate(a.Sync.State), 60));

        Assert.Equal(folder, Says(window, "LibraryLocationPath"));
        Assert.StartsWith("Up to date. Last saved to the folder at ", Says(window, "LibraryLocationState"));
        Assert.Null(Find(window, "LibraryLocationNotice"));
        Assert.Null(Find(window, "LibraryLocationMadeInside"));
        Assert.Null(Find(window, "LibraryLocationTrial"));
        Assert.True(Button(window, "LibraryLocationShow").IsEnabled);
        Assert.True(File.Exists(LibraryFile(folder)));
        Assert.Equal(folder, setting.Folder);

        Press(window, "LibraryLocationStop");

        Assert.Null(a.Sync.Folder);
        Assert.Null(setting.Folder);
        Assert.Equal("On this PC only", Says(window, "LibraryLocationPath"));
        Assert.Null(Find(window, "LibraryLocationStop"));
        // The folder and everything in it are as they were.
        Assert.True(File.Exists(LibraryFile(folder)));
    });

    [Fact]
    public void AFolderOfOtherThingsIsSaidToHoldAHeraclesFolder() => Run(place =>
    {
        var (a, _) = Choosing(place, "pc-a", "Study PC");
        a.Page("Garden plan");
        var folder = place.Folder("Documents");
        File.WriteAllText(Path.Combine(folder, "notes.txt"), "a list of seeds");
        var window = Window(a, () => folder);

        Press(window, "LibraryLocationChoose");
        Assert.True(Until(() => !a.Sync.IsBusy && IsUpToDate(a.Sync.State), 60));

        Assert.Equal(Path.Combine(folder, "Heracles"), Says(window, "LibraryLocationPath"));
        Assert.Equal("The library is kept in a folder named Heracles inside the one you chose.", Says(window, "LibraryLocationMadeInside"));
    });

    [Fact]
    public void AFolderWhoseHeraclesFolderHoldsOtherThingsIsSaidToNeedAnEmptyOne() => Run(place =>
    {
        var (a, _) = Choosing(place, "pc-a", "Study PC");
        a.Page("Garden plan");
        var folder = place.Folder("Documents");
        File.WriteAllText(Path.Combine(folder, "notes.txt"), "a list of seeds");
        File.WriteAllText(Path.Combine(place.Folder(@"Documents\Heracles"), "more.txt"), "another list");
        var window = Window(a, () => folder);

        Press(window, "LibraryLocationChoose");
        Assert.True(Until(() => Find(window, "LibraryLocationNotice") is not null, 60));

        Assert.Equal(LibraryLocationWindow.NeedsAnEmptyFolder, Says(window, "LibraryLocationNotice"));
        Assert.Null(a.Sync.Folder);
        Assert.Equal("On this PC only", Says(window, "LibraryLocationPath"));
    });

    [Fact]
    public void AFolderThatHoldsAnotherLibraryIsAskedAboutAndAddingKeepsBoth() => Run(place =>
    {
        var (a, _) = Choosing(place, "pc-a", "Study PC");
        var (b, _) = Choosing(place, "pc-b", "Kitchen PC");
        a.Page("Garden plan");
        b.Page("Shopping list");
        var folder = place.Folder("Shared");
        Wait(a.Sync.Choose(folder));
        var window = Window(b, () => folder);

        Press(window, "LibraryLocationChoose");
        Assert.True(Until(() => Find(window, "LibraryLocationQuestion") is not null, 60));

        Assert.Equal("This folder already holds a Heracles library.", Says(window, "LibraryLocationQuestion"));
        Assert.Equal(folder, Says(window, "LibraryLocationPath"));
        Assert.Equal(LibraryLocationWindow.AddMineSays, Says(window, "LibraryLocationAddMineSays"));
        Assert.Equal(LibraryLocationWindow.UseThatSays, Says(window, "LibraryLocationUseThatSays"));
        // Adding is the answer Enter gives; Escape only puts the window away.
        Assert.True(Button(window, "LibraryLocationAddMine").IsDefault);
        Assert.Equal("Add This PC's Notes to It", Button(window, "LibraryLocationAddMine").Content);
        Assert.False(Button(window, "LibraryLocationUseThat").IsDefault);
        Assert.True(Button(window, "LibraryLocationDone").IsCancel);
        Assert.True(Button(window, "LibraryLocationCancel").IsEnabled);
        Assert.Null(Find(window, "LibraryLocationChoose"));

        Press(window, "LibraryLocationAddMine");
        Assert.True(Until(() => !b.Sync.IsBusy && IsUpToDate(b.Sync.State), 60));

        Assert.Null(Find(window, "LibraryLocationQuestion"));
        Assert.Equal(folder, Says(window, "LibraryLocationPath"));
        Assert.Null(Find(window, "LibraryLocationSetAside"));
        var onB = b.Titles();
        Assert.Contains("Garden plan", onB);
        Assert.Contains("Shopping list", onB);
    });

    [Fact]
    public void UsingThatLibrarySaysWhereThisPCsNotesWereSetAside() => Run(place =>
    {
        var (a, _) = Choosing(place, "pc-a", "Study PC");
        var (b, _) = Choosing(place, "pc-b", "Kitchen PC");
        a.Page("Garden plan");
        b.Page("Shopping list");
        var folder = place.Folder("Shared");
        Wait(a.Sync.Choose(folder));
        var window = Window(b, () => folder);
        Press(window, "LibraryLocationChoose");
        Assert.True(Until(() => Find(window, "LibraryLocationQuestion") is not null, 60));

        Press(window, "LibraryLocationUseThat");
        Assert.True(Until(() => !b.Sync.IsBusy && IsUpToDate(b.Sync.State), 60));

        Assert.Equal("This PC's notes were set aside at:", Says(window, "LibraryLocationSetAsideSays"));
        var aside = Says(window, "LibraryLocationSetAside");
        Assert.NotNull(aside);
        Assert.True(File.Exists(aside));
        Assert.DoesNotContain("Shopping list", b.Titles());
    });

    [Fact]
    public void CancellingTheQuestionGoesBackToWhereTheLibraryWas() => Run(place =>
    {
        var (a, _) = Choosing(place, "pc-a", "Study PC");
        var (b, setting) = Choosing(place, "pc-b", "Kitchen PC");
        a.Page("Garden plan");
        b.Page("Shopping list");
        var folder = place.Folder("Shared");
        Wait(a.Sync.Choose(folder));
        var window = Window(b, () => folder);
        Press(window, "LibraryLocationChoose");
        Assert.True(Until(() => Find(window, "LibraryLocationQuestion") is not null, 60));

        Press(window, "LibraryLocationCancel");
        Assert.True(Until(() => Find(window, "LibraryLocationQuestion") is null));

        Assert.Equal("On this PC only", Says(window, "LibraryLocationPath"));
        Assert.Null(setting.Folder);
        Assert.Null(b.Sync.Pending);
    });

    [Fact]
    public void ATrialRunSaysSoAndOffersNoOtherFolder() => Run(place =>
    {
        var given = place.Folder("Given");
        var pc = place.PC(new Device("pc-a", "Study PC"), null);
        var device = pc.Device;
        var sync = place.Keep(new LibraryFolderSync(pc.Model, () => device, given, null, pc.Outside, null, AnHour, AnHour, trial: true));
        sync.WatchesFolder = false;
        Wait(sync.Launch()!);
        var window = new LibraryLocationWindow(sync) { AskForFolder = _ => place.Folder("Elsewhere") };

        Assert.Equal(given, Says(window, "LibraryLocationPath"));
        Assert.Equal("This is a trial run. It uses only the folder it was started with.", Says(window, "LibraryLocationTrial"));
        Assert.False(Button(window, "LibraryLocationChoose").IsEnabled);
        Assert.False(Button(window, "LibraryLocationStop").IsEnabled);
        Assert.True(Button(window, "LibraryLocationDone").IsEnabled);
        sync.StopWatching();
    });

    [Fact]
    public void WhileAFolderIsLookedAtTheWindowSaysSoAndItsButtonsWait() => Run(place =>
    {
        var pc = place.PC(new Device("pc-a", "Study PC"), null);
        var entered = new Box<bool>(false);
        var letGo = new Box<bool>(false);
        var real = FolderCore.Real(pc.Store);
        var device = pc.Device;
        var sync = place.Keep(new LibraryFolderSync(
            pc.Model, () => device, null, null, pc.Outside,
            real with
            {
                Look = (folder, privateDir, seen, readAnyway) =>
                {
                    entered.Value = true;
                    var waited = System.Diagnostics.Stopwatch.StartNew();
                    while (!letGo.Value && waited.Elapsed < TimeSpan.FromSeconds(60)) Thread.Sleep(10);
                    return real.Look(folder, privateDir, seen, readAnyway);
                },
            },
            AnHour, AnHour));
        sync.WatchesFolder = false;
        var folder = place.Folder("Shared");
        var window = new LibraryLocationWindow(sync) { AskForFolder = _ => folder };

        Press(window, "LibraryLocationChoose");
        Assert.True(Until(() => entered.Value));

        Assert.Equal("Looking at the folder…", Says(window, "LibraryLocationState"));
        Assert.False(Button(window, "LibraryLocationChoose").IsEnabled);
        // Done is never off: the window can always be put away while the folder is slow.
        Assert.True(Button(window, "LibraryLocationDone").IsEnabled);

        letGo.Value = true;
        Assert.True(Until(() => !sync.IsBusy && IsUpToDate(sync.State), 60));
        Assert.True(Button(window, "LibraryLocationChoose").IsEnabled);
        Assert.Equal(folder, Says(window, "LibraryLocationPath"));
        sync.StopWatching();
    });
}
