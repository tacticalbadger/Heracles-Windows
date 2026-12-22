namespace Heracles.LibraryFolder;

// What starts a round by itself, as the design's "When things happen" sets
// it out: the folder changing, every minute besides, a while after the
// last change made here, the app left or brought forward, the PC going to
// sleep or waking; and the last round, before quitting.
internal sealed partial class LibraryFolderSync
{
    /// <summary>How long after the last change made on this PC a round starts.</summary>
    public static readonly TimeSpan AfterAChange = TimeSpan.FromSeconds(5);

    /// <summary>How often a round starts whatever happens.</summary>
    public static readonly TimeSpan Every = TimeSpan.FromSeconds(60);

    /// <summary>How long quitting waits for the last round.</summary>
    public static readonly TimeSpan LastRoundLimit = TimeSpan.FromSeconds(10);

    // What starts a round by itself.

    /// <summary>True between <see cref="Start"/> and <see cref="StopWatching"/>.</summary>
    private bool watching;

    /// <summary>True once quitting gave up on a round: what is left of it touches nothing more.</summary>
    private bool givenUp;

    private readonly FolderWatcher watcher;

    /// <summary>
    /// How the folder stood when this PC's last round had finished with
    /// it. The watcher's asking is let go when it stands so still.
    /// </summary>
    private FolderStanding? standing;

    private CancellationTokenSource? tick;
    private CancellationTokenSource? afterChange;

    /// <summary>True while the rounds start by themselves. Tests read it.</summary>
    internal bool IsWatching => watching;

    /// <summary>How long the watcher gathers events into one asking. A test shortens it before <see cref="Start"/>.</summary>
    internal TimeSpan WatcherGathers
    {
        get => watcher.Together;
        set => watcher.Together = value;
    }

    /// <summary>
    /// Begin watching and timing. Called once, at launch, when there is a
    /// folder; again when one is chosen.
    /// </summary>
    public void Start()
    {
        StopWatching();
        watching = true;
        // The core says so on whichever thread made the change.
        Changes.Tell(() => post(AChangeWasMade));
        var stop = new CancellationTokenSource();
        tick = stop;
        Go(() => Tick(stop.Token));
        if (WatchesFolder) watcher.Watch(Folder);
        // Launch does not wait for it.
        Ask();
    }

    private async Task Tick(CancellationToken stop)
    {
        while (!stop.IsCancellationRequested)
        {
            try { await Task.Delay(every, stop); }
            catch (OperationCanceledException) { return; }
            if (stop.IsCancellationRequested) return;
            // The round watches the folder afresh when it is over: one
            // that was gone and is back is found here.
            await Round();
        }
    }

    public void StopWatching()
    {
        watching = false;
        Changes.Tell(null);
        tick?.Cancel();
        tick = null;
        afterChange?.Cancel();
        afterChange = null;
        watcher.Stop();
    }

    /// <summary>
    /// For quitting: one round, given up on after <paramref name="limit"/>.
    /// The task's answer is whether it finished.
    /// </summary>
    public async Task<bool> LastRound(TimeSpan? limit = null)
    {
        StopWatching();
        var round = Round();
        if (await Task.WhenAny(round, Task.Delay(limit ?? LastRoundLimit)) == round) return true;
        // The app goes on to quit. What is left of the round, still waiting
        // on the folder, touches nothing more when it wakes, and what it
        // left on the round's queue stops at its next check.
        givenUp = true;
        turn.Next();
        return false;
    }

    /// <summary>
    /// The PC woke. A file found unreadable before it slept is given its
    /// ten minutes again from the next look: the service has had no time
    /// to finish bringing it down.
    /// </summary>
    public void Woke()
    {
        unreadableSince = null;
    }

    /// <summary>
    /// A round now, unless the watching has stopped by the time it would
    /// begin. The app says so when it is left for another program or
    /// brought forward, and when the PC is going to sleep or has woken.
    /// </summary>
    public void Ask()
    {
        post(() => Go(async () =>
        {
            if (watching) await Round();
        }));
    }

    /// <summary>
    /// A change the person made, or a round that found a file in the
    /// folder it did not know: a round once there have been none for a
    /// while.
    /// </summary>
    internal void AChangeWasMade()
    {
        if (!watching) return;
        afterChange?.Cancel();
        var stop = new CancellationTokenSource();
        afterChange = stop;
        Go(async () =>
        {
            try { await Task.Delay(afterAChange, stop.Token); }
            catch (OperationCanceledException) { return; }
            if (stop.IsCancellationRequested || !watching) return;
            await Round();
        });
    }

    /// <summary>
    /// After a round that joined: is anything of this PC's own still
    /// unstamped? A change made on another thread, as a PDF's import is,
    /// just after a join's write can have its word arrive while the round
    /// is not counting the join's changes, and then nothing would start a
    /// round for it until the tick. The stamp is exact, and what the join
    /// itself took in is already stamped, so a join alone finds nothing
    /// here and starts no round.
    /// </summary>
    private async Task CheckAfterAJoin()
    {
        var began = turn.Now;
        var device = await ThisDevice();
        bool stamped;
        try { stamped = await queue.Run(() => store.FolderStamp(device)); }
        catch (UniffiException) { stamped = false; }
        if (!stamped || givenUp || began != turn.Now) return;
        OwesTheFolder = true;
        AChangeWasMade();
    }

    /// <summary>
    /// The watcher saw the folder change. Unless it stands as this PC's
    /// own last round left it, a round.
    /// </summary>
    private async Task FolderMayHaveChanged()
    {
        if (!watching) return;
        // While the folder cannot be reached, retries are left to the tick
        // and to the app or the PC coming back: a round that fails there
        // can stir the folder itself, and must not start the next one.
        if (State is FolderState.Unreachable) return;
        if (Folder is { } watched && standing is { } stood)
        {
            // On the round's queue, after whatever of a round is under way.
            var now = await queue.Run(() => FolderStanding.Of(watched));
            if (now == stood) return;
        }
        if (!watching) return;
        await Round();
    }
}

