namespace Heracles.Support;

/// <summary>
/// A testing aid: a few notes of every kind in an empty library, so the
/// end-to-end checks have something to look at. It does nothing unless the
/// library folder was given by <c>HERACLES_DATA_DIR</c>, which the real
/// library never is, and nothing in a library that already holds notes.
/// </summary>
internal static class E2eSeed
{
    public const string Argument = "--e2e-seed";

    private static string Document(string text) =>
        """{"type":"doc","content":[{"type":"paragraph","content":[{"type":"text","text":""" + System.Text.Json.JsonSerializer.Serialize(text) + "}]}]}";

    /// <summary>A note holding one of everything the editor draws, to be looked at.</summary>
    private const string EveryKind =
        """
        {"type":"doc","content":[
          {"type":"heading","attrs":{"level":1},"content":[{"type":"text","text":"A trip to the coast"}]},
          {"type":"paragraph","content":[
            {"type":"text","text":"Plain words, then "},{"type":"text","text":"bold","marks":[{"type":"bold"}]},
            {"type":"text","text":", "},{"type":"text","text":"italic","marks":[{"type":"italic"}]},
            {"type":"text","text":", "},{"type":"text","text":"struck","marks":[{"type":"strike"}]},
            {"type":"text","text":", "},{"type":"text","text":"code","marks":[{"type":"code"}]},
            {"type":"text","text":" and "},{"type":"text","text":"a link","marks":[{"type":"link","attrs":{"href":"https://example.com"}}]},
            {"type":"text","text":", with a lantern 💡 and a compass 🧭 among them."}]},
          {"type":"heading","attrs":{"level":2},"content":[{"type":"text","text":"What to bring"}]},
          {"type":"bulletList","content":[
            {"type":"listItem","content":[{"type":"paragraph","content":[{"type":"text","text":"Tent"}]},
              {"type":"bulletList","content":[{"type":"listItem","content":[{"type":"paragraph","content":[{"type":"text","text":"Pegs and a mallet"}]}]}]}]},
            {"type":"listItem","content":[{"type":"paragraph","content":[{"type":"text","text":"Stove"}]}]}]},
          {"type":"orderedList","content":[
            {"type":"listItem","content":[{"type":"paragraph","content":[{"type":"text","text":"Book the ferry"}]}]},
            {"type":"listItem","content":[{"type":"paragraph","content":[{"type":"text","text":"Pack the car"}]}]}]},
          {"type":"taskList","content":[
            {"type":"taskItem","attrs":{"checked":true},"content":[{"type":"paragraph","content":[{"type":"text","text":"Charge the lantern"}]}]},
            {"type":"taskItem","attrs":{"checked":false},"content":[{"type":"paragraph","content":[{"type":"text","text":"Find the map"}]}]}]},
          {"type":"heading","attrs":{"level":3},"content":[{"type":"text","text":"Notes"}]},
          {"type":"blockquote","content":[{"type":"paragraph","content":[{"type":"text","text":"The sea is never the same twice."}]}]},
          {"type":"calloutBlock","attrs":{"emoji":"🔥"},"content":[{"type":"paragraph","content":[{"type":"text","text":"No fires on the beach after June."}]}]},
          {"type":"toggleBlock","attrs":{"open":true},"content":[
            {"type":"paragraph","content":[{"type":"text","text":"Tide times"}]},
            {"type":"paragraph","content":[{"type":"text","text":"High water at six, low at noon."}]}]},
          {"type":"codeMirrorBlock","attrs":{"language":"rust","code":"fn main() {\n    println!(\"ahoy\");\n}"}},
          {"type":"horizontalRule"},
          {"type":"columnBlock","content":[
            {"type":"column","attrs":{"width":1},"content":[{"type":"paragraph","content":[{"type":"text","text":"On the left, the way there."}]}]},
            {"type":"column","attrs":{"width":1},"content":[{"type":"paragraph","content":[{"type":"text","text":"On the right, the way back."}]}]}]},
          {"type":"table","content":[
            {"type":"tableRow","content":[
              {"type":"tableHeader","content":[{"type":"paragraph","content":[{"type":"text","text":"Item"}]}]},
              {"type":"tableHeader","attrs":{"align":"right"},"content":[{"type":"paragraph","content":[{"type":"text","text":"Weight"}]}]},
              {"type":"tableHeader","content":[{"type":"paragraph","content":[{"type":"text","text":"Who carries it"}]}]}]},
            {"type":"tableRow","content":[
              {"type":"tableCell","content":[{"type":"paragraph","content":[{"type":"text","text":"Tent"}]}]},
              {"type":"tableCell","attrs":{"align":"right"},"content":[{"type":"paragraph","content":[{"type":"text","text":"2.4 kg"}]}]},
              {"type":"tableCell","content":[{"type":"paragraph","content":[{"type":"text","text":"Whoever lost the toss"}]}]}]},
            {"type":"tableRow","content":[
              {"type":"tableCell","content":[{"type":"paragraph","content":[{"type":"text","text":"Stove"}]}]},
              {"type":"tableCell","attrs":{"align":"right"},"content":[{"type":"paragraph","content":[{"type":"text","text":"0.9 kg"}]}]},
              {"type":"tableCell","content":[{"type":"paragraph","content":[
                {"type":"text","text":"Not me","marks":[{"type":"bold"}]},{"type":"text","text":", and that is final"}]}]}]}]},
          {"type":"image","attrs":{"src":"PICTURE","alt":"A map of the coast","title":null}},
          {"type":"image","attrs":{"src":"heracles-image://local/0000000000000000000000000000000000000000000000000000000000000000","alt":"A picture that has gone missing","title":null}},
          {"type":"paragraph","content":[{"type":"text","text":"The end."}]}
        ]}
        """;

