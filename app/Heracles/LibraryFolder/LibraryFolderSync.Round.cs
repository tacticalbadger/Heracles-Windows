using System.Globalization;

namespace Heracles.LibraryFolder;

// The round itself: look, take in, write, carry, as the design's "When
// things happen" sets them out.
internal sealed partial class LibraryFolderSync
{
    /// <summary>The folder's file is read this often even when it does not look changed.</summary>
    public static readonly TimeSpan ReadEvery = TimeSpan.FromMinutes(10);

    /// <summary>An unreadable file is set aside once it has been so this long.</summary>
    public static readonly TimeSpan SetAsideAfter = TimeSpan.FromMinutes(10);

    /// <summary>
    /// How many times the write step goes back to look before it leaves the
    /// writing to the next round.
    /// </summary>
    public const int TurnsBack = 3;

    /// <summary>What a look found, and what the round does about it.</summary>
    private abstract record Found
    {
        /// <summary>
        /// Take in these private copies, then go on. <c>MainFileId</c> is the
        /// id of the folder's file when it is among them.
        /// </summary>
        public sealed record GoOn(IReadOnlyList<Copy> Joining, string? MainFileId, bool SetAside) : Found;

        /// <summary>Nothing is taken in or written this round, and this is the state.</summary>
        public sealed record Stop(FolderState State) : Found;
    }

    /// <summary>
    /// A private copy to join, and what it stands for in the folder: the
    /// folder's own file, or a stray a service made, named by its path.
    /// </summary>
    private sealed record Copy(string Path, string? Stray);

    /// <summary>
    /// Go on only if quitting has not given up on the round, and the
    /// folder is still the one the round began with: a stop, a choice or an
    /// answer made meanwhile ends it.
    /// </summary>
    private void CarryOn(int began)
    {
        if (givenUp) throw new FolderTurn.MovedOn();
        turn.Check(began);
    }

