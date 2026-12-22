using System.Diagnostics;
using System.Windows.Threading;
using Heracles.LibraryFolder;
using Xunit.Abstractions;
using static Heracles.Tests.LibraryFolder.Folders;

namespace Heracles.Tests.LibraryFolder;

/// <summary>
/// A test that measures. It is skipped unless <c>HERACLES_MEASURE</c> is
/// 1: in the ordinary run other tests want the views' thread at the same
/// time, and the number would say more about them than about a round.
/// </summary>
public sealed class MeasuredFactAttribute : FactAttribute
{
    public const string Variable = "HERACLES_MEASURE";

    public MeasuredFactAttribute()
    {
        if (Environment.GetEnvironmentVariable(Variable) != "1")
        {
            Skip = $"Set {Variable}=1 to measure how long a round holds the thread that draws.";
        }
    }
}

/// <summary>
/// How much of the thread that draws a round with nothing to do takes,
/// with a library of some size: 2,000 pages of about 2 KB in 20 sections,
/// and 10 lists of 20 tasks, as the core's own measurement
/// (core/tests/folder_size.rs) makes it. The design's limit is 20 ms. The
/// Mac's LibraryFolderLimitTests.swift.
///
/// It is measured as the longest wait the thread makes something wait
/// during the round: another thread asks it, every thousandth of a second
/// or so, to note the time, and the longest it took to answer is the
/// number. Each round's number is taken, and the best of five is the one
/// judged, so that other work on the machine counts as little as it can.
///
/// Run it by itself, built for release:
/// <c>$env:HERACLES_MEASURE = 1; dotnet test -c Release --filter LibraryFolderLimitTests</c>.
/// </summary>
public sealed class LibraryFolderLimitTests(ITestOutputHelper output)
{
    private const int Sections = 20;
    private const int PagesPerSection = 100;
    private const int Lists = 10;
    private const int TasksPerList = 20;
    private const int Runs = 5;
    private const double Limit = 20;

    /// <summary>Words a page is made of, so that no two pages say the same.</summary>
    private static readonly string[] Words =
    [
        "harbour", "lantern", "orchard", "granite", "meadow", "copper", "willow", "ember", "quarry", "thistle", "saffron",
        "beacon", "hollow", "juniper", "cobalt", "marsh",
    ];

    /// <summary>A paragraph of about 2 KB, different for each page.</summary>
    private static string AboutTwoKilobytes(int page)
    {
        var text = new System.Text.StringBuilder($"Page {page}.");
        long word = page * 7;
        while (text.Length < 2000)
        {
            text.Append(' ').Append(Words[word % Words.Length]);
            word = (word * 5 + 1) % 1_000_003;
        }
        return text.ToString();
    }

    /// <summary>The library, made in the PC's own store.</summary>
    private static void Fill(TestPC pc)
    {
        var store = pc.Store;
        var number = 0;
        for (var section = 0; section < Sections; section++)
        {
            var made = store.CreateNote(new NewNote(Kind: NoteKind.Section, Title: $"Section {section + 1}"));
            for (var page = 0; page < PagesPerSection; page++)
            {
                number++;
                store.CreateNote(new NewNote(
                    Kind: NoteKind.Page, ParentId: made.Id, Title: $"Page {number}", Content: Paragraph(AboutTwoKilobytes(number))));
            }
        }
        for (var list = 0; list < Lists; list++)
        {
            var made = store.CreateNote(new NewNote(Kind: NoteKind.TodoList, Title: $"List {list + 1}"));
            var column = store.ListColumns(made.Id)[0];
            for (var task = 0; task < TasksPerList; task++)
            {
                store.CreateTask(new NewTask(TodoListId: made.Id, ColumnId: column.Id, Title: $"Task {task + 1}"));
            }
        }
    }

