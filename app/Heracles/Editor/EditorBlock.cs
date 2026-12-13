namespace Heracles.Editor;

/// <summary>
/// Makes ids for new blocks. Random in the app, in sequence in tests so that
/// a test can name the blocks an edit creates. Shared by whoever is handed
/// it, as an <c>inout</c> argument is on the Mac.
/// </summary>
internal sealed class BlockIds
{
    private readonly string? prefix;
    private int count;

    private BlockIds(string? prefix)
    {
        this.prefix = prefix;
    }

    /// <summary>Ids like the web editor made: lowercase UUIDs.</summary>
    public static BlockIds Random() => new(null);

    /// <summary><c>n1</c>, <c>n2</c>, and so on.</summary>
    public static BlockIds Sequential(string prefix = "n") => new(prefix);

    public string Make() => prefix is null ? Guid.NewGuid().ToString().ToLowerInvariant() : $"{prefix}{++count}";
}

/// <summary>
/// What a table is beyond its rows: its two header switches and the widths
/// its columns were given.
/// </summary>
internal sealed class TableSettings
{
    /// <summary>The first row is a header row.</summary>
    public bool HeaderRow { get; set; }

    /// <summary>The first cell of every row is a header.</summary>
    public bool HeaderColumn { get; set; }

    /// <summary>One for each column, in points. Null for a column that sizes itself.</summary>
    public List<double?> Widths { get; set; }

    public TableSettings(bool headerRow = false, bool headerColumn = false, IEnumerable<double?>? widths = null)
    {
        HeaderRow = headerRow;
        HeaderColumn = headerColumn;
        Widths = widths?.ToList() ?? [];
    }

    public TableSettings Clone() => new(HeaderRow, HeaderColumn, Widths);

    public bool SameAs(TableSettings other) =>
        HeaderRow == other.HeaderRow && HeaderColumn == other.HeaderColumn && Widths.SequenceEqual(other.Widths);
}

/// <summary>Where a cell's text sits. A cell that says nothing is aligned left.</summary>
internal enum CellAlign
{
    Left,
    Center,
    Right,
}

internal enum BlockKind
{
    Paragraph,
    Heading,

    // Items of a bullet list, a numbered list and a task list.
    Bullet,
    Numbered,
    Todo,
    Code,

    // Blocks that hold other blocks and have no text of their own.
    Quote,
    Callout,
    Toggle,

    // A row of columns, and one column of it.
    Columns,
    Column,
    Divider,
    Image,

    // A table, a row of it, and a cell of a row. A table holds rows and a
    // row holds cells. A cell has its text on it, as a list item has, and
    // holds nothing.
    Table,
    TableRow,
    TableCell,

    /// <summary>A block this editor does not know. It is kept as stored.</summary>
    Unknown,
}

/// <summary>
/// One block of a note.
///
/// The stored document nests lists the way HTML does: a list holds items, an
/// item holds a paragraph and then anything else. Here a list item is a block
/// of its own with its text on it and the rest as its children, and the list
/// around it is implied by its neighbours. That is the shape the editor works
/// in: every block is a row you can move.
///
/// A block is changed in place, as on the Mac. Where the Mac copies one by
/// assigning it, call <see cref="Clone"/>.
/// </summary>
internal sealed class Block
{
    /// <summary>
    /// The block's id. Links to a block use it. Rows, columns and unknown
    /// blocks have no stored id, and theirs lasts only while the note is open.
    /// </summary>
    public string Id { get; set; }

    public BlockKind Kind { get; set; }

    /// <summary>The block's text. Empty for blocks that have none.</summary>
    public RichText Text { get; set; }

    public List<Block> Children { get; set; }

    /// <summary>
    /// Attributes as stored, apart from the id: a heading's level, a task's
    /// state, and any this editor does not know.
    /// </summary>
    public Dictionary<string, JsonValue> Attrs { get; set; }

    /// <summary>For a list item, the id of the stored paragraph that holds its text.</summary>
    public string? ParagraphId { get; set; }

    /// <summary>
    /// True for an item that begins a list of its own although the block
    /// before it is an item of the same kind.
    /// </summary>
    public bool StartsList { get; set; }

    /// <summary>
    /// The stored attributes of the list an item begins, such as the number a
    /// numbered list starts from. Only the first item's are used.
    /// </summary>
    public Dictionary<string, JsonValue> ListAttrs { get; set; } = [];

