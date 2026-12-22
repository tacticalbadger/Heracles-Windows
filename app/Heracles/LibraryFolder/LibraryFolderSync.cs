using System.Globalization;
using Heracles.Model;

namespace Heracles.LibraryFolder;

/// <summary>How the library's folder stands, as the window and the sidebar say it.</summary>
internal abstract record FolderState
{
    private FolderState()
    {
    }

    public sealed record Off : FolderState;

    public sealed record UpToDate(DateTimeOffset At) : FolderState;

    public sealed record Saving : FolderState;

    public sealed record TakingIn : FolderState;

    public sealed record Unreachable(DateTimeOffset Since) : FolderState;

    public sealed record Newer : FolderState;

    public sealed record Different(LibraryFile File) : FolderState;

    /// <summary>Set aside, and this PC's library written in its place.</summary>
    public sealed record Unreadable : FolderState;

    public sealed record NotJoined(string Why) : FolderState;
}

/// <summary>
/// The library kept in a folder: the state of it, and the rounds that keep
/// this PC's working copy and the folder's library file in step.
///
/// A round is look, take in, write, carry, in that order. Everything that
/// touches the folder runs off the thread that draws, one call at a time,
/// on the round's own queue. Only the join runs on the thread that draws,
/// after the editors have handed over, so that nothing typed can come
/// between.
///
/// Everything here but what is said to be for any thread is used on the
/// thread that made it, the one that draws: a call that waits comes back to
/// that thread, as the dispatcher has it.
/// </summary>
internal sealed partial class LibraryFolderSync : IDisposable
{
    private FolderState state = new FolderState.Off();
    private string? folder;
    private string? setAside;
    private string? madeInside;
    private PendingChoice? pending;
    private bool isBusy;
    private bool isLooking;

    /// <summary>Something the window or the sidebar shows has changed.</summary>
    public event Action? Changed;