    private async Task RunOneRound()
    {
        if (givenUp) return;
        if (Folder is not { } folder)
        {
            Show(new FolderState.Off());
            return;
        }
        // The round belongs to this folder. What is left of it once the
        // folder has changed touches nothing more.
        var began = turn.Now;
        var turns = turn;
        var before = State;
        var device = await ThisDevice();
        if (givenUp || began != turn.Now) return;
        // Stamped first, even when the folder cannot be reached, so that the
        // times of what changed here are right. What the stamp found
        // changed is owed to the folder, whatever the change feed said: the
        // stamp is exact, and the feed's word of a write made elsewhere can
        // come while the join's own changes are being ignored. The feed's
        // word of a change starts a round; whatever it said before the
        // stamp, the stamp has found.
        Changes.Forget();
        bool stamped;
        try { stamped = await queue.Run(() => store.FolderStamp(device)); }
        catch (UniffiException) { stamped = false; }
        if (givenUp || began != turn.Now) return;
        if (stamped) OwesTheFolder = true;

        var arrived = false;
        var strays = new List<string>();
        var setAside = false;
        var gaveUp = false;
        // Which step the round is in, for the log when it fails.
        var step = "beginning";
        try
        {
            if (model.PrivateFolder is not { } privateFolder)
            {
                throw new CoreException.Io("The library's private folder could not be made.");
            }
            var (libraryId, formerIds, copyId) = await queue.Run(() =>
                (store.FolderBegin(device), store.FolderFormerIds(), store.FolderCopyId(device)));
            CarryOn(began);
            bool Mine(string? id) => id is not null && (id == libraryId || formerIds.Contains(id));

            var turnsBack = 0;
            while (true)
            {
                step = "looking at the folder";
                var look = await LookAtTheFolder(folder, privateFolder);
                CarryOn(began);
                var found = await Judge(look, folder, before, Mine, began);
                CarryOn(began);
                if (found is not Found.GoOn goOn)
                {
                    unreachableSince = null;
                    await RecordStanding(folder, began);
                    CarryOn(began);
                    if (found is Found.Stop stopped)
                    {
                        if (stopped.State is FolderState.Different && before is not FolderState.Different)
                        {
                            Log.Info("folder: it holds another library: its question waits for an answer");
                        }
                        Show(stopped.State);
                    }
                    return;
                }
                setAside = setAside || goOn.SetAside;

                // Take in.
                if (goOn.Joining.Count > 0)
                {
                    CarryOn(began);
                    step = "taking in";
                    Show(new FolderState.TakingIn());
                    model.SaveEverything();
                    CarryOn(began);
                    joinedThisRound = true;
                    foreach (var copy in goOn.Joining)
                    {
                        var report = Join(copy.Path, device);
                        if (copy.Stray is { } stray)
                        {
                            strays.Add(stray);
                            OwesTheFolder = OwesTheFolder || Brought(report);
                        }
                        else
                        {
                            OwesTheFolder = OwesTheFolder || report.Ahead;
                        }
                    }
                    if (goOn.MainFileId is { } joined) LastJoined = joined;
                }
                if (look.File?.State == LibraryFileState.Good) Seen = look.Mark;

                // Write, when this PC is ahead of the folder or the folder
                // has no file. A change the stamp found nothing for, as a
                // refresh of the GitHub board is, does not travel, and is
                // not by itself a reason to write.
                var expect = goOn.SetAside ? null : look.Mark;
                if (!OwesTheFolder && expect is not null) break;
                CarryOn(began);
                step = "writing";
                Show(new FolderState.Saving());
                var written = await Write(folder, privateFolder, copyId, expect, device, began);
                arrived = arrived || written.Arrived;
                if (written.Put) break;
                // The folder's file changed under the write: back to look,
                // and take it in.
                turnsBack++;
                if (turnsBack > TurnsBack)
                {
                    gaveUp = true;
                    break;
                }
            }

            // Carry, both ways.
            CarryOn(began);
            step = "carrying pictures and PDFs";
            var carried = await queue.Run(() =>
            {
                turns.Check(began);
                return core.Carry(folder);
            });
            arrived = arrived || carried.Brought.Length > 0;

            // What was taken in from the service's copies is let go of.
            CarryOn(began);
            step = "letting go of the service's copies";
            var library = Path.Combine(folder, FolderFiles.LibraryFile);
            var (now, there) = await queue.Run(() =>
            {
                foreach (var stray in strays)
                {
                    turns.Check(began);
                    try { outside.Trash(stray); }
                    // Left where it is: it is joined again another round,
                    // which changes nothing.
                    catch (Exception error) when (error is IOException or UnauthorizedAccessException)
                    {
                        Log.Info("folder: a service's copy could not be moved to the Recycle Bin: " + error.Message);
                    }
                }
                turns.Check(began);
                CoreApi.FolderSweep(folder, copyId);
                // How the folder stands with all of this round's own changes
                // in it, so that the watcher's word of them starts no round.
                return (FolderStanding.Of(folder), FolderFiles.FileNumber(library));
            });
            CarryOn(began);
            if (there == Seen?.Number || gaveUp)
            {
                standing = now;
            }
            else
            {
                // The folder's file is not the one this round last wrote or
                // read: another PC put its own there meanwhile, perhaps the
                // moment after this one's. The watcher's word of it is not
                // let go, and another round takes it in, after the same
                // delay as a change made here: a folder whose file a cloud
                // service keeps making again cannot drive rounds back to back.
                standing = null;
                AChangeWasMade();
            }
            unreachableSince = null;
            // Up to date only when the folder's file holds what this PC
            // has: after a write left to the next round, the state stays.
            Show(setAside ? new FolderState.Unreadable() : gaveUp ? before : new FolderState.UpToDate(outside.Now()));
        }
        catch (FolderTurn.MovedOn)
        {
        }
        catch (CoreException.Join error)
        {
            if (givenUp || began != turn.Now) return;
            // The core's words name kinds and ids, never a title or text.
            Log.Error("folder: a round could not take in the folder's library: " + error.Message);
            // Read again next round, and nothing is written while it lasts.
            unreachableSince = null;
            Seen = null;
            await RecordStanding(folder, began);
            if (began != turn.Now) return;
            Show(new FolderState.NotJoined(error.Message));
        }
        catch (Exception error) when (error is not (OutOfMemoryException or StackOverflowException))
        {
            if (givenUp || began != turn.Now) return;
            // Said once for as long as the folder stays out of reach the
            // same way: a round fails every minute, and a PC that is away
            // from its folder for a week would otherwise write ten thousand
            // lines that say one thing.
            var failure = $"{step}: {error.GetType().Name}: {error.Message}";
            if (unreachableSince is null || failure != lastFailure) Log.Error("folder: a round failed while " + failure);
            lastFailure = failure;
            var since = unreachableSince ?? outside.Now();
            unreachableSince = since;
            await RecordStanding(folder, began);
            if (began != turn.Now) return;
            Show(new FolderState.Unreachable(since));
        }
        finally
        {
            if (arrived) CountArrival();
        }
    }

    /// <summary>
    /// How the folder stands as a round leaves it, failed or not, so that
    /// what the round itself did there starts no other round.
    /// </summary>
    private async Task RecordStanding(string folder, int began)
    {
        var now = await queue.Run(() => FolderStanding.Of(folder));
        if (givenUp || began != turn.Now) return;
        standing = now;
    }