    /// <summary>An unknown block, as stored.</summary>
    public JsonValue? Raw { get; set; }

    /// <summary>A table's header switches and column widths. Null on anything else.</summary>
    public TableSettings? Table { get; set; }

    /// <summary>
    /// True for a cell its table's switches make a header. Not stored:
    /// <see cref="EditorDocument.RefreshTables"/> works it out from where
    /// the cell is.
    /// </summary>
    public bool IsHeader { get; set; }

    /// <summary>
    /// What a cell of a table was last written as, and what it was then. A
    /// note is written whole at every pause in typing, and a sheet is ten
    /// thousand cells of which one has changed: the others are not built
    /// again. Nothing is stored of this, and it says nothing about the cell.
    /// </summary>
    internal (RichText Text, string Id, bool IsHeader, double? Width, int Attrs, CellAlign? Align, JsonValue Node)? Written { get; set; }

    public Block(
        string id, BlockKind kind, RichText? text = null, IEnumerable<Block>? children = null,
        IEnumerable<KeyValuePair<string, JsonValue>>? attrs = null, string? paragraphId = null)
    {
        Id = id;
        Kind = kind;
        Text = text ?? new RichText();
        Children = children?.ToList() ?? [];
        Attrs = attrs is null ? [] : new Dictionary<string, JsonValue>(attrs);
        ParagraphId = paragraphId;
        Table = kind == BlockKind.Table ? new TableSettings() : null;
    }

    // What kind of block

    public bool IsListItem => Kind is BlockKind.Bullet or BlockKind.Numbered or BlockKind.Todo;

    /// <summary>True for blocks whose text the user types into.</summary>
    public bool HasText => Kind is BlockKind.Paragraph or BlockKind.Heading or BlockKind.Code or BlockKind.TableCell || IsListItem;

    /// <summary>True for blocks that only hold other blocks.</summary>
    public bool IsContainer => Kind is BlockKind.Quote or BlockKind.Callout or BlockKind.Toggle or BlockKind.Columns or BlockKind.Column
        or BlockKind.Table or BlockKind.TableRow;

    /// <summary>True for a table and for the rows and cells of one.</summary>
    public bool IsTablePart => Kind is BlockKind.Table or BlockKind.TableRow or BlockKind.TableCell;

    /// <summary>True for blocks that may have children at all.</summary>
    public bool HoldsBlocks => IsListItem || IsContainer;

    // Attributes by name

    /// <summary>A heading's level, 1 to 6.</summary>
    public int Level
    {
        get => Math.Clamp(Attrs.GetValueOrDefault("level")?.IntValue ?? 1, 1, 6);
        set => Attrs["level"] = JsonValue.Of(Math.Clamp(value, 1, 6));
    }

    public bool IsChecked
    {
        get => Attrs.GetValueOrDefault("checked")?.BoolValue ?? false;
        set => Attrs["checked"] = JsonValue.Of(value);
    }

    public string Language
    {
        get => Attrs.GetValueOrDefault("language")?.StringValue ?? "plaintext";
        set => Attrs["language"] = JsonValue.Of(value);
    }

    public string Emoji
    {
        get => Attrs.GetValueOrDefault("emoji")?.StringValue ?? "💡";
        set => Attrs["emoji"] = JsonValue.Of(value);
    }

    /// <summary>Whether a toggle shows more than its first block.</summary>
    public bool IsOpen
    {
        get => Attrs.GetValueOrDefault("open")?.BoolValue ?? true;
        set => Attrs["open"] = JsonValue.Of(value);
    }

    /// <summary>A column's share of its row, as a weight. Equal weights are equal widths.</summary>
    public double Width
    {
        get => Attrs.GetValueOrDefault("width")?.DoubleValue is { } stored and > 0 ? stored : 1;
        set => Attrs["width"] = JsonValue.Of(value);
    }

    public string? ImageSource => Attrs.GetValueOrDefault("src")?.StringValue;

    /// <summary>Where a cell's text sits, when it says.</summary>
    public CellAlign? Align
    {
        get => Attrs.GetValueOrDefault("align")?.StringValue switch
        {
            "left" => CellAlign.Left,
            "center" => CellAlign.Center,
            "right" => CellAlign.Right,
            _ => null,
        };
        set
        {
            if (value is { } align) Attrs["align"] = JsonValue.Of(align.ToString().ToLowerInvariant());
            else Attrs.Remove("align");
        }
    }