    private void Set<T>(ref T field, T value)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return;
        field = value;
        Changed?.Invoke();
    }

    public FolderState State
    {
        get => state;
        private set => Set(ref state, value);
    }

    public string? Folder
    {
        get => folder;
        private set => Set(ref folder, value);
    }

    /// <summary>Goes up each time a round brings pictures or PDFs here. Tests read it.</summary>
    public int Arrivals { get; private set; }

    // What the window shows of a choice: see LibraryFolderSync.Asking.cs.

    /// <summary>Where "Use That Library" set this PC's notes aside, for the window to show. Null until it has.</summary>
    public string? SetAside
    {
        get => setAside;
        private set => Set(ref setAside, value);
    }

    /// <summary>The folder the last choice made inside the one chosen, for the window to say so.</summary>
    public string? MadeInside
    {
        get => madeInside;
        private set => Set(ref madeInside, value);
    }

    /// <summary>
    /// A folder chosen that holds another library, waiting for the answer
    /// to the window's question. Nothing is kept or written meanwhile.
    /// </summary>
    public PendingChoice? Pending
    {
        get => pending;
        internal set => Set(ref pending, value);
    }

    /// <summary>True while a choice or an answer is being carried out.</summary>
    public bool IsBusy
    {
        get => isBusy;
        private set => Set(ref isBusy, value);
    }

    /// <summary>True while a choice or an answer looks at the folder.</summary>
    public bool IsLooking
    {
        get => isLooking;
        private set => Set(ref isLooking, value);
    }

    /// <summary>
    /// True when the window was put away while a choice or an answer was
    /// being made: a question that comes of it is not left waiting unseen.
    /// </summary>
    internal bool SheetClosedWhileBusy { get; set; }

    internal sealed record PendingChoice(string Folder, string? MadeInside);

    private readonly AppModel model;

    /// <summary>Makes this PC's Device. Called once, when a folder is first used or chosen.</summary>
    private readonly Func<Device> makeDevice;

    /// <summary>This PC's Device, once it has been made: see <see cref="ThisDevice"/>.</summary>
    private Device? device;

    private readonly LibraryFolderSetting? setting;
    private readonly FolderOutside outside;
    private readonly FolderCore core;

    /// <summary>How something made on another thread reaches the thread this belongs to.</summary>
    private readonly Action<Action> post;

    /// <summary>
    /// True in a run with HERACLES_DATA_DIR set: it uses only the folder
    /// HERACLES_LIBRARY_FOLDER names, which it was made with. Choosing and
    /// answering work for that folder alone, and stopping does nothing.
    /// </summary>
    public bool Trial { get; }

    /// <summary>The one folder a trial run may use, or null.</summary>
    private readonly string? trialFolder;

    /// <summary>
    /// Which use of a folder a round belongs to. It goes up each time the
    /// folder changes, and a round begun under another goes no further.
    /// </summary>
    private readonly FolderTurn turn = new();

    /// <summary>How long after the last change a round starts, and how often one starts besides.</summary>
    private readonly TimeSpan afterAChange;
    private readonly TimeSpan every;

    /// <summary>
    /// Whether the folder is watched once the rounds have started. A test
    /// turns it off to leave the rounds to the tick.
    /// </summary>
    internal bool WatchesFolder { get; set; } = true;

    /// <summary>How many rounds have begun. Tests read it.</summary>
    internal int RoundsRun { get; private set; }

    /// <summary>The round's own place off the thread that draws.</summary>
    private readonly FolderQueue queue = new();

    /// <summary>Whether the library has changed since the last write.</summary>
    internal RoundChanges Changes { get; } = new();

    private readonly Store store;
    private readonly ulong subscription;

    // What the rounds remember from one to the next.

    /// <summary>
    /// The mark of the folder's file as last taken in or written. The file
    /// is read again when its mark is not this one.
    /// </summary>
    internal FileMark? Seen { get; set; }

    /// <summary>When the folder's file was last read, whether or not it looked changed.</summary>
    private DateTimeOffset? lastRead;

    /// <summary>The id of the library file this PC last wrote, and of the one it last joined.</summary>
    internal string? LastWritten { get; private set; }

    internal string? LastJoined { get; private set; }

    /// <summary>
    /// True while this PC holds something the folder's file lacks that no
    /// change of the person's has said: what a join found it ahead with.
    /// </summary>
    internal bool OwesTheFolder { get; private set; }

    /// <summary>When the folder's file was first found unreadable, while it still is.</summary>
    private DateTimeOffset? unreadableSince;

    /// <summary>When the folder was first found out of reach, while it still is.</summary>
    private DateTimeOffset? unreachableSince;

    /// <summary>What the last round that failed said in the log, so that the same thing is not said every minute.</summary>
    private string? lastFailure;

    // One round at a time.
    private bool running;
    private bool again;
    private readonly List<TaskCompletionSource> waiting = [];

    /// <summary>Those waiting for no round to be running.</summary>
    private readonly List<TaskCompletionSource> idle = [];

    /// <summary>True once the round under way has begun to join.</summary>
    private bool joinedThisRound;

    /// <param name="device">
    /// Makes this PC's Device. It is made when it is first needed, on the
    /// round's queue, so that a run with no folder never reads the PC's
    /// name or its id.
    /// </param>
    /// <param name="post">
    /// How something made on another thread reaches the thread that owns
    /// this. Left out, it is the synchronization context current now (the
    /// dispatcher, in the app).
    /// </param>
    public LibraryFolderSync(
        AppModel model, Func<Device> device, string? folder, LibraryFolderSetting? setting = null,
        FolderOutside? outside = null, FolderCore? core = null, TimeSpan? afterAChange = null, TimeSpan? every = null,
        bool trial = false, Action<Action>? post = null)
    {
        this.model = model;
        makeDevice = device;
        this.folder = folder is null ? null : FolderFiles.Whole(folder);
        this.setting = setting;
        this.outside = outside ?? FolderOutside.Real;
        this.core = core ?? FolderCore.Real(model.Store);
        Trial = trial;
        trialFolder = trial ? this.folder : null;
        this.afterAChange = afterAChange ?? AfterAChange;
        this.every = every ?? Every;
        if (post is null)
        {
            var context = SynchronizationContext.Current;
            post = context is null ? action => action() : action => context.Post(_ => action(), null);
        }
        this.post = post;
        store = model.Store;
        subscription = store.Subscribe(Changes);
        watcher = new FolderWatcher(() => this.post(() => Go(FolderMayHaveChanged)));
    }

    /// <summary>The app is going: nothing more is watched, timed or heard.</summary>
    public void Dispose()
    {
        StopWatching();
        watcher.Dispose();
        store.Unsubscribe(subscription);
    }

    /// <summary>
    /// This PC as the core is told it. Made the first time a folder is
    /// used or chosen, off the thread that draws, and kept.
    /// </summary>
    private async Task<Device> ThisDevice()
    {
        if (device is not null) return device;
        var made = await queue.Run(makeDevice);
        device ??= made;
        return device;
    }

    /// <summary>
    /// Start something that is not waited for. Whatever it throws is
    /// written in the log: nothing about the folder is ever put on the
    /// screen unasked, and nothing of it ends the app.
    /// </summary>
    private static void Go(Func<Task> work)
    {
        _ = Guarded();

        async Task Guarded()
        {
            try { await work(); }
            catch (Exception error) when (error is not (OutOfMemoryException or StackOverflowException))
            {
                Log.Error("folder: something that was not waited for failed", error);
            }
        }
    }

    /// <summary>
    /// One round: look, take in, write, carry. The task ends when it is
    /// over. A round asked for while one runs is run once after it.
    /// </summary>
    public async Task Round()
    {
        if (running)
        {
            again = true;
            var asked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            waiting.Add(asked);
            await asked.Task;
            return;
        }
        running = true;
        await OneRound();
        while (again)
        {
            again = false;
            // Those who asked during the last round are answered by this one.
            var answered = waiting.ToList();
            waiting.Clear();
            await OneRound();
            foreach (var asked in answered) asked.TrySetResult();
        }
        running = false;
        // A round that was under way when the folder stopped being used
        // says nothing of it.
        if (Folder is null) Show(new FolderState.Off());
        var finished = idle.ToList();
        idle.Clear();
        foreach (var waiter in finished) waiter.TrySetResult();
        // A folder that was gone and is back, or one that was chosen, is
        // watched afresh.
        if (watching && WatchesFolder) watcher.Watch(Folder);
    }

    /// <summary>
    /// One round, and after one that joined, the check that nothing made
    /// meanwhile was missed: see <see cref="CheckAfterAJoin"/>.
    /// </summary>
    private async Task OneRound()
    {
        RoundsRun++;
        joinedThisRound = false;
        try { await RunOneRound(); }
        // The round answers for everything it does. What gets past it is
        // a fault of the app's, said in the log, and the rounds go on.
        catch (Exception error) when (error is not (OutOfMemoryException or StackOverflowException))
        {
            Log.Error("folder: a round ended in a way it has no words for", error);
        }
        if (joinedThisRound) await CheckAfterAJoin();
    }

    /// <summary>The task ends once no round is running.</summary>
    internal Task UntilNoRoundRuns()
    {
        if (!running) return Task.CompletedTask;
        var waiter = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        idle.Add(waiter);
        return waiter.Task;
    }

    /// <summary>
    /// Use this folder, or none. Everything the rounds remembered about the
    /// last one is forgotten: it belonged to that folder alone.
    /// </summary>
    private void Use(string? folder, string? madeInside = null, string? setAside = null)
    {
        // A round under way belonged to the folder before.
        turn.Next();
        Folder = folder;
        MadeInside = madeInside;
        SetAside = setAside;
        Seen = null;
        lastRead = null;
        LastWritten = null;
        LastJoined = null;
        OwesTheFolder = false;
        unreadableSince = null;
        unreachableSince = null;
        standing = null;
    }

    // What the round may change

    internal void Show(FolderState shown)
    {
        if (givenUp) return;
        State = shown;
    }

    private void CountArrival()
    {
        Arrivals++;
        // What shows a picture or a PDF that had not arrived asks for it again.
        model.FilesArrived();
    }

    // What is said

    public const string OnThisPCOnly = "The library is kept on this PC only.";
    public const string Looking = "Looking at the folder…";
    public const string HoldsAnother = "This folder already holds a Heracles library.";

    /// <summary>The line for the foot of the sidebar, or null when there is nothing to say there.</summary>
    public string? Attention
    {
        get
        {
            // A question left waiting, as a trial run's launch may leave one.
            if (Pending is not null && !IsBusy) return Line;
            return State is FolderState.Off or FolderState.UpToDate or FolderState.Saving or FolderState.TakingIn ? null : Line;
        }
    }

    /// <summary>The line for the window.</summary>
    public string Line
    {
        get
        {
            // While an answer is carried out, the round's own words.
            if (Pending is not null && !IsBusy) return HoldsAnother;
            return State switch
            {
                // A folder in use, of which no round has spoken yet.
                FolderState.Off => Folder is null ? OnThisPCOnly : Looking,
                FolderState.UpToDate upToDate =>
                    $"Up to date. Last saved to the folder at {upToDate.At.ToLocalTime().ToString("t", CultureInfo.CurrentCulture)}.",
                FolderState.Saving => "Saving to the folder…",
                FolderState.TakingIn => "Taking in changes…",
                FolderState.Unreachable =>
                    "The folder can't be reached. Your notes are safe on this PC and will be saved to the folder when it is back.",
                FolderState.Newer =>
                    "The folder's library was written by a newer version of Heracles. Update Heracles on this PC to carry on sharing it.",
                FolderState.Different => HoldsAnother,
                FolderState.Unreadable =>
                    "The library file in the folder couldn't be read. It has been set aside, and this PC's library saved in its place.",
                FolderState.NotJoined => "The folder's library couldn't be taken in. Nothing was changed on this PC or in the folder.",
                _ => "",
            };
        }
    }
}