    /// <summary>
    /// The longest the views' thread kept something waiting while the task
    /// ran, in milliseconds, and how many times it was asked.
    /// </summary>
    private static (double Milliseconds, int Asked) LongestHold(Func<Task> work)
    {
        var dispatcher = Dispatcher.CurrentDispatcher;
        var longest = 0.0;
        var asked = 0;
        using var stop = new CancellationTokenSource();
        var asking = new Thread(() =>
        {
            while (!stop.IsCancellationRequested)
            {
                var sent = Stopwatch.GetTimestamp();
                try
                {
                    dispatcher.Invoke(
                        () =>
                        {
                            longest = Math.Max(longest, Stopwatch.GetElapsedTime(sent).TotalMilliseconds);
                            asked++;
                        },
                        DispatcherPriority.Send, stop.Token);
                }
                catch (OperationCanceledException) { return; }
                // Half a thousandth of a second, counted and not slept:
                // Windows lets a thread sleep no less than a hundredth or so.
                var waited = Stopwatch.GetTimestamp();
                while (Stopwatch.GetElapsedTime(waited) < TimeSpan.FromMilliseconds(0.5)) Thread.SpinWait(50);
            }
        })
        {
            IsBackground = true,
        };
        asking.Start();
        try
        {
            // The thread turns until the work is over, and sleeps only
            // when it has nothing to do: a wait that slept between looks
            // would itself be the longest hold measured.
            var running = work();
            var frame = new DispatcherFrame();
            running.ContinueWith(_ => dispatcher.BeginInvoke(DispatcherPriority.Send, () => frame.Continue = false), TaskScheduler.Default);
            Dispatcher.PushFrame(frame);
            running.GetAwaiter().GetResult();
        }
        finally
        {
            stop.Cancel();
            // The thread may be waiting for this one: let it be answered.
            while (!asking.Join(5)) Tests.Editor.Views.Pump();
        }
        return (longest, asked);
    }

    [MeasuredFact]
    public void ARoundWithNothingToDoHoldsTheViewsThreadUnderTwentyMilliseconds() => Run(place =>
    {
        var folder = place.Folder("Library");
        var a = place.PC(new Device("pc-a", "Study PC"), folder);
        var filling = Stopwatch.StartNew();
        Fill(a);
        filling.Stop();

        // The first round writes the library to the folder, and the next
        // two let whatever that stirred settle. None of them is measured.
        var writing = Stopwatch.StartNew();
        Wait(a.Sync.Round(), 300);
        writing.Stop();
        Wait(a.Sync.Round());
        Wait(a.Sync.Round());
        var size = new FileInfo(LibraryFile(folder)).Length;
        Assert.True(size > 0);

        var holds = new List<double>();
        var askings = new List<int>();
        var walls = new List<double>();
        var roundsBefore = a.Sync.RoundsRun;
        for (var run = 0; run < Runs; run++)
        {
            var wall = Stopwatch.StartNew();
            var hold = LongestHold(a.Sync.Round);
            walls.Add(wall.Elapsed.TotalMilliseconds);
            holds.Add(hold.Milliseconds);
            askings.Add(hold.Asked);
        }
        var best = holds.Min();

        output.WriteLine(
            $"a round with nothing to do, {Sections * PagesPerSection} pages in {Sections} sections, {Lists} lists of {TasksPerList} tasks");
        output.WriteLine($"  making the library: {filling.Elapsed.TotalSeconds:0.0} s; the first round, writing {size / 1024} KB: {writing.Elapsed.TotalSeconds:0.00} s");
        output.WriteLine($"  longest hold of the views' thread, each of {Runs} rounds: {string.Join(", ", holds.Select(hold => $"{hold:0.0} ms"))}");
        output.WriteLine($"  each round from start to end: {string.Join(", ", walls.Select(wall => $"{wall:0} ms"))}");
        output.WriteLine($"  times the thread was asked in each: {string.Join(", ", askings)}");
        output.WriteLine($"  best of {Runs}: {best:0.0} ms (limit {Limit} ms)");

        Assert.Equal(roundsBefore + Runs, a.Sync.RoundsRun);
        Assert.True(IsUpToDate(a.Sync.State));
        // A thread never asked would make the whole round one wait.
        Assert.All(askings, asked => Assert.True(asked > 0, "the thread was asked during every round"));
        Assert.True(best < Limit, $"the views' thread was held {best:0.0} ms, best of {Runs}");
    });
}