    // Copies and comparison: what a Swift struct does by itself.

    /// <summary>A copy with nothing shared: its children are copies too.</summary>
    public Block Clone() => CopyHolding(Children.Select(child => child.Clone()));

    /// <summary>A copy of this block alone, holding the blocks given in place of its own.</summary>
    internal Block CopyHolding(IEnumerable<Block> children) => new(Id, Kind, Text, children, Attrs, ParagraphId)
    {
        StartsList = StartsList,
        ListAttrs = new Dictionary<string, JsonValue>(ListAttrs),
        Raw = Raw,
        Table = Table?.Clone(),
        IsHeader = IsHeader,
        Written = Written,
    };

    /// <summary>True when the two blocks hold the same things all the way down.</summary>
    public bool SameAs(Block other) =>
        Id == other.Id && Kind == other.Kind && Text == other.Text && ParagraphId == other.ParagraphId
        && StartsList == other.StartsList && Raw == other.Raw && IsHeader == other.IsHeader
        && (Table is null ? other.Table is null : other.Table is not null && Table.SameAs(other.Table))
        && Same(Attrs, other.Attrs) && Same(ListAttrs, other.ListAttrs)
        && Children.Count == other.Children.Count
        && Children.Zip(other.Children).All(pair => pair.First.SameAs(pair.Second));

    private static bool Same(Dictionary<string, JsonValue> a, Dictionary<string, JsonValue> b) =>
        a.Count == b.Count && a.All(entry => b.TryGetValue(entry.Key, out var value) && value == entry.Value);
}

/// <summary>A note's content as the editor holds it: a tree of blocks.</summary>
internal sealed partial class EditorDocument
{
    public List<Block> Blocks { get; set; }

    public EditorDocument(IEnumerable<Block> blocks)
    {
        Blocks = blocks.ToList();
    }

    /// <summary>A copy with nothing shared, for a snapshot or a comparison.</summary>
    public EditorDocument Clone() => new(Blocks.Select(block => block.Clone()));

    public bool SameAs(EditorDocument other) =>
        Blocks.Count == other.Blocks.Count && Blocks.Zip(other.Blocks).All(pair => pair.First.SameAs(pair.Second));

    /// <summary>
    /// Bring every table in step with its switches: each cell knows whether
    /// it is a header, and there is a width, or none, for each column.
    /// </summary>
    public void RefreshTables()
    {
        static void Refresh(List<Block> blocks)
        {
            foreach (var block in blocks)
            {
                if (block.Kind == BlockKind.Table) RefreshTable(block);
                else if (block.Children.Count > 0) Refresh(block.Children);
            }
        }

        Refresh(Blocks);
    }

    /// <summary>One table brought in step with its switches.</summary>
    internal static void RefreshTable(Block table)
    {
        var settings = table.Table ??= new TableSettings();
        var columns = table.Children.Count == 0 ? 0 : table.Children.Max(row => row.Children.Count);
        if (settings.Widths.Count > columns) settings.Widths.RemoveRange(columns, settings.Widths.Count - columns);
        while (settings.Widths.Count < columns) settings.Widths.Add(null);
        for (var row = 0; row < table.Children.Count; row++)
        {
            var cells = table.Children[row].Children;
            for (var column = 0; column < cells.Count; column++)
            {
                cells[column].IsHeader = (row == 0 && settings.HeaderRow) || (column == 0 && settings.HeaderColumn);
            }
        }
    }

    // Reading and writing the stored document

    private static readonly (string Type, BlockKind Kind)[] ListTypes =
    [
        ("bulletList", BlockKind.Bullet), ("orderedList", BlockKind.Numbered), ("taskList", BlockKind.Todo),
    ];

    private static readonly Dictionary<string, BlockKind> BlockTypes = new()
    {
        ["paragraph"] = BlockKind.Paragraph, ["heading"] = BlockKind.Heading, ["blockquote"] = BlockKind.Quote,
        ["calloutBlock"] = BlockKind.Callout, ["toggleBlock"] = BlockKind.Toggle, ["columnBlock"] = BlockKind.Columns,
        ["column"] = BlockKind.Column, ["horizontalRule"] = BlockKind.Divider, ["codeMirrorBlock"] = BlockKind.Code,
        ["image"] = BlockKind.Image,
    };