/// <summary>
/// A queue of the round's own, for the calls that touch the folder: they
/// can wait on a disk or a service, and the thread that draws never does.
/// One call at a time, in the order they were asked for. For any thread.
/// </summary>
internal sealed class FolderQueue
{
    private readonly object gate = new();
    private Task last = Task.CompletedTask;

    public Task<T> Run<T>(Func<T> work)
    {
        lock (gate)
        {
            // Whatever became of the call before, this one runs after it.
            var next = last.ContinueWith(_ => work(), CancellationToken.None, TaskContinuationOptions.DenyChildAttach, TaskScheduler.Default);
            last = next;
            return next;
        }
    }

    public Task Run(Action work) => Run(() =>
    {
        work();
        return true;
    });
}

/// <summary>
/// Which use of a folder it is: a count that goes up each time the folder
/// changes. Read from any thread, so that work already on the round's
/// queue sees a stop made on the thread that draws.
/// </summary>
internal sealed class FolderTurn
{
    /// <summary>Thrown when the folder changed since a round began.</summary>
    public sealed class MovedOn : Exception;

    private int count;

    public int Now => Volatile.Read(ref count);

    public void Next() => Interlocked.Increment(ref count);

    /// <summary>Go on only if the folder is still the one of <paramref name="turn"/>.</summary>
    public void Check(int turn)
    {
        if (Now != turn) throw new MovedOn();
    }
}

/// <summary>
/// Whether the library has changed since the last write, as the store's
/// change feed says. The round's own joins are not changes of this kind.
/// For any thread: the core calls it on whichever thread made the write.
/// </summary>
internal sealed class RoundChanges : ChangeObserver
{
    private readonly object gate = new();
    private bool changed;
    private bool ignoring;
    private Action? told;

    public void OnChanges(Change[] changes)
    {
        Action? tell;
        lock (gate)
        {
            if (ignoring) return;
            changed = true;
            tell = told;
        }
        tell?.Invoke();
    }

    /// <summary>Called, on the thread that made it, after each change of this kind.</summary>
    public void Tell(Action? told)
    {
        lock (gate) this.told = told;
    }

    public bool Any
    {
        get
        {
            lock (gate) return changed;
        }
    }

    public void Forget()
    {
        lock (gate) changed = false;
    }

    /// <summary>Changes made while <paramref name="work"/> runs are not counted.</summary>
    public T Ignoring<T>(Func<T> work)
    {
        lock (gate) ignoring = true;
        try { return work(); }
        finally
        {
            lock (gate) ignoring = false;
        }
    }
}