    public static void Run(Store store)
    {
        if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable(AppPaths.DataDirectoryVariable)))
        {
            Log.Info("seed: refused, this is not a test library");
            return;
        }
        var existing = store.ListNotes();
        if (existing.Length != 1)
        {
            Log.Info("seed: skipped, the library is not empty");
            return;
        }
        var notebook = existing[0];

        var plans = store.CreateNote(new NewNote(Kind: NoteKind.Section, ParentId: notebook.Id, Title: "Plans"));
        var trip = store.CreateNote(new NewNote(ParentId: plans.Id, Title: "Trip", Icon: "🧭", Content: Document("Pack the lantern.")));
        store.SetNoteFavorited(trip.Id, true);
        store.CreateNote(new NewNote(ParentId: plans.Id, Title: "Budget", Content: Document("Ferry tickets, and a new lantern.")));
        Board(store, store.CreateNote(new NewNote(Kind: NoteKind.TodoList, ParentId: notebook.Id, Title: "Packing")));
        var old = store.CreateNote(new NewNote(ParentId: notebook.Id, Title: "Old ideas"));
        store.SetNoteArchived(old.Id, true);
        var scrap = store.CreateNote(new NewNote(ParentId: notebook.Id, Title: "Scrap"));
        store.TrashNote(scrap.Id);
        store.CreateNote(new NewNote(ParentId: plans.Id, Title: "Every kind of block", Icon: "🧪", Content: EveryKind.Replace("PICTURE", store.StoreImage(Picture(), "image/png").Url)));
        Pdf(store, plans.Id);
        store.CreateNote(new NewNote(Kind: NoteKind.Whiteboard, ParentId: plans.Id, Title: "Harbour board", Content: Whiteboard(trip.Id)));
        store.CreateNote(new NewNote(
            Kind: NoteKind.MindMap, ParentId: plans.Id, Title: "Harbour map",
            Content: MindMap(trip.Id, store.StoreImage(Picture(), "image/png").Url)));
        // Titles a view must cope with: none at all, and far too long.
        var unnamed = store.CreateNote(new NewNote(ParentId: notebook.Id));
        store.RenameNote(unnamed.Id, "");
        store.CreateNote(new NewNote(ParentId: notebook.Id, Title: "A very long title " + new string('x', 280)));

        Log.Info($"seed: created {store.ListNotes().Length - 1} notes");
    }

    /// <summary>
    /// A whiteboard with one of each kind of thing on it: a shape behind a
    /// card and a sticky note, an arrow from the one to the other, a link
    /// to a note, and a stroke of the pen. The checks find each by its id.
    /// </summary>
    private static string Whiteboard(string linkedNoteId)
    {
        // A wave, as a pen would draw it.
        var wave = string.Join(",", Enumerable.Range(0, 41).Select(step =>
            System.FormattableString.Invariant($"{330 + step * 6},{385 + Math.Round(12 * Math.Sin(step / 3.0) * 2) / 2}")));
        return """
            {"type":"doc","content":[
              {"type":"boardShape","attrs":{"id":"seed-shape","x":0,"y":0,"width":620,"height":300,"shape":"rectangle","color":"blue"}},
              {"type":"boardCard","attrs":{"id":"seed-card","x":30,"y":40,"width":300,"height":0,"color":null},"content":[
                {"type":"heading","attrs":{"level":2},"content":[{"type":"text","text":"Friday"}]},
                {"type":"taskList","content":[
                  {"type":"taskItem","attrs":{"checked":true},"content":[{"type":"paragraph","content":[{"type":"text","text":"Book the ferry"}]}]},
                  {"type":"taskItem","attrs":{"checked":false},"content":[{"type":"paragraph","content":[{"type":"text","text":"Pack the car"}]}]}]},
                {"type":"paragraph","content":[{"type":"text","text":"Back by "},{"type":"text","text":"dark","marks":[{"type":"bold"}]},{"type":"text","text":"."}]}]},
              {"type":"boardCard","attrs":{"id":"seed-sticky","x":400,"y":50,"width":190,"height":190,"color":"yellow"},"content":[
                {"type":"paragraph","content":[{"type":"text","text":"Ferry 07:40"}]}]},
              {"type":"boardLink","attrs":{"id":"seed-link","x":30,"y":350,"width":260,"noteId":"NOTE"}},
              {"type":"boardArrow","attrs":{"id":"seed-arrow","from":{"item":"seed-card"},"to":{"item":"seed-sticky"},"ends":"end","color":"gray"}},
              {"type":"boardInk","attrs":{"id":"seed-ink","points":[WAVE],"width":3,"color":"red"}}
            ]}
            """.Replace("NOTE", linkedNoteId).Replace("WAVE", wave);
    }

    /// <summary>
    /// A mind map with one of everything a map holds: topics on both sides
    /// of the centre, a checkbox to do and one done, a marker, a label, a
    /// colour, a note, a topic that stands for a note, a picture, a summary,
    /// a boundary with a title, a relationship with words, and a topic
    /// floating by itself. The checks find each by its id.
    /// </summary>
    private static string MindMap(string linkedNoteId, string picture)
    {
        static string Title(string text) =>
            "{\"type\":\"mindTitle\",\"content\":[{\"type\":\"text\",\"text\":\"" + text + "\"}]}";
        return """
            {"type":"doc","content":[
              {"type":"mindMap","attrs":{"theme":"classic"}},
              {"type":"mindTopic","attrs":{"id":"seed-centre","structure":"map"},"content":[T(Harbour trip)]},
              {"type":"mindTopic","attrs":{"id":"seed-there","parent":"seed-centre","side":"right"},"content":[T(Getting there)]},
              {"type":"mindTopic","attrs":{"id":"seed-ferry","parent":"seed-there","check":"todo"},"content":[T(Ferry at nine)]},
              {"type":"mindTopic","attrs":{"id":"seed-car","parent":"seed-there","check":"done","markers":["\u2B50"]},"content":[T(Car hire),
                {"type":"mindLabel","content":[{"type":"text","text":"booked"}]}]},
              {"type":"mindTopic","attrs":{"id":"seed-sum","parent":"seed-there","summary":["seed-ferry","seed-car"]},"content":[T(Booked by May)]},
              {"type":"mindTopic","attrs":{"id":"seed-stay","parent":"seed-centre","side":"left","color":"blue"},"content":[T(Staying)]},
              {"type":"mindTopic","attrs":{"id":"seed-hotel","parent":"seed-stay"},"content":[T(Harbour hotel),
                {"type":"mindNote","content":[{"type":"paragraph","content":[{"type":"text","text":"Ask for a room on the quay side."}]}]}]},
              {"type":"mindTopic","attrs":{"id":"seed-walk","parent":"seed-stay","href":"heracles://note/NOTE"}},
              {"type":"mindTopic","attrs":{"id":"seed-picture","parent":"seed-stay"},"content":[T(The quay),
                {"type":"image","attrs":{"src":"PICTURE","alt":null,"title":null}}]},
              {"type":"mindTopic","attrs":{"id":"seed-ideas","x":300,"y":190},"content":[T(Ideas)]},
              {"type":"mindBoundary","attrs":{"id":"seed-frame","topics":["seed-hotel","seed-walk"]},"content":[T(On foot)]},
              {"type":"mindRelation","attrs":{"id":"seed-line","from":"seed-hotel","to":"seed-ferry"},"content":[T(after)]}
            ]}
            """.Replace("NOTE", linkedNoteId).Replace("PICTURE", picture)
            .Replace("T(Harbour trip)", Title("Harbour trip")).Replace("T(Getting there)", Title("Getting there"))
            .Replace("T(Ferry at nine)", Title("Ferry at nine")).Replace("T(Car hire)", Title("Car hire"))
            .Replace("T(Booked by May)", Title("Booked by May")).Replace("T(Staying)", Title("Staying"))
            .Replace("T(Harbour hotel)", Title("Harbour hotel")).Replace("T(The quay)", Title("The quay"))
            .Replace("T(Ideas)", Title("Ideas")).Replace("T(On foot)", Title("On foot")).Replace("T(after)", Title("after"));
    }

    /// <summary>What the seeded PDF says: three pages, a line to a line.</summary>
    internal static readonly string[][] PdfPages =
    [
        ["Ferry timetable", "Morning 07:40", "Midday 12:15"],
        ["Sundays", "One ferry, at ten"],
        ["Return", "Evening 18:15", "The last ferry waits for nobody"],
    ];

    /// <summary>
    /// A PDF, drawn here so the seed needs no file, and imported as any PDF
    /// is: "Ferry timetable", three pages of plain text.
    /// </summary>
    private static void Pdf(Store store, string parentId)
    {
        var folder = Path.Combine(Path.GetTempPath(), $"heracles-seed-{Guid.NewGuid():N}");
        try
        {
            Directory.CreateDirectory(folder);
            var file = Path.Combine(folder, "Ferry timetable.pdf");
            if (!Heracles.Pdf.PdfBuilder.WriteSample(file, PdfPages))
            {
                Log.Info("seed: the PDF could not be written");
                return;
            }
            var (_, refusal) = Heracles.Workspaces.Workspace.ImportPdf(file, parentId, store);
            if (refusal is not null) Log.Info("seed: the PDF did not come in: " + refusal);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or DllNotFoundException)
        {
            Log.Info("seed: no PDF: " + error.GetType().Name);
        }
        finally
        {
            try { Directory.Delete(folder, recursive: true); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
        }
    }

    /// <summary>
    /// A picture made here, so the seed needs no file: sea, sand and a sun, 480
    /// by 200. Something with colour and shape in it, to be looked at.
    /// </summary>
    private static byte[] Picture()
    {
        const int width = 480;
        const int height = 200;
        var pixels = new byte[width * height * 4];
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                // Sky above, sea in the middle, sand below; a sun in the sky.
                var (red, green, blue) = y < 90 ? (150, 200, 240) : y < 150 ? (40, 110, 170) : (225, 200, 150);
                var fromSun = Math.Sqrt(Math.Pow(x - 370, 2) + Math.Pow(y - 48, 2));
                if (fromSun < 26) (red, green, blue) = (250, 210, 80);
                var at = (y * width + x) * 4;
                pixels[at] = (byte)blue;
                pixels[at + 1] = (byte)green;
                pixels[at + 2] = (byte)red;
                pixels[at + 3] = 255;
            }
        }
        var bitmap = System.Windows.Media.Imaging.BitmapSource.Create(
            width, height, 96, 96, System.Windows.Media.PixelFormats.Bgra32, null, pixels, width * 4);
        var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder();
        encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bitmap));
        using var stream = new MemoryStream();
        encoder.Save(stream);
        return stream.ToArray();
    }

    /// <summary>A board with a card of every sort: plain, done, and one with everything a card can say.</summary>
    private static void Board(Store store, Note list)
    {
        var columns = store.ListColumns(list.Id);
        var tent = store.CreateTask(new NewTask(TodoListId: list.Id, ColumnId: columns[0].Id, Title: "Tent", Description: "The green one.", Priority: 2));
        store.UpdateTask(tent.Id, new TaskPatch(Labels: ["camping"], DueDate: Heracles.Boards.TaskDates.DueDate(DateTimeOffset.Now.AddDays(3))));
        var pegs = store.CreateTask(new NewTask(TodoListId: list.Id, ParentTaskId: tent.Id, Title: "Pegs"));
        store.UpdateTask(pegs.Id, new TaskPatch(Completed: true));
        store.CreateTask(new NewTask(TodoListId: list.Id, ParentTaskId: tent.Id, Title: "Mallet"));
        store.CreateComment(tent.Id, "Borrow the big one?");
        store.CreateTask(new NewTask(TodoListId: list.Id, ColumnId: columns[0].Id, Title: "Stove"));
        store.CreateTask(new NewTask(TodoListId: list.Id, ColumnId: columns[1].Id, Title: "Map"));
        var lantern = store.CreateTask(new NewTask(TodoListId: list.Id, ColumnId: columns[2].Id, Title: "Lantern"));
        store.UpdateTask(lantern.Id, new TaskPatch(Completed: true));
    }
}