    /// <summary>
    /// Read a stored document. Null when the text is not one.
    ///
    /// Every block ends up with an id of its own: a block stored without one
    /// is given one, and so is the second block to carry the same id.
    /// </summary>
    public static EditorDocument? FromJson(string json, BlockIds ids)
    {
        if (JsonValue.Parse(json) is not { } root || root["type"]?.StringValue != "doc") return null;
        var reader = new Reader(ids);
        var blocks = reader.Blocks(root["content"]?.ArrayValue ?? []);
        if (blocks.Count == 0) blocks.Add(new Block(ids.Make(), BlockKind.Paragraph));
        return new EditorDocument(blocks);
    }

    /// <summary>The document to store.</summary>
    public string Json => JsonValue.ObjectOf(("type", JsonValue.Of("doc")), ("content", JsonValue.ArrayOf(Nodes(Blocks)))).Text;

    /// <summary>Blocks as the nodes of a stored document.</summary>
    internal static List<JsonValue> Nodes(IReadOnlyList<Block> blocks)
    {
        var nodes = new List<JsonValue>();
        var index = 0;
        while (index < blocks.Count)
        {
            var block = blocks[index];
            if (!block.IsListItem)
            {
                nodes.Add(Node(block));
                index++;
                continue;
            }
            // Items of one kind in a row are one list, until an item says it
            // begins another.
            var items = new List<JsonValue> { Item(block) };
            index++;
            while (index < blocks.Count && blocks[index].Kind == block.Kind && !blocks[index].StartsList)
            {
                items.Add(Item(blocks[index]));
                index++;
            }
            var list = new Dictionary<string, JsonValue>
            {
                ["type"] = JsonValue.Of(ListTypes.First(type => type.Kind == block.Kind).Type),
                ["content"] = JsonValue.ArrayOf(items),
            };
            if (block.ListAttrs.Count > 0) list["attrs"] = JsonValue.ObjectOf(block.ListAttrs);
            nodes.Add(JsonValue.ObjectOf(list));
        }
        return nodes;
    }

    private static JsonValue Item(Block block)
    {
        var paragraph = new Dictionary<string, JsonValue> { ["type"] = JsonValue.Of("paragraph") };
        if (block.ParagraphId is { } paragraphId) paragraph["attrs"] = JsonValue.ObjectOf(("blockId", JsonValue.Of(paragraphId)));
        var inline = block.Text.InlineJson;
        if (inline.Count > 0) paragraph["content"] = JsonValue.ArrayOf(inline);

        var attrs = new Dictionary<string, JsonValue>(block.Attrs) { ["blockId"] = JsonValue.Of(block.Id) };
        if (block.Kind == BlockKind.Todo && !attrs.ContainsKey("checked")) attrs["checked"] = JsonValue.Of(false);
        return JsonValue.ObjectOf(
            ("type", JsonValue.Of(block.Kind == BlockKind.Todo ? "taskItem" : "listItem")),
            ("attrs", JsonValue.ObjectOf(attrs)),
            ("content", JsonValue.ArrayOf(Nodes(block.Children).Prepend(JsonValue.ObjectOf(paragraph)))));
    }

