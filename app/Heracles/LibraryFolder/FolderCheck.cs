using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Heracles.Model;

namespace Heracles.LibraryFolder;

/// <summary>
/// Two real copies of the app on one library folder, run by
/// <c>tools\e2e\check-folder.ps1</c>. Each copy is started with
/// <c>--folder-check &lt;role&gt; &lt;turns&gt;</c>: its role, <c>a</c> or
/// <c>b</c>, and the throwaway folder the two take turns through. The data
/// folders and the library folder are inside it too.
///
/// Each copy works the app's own model, as the views do, and waits for
/// what the other did to arrive by the app's own rounds. A step that does
/// not come about within a minute is said, with what was seen, and the
/// copy ends with 1. A third start, with the role <c>check</c>, opens B's
/// library once B has quit, with no folder, and checks what B left.
///
/// What a copy says goes to <c>&lt;role&gt;.log</c> in the folder of
/// turns: a program with windows has nowhere else to say it.
/// </summary>
internal static class FolderCheck
{
    public const string Argument = "--folder-check";

    /// <summary>How long one step may take to come about.</summary>
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(60);

    /// <summary>
    /// How long a copy waits for the other's turn. The other has its own
    /// limit for each step, and says when it fails: this is only a backstop.
    /// </summary>
    private static readonly TimeSpan TurnLimit = TimeSpan.FromSeconds(240);

    /// <summary>The role and the folder of turns the arguments give, or null.</summary>
    public static (string Role, string Turns)? Given(string[] arguments)
    {
        var flag = Array.IndexOf(arguments, Argument);
        if (flag < 0 || arguments.Length <= flag + 2) return null;
        try { return (arguments[flag + 1], FolderFiles.Whole(arguments[flag + 2])); }
        catch (Exception error) when (error is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return null;
        }
    }

    /// <summary>
    /// Why this run must not be a folder check, or null if it may be one.
    /// The check makes and deletes notes and quits the app: run as the
    /// everyday app it would do that to the person's library and folder.
    /// </summary>
    public static string? Refusal(string[] arguments, Func<string, string?> environment)
    {
        if (Given(arguments) is not { } given || given.Role is not ("a" or "b" or "check"))
        {
            return "the folder check is started as --folder-check a|b|check <folder of turns>: use tools\\e2e\\check-folder.ps1";
        }
        var dataDir = environment(AppPaths.DataDirectoryVariable) ?? "";
        if (dataDir.Length == 0)
        {
            return "the folder check needs a library of its own: set HERACLES_DATA_DIR to a throwaway folder";
        }
        if (!Directory.Exists(given.Turns)) return $"the folder of turns {given.Turns} is not there";
        // Everything the check touches is inside its own throwaway folder.
        if (!IsInside(dataDir, given.Turns)) return "HERACLES_DATA_DIR is not inside the folder of turns";
        var folder = environment(LibraryFolderPolicy.FolderVariable) ?? "";
        if (given.Role == "check")
        {
            if (folder.Length > 0) return "the check of a library after quitting uses no folder";
        }
        else if (folder.Length == 0 || !IsInside(folder, given.Turns))
        {
            return "HERACLES_LIBRARY_FOLDER must name a folder inside the folder of turns";
        }
        return null;
    }