/// <summary>
/// The folder check's own refusal: its data and library folders must be
/// inside its folder of turns. The Mac's FolderCheckTests.swift.
/// </summary>
public sealed class FolderCheckTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), $"folder-check-tests-{Guid.NewGuid()}");
    private readonly string turns;
    private readonly string outside;

    public FolderCheckTests()
    {
        turns = Path.Combine(root, "turns");
        outside = Path.Combine(root, "outside");
        Directory.CreateDirectory(Path.Combine(turns, "a-data"));
        Directory.CreateDirectory(Path.Combine(turns, "library"));
        Directory.CreateDirectory(outside);
    }

    public void Dispose()
    {
        try { Directory.Delete(root, recursive: true); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    private string? Refusal(string? data, string? library, string role = "a", string? folderOfTurns = null) => FolderCheck.Refusal(
        [FolderCheck.Argument, role, folderOfTurns ?? turns],
        name => name switch
        {
            "HERACLES_DATA_DIR" => data,
            "HERACLES_LIBRARY_FOLDER" => library,
            _ => null,
        });

    [Fact]
    public void FoldersInsideTheFolderOfTurnsAreAccepted()
    {
        Assert.Null(Refusal(Path.Combine(turns, "a-data"), Path.Combine(turns, "library")));
        Assert.Null(Refusal(Path.Combine(turns, "b-data"), Path.Combine(turns, "library"), "b"));
        // Another spelling of the same place is the same place.
        Assert.Null(Refusal(Path.Combine(turns.ToUpperInvariant(), "a-data"), Path.Combine(turns, "library") + Path.DirectorySeparatorChar));
    }

    [Fact]
    public void AnEverydayRunIsRefused()
    {
        // No library of its own: it would be the person's.
        Assert.Contains("needs a library of its own", Refusal(null, Path.Combine(turns, "library")));
        Assert.Contains("needs a library of its own", Refusal("", Path.Combine(turns, "library")));
    }

    [Fact]
    public void AFolderOutsideTheFolderOfTurnsIsRefused()
    {
        Assert.NotNull(Refusal(outside, Path.Combine(turns, "library")));
        Assert.NotNull(Refusal(Path.Combine(turns, "a-data"), outside));
        // A path that climbs out of the folder of turns leads outside it.
        Assert.NotNull(Refusal(Path.Combine(turns, "..", "outside"), Path.Combine(turns, "library")));
        Assert.NotNull(Refusal(Path.Combine(turns, "a-data"), Path.Combine(turns, "..", "outside")));
        // Nor is the folder of turns itself a place for either.
        Assert.NotNull(Refusal(turns, Path.Combine(turns, "library")));
        // A folder whose name only begins like it is another folder.
        Assert.NotNull(Refusal(turns + "-other", Path.Combine(turns, "library")));
    }

    [Fact]
    public void ALinkInsideTheFolderOfTurnsThatLeadsOutsideIsRefused()
    {
        // A junction, which Windows lets anyone make.
        var link = Path.Combine(turns, "elsewhere");
        using (var made = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd.exe", $"/c mklink /J \"{link}\" \"{outside}\"")
        {
            CreateNoWindow = true,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        })!)
        {
            made.WaitForExit();
            Assert.Equal(0, made.ExitCode);
        }
        try
        {
            Assert.NotNull(new DirectoryInfo(link).LinkTarget);
            Assert.NotNull(Refusal(link, Path.Combine(turns, "library")));
            Assert.NotNull(Refusal(Path.Combine(link, "a-data"), Path.Combine(turns, "library")));
            Assert.NotNull(Refusal(Path.Combine(turns, "a-data"), link));
            // The folders that are really inside are still accepted.
            Assert.Null(Refusal(Path.Combine(turns, "a-data"), Path.Combine(turns, "library")));
        }
        finally
        {
            // The link alone: what it leads to is not this folder's to remove.
            Directory.Delete(link);
        }
    }

    [Fact]
    public void TheRolesAndTheirFoldersAreChecked()
    {
        var data = Path.Combine(turns, "a-data");
        var library = Path.Combine(turns, "library");
        Assert.NotNull(Refusal(data, library, "c"));
        Assert.NotNull(Refusal(data, null));
        Assert.NotNull(Refusal(data, library, folderOfTurns: Path.Combine(root, "not there")));
        // The look at a library after quitting uses no folder.
        Assert.Null(Refusal(data, null, "check"));
        Assert.Null(Refusal(data, "", "check"));
        Assert.NotNull(Refusal(data, library, "check"));
        // And an argument with nothing after it names no check at all.
        Assert.NotNull(FolderCheck.Refusal([FolderCheck.Argument], _ => data));
        Assert.Null(FolderCheck.Given(["--new-window"]));
        Assert.Equal(("b", turns), FolderCheck.Given(["--new-window", FolderCheck.Argument, "b", turns]));
    }
}