    private static JsonValue Node(Block block)
    {
        var attrs = new Dictionary<string, JsonValue>(block.Attrs);
        var node = new Dictionary<string, JsonValue>();
        switch (block.Kind)
        {
            case BlockKind.Paragraph:
            case BlockKind.Heading:
                node["type"] = JsonValue.Of(block.Kind == BlockKind.Heading ? "heading" : "paragraph");
                attrs["blockId"] = JsonValue.Of(block.Id);
                var inline = block.Text.InlineJson;
                if (inline.Count > 0) node["content"] = JsonValue.ArrayOf(inline);
                break;
            case BlockKind.Code:
                node["type"] = JsonValue.Of("codeMirrorBlock");
                attrs["blockId"] = JsonValue.Of(block.Id);
                attrs["language"] = JsonValue.Of(block.Language);
                attrs["code"] = JsonValue.Of(block.Text.String);
                break;
            case BlockKind.Quote:
            case BlockKind.Callout:
            case BlockKind.Toggle:
                node["type"] = JsonValue.Of(block.Kind switch
                {
                    BlockKind.Quote => "blockquote",
                    BlockKind.Callout => "calloutBlock",
                    _ => "toggleBlock",
                });
                attrs["blockId"] = JsonValue.Of(block.Id);
                // These must hold at least one block to be a valid document.
                var inside = Nodes(block.Children);
                node["content"] = JsonValue.ArrayOf(inside.Count == 0 ? [JsonValue.ObjectOf(("type", JsonValue.Of("paragraph")))] : inside);
                break;
            case BlockKind.Columns:
                node["type"] = JsonValue.Of("columnBlock");
                node["content"] = JsonValue.ArrayOf(Nodes(block.Children));
                break;
            case BlockKind.Column:
                node["type"] = JsonValue.Of("column");
                node["content"] = JsonValue.ArrayOf(Nodes(block.Children));
                break;
            case BlockKind.Divider:
                node["type"] = JsonValue.Of("horizontalRule");
                attrs["blockId"] = JsonValue.Of(block.Id);
                break;
            case BlockKind.Image:
                node["type"] = JsonValue.Of("image");
                attrs["blockId"] = JsonValue.Of(block.Id);
                break;
            case BlockKind.Table:
                return TableNode(block);
            case BlockKind.TableRow:
                // Only ever written by its table. Alone it is nothing.
                return JsonValue.ObjectOf(("type", JsonValue.Of("paragraph")));
            case BlockKind.TableCell:
                // Outside a table a cell is its text.
                node["type"] = JsonValue.Of("paragraph");
                attrs = new Dictionary<string, JsonValue> { ["blockId"] = JsonValue.Of(block.Id) };
                var words = block.Text.InlineJson;
                if (words.Count > 0) node["content"] = JsonValue.ArrayOf(words);
                break;
            case BlockKind.Unknown:
                return block.Raw ?? JsonValue.ObjectOf(("type", JsonValue.Of("paragraph")));
            default:
                // List items are written by Nodes, which knows the list around them.
                return Item(block);
        }
        if (attrs.Count > 0) node["attrs"] = JsonValue.ObjectOf(attrs);
        return JsonValue.ObjectOf(node);
    }

    /// <summary>
    /// A table as its stored node. Which cells are headers comes from the
    /// table's two switches and each cell's place, and a column's width is
    /// written on every cell of the column. A cell's attributes are written
    /// only when they say something: a sheet is thousands of cells.
    /// </summary>
    private static JsonValue TableNode(Block block)
    {
        var settings = block.Table ?? new TableSettings();
        var rows = new List<JsonValue>(block.Children.Count);
        for (var rowIndex = 0; rowIndex < block.Children.Count; rowIndex++)
        {
            var row = block.Children[rowIndex];
            var cells = new List<JsonValue>(row.Children.Count);
            for (var columnIndex = 0; columnIndex < row.Children.Count; columnIndex++)
            {
                var cell = row.Children[columnIndex];
                var stored = columnIndex < settings.Widths.Count ? settings.Widths[columnIndex] : null;
                var asHeader = (rowIndex == 0 && settings.HeaderRow) || (columnIndex == 0 && settings.HeaderColumn);
                // A cell that is as it was when it was last written is
                // written as it was. Of its attributes only its alignment is
                // ever changed here, so how many there are and what the
                // alignment is say whether any has.
                if (cell.Written is { } written && ReferenceEquals(written.Text, cell.Text) && written.Id == cell.Id
                    && written.IsHeader == asHeader && written.Width == stored && written.Attrs == cell.Attrs.Count
                    && written.Align == cell.Align)
                {
                    cells.Add(written.Node);
                    continue;
                }
                var attrs = new Dictionary<string, JsonValue>(cell.Attrs);
                if (stored is { } width) attrs["colwidth"] = JsonValue.ArrayOf([JsonValue.Of(width)]);
                var paragraph = new Dictionary<string, JsonValue>
                {
                    ["type"] = JsonValue.Of("paragraph"),
                    ["attrs"] = JsonValue.ObjectOf(("blockId", JsonValue.Of(cell.Id))),
                };
                var inline = cell.Text.InlineJson;
                if (inline.Count > 0) paragraph["content"] = JsonValue.ArrayOf(inline);
                var node = new Dictionary<string, JsonValue>
                {
                    ["type"] = JsonValue.Of(asHeader ? "tableHeader" : "tableCell"),
                    ["content"] = JsonValue.ArrayOf([JsonValue.ObjectOf(paragraph)]),
                };
                if (attrs.Count > 0) node["attrs"] = JsonValue.ObjectOf(attrs);
                var made = (JsonObject)JsonValue.ObjectOf(node) with { KeepsText = true };
                cell.Written = (cell.Text, cell.Id, asHeader, stored, cell.Attrs.Count, cell.Align, made);
                cells.Add(made);
            }
            var rowNode = new Dictionary<string, JsonValue>
            {
                ["type"] = JsonValue.Of("tableRow"),
                ["content"] = JsonValue.ArrayOf(cells),
            };
            if (row.Attrs.Count > 0) rowNode["attrs"] = JsonValue.ObjectOf(row.Attrs);
            rows.Add(JsonValue.ObjectOf(rowNode));
        }
        var tableAttrs = new Dictionary<string, JsonValue>(block.Attrs) { ["blockId"] = JsonValue.Of(block.Id) };
        return JsonValue.ObjectOf(
            ("type", JsonValue.Of("table")), ("attrs", JsonValue.ObjectOf(tableAttrs)), ("content", JsonValue.ArrayOf(rows)));
    }