    /// <summary>
    /// Look at the folder, reading its file when it looks changed or when
    /// it has not been read for a while.
    /// </summary>
    private async Task<Look> LookAtTheFolder(string folder, string privateFolder)
    {
        var now = outside.Now();
        var readAnyway = lastRead is not { } read || now - read >= ReadEvery;
        var seen = Seen;
        var look = await queue.Run(() => core.Look(folder, privateFolder, seen, readAnyway));
        if (look.Copy is not null) lastRead = now;
        return look;
    }

    /// <summary>What to take in from a look, or why nothing is.</summary>
    private async Task<Found> Judge(Look look, string folder, FolderState before, Func<string?, bool> mine, int began)
    {
        var joining = new List<Copy>();
        string? mainFileId = null;
        var setAside = false;
        if (look.File is { } file)
        {
            switch (file.State)
            {
                case LibraryFileState.Newer:
                    unreadableSince = null;
                    Seen = null;
                    return new Found.Stop(new FolderState.Newer());
                case LibraryFileState.Unreadable:
                    Seen = null;
                    var now = outside.Now();
                    var since = unreadableSince ?? now;
                    unreadableSince = since;
                    if (now - since < SetAsideAfter)
                    {
                        // Perhaps the service is still bringing it down. Looked
                        // at again next round, and the state stays as it was.
                        return new Found.Stop(before);
                    }
                    var date = now.ToLocalTime().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                    var turns = turn;
                    var setAsideAs = await queue.Run(() =>
                    {
                        turns.Check(began);
                        return CoreApi.FolderSetAside(folder, date);
                    });
                    CarryOn(began);
                    Log.Info("folder: its library file could not be read and was set aside as " + Path.GetFileName(setAsideAs));
                    unreadableSince = null;
                    setAside = true;
                    break;
                default:
                    unreadableSince = null;
                    if (!mine(file.LibraryId))
                    {
                        Seen = null;
                        return new Found.Stop(new FolderState.Different(file));
                    }
                    // A file with no id of its own is joined: it cannot be told
                    // from one this PC has not seen.
                    if (look.Copy is { } copy && (file.FileId is null || (file.FileId != LastWritten && file.FileId != LastJoined)))
                    {
                        joining.Add(new Copy(copy, null));
                        mainFileId = file.FileId;
                    }
                    break;
            }
        }
        else if (look.Mark is null)
        {
            unreadableSince = null;
        }

        // Other library files of this library, which a service made.
        foreach (var stray in look.Strays)
        {
            if (stray.File.State == LibraryFileState.Good && mine(stray.File.LibraryId))
            {
                joining.Add(new Copy(stray.Copy, Path.Combine(folder, stray.Name)));
            }
        }
        return new Found.GoOn(joining, mainFileId, setAside);
    }

    /// <summary>
    /// Join a private copy, on the thread that draws. What the join changes
    /// is not a change for the folder: it came from there.
    /// </summary>
    private JoinReport Join(string path, Device device) => Changes.Ignoring(() => core.Join(path, device));

    /// <summary>
    /// True if a join of a service's copy stored anything, which the
    /// folder's own file then lacks.
    /// </summary>
    private static bool Brought(JoinReport report) => report.Taken > 0 || report.Deleted > 0 || report.KeptTwice.Length > 0;

    /// <summary>
    /// Copy the pictures and PDFs in, make the library file, and put it in
    /// place if the folder's file is still <paramref name="expect"/>.
    /// <c>Put</c> is false if it was not.
    /// </summary>
    private async Task<(bool Put, bool Arrived)> Write(
        string folder, string privateFolder, string copyId, FileMark? expect, Device device, int began)
    {
        OwesTheFolder = true;
        var turns = turn;
        var changes = Changes;
        var outgoing = Path.Combine(privateFolder, "outgoing.heracles");
        var (mark, fileId, brought, number) = await queue.Run(() =>
        {
            turns.Check(began);
            var carried = core.Carry(folder);
            // A change made from here on is not in the file, and is written next time.
            changes.Forget();
            var written = core.WriteFile(outgoing, device);
            turns.Check(began);
            var itsNumber = FolderFiles.FileNumber(outgoing);
            var put = core.Put(outgoing, folder, copyId, expect);
            return (put, written, carried.Brought, itsNumber);
        });
        CarryOn(began);
        if (mark is null) return (false, brought.Length > 0);
        // The mark is of what is there once the file was moved in. It is
        // this file's only if it is the same file on the disk: one another
        // PC put there the moment after is read at the next look. A file
        // copied in from another disk is read once more too, and is then
        // found to be this PC's own.
        Seen = number is { } own && mark.Number == own ? mark : null;
        LastWritten = fileId;
        OwesTheFolder = false;
        return (true, brought.Length > 0);
    }
}
