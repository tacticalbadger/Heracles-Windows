namespace Heracles.LibraryFolder;

/// <summary>The answers to the window's question.</summary>
internal enum FolderAnswer
{
    AddMine,
    UseThat,
    Cancel,
}

/// <summary>What came of an answer, for the window to say.</summary>
internal abstract record FolderAnswered
{
    private FolderAnswered()
    {
    }

    /// <summary>Carried out, or cancelled.</summary>
    public sealed record Done : FolderAnswered;

    /// <summary>
    /// It could not be done. The question still waits, and the folder was
    /// left as it was.
    /// </summary>
    public sealed record Failed : FolderAnswered;

    /// <summary>
    /// The folder no longer held another library with notes: what the
    /// table said of it was done instead.
    /// </summary>
    public sealed record Chose(FolderChoice Choice) : FolderAnswered;
}

// Choosing a folder, the question asked when it holds another library, its
// answers, and stopping, as the design's "Choosing" and "A different
// library" set them out.
//
// Nothing is written to the folder, and the choice is not kept, until it
// is certain. Everything that touches the folder runs on the round's own
// queue; the joins run on the thread that draws after the editors have
// handed over, as the round's do.
internal sealed partial class LibraryFolderSync
{
    /// <summary>
    /// What choosing <paramref name="chosen"/> leads to. Carries out
    /// everything but <see cref="FolderChoice.Ask"/>,
    /// <see cref="FolderChoice.NeedsAnEmptyFolder"/> and
    /// <see cref="FolderChoice.CannotBeReached"/>, which it returns for the
    /// window to show. Null, and nothing is started, while a choice or an
    /// answer is already being carried out.
    /// </summary>
    public async Task<FolderChoice?> Choose(string chosen)
    {
        // A second folder dialog, or another window's, waits its turn.
        if (IsBusy) return null;
        try { chosen = FolderFiles.Whole(chosen); }
        catch (Exception error) when (error is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return new FolderChoice.CannotBeReached(chosen);
        }
        // A trial run uses only the folder it was started with.
        if (Trial && !FolderFiles.SamePlace(chosen, trialFolder)) return new FolderChoice.CannotBeReached(chosen);
        IsBusy = true;
        SheetClosedWhileBusy = false;
        try
        {
            var wasWatching = watching;
            StopWatching();
            await UntilNoRoundRuns();
            var choice = await Choosing(chosen, decided: null, wasWatching, before: State);
            ForgetIfNobodyIsAsked(choice);
            return choice;
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>
    /// Begin, at launch. An ordinary run starts the rounds on the folder it
    /// was given. A trial run chooses its one folder, so that the design's
    /// table is applied to it: it is not waited for, and a question that
    /// comes of it is left waiting. The task is returned for a test to
    /// wait for.
    /// </summary>
    public Task? Launch()
    {
        if (Folder is not { } named) return null;
        if (!Trial)
        {
            Start();
            return null;
        }
        var launching = Chosen();
        Go(() => launching);
        return launching;

        async Task Chosen()
        {
            // A folder that cannot be reached now is used all the same: the
            // rounds try again, and the state says so.
            if (await Choose(named) is FolderChoice.CannotBeReached) Start();
        }
    }

    /// <summary>
    /// The answer to <see cref="FolderChoice.Ask"/>, or to the state
    /// <see cref="FolderState.Different"/>. A trial run's answers are for
    /// its one folder, the only one it can have chosen.
    /// </summary>
    public async Task<FolderAnswered> Answer(FolderAnswer answer)
    {
        string target;
        string? inside;
        var wasPending = Pending is not null;
        if (Pending is { } waitingChoice)
        {
            target = waitingChoice.Folder;
            inside = waitingChoice.MadeInside;
        }
        else if (State is FolderState.Different && Folder is { } inUse)
        {
            target = inUse;
            inside = MadeInside;
        }
        else
        {
            return new FolderAnswered.Done();
        }
        if (answer == FolderAnswer.Cancel)
        {
            if (wasPending)
            {
                Pending = null;
                OwedByAChoiceThatCameToNothing();
            }
            else
            {
                Stop();
            }
            return new FolderAnswered.Done();
        }

        IsBusy = true;
        SheetClosedWhileBusy = false;
        try
        {
            var wasWatching = watching;
            StopWatching();
            await UntilNoRoundRuns();
            var before = State;

            // Nothing was done. The question still waits; a folder in use
            // goes on as it was, and with none the state is off.
            FolderAnswered Failed(string why)
            {
                Log.Error($"folder: an answer ({answer}) came to nothing: {why}");
                OwedByAChoiceThatCameToNothing();
                Show(Folder is null ? new FolderState.Off() : before);
                if (wasWatching) Start();
                return new FolderAnswered.Failed();
            }

            // The folder is looked at again, and the table applied again to
            // what it holds now: the folder that was chosen is the one the
            // library was to be made inside, if it was.
            var chosen = inside is null ? target : Path.GetDirectoryName(inside) ?? target;
            if (await Decide(chosen) is not { } decision)
            {
                return Failed("the folder, or what the table needs of this PC's library, could not be read");
            }
            string used;
            switch (decision.Choice)
            {
                case FolderChoice.Ask asked:
                    used = asked.Folder;
                    break;
                // An answer to add is carried out as one, even when this
                // PC's library now counts as never used: it is never turned
                // into a replacement.
                case FolderChoice.TakeTheirs named when answer == FolderAnswer.AddMine:
                    used = named.Folder;
                    break;
                default:
                    Pending = null;
                    var choice = await Choosing(chosen, decision, wasWatching, before);
                    ForgetIfNobodyIsAsked(choice);
                    return new FolderAnswered.Chose(choice);
            }
            if (decision.Look.File is not { } file || decision.Look.Copy is not { } copy)
            {
                return Failed("the folder's library file could not be copied out");
            }

            var device = await ThisDevice();
            Show(new FolderState.TakingIn());
            model.SaveEverything();
            var strays = new List<string>();
            string? setAside = null;
            JoinReport joined;
            try
            {
                // Strays of this library, or of one it was before, are
                // joined first, so that the answer covers them too.
                foreach (var stray in decision.Look.Strays)
                {
                    if (stray.File.State != LibraryFileState.Good || !decision.IsMine(stray.File.LibraryId)) continue;
                    Changes.Ignoring(() => core.Join(stray.Copy, device));
                    strays.Add(Path.Combine(used, stray.Name));
                }
                if (answer == FolderAnswer.AddMine)
                {
                    joined = Changes.Ignoring(() => store.FolderAddTo(copy, device));
                }
                else
                {
                    var report = Changes.Ignoring(() => store.FolderUse(copy, device));
                    setAside = report.SetAside;
                    joined = report.Join;
                }
            }
            catch (UniffiException error)
            {
                return Failed(error.GetType().Name + ": " + error.Message);
            }
            // What this PC holds that the folder's file lacks is written by the round.
            var ahead = joined.Ahead || strays.Count > 0;
            await CarryOut(used, FolderFiles.SamePlace(used, chosen) ? null : used, setAside, () =>
            {
                LastJoined = file.FileId;
                OwesTheFolder = ahead;
            });

            // The strays go to the Recycle Bin only once the folder's file
            // holds what they held. Otherwise a later round joins them
            // again, which changes nothing, and lets go of them once it has
            // written.
            if (State is not FolderState.UpToDate) return new FolderAnswered.Done();
            await queue.Run(() =>
            {
                foreach (var stray in strays)
                {
                    if (!File.Exists(stray)) continue;
                    try { outside.Trash(stray); }
                    catch (Exception error) when (error is IOException or UnauthorizedAccessException)
                    {
                        Log.Info("folder: a service's copy could not be moved to the Recycle Bin: " + error.Message);
                    }
                }
            });
            return new FolderAnswered.Done();
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>
    /// Stop using the folder. Nothing in it is touched, and a round under
    /// way touches nothing more.
    /// </summary>
    public void Stop()
    {
        if (Trial) return;
        StopWatching();
        Pending = null;
        Use(null);
        // Clearing the setting only removes a small file: nothing waits on a folder.
        if (setting is not null) setting.Folder = null;
        Show(new FolderState.Off());
    }

    /// <summary>
    /// True while the window asks its question: of a folder just chosen,
    /// or of the folder in use once it was found to hold another library.
    /// </summary>
    public bool IsAsking => Pending is not null || State is FolderState.Different;

    // What the window may offer

    /// <summary>Whether the question's answers can be given now.</summary>
    public bool CanAnswer => !IsBusy;

    /// <summary>Whether Cancel can be clicked. Never in a trial, where it would do nothing.</summary>
    public bool CanCancel => !IsBusy && !Trial;

    /// <summary>Whether Choose Folder… and Stop Using This Folder can be clicked.</summary>
    public bool CanChoose => !IsBusy && !Trial;

    /// <summary>The window was shown.</summary>
    public void SheetOpened()
    {
        SheetClosedWhileBusy = false;
    }

    /// <summary>
    /// The window was put away. A question that comes of a choice still
    /// being made is not left waiting where no one sees it.
    /// </summary>
    public void SheetClosed()
    {
        if (IsBusy) SheetClosedWhileBusy = true;
    }

    // Carrying out

    /// <summary>
    /// What the table said of a folder, the look at the folder it names,
    /// and what this PC's library is.
    /// </summary>
    private sealed record Decision(FolderChoice Choice, Look Look, string? LibraryId, IReadOnlyList<string> FormerIds)
    {
        /// <summary>True if a library of that id is this one, now or before.</summary>
        public bool IsMine(string? id) => id is not null && (id == LibraryId || FormerIds.Contains(id));
    }

    /// <summary>
    /// Apply the table to <paramref name="chosen"/>, or take what
    /// <paramref name="decided"/> says of it, and carry that out. A refused
    /// write over a library never used is decided again from a fresh look.
    /// Whenever a step fails nothing is kept, and a folder in use goes on
    /// as before.
    /// </summary>
    private async Task<FolderChoice> Choosing(string chosen, Decision? decided, bool wasWatching, FolderState before)
    {
        // Nothing was kept or written.
        FolderChoice NothingDone(FolderChoice choice, string why)
        {
            Log.Info($"folder: choosing a folder ({Path.GetFileName(chosen)}) came to nothing: {why}");
            OwedByAChoiceThatCameToNothing();
            Show(before);
            if (wasWatching) Start();
            return choice;
        }

        string? Inside(string used) => FolderFiles.SamePlace(used, chosen) ? null : used;
        var device = await ThisDevice();
        var next = decided;
        var refusals = 0;
        while (true)
        {
            Decision decision;
            if (next is not null)
            {
                decision = next;
                next = null;
            }
            else if (await Decide(chosen) is { } fresh)
            {
                decision = fresh;
            }
            else
            {
                return NothingDone(
                    new FolderChoice.CannotBeReached(chosen),
                    "the folder, or what the table needs of this PC's library, could not be read");
            }
            var look = decision.Look;
            switch (decision.Choice)
            {
                case FolderChoice.Ask ask:
                    Pending = new PendingChoice(ask.Folder, Inside(ask.Folder));
                    return NothingDone(decision.Choice, "it holds another library with notes: the question waits for an answer");
                case FolderChoice.NeedsAnEmptyFolder or FolderChoice.CannotBeReached:
                    return NothingDone(decision.Choice, "it holds other things, and so does the Heracles folder inside it");
                case FolderChoice.Write write:
                    try
                    {
                        await queue.Run(() =>
                        {
                            store.FolderBegin(device);
                            Directory.CreateDirectory(write.Folder);
                        });
                    }
                    catch (Exception error) when (error is UniffiException or IOException or UnauthorizedAccessException or NotSupportedException)
                    {
                        return NothingDone(new FolderChoice.CannotBeReached(chosen), error.GetType().Name + ": " + error.Message);
                    }
                    await CarryOut(write.Folder, Inside(write.Folder));
                    return decision.Choice;
                case FolderChoice.Join join:
                    await CarryOut(join.Folder, Inside(join.Folder));
                    return decision.Choice;
                case FolderChoice.TakeTheirs take:
                    // This PC's library was never used: what the core sets
                    // aside holds nothing of the person's, and is not shown.
                    if (look.Copy is not { } copy)
                    {
                        return NothingDone(new FolderChoice.CannotBeReached(chosen), "the folder's library file could not be copied out");
                    }
                    Show(new FolderState.TakingIn());
                    model.SaveEverything();
                    UseReport used;
                    try
                    {
                        // Read again now, with nothing waited for between
                        // this and the replacing: something saved since the
                        // look makes the library used, and then the person
                        // is asked.
                        if (!store.FolderNeverUsed())
                        {
                            Pending = new PendingChoice(take.Folder, Inside(take.Folder));
                            return NothingDone(
                                new FolderChoice.Ask(take.Folder),
                                "this PC's library was used meanwhile: the question waits for an answer");
                        }
                        used = Changes.Ignoring(() => store.FolderUse(copy, device));
                    }
                    catch (UniffiException error)
                    {
                        return NothingDone(new FolderChoice.CannotBeReached(chosen), error.GetType().Name + ": " + error.Message);
                    }
                    await CarryOut(take.Folder, Inside(take.Folder), null, () =>
                    {
                        LastJoined = look.File?.FileId;
                        OwesTheFolder = used.Join.Ahead;
                    });
                    return decision.Choice;
                case FolderChoice.WriteOver over:
                    Show(new FolderState.Saving());
                    (FileMark Mark, string FileId, ulong? Number)? written;
                    try
                    {
                        written = await WriteOver(over.Folder, look.Mark, device);
                    }
                    // An error is not a refusal: nothing is kept.
                    catch (Exception error) when (error is UniffiException or IOException or UnauthorizedAccessException)
                    {
                        return NothingDone(new FolderChoice.CannotBeReached(chosen), error.GetType().Name + ": " + error.Message);
                    }
                    if (written is not { } put)
                    {
                        // The folder's file changed since it was looked at:
                        // the choice is made again from a fresh look, not
                        // forced.
                        refusals++;
                        if (refusals > TurnsBack)
                        {
                            return NothingDone(new FolderChoice.CannotBeReached(chosen), "the folder's file kept changing under the write");
                        }
                        Show(before);
                        continue;
                    }
                    await CarryOut(over.Folder, Inside(over.Folder), null, () =>
                    {
                        // As the round's own write: the mark is this file's
                        // only if it is the same file on the disk.
                        Seen = put.Number is { } own && put.Mark.Number == own ? put.Mark : null;
                        LastWritten = put.FileId;
                    });
                    return decision.Choice;
                default:
                    return NothingDone(new FolderChoice.CannotBeReached(chosen), "the table gave an answer nothing here knows");
            }
        }
    }

    /// <summary>
    /// A choice or an answer that did not take a new folder into use may
    /// have written this PC's library aside, which stamped it and let go of
    /// the word that it had changed. The folder still in use is owed a
    /// write: one more than needed is harmless.
    /// </summary>
    private void OwedByAChoiceThatCameToNothing()
    {
        if (Folder is not null) OwesTheFolder = true;
    }

    /// <summary>
    /// A question, or a word about the folder, that comes of a choice made
    /// while the window was put away is forgotten, as Cancel forgets it. A
    /// trial's question is its driver's to answer, and is kept.
    /// </summary>
    private void ForgetIfNobodyIsAsked(FolderChoice choice)
    {
        if (!SheetClosedWhileBusy || Trial) return;
        if (choice is FolderChoice.Ask or FolderChoice.NeedsAnEmptyFolder or FolderChoice.CannotBeReached) Pending = null;
    }

    /// <summary>
    /// The table's answer for a chosen folder, and the look at the folder
    /// it names. Null if the folder could not be looked at, or if what the
    /// table needs of this PC's library could not be read.
    /// </summary>
    private async Task<Decision?> Decide(string chosen)
    {
        IsLooking = true;
        try
        {
            if (model.PrivateFolder is not { } privateFolder) return null;
            (Look Look, Look? Inner, string? LibraryId, string[] FormerIds, bool NeverUsed) found;
            try
            {
                found = await queue.Run(() =>
                {
                    var look = core.Look(chosen, privateFolder, null, true);
                    // The Heracles folder inside is looked at only when the
                    // one chosen holds other things and no library. A
                    // second look removes the copies the first made.
                    Look? inner = null;
                    if (look.Mark is null && look.File is null && look.Others)
                    {
                        var innerFolder = Path.Combine(chosen, FolderChoice.InnerName);
                        if (Directory.Exists(innerFolder)) inner = core.Look(innerFolder, privateFolder, null, true);
                    }
                    return (look, inner, store.FolderLibraryId(), store.FolderFormerIds(), store.FolderNeverUsed());
                });
            }
            catch (Exception error) when (error is UniffiException or IOException or UnauthorizedAccessException)
            {
                return null;
            }
            var choice = FolderChoice.Decide(chosen, found.Look, found.Inner, found.LibraryId, found.FormerIds, found.NeverUsed);
            return new Decision(choice, found.Inner ?? found.Look, found.LibraryId, found.FormerIds);
        }
        finally
        {
            IsLooking = false;
        }
    }

    /// <summary>
    /// Write this PC's library over a library never used, if the folder's
    /// file is still the one that was seen. Null if it was not: the put was
    /// refused. Throws if the writing failed. This PC's pictures and PDFs
    /// are carried by the round that follows a put, never before it.
    /// </summary>
    private async Task<(FileMark Mark, string FileId, ulong? Number)?> WriteOver(string folder, FileMark? expecting, Device device)
    {
        if (model.PrivateFolder is not { } privateFolder)
        {
            throw new CoreException.Io("The library's private folder could not be made.");
        }
        var changes = Changes;
        var outgoing = Path.Combine(privateFolder, "outgoing.heracles");
        return await queue.Run<(FileMark, string, ulong?)?>(() =>
        {
            store.FolderBegin(device);
            var copyId = store.FolderCopyId(device);
            changes.Forget();
            var fileId = core.WriteFile(outgoing, device);
            var number = FolderFiles.FileNumber(outgoing);
            return core.Put(outgoing, folder, copyId, expecting) is { } put ? (put, fileId, number) : null;
        });
    }

    /// <summary>
    /// Use the folder: everything remembered of the last is forgotten, the
    /// choice is kept, the rounds start, and one runs now.
    /// </summary>
    private async Task CarryOut(string used, string? inside, string? aside = null, Action? remembering = null)
    {
        Pending = null;
        Use(used, inside, aside);
        remembering?.Invoke();
        if (setting is not null)
        {
            // Off the thread that draws: the file is on a disk.
            await queue.Run(() => setting.Folder = used);
        }
        Start();
        await Round();
    }
}