    private sealed class Reader(BlockIds ids)
    {
        private readonly HashSet<string> seen = [];

        /// <summary>
        /// The id stored on a node, or a new one when it has none or when an
        /// earlier block already has it.
        /// </summary>
        private string Id(IReadOnlyDictionary<string, JsonValue>? attrs)
        {
            if (attrs?.GetValueOrDefault("blockId")?.StringValue is { Length: > 0 } stored && seen.Add(stored)) return stored;
            var made = ids.Make();
            while (!seen.Add(made)) made = ids.Make();
            return made;
        }

        private static Dictionary<string, JsonValue> Attrs(JsonValue node, params string[] without)
        {
            var attrs = new Dictionary<string, JsonValue>(node["attrs"]?.ObjectValue ?? new Dictionary<string, JsonValue>());
            foreach (var name in without) attrs.Remove(name);
            return attrs;
        }

        public List<Block> Blocks(IReadOnlyList<JsonValue> nodes)
        {
            var blocks = new List<Block>();
            foreach (var node in nodes)
            {
                var type = node["type"]?.StringValue ?? "";
                var list = ListTypes.FirstOrDefault(candidate => candidate.Type == type);
                if (list.Type is null)
                {
                    blocks.Add(Block(node, type));
                    continue;
                }
                var items = node["content"]?.ArrayValue ?? [];
                for (var index = 0; index < items.Count; index++)
                {
                    var block = Item(items[index], list.Kind);
                    if (index == 0)
                    {
                        block.ListAttrs = Attrs(node);
                        block.StartsList = blocks.Count > 0 && blocks[^1].Kind == list.Kind;
                    }
                    blocks.Add(block);
                }
            }
            return blocks;
        }

        private Block Item(JsonValue node, BlockKind kind)
        {
            var block = new Block(Id(node["attrs"]?.ObjectValue), kind, attrs: Attrs(node, "blockId"));
            var content = (node["content"]?.ArrayValue ?? []).ToList();
            // An item's text is its first paragraph. Whatever follows is nested in it.
            if (content.Count > 0 && content[0]["type"]?.StringValue == "paragraph")
            {
                block.Text = RichText.FromInline(content[0]["content"]?.ArrayValue ?? []);
                block.ParagraphId = Id(content[0]["attrs"]?.ObjectValue);
                content.RemoveAt(0);
            }
            else
            {
                block.ParagraphId = Id(null);
            }
            block.Children = Blocks(content);
            return block;
        }