    /// <summary>
    /// True if the path is inside the folder. Both are written whole and
    /// followed through every link on the way first, so that neither a
    /// "..", nor another spelling of the same place, nor a link inside the
    /// folder that leads out of it, takes the check anywhere else.
    /// </summary>
    private static bool IsInside(string path, string folder)
    {
        try
        {
            return Real(path).StartsWith(Real(folder) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception error) when (error is ArgumentException or NotSupportedException or PathTooLongException or IOException
            or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>
    /// The path with every part of it that is a link (a symbolic link, or
    /// a junction) followed to where it leads. Parts that are not there
    /// yet cannot be links, and are kept as they are written.
    /// </summary>
    private static string Real(string path)
    {
        var whole = FolderFiles.Whole(path);
        var root = Path.GetPathRoot(whole) ?? "";
        var real = root;
        foreach (var part in whole[root.Length..].Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries))
        {
            real = Path.Combine(real, part);
            var there = new DirectoryInfo(real);
            if (there.Exists && there.LinkTarget is not null && there.ResolveLinkTarget(returnFinalTarget: true) is { } leads)
            {
                real = FolderFiles.Whole(leads.FullName);
            }
        }
        return real;
    }

    /// <summary>
    /// Run this copy's part, and end. A and the check end with 0 when they
    /// pass; B, once it has passed, quits by the app's own path. Whichever
    /// fails ends with 1.
    /// </summary>
    /// <param name="quit">The app's own way of quitting, as File ▸ Exit does it.</param>
    /// <param name="end">Ends the app with an exit code.</param>
    public static async Task Run(AppModel model, string[] arguments, Action quit, Action<int> end)
    {
        if (Given(arguments) is not { } given)
        {
            end(1);
            return;
        }
        var check = new Check(given.Role, given.Turns, model, quit);
        try
        {
            switch (given.Role)
            {
                case "a":
                    await check.AsA();
                    break;
                case "b":
                    await check.AsB();
                    return;
                default:
                    check.AfterQuitting();
                    break;
            }
            end(0);
            return;
        }
        catch (StepFailed failure)
        {
            var waited = failure.Waited.Length == 0 ? "" : $"waited {failure.Waited} for ";
            check.Say($"FAIL: step {failure.Step} (copy {given.Role}): {waited}{failure.What}; saw {failure.Saw}");
            check.Say($"the folder's state here: {model.LibraryFolder?.Line ?? "no folder"}");
        }
        catch (Exception error) when (error is not (OutOfMemoryException or StackOverflowException))
        {
            check.Say($"FAIL: copy {given.Role}: {error.GetType().Name}: {error.Message}");
        }
        try { File.WriteAllBytes(Path.Combine(given.Turns, $"{given.Role}.failed"), []); }
        catch (IOException) { }
        end(1);
    }

    /// <summary>A step that did not come about.</summary>
    private sealed class StepFailed(string step, string what, string waited, string saw) : Exception(what)
    {
        public string Step { get; } = step;

        public string What { get; } = what;

        public string Waited { get; } = waited;

        public string Saw { get; } = saw;
    }

    /// <summary>One copy's part, and what it needs to take turns.</summary>
    private sealed class Check(string role, string turns, AppModel model, Action quit)
    {
        private readonly Stopwatch began = Stopwatch.StartNew();

        private string Other => role == "a" ? "b" : "a";

        private Store Store => model.Store;

        // Saying and taking turns

        /// <summary>A line of this copy's log, with the seconds since it started.</summary>
        public void Say(string line)
        {
            var text = string.Create(CultureInfo.InvariantCulture, $"[{role} {(long)began.Elapsed.TotalSeconds,4}s] {line}\n");
            try { File.AppendAllText(Path.Combine(turns, $"{role}.log"), text); }
            catch (IOException) { }
            Log.Info("folder-check: " + line);
        }

        private string Named(string name) => Path.Combine(turns, name);

        /// <summary>Say that this copy is at <paramref name="name"/>, for the other to see.</summary>
        private void Mark(string name) => File.WriteAllBytes(Named($"{role}.{name}"), []);

        /// <summary>
        /// Wait for the other copy to be at <paramref name="name"/>. If it
        /// says it failed, this one stops at once.
        /// </summary>
        private async Task WaitForOther(string name, string step)
        {
            var wanted = Named($"{Other}.{name}");
            var failed = Named($"{Other}.failed");
            await Until(
                step, $"copy {Other} to reach {Other}.{name}", () => File.Exists(failed) ? $"copy {Other} failed" : "not yet",
                () => File.Exists(wanted) || File.Exists(failed), TurnLimit);
            if (File.Exists(failed)) throw new StepFailed(step, $"copy {Other} to reach {Other}.{name}", "", $"copy {Other} failed");
        }

        /// <summary>
        /// The signal of a step: B says it is ready, A then makes
        /// <c>go.&lt;step&gt;</c>, and both act as soon as they see it.
        /// </summary>
        private async Task Signal(string step)
        {
            if (role == "b")
            {
                Mark($"{step}.ready");
            }
            else
            {
                await WaitForOther($"{step}.ready", step);
                File.WriteAllBytes(Named($"go.{step}"), []);
            }
            await Until(step, $"go.{step}", () => "no signal", () => File.Exists(Named($"go.{step}")), TurnLimit);
        }

        /// <summary>
        /// Wait until the condition holds, for at most the limit. Throws
        /// what was seen if it does not. Timed by a stopwatch: the clock of
        /// a PC can step.
        /// </summary>
        private static async Task Until(string step, string what, Func<string> seen, Func<bool> condition, TimeSpan? limit = null)
        {
            var allowed = limit ?? Limit;
            var waited = Stopwatch.StartNew();
            while (!condition())
            {
                if (waited.Elapsed >= allowed) throw new StepFailed(step, what, $"{allowed.TotalSeconds:0} s", seen());
                await Task.Delay(100);
            }
        }

        /// <summary>Run one step: say it, do it, say how long it took.</summary>
        private async Task Step(string name, string words, Func<Task> work)
        {
            var took = Stopwatch.StartNew();
            Say($"step {name}: {words}");
            await work();
            Say(string.Create(CultureInfo.InvariantCulture, $"step {name} passed in {took.Elapsed.TotalSeconds:0.0} s"));
        }

        // What a copy reads of its library

        /// <summary>The notes of the library, trashed or not.</summary>
        private Note[] Notes()
        {
            try { return Store.ListNotes(); }
            catch (UniffiException) { return []; }
        }

        private List<Note> Titled(string title) => Notes().Where(note => note.Title == title && !note.Trashed).ToList();

        private string Text(string id) => model.Document(id)?.Content ?? "";

        /// <summary>The one notebook both copies share.</summary>
        private Note Notebook() =>
            model.Library.Notebooks.FirstOrDefault()?.Note ?? throw new StepFailed("0", "a notebook", "", "none");

        /// <summary>Save a page's text as its editor does: from the revision it holds.</summary>
        private void Write(string text, string id, string step)
        {
            var revision = model.Document(id)?.Revision ?? 0;
            if (model.SaveDocument(id, Paragraph(text), "folder-check", revision) is null)
            {
                throw new StepFailed(step, $"a save of {id}", "", model.LastError ?? "it failed");
            }
        }

        private string Titles() => string.Join(
            ", ",
            Notes().Where(note => note.Kind != NoteKind.GithubBoard)
                .Select(note => note.Trashed ? $"{note.Title} (in the trash)" : note.Title).Order(StringComparer.Ordinal));

        /// <summary>Up to date with the folder, as the window says it.</summary>
        private bool UpToDate() => model.LibraryFolder is { Pending: null, State: FolderState.UpToDate };

        // The steps

        private async Task Launched()
        {
            await Step("0", "the copy has its folder", () => Until(
                "0", "the folder to be in use and up to date", () => model.LibraryFolder?.Line ?? "no folder", UpToDate));
            Mark("0.done");
        }

        public async Task AsA()
        {
            await Launched();
            var notebook = Notebook();
            await WaitForOther("0.done", "1");

            // 1. A page made here arrives there by itself.
            var page = Require(model.CreateNote(NoteKind.Page, notebook.Id, "Garden plan"), "1");
            await Step("1", "A makes a page \"Garden plan\" with text", () =>
            {
                Write("Beans by the fence", page.Id, "1");
                return Task.CompletedTask;
            });
            Mark("1.done");

            // 2. B's edit arrives here.
            await WaitForOther("2.done", "2");
            await Step("2", "A waits for B's text", () => Until(
                "2", "B's text in \"Garden plan\"", () => Text(page.Id), () => Text(page.Id).Contains("peas")));
            Mark("2.done");

            // 3. Both edit it at once.
            await Signal("3");
            await Step("3", "A edits \"Garden plan\" as B does", async () =>
            {
                Write("Beans and peas by the fence, and onions", page.Id, "3");
                await BothEdited();
            });
            Mark("3.done");

            // 4. A list made here; one task ticked on each PC.
            await WaitForOther("3.done", "4");
            var list = Require(model.CreateNote(NoteKind.TodoList, notebook.Id, "Seeds to buy"), "4");
            var column = Require(model.Columns(list.Id).FirstOrDefault(), "4");
            model.AddCard(list.Id, column.Id, "Broad beans");
            model.AddCard(list.Id, column.Id, "Sweet peas");
            Mark("4.made");
            await Signal("4");
            await Step("4", "A ticks \"Sweet peas\" while B ticks \"Broad beans\"", async () =>
            {
                var peas = Require(model.Tasks(list.Id).FirstOrDefault(task => task.Title == "Sweet peas"), "4");
                model.SetCompleted(peas.Id, true);
                await BothTicked();
            });
            Mark("4.done");

            // 5. A section deleted here while its page is edited there.
            await WaitForOther("4.done", "5");
            var section = Require(model.CreateNote(NoteKind.Section, notebook.Id, "Spring"), "5");
            var sowing = Require(model.CreateNote(NoteKind.Page, section.Id, "Sowing"), "5");
            Write("Sow under glass", sowing.Id, "5");
            Mark("5.made");
            await Signal("5");
            await Step("5", "A deletes the section \"Spring\" for good while B edits a page in it", async () =>
            {
                // As the sidebar does it: to the trash, then deleted for good.
                model.Trash(section.Id);
                model.Delete(section.Id);
                await SectionBack(section.Id, sowing.Id);
            });
            Mark("5.done");

            // 6. A picture stored here arrives there.
            await WaitForOther("5.done", "6");
            await Step("6", "A stores a picture in a page", () =>
            {
                var picture = Require(model.Attempt(() => Store.StoreImage(PicturePng(), "image/png")), "6");
                var photo = Require(model.CreateNote(NoteKind.Page, notebook.Id, "Garden photo"), "6");
                var revision = model.Document(photo.Id)?.Revision ?? 0;
                var content =
                    """{"type":"doc","content":[{"type":"image","attrs":{"blockId":"i1","src":"SRC","alt":"The beds","title":null}}]}"""
                        .Replace("SRC", picture.Url);
                if (model.SaveDocument(photo.Id, content, "folder-check", revision) is null)
                {
                    throw new StepFailed("6", "the picture's page to be saved", "", model.LastError ?? "");
                }
                return Task.CompletedTask;
            });
            Mark("6.done");

            // 7. B quits with a page just made; it arrives here.
            await WaitForOther("7.quitting", "7");
            await Step("7", "A waits for the page B made as it quit", () => Until(
                "7", "the page \"Made as B quit\"", Titles, () => Titled("Made as B quit").Count > 0));
            CheckDatabase();
            Mark("7.done");
            Say("COPY A PASSED");
        }

        public async Task AsB()
        {
            await Launched();
            var notebook = Notebook();

            // 1. A's page arrives by itself.
            await WaitForOther("1.done", "1");
            var pageId = "";
            await Step("1", "B waits for A's page", () => Until("1", "\"Garden plan\" holding A's text", Titles, () =>
            {
                if (Titled("Garden plan").FirstOrDefault() is not { } page || !Text(page.Id).Contains("Beans")) return false;
                pageId = page.Id;
                return true;
            }));
            Mark("1.done");

            // 2. B edits it.
            await Step("2", "B edits \"Garden plan\"", () =>
            {
                Write("Beans and peas by the fence", pageId, "2");
                return Task.CompletedTask;
            });
            Mark("2.done");

            // 3. Both edit it at once.
            await WaitForOther("2.done", "3");
            await Signal("3");
            await Step("3", "B edits \"Garden plan\" as A does", async () =>
            {
                Write("Beans and peas by the fence, and leeks", pageId, "3");
                await BothEdited();
            });
            Mark("3.done");

            // 4. A's list arrives; one task ticked on each PC.
            await WaitForOther("4.made", "4");
            var listId = "";
            await Until("4", "the list \"Seeds to buy\" with its two tasks", Titles, () =>
            {
                if (Titled("Seeds to buy").FirstOrDefault() is not { } list) return false;
                listId = list.Id;
                return model.Tasks(list.Id).Count == 2;
            });
            await Signal("4");
            await Step("4", "B ticks \"Broad beans\" while A ticks \"Sweet peas\"", async () =>
            {
                var beans = Require(model.Tasks(listId).FirstOrDefault(task => task.Title == "Broad beans"), "4");
                model.SetCompleted(beans.Id, true);
                await BothTicked();
            });
            Mark("4.done");

            // 5. A section deleted there while its page is edited here.
            await WaitForOther("5.made", "5");
            var sectionId = "";
            var sowingId = "";
            await Until("5", "the section \"Spring\" holding \"Sowing\"", Titles, () =>
            {
                if (Titled("Spring").FirstOrDefault() is not { } section) return false;
                if (Titled("Sowing").FirstOrDefault(note => note.ParentId == section.Id) is not { } sowing) return false;
                if (!Text(sowing.Id).Contains("glass")) return false;
                (sectionId, sowingId) = (section.Id, sowing.Id);
                return true;
            });
            await Signal("5");
            await Step("5", "B edits \"Sowing\" while A deletes its section for good", async () =>
            {
                Write("Sow under glass in March", sowingId, "5");
                // B's own edit holds the page at once: what counts is that
                // it stays so once A's delete has come in. A says when it
                // has the section back with nothing more to write.
                await WaitForOther("5.done", "5");
                await SectionBack(sectionId, sowingId);
            });
            Mark("5.done");

            // 6. A's picture arrives.
            await WaitForOther("6.done", "6");
            await Step("6", "B waits until the picture's file is here", () => Until(
                "6", "the picture in \"Garden photo\" to have a file here", PictureSeen, () => PictureFile() is not null));
            Mark("6.done");

            // 7. B quits by the app's own path, with a page made in the
            // same turn of the dispatcher.
            Say("COPY B PASSED");
            Mark("7.quitting");
            Say("step 7: B makes a page and quits in the same turn");
            model.CreateNote(NoteKind.Page, notebook.Id, "Made as B quit");
            quit();
        }

        /// <summary>
        /// Started on B's library once B has quit, with no folder: the page
        /// B made as it quit is there, and the database is whole.
        /// </summary>
        public void AfterQuitting()
        {
            Say("step 7: B's library, opened again after B quit, holds the page made as it quit");
            if (Titled("Made as B quit").Count == 0)
            {
                throw new StepFailed("7", "the page \"Made as B quit\" in B's library", "", Titles());
            }
            CheckDatabase();
            Say("COPY B AFTER QUITTING PASSED");
        }

        // What both wait for

        /// <summary>
        /// Two notes: "Garden plan" and "Garden plan (from …)", holding
        /// both texts between them.
        /// </summary>
        private Task BothEdited()
        {
            List<Note> Plans() => Notes().Where(note => !note.Trashed && note.Title.StartsWith("Garden plan", StringComparison.Ordinal)).ToList();
            return Until(
                "3", "\"Garden plan\" and \"Garden plan (from …)\" holding onions and leeks",
                () => string.Join("; ", Plans().Select(note => $"{note.Title}: {Text(note.Id).Length} characters")),
                () =>
                {
                    var found = Plans();
                    if (found.Count != 2 || found.All(note => note.Title != "Garden plan")) return false;
                    if (!found.Any(note => note.Title.StartsWith("Garden plan (from ", StringComparison.Ordinal))) return false;
                    var texts = string.Concat(found.Select(note => Text(note.Id)));
                    return texts.Contains("onions") && texts.Contains("leeks");
                });
        }

        /// <summary>One list, and both of its tasks ticked.</summary>
        private Task BothTicked()
        {
            List<Note> Lists() => Notes().Where(note => note.Kind == NoteKind.TodoList && !note.Trashed).ToList();
            return Until(
                "4", "one list with both tasks ticked",
                () => string.Join("; ", Lists().Select(list =>
                    $"{list.Title}: " + string.Join(", ", model.Tasks(list.Id).Select(task => $"{task.Title} {(task.Completed ? "ticked" : "not ticked")}")))),
                () =>
                {
                    var found = Lists();
                    if (found.Count != 1) return false;
                    var tasks = model.Tasks(found[0].Id);
                    return tasks.Count == 2 && tasks.All(task => task.Completed);
                });
        }

        /// <summary>
        /// The section back, out of the trash, holding the page with B's
        /// text, and this copy in step with the folder.
        /// </summary>
        private Task SectionBack(string sectionId, string pageId) => Until(
            "5", "the section \"Spring\" back, holding \"Sowing\" with B's text, in step with the folder",
            () =>
            {
                var section = model.Library.Note(sectionId);
                var page = model.Library.Note(pageId);
                return $"section {(section is null ? "gone" : section.Trashed ? "in the trash" : "there")}, page "
                    + (page is null ? "gone" : $"{(page.ParentId == sectionId ? "in it" : "elsewhere")}: {Text(page.Id)}")
                    + (Settled() ? ", in step" : ", not in step with the folder");
            },
            () => model.Library.Note(sectionId) is { Trashed: false }
                && model.Library.Note(pageId) is { Trashed: false } page && page.ParentId == sectionId
                && Text(pageId).Contains("March") && Settled());

        /// <summary>
        /// True when this copy is up to date with nothing left to write,
        /// and the folder's file is the one it last wrote or last took in.
        /// </summary>
        private bool Settled()
        {
            if (model.LibraryFolder is not { State: FolderState.UpToDate, OwesTheFolder: false } sync || sync.Changes.Any) return false;
            return FolderFileId() is { } id && (id == sync.LastWritten || id == sync.LastJoined);
        }

        /// <summary>
        /// The id of the folder's library file, read from a copy of it in
        /// the folder of turns: nothing opens the folder's own.
        /// </summary>
        private string? FolderFileId()
        {
            if (model.LibraryFolder?.Folder is not { } folder) return null;
            var copy = Named($"{role}-reading.heracles");
            try
            {
                File.Copy(Path.Combine(folder, FolderFiles.LibraryFile), copy, overwrite: true);
                return CoreApi.FolderInspect(copy).FileId;
            }
            catch (IOException) { return null; }
            catch (UnauthorizedAccessException) { return null; }
            finally
            {
                try { File.Delete(copy); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }

        /// <summary>The file of the picture in "Garden photo", once it is here.</summary>
        private string? PictureFile()
        {
            if (Titled("Garden photo").FirstOrDefault() is not { } page || PictureSource(page.Id) is not { } source) return null;
            try { return Store.ImagePath(source) is { } path && File.Exists(path) ? path : null; }
            catch (UniffiException) { return null; }
        }

        private string PictureSeen()
        {
            if (Titled("Garden photo").FirstOrDefault() is not { } page) return "no page \"Garden photo\"";
            return PictureSource(page.Id) is { } source
                ? $"the page and its picture {source}, but no file for it"
                : "the page, without a picture in it";
        }

        /// <summary>What the picture in a page's text names.</summary>
        private string? PictureSource(string id)
        {
            var match = Regex.Match(Text(id), "\"src\":\"([^\"]+)\"");
            return match.Success ? match.Groups[1].Value : null;
        }

        /// <summary>
        /// The core's own look at the database: whole, and nothing in it
        /// naming what is not there.
        /// </summary>
        private void CheckDatabase()
        {
            var found = Store.FolderCheckDatabase();
            if (found.Length > 0)
            {
                throw new StepFailed("end", "integrity_check and foreign_key_check to find nothing", "", string.Join("; ", found));
            }
            Say("the database is whole: integrity_check and foreign_key_check find nothing");
        }

        private T Require<T>(T? value, string step) where T : class =>
            value ?? throw new StepFailed(step, "an action to succeed", "", model.LastError ?? "nothing");
    }

    /// <summary>A document of one paragraph.</summary>
    private static string Paragraph(string text) =>
        """{"type":"doc","content":[{"type":"paragraph","attrs":{"blockId":"p1"},"content":[{"type":"text","text":"""
        + JsonSerializer.Serialize(text) + "}]}]}";

    /// <summary>A small picture, drawn for the check.</summary>
    private static byte[] PicturePng()
    {
        const int side = 8;
        var pixels = new byte[side * side * 4];
        for (var at = 0; at < pixels.Length; at += 4)
        {
            // Green, as blue, green, red and how solid.
            pixels[at] = 0x4B;
            pixels[at + 1] = 0xB0;
            pixels[at + 2] = 0x30;
            pixels[at + 3] = 0xFF;
        }
        var picture = BitmapSource.Create(side, side, 96, 96, PixelFormats.Bgra32, null, pixels, side * 4);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(picture));
        using var stream = new MemoryStream();
        encoder.Save(stream);
        return stream.ToArray();
    }
}