/// <summary>
/// How the folder stands: each thing in it, and in its <c>images</c> and
/// <c>files</c>, by name, date and size, and for a file its number on the
/// disk. It changes whenever something there is added, removed or
/// replaced: a file put among the pictures changes the date of the folder
/// it went into.
/// </summary>
internal sealed class FolderStanding : IEquatable<FolderStanding>
{
    private readonly List<string> entries = [];

    private FolderStanding()
    {
    }

    /// <summary>How the folder stands now. It reads the disk: called on the round's queue.</summary>
    public static FolderStanding Of(string folder)
    {
        var standing = new FolderStanding();
        foreach (var place in new[] { folder, Path.Combine(folder, "images"), Path.Combine(folder, "files") })
        {
            FileSystemInfo[] found;
            try { found = new DirectoryInfo(place).GetFileSystemInfos(); }
            catch (IOException) { continue; }
            catch (UnauthorizedAccessException) { continue; }
            var inside = Path.GetFileName(place);
            foreach (var entry in found.OrderBy(entry => entry.Name, StringComparer.Ordinal))
            {
                try
                {
                    // Asked of the thing itself. What a listing of the
                    // folder says of it is Windows' copy of its date and
                    // size, which is brought up to date only now and then:
                    // a folder that has just had a file put in it is listed
                    // with the date it had before.
                    entry.Refresh();
                    var file = entry as FileInfo;
                    var number = file is null ? 0 : FolderFiles.FileNumber(entry.FullName) ?? 0;
                    standing.entries.Add($"{inside}/{entry.Name} {number} {entry.LastWriteTimeUtc.Ticks} {file?.Length ?? 0}");
                }
                // Gone since the folder was listed.
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }
        return standing;
    }

    public bool Equals(FolderStanding? other) => other is not null && entries.SequenceEqual(other.entries);

    public override bool Equals(object? other) => Equals(other as FolderStanding);

    public override int GetHashCode() => entries.Count;

    public static bool operator ==(FolderStanding? one, FolderStanding? other) => one is null ? other is null : one.Equals(other);

    public static bool operator !=(FolderStanding? one, FolderStanding? other) => !(one == other);
}

/// <summary>
/// The folder watched, with everything inside it. Several events within
/// one second are one asking.
///
/// It holds nothing that keeps the round alive: what it asks is given to
/// it. A watch on a folder that went away is let go, and
/// <see cref="Watch"/> sets one up afresh when the folder is not watched.
///
/// Windows does not promise to tell of every change: when it says some
/// were missed, that is an asking too, and the round's own tick finds
/// whatever no watch said. For any thread.
/// </summary>
internal sealed class FolderWatcher(Action asks) : IDisposable
{
    /// <summary>Events this close together are one asking.</summary>
    public static readonly TimeSpan TogetherByDefault = TimeSpan.FromSeconds(1);

    private readonly object gate = new();
    private string? folder;
    private FileSystemWatcher? watch;
    private bool gathering;

    /// <summary>How long events are gathered into one asking.</summary>
    public TimeSpan Together { get; set; } = TogetherByDefault;

    /// <summary>Watch this folder. One already watched is left as it is.</summary>
    public void Watch(string? folder)
    {
        lock (gate) Arm(folder);
    }

    /// <summary>Watch nothing.</summary>
    public void Stop()
    {
        lock (gate) Arm(null);
    }

    public void Dispose() => Stop();

    private void Arm(string? wanted)
    {
        if (!FolderFiles.SamePlace(wanted, folder))
        {
            LetGo();
            gathering = false;
        }
        folder = wanted;
        if (wanted is null || watch is not null) return;
        FileSystemWatcher? made = null;
        try
        {
            made = new FileSystemWatcher(wanted)
            {
                IncludeSubdirectories = true,
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite | NotifyFilters.Size
                    | NotifyFilters.CreationTime,
            };
            made.Changed += (_, _) => Happened();
            made.Created += (_, _) => Happened();
            made.Deleted += (_, _) => Happened();
            made.Renamed += (_, _) => Happened();
            made.Error += (source, _) => Failed(source as FileSystemWatcher);
            made.EnableRaisingEvents = true;
            watch = made;
        }
        // A folder that is not there, or cannot be watched, is not: the
        // round's tick looks at it all the same, and asks for it to be
        // watched again when a round is over.
        catch (Exception error) when (error is ArgumentException or IOException or UnauthorizedAccessException or PlatformNotSupportedException)
        {
            made?.Dispose();
        }
    }

    private void LetGo()
    {
        var old = watch;
        watch = null;
        if (old is null) return;
        old.EnableRaisingEvents = false;
        old.Dispose();
    }

    /// <summary>
    /// The watch failed: the folder was removed or moved, or more happened
    /// than Windows kept word of. It is let go, and whatever was missed is
    /// an asking.
    /// </summary>
    private void Failed(FileSystemWatcher? failed)
    {
        lock (gate)
        {
            if (ReferenceEquals(failed, watch)) LetGo();
        }
        Happened();
    }

    private void Happened()
    {
        TimeSpan wait;
        lock (gate)
        {
            if (folder is null || gathering) return;
            gathering = true;
            wait = Together;
        }
        Task.Delay(wait).ContinueWith(
            _ =>
            {
                lock (gate)
                {
                    if (!gathering) return;
                    gathering = false;
                }
                asks();
            },
            TaskScheduler.Default);
    }
}