        private Block Block(JsonValue node, string type)
        {
            var content = node["content"]?.ArrayValue ?? [];
            if (type == "table" && IsTableOfText(node)) return Table(node);
            if (!BlockTypes.TryGetValue(type, out var kind))
            {
                return new Block(Id(node["attrs"]?.ObjectValue), BlockKind.Unknown) { Raw = node };
            }
            var block = new Block(Id(node["attrs"]?.ObjectValue), kind, attrs: Attrs(node, "blockId"));
            switch (kind)
            {
                case BlockKind.Paragraph:
                case BlockKind.Heading:
                    block.Text = RichText.FromInline(content);
                    break;
                case BlockKind.Code:
                    block.Text = new RichText(block.Attrs.GetValueOrDefault("code")?.StringValue ?? "");
                    block.Attrs.Remove("code");
                    break;
                case BlockKind.Quote:
                case BlockKind.Callout:
                case BlockKind.Toggle:
                case BlockKind.Columns:
                case BlockKind.Column:
                    block.Children = Blocks(content);
                    break;
            }
            return block;
        }

        /// <summary>
        /// True for a table this editor can hold: rows of cells, none
        /// merged, each holding paragraphs and nothing else. Any other table
        /// was made by something that knows more, and is kept as stored.
        /// </summary>
        private static bool IsTableOfText(JsonValue node)
        {
            if (node["content"]?.ArrayValue is not { Count: > 0 } rows) return false;
            return rows.All(row =>
            {
                if (row["type"]?.StringValue != "tableRow" || row["content"]?.ArrayValue is not { Count: > 0 } cells) return false;
                return cells.All(cell =>
                {
                    if (cell["type"]?.StringValue is not ("tableCell" or "tableHeader")) return false;
                    foreach (var name in (string[])["colspan", "rowspan"])
                    {
                        if (cell["attrs"]?[name] is { } span and not JsonNull && span.IntValue != 1) return false;
                    }
                    return (cell["content"]?.ArrayValue ?? []).All(inner => inner["type"]?.StringValue == "paragraph");
                });
            });
        }

        private Block Table(JsonValue node)
        {
            var table = new Block(Id(node["attrs"]?.ObjectValue), BlockKind.Table, attrs: Attrs(node, "blockId"));
            var widths = new List<double?>();
            // Which cells were stored as headers, row by row.
            var headers = new List<List<bool>>();
            var rowNodes = node["content"]?.ArrayValue ?? [];
            for (var rowIndex = 0; rowIndex < rowNodes.Count; rowIndex++)
            {
                var rowNode = rowNodes[rowIndex];
                var row = new Block(Id(null), BlockKind.TableRow, attrs: Attrs(rowNode));
                var rowHeaders = new List<bool>();
                foreach (var cellNode in rowNode["content"]?.ArrayValue ?? [])
                {
                    var paragraphs = cellNode["content"]?.ArrayValue ?? [];
                    // A cell is known by the id of its paragraph, so a link
                    // to the paragraph is a link to the cell.
                    var cell = new Block(
                        Id(paragraphs.Count > 0 ? paragraphs[0]["attrs"]?.ObjectValue : null), BlockKind.TableCell,
                        attrs: Attrs(cellNode, "colwidth", "colspan", "rowspan"));
                    var text = new RichText();
                    for (var index = 0; index < paragraphs.Count; index++)
                    {
                        if (index > 0) text += new RichText("\n");
                        text += RichText.FromInline(paragraphs[index]["content"]?.ArrayValue ?? []);
                    }
                    cell.Text = text;
                    if (rowIndex == 0)
                    {
                        var width = cellNode["attrs"]?["colwidth"]?.ArrayValue is { Count: > 0 } stored ? stored[0].DoubleValue : null;
                        widths.Add(width is > 0 ? width : null);
                    }
                    rowHeaders.Add(cellNode["type"]?.StringValue == "tableHeader");
                    row.Children.Add(cell);
                }
                headers.Add(rowHeaders);
                table.Children.Add(row);
            }

            // Every row is as long as the longest.
            var columns = table.Children.Count == 0 ? 0 : table.Children.Max(row => row.Children.Count);
            foreach (var row in table.Children)
            {
                while (row.Children.Count < columns) row.Children.Add(new Block(Id(null), BlockKind.TableCell));
            }
            // A header row is one whose every cell was a header. A header
            // column needs more than one row to be told from a header row.
            var headerRow = headers.Count > 0 && headers[0].All(isHeader => isHeader);
            var headerColumn = headers.Count > 1 && headers.All(row => row.Count > 0 && row[0]);
            table.Table = new TableSettings(headerRow, headerColumn, widths);
            RefreshTable(table);
            return table;
        }
    }
}
