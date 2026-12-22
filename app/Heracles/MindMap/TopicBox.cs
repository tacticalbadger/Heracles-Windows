using System.Collections.Immutable;
using System.Globalization;
using System.Windows.Media;
using Heracles.Editor;
using Heracles.Emojis;

namespace Heracles.MindMap;

/// <summary>A topic's parts, each a rectangle from the topic's own top left.</summary>
internal sealed record TopicBox
{
    public Size Size { get; init; }

    /// <summary>The word "Summary" before a summary's title, in the outline.</summary>
    public Rect? SummaryTag { get; init; }

    public Rect? Picture { get; init; }

    public Rect? Checkbox { get; init; }

    public ImmutableArray<Rect> Markers { get; init; } = [];

    public Rect Text { get; init; }

    public Rect? NoteSign { get; init; }

    public Rect? LinkSign { get; init; }

    public ImmutableArray<Rect> Labels { get; init; } = [];

    public bool Equals(TopicBox? other) =>
        other is not null && Size == other.Size && SummaryTag == other.SummaryTag && Picture == other.Picture
        && Checkbox == other.Checkbox && Text == other.Text && NoteSign == other.NoteSign && LinkSign == other.LinkSign
        && Markers.SequenceEqual(other.Markers) && Labels.SequenceEqual(other.Labels);

    public override int GetHashCode() => HashCode.Combine(Size, Text, Markers.Length, Labels.Length);
}

/// <summary>
/// The colour a title is set in: the text's own, or white or black on a
/// solid fill.
/// </summary>
internal enum TitleInk
{
    Plain,
    White,
    Black,
}

/// <summary>
/// A line of text with its marks, laid out to be measured and drawn: a
/// topic's title. It is the engine that draws it that measures it, so a
/// title wraps the same when measured and when drawn.
///
/// The Mac lays a title out with the engine its table's cells use. Here it
/// is the system's formatted text, which a canvas draws straight from: no
/// view is made for a title. Emoji the panel offers are drawn as their
/// pictures, in colour, over the place the text keeps for them.
/// </summary>
internal sealed class TopicTitle
{
    /// <summary>What the screen's scaling is, for text made sharp on it. 1 until a map is shown.</summary>
    public static double PixelsPerDip { get; set; } = 1;

    private readonly FormattedText text;
    private readonly List<(int Start, int Length, string Emoji)> emoji = [];
    private readonly List<(int Start, int Length)> code = [];
    private readonly Brush codePanel;

    /// <summary>The words, as plain text.</summary>
    public string Words { get; }

    private TopicTitle(FormattedText text, string words, Brush codePanel)
    {
        this.text = text;
        this.codePanel = codePanel;
        Words = words;
    }

    private static FormattedText Formatted(string words, EditorFont font, Brush ink) => new(
        words, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
        new Typeface(font.Family, FontStyles.Normal, font.Weight, FontStretches.Normal), font.Size, ink, PixelsPerDip)
    {
        LineHeight = MapLook.LineHeight(font),
    };

    /// <summary>Plain words in one colour.</summary>
    public static TopicTitle Plain(string words, EditorFont font, Brush ink) => new(Formatted(words, font, ink), words, Brushes.Transparent);

    /// <summary>A title with its marks: bold, italic, underline, strikethrough, code and links.</summary>
    public static TopicTitle Marked(RichText rich, EditorFont font, Brush ink, MapColours colours, bool plainInk)
    {
        var words = rich.String;
        var formatted = Formatted(words, font, ink);
        var title = new TopicTitle(formatted, words, MapColours.Brush(Colors.Gray, 0.12));
        var at = 0;
        foreach (var span in rich.Spans)
        {
            var length = span.Length;
            if (length == 0) continue;
            var style = span.Style;
            if (span.Atom is not null)
            {
                formatted.SetForegroundBrush(MapColours.Brush(colours.Tertiary), at, length);
            }
            else
            {
                if (style.Bold) formatted.SetFontWeight(FontWeights.Bold, at, length);
                if (style.Italic) formatted.SetFontStyle(FontStyles.Italic, at, length);
                if (style.Code)
                {
                    formatted.SetFontFamily(EditorTheme.Mono, at, length);
                    formatted.SetFontSize(Math.Round(font.Size * 0.9), at, length);
                    if (plainInk) formatted.SetForegroundBrush(MapColours.Brush(colours.Code), at, length);
                    title.code.Add((at, length));
                }
                if (style.Link is not null && plainInk) formatted.SetForegroundBrush(MapColours.Brush(colours.Link), at, length);
                var underlined = style.Underline || style.Link is not null;
                if (style.Strike || underlined)
                {
                    var decorations = new TextDecorationCollection();
                    if (style.Strike) decorations.Add(TextDecorations.Strikethrough);
                    if (underlined) decorations.Add(TextDecorations.Underline);
                    decorations.Freeze();
                    formatted.SetTextDecorations(decorations, at, length);
                }
            }
            at += length;
        }
        // The emoji are found by the core's list, as the panel they are
        // chosen from has them, and only those this PC has a picture for.
        var known = EmojiCatalog.System;
        if (known.MayHold(words))
        {
            foreach (var (start, length) in known.Runs(words))
            {
                var one = words.Substring(start, length);
                if (EmojiGlyphs.Picture(one) is null) continue;
                formatted.SetForegroundBrush(Brushes.Transparent, start, length);
                title.emoji.Add((start, length, one));
            }
        }
        return title;
    }

    /// <summary>How wide the text is on lines as long as they like.</summary>
    public double NaturalWidth
    {
        get
        {
            text.MaxTextWidth = 0;
            return Math.Ceiling(text.WidthIncludingTrailingWhitespace);
        }
    }

    /// <summary>How tall the text is in lines no wider than this: never less than a line.</summary>
    public double Height(double width)
    {
        Wrap(width);
        return Math.Max(Math.Ceiling(text.Height), text.LineHeight);
    }

    /// <summary>The width its lines are held to, from now on.</summary>
    public void Wrap(double width) => text.MaxTextWidth = Math.Max(width, 1);

    /// <summary>The width of the widest line, as it is wrapped.</summary>
    public double Width => Math.Ceiling(text.WidthIncludingTrailingWhitespace);

    /// <summary>A line and no more, cut short with an ellipsis where it would run past its width.</summary>
    public void OneLine(double width)
    {
        text.MaxTextWidth = Math.Max(width, 1);
        text.MaxLineCount = 1;
        text.Trimming = TextTrimming.CharacterEllipsis;
    }

    public void Draw(DrawingContext context, Point origin)
    {
        foreach (var (start, length) in code)
        {
            if (text.BuildHighlightGeometry(origin, start, length) is { } panel) context.DrawGeometry(codePanel, null, panel);
        }
        context.DrawText(text, origin);
        foreach (var (start, length, one) in emoji)
        {
            if (EmojiGlyphs.Picture(one) is not { } picture || text.BuildHighlightGeometry(origin, start, length) is not { } place) continue;
            // A square of the line's height, in the middle of the room the
            // text kept for it.
            var room = place.Bounds;
            var side = Math.Min(room.Width, room.Height);
            context.DrawImage(picture, new Rect(room.X + (room.Width - side) / 2, room.Y + (room.Height - side) / 2, side, side));
        }
    }
}

/// <summary>
/// Measures topics: what each one's title says, and where its parts go.
///
/// A box is worked out from everything that shows in it and remembered by
/// all of that, so that changing one topic measures that topic alone, and
/// laying a map out again after a change costs one measurement and not one
/// for every topic. The text is measured by what draws it, so a title wraps
/// the same when measured and when drawn.
/// </summary>
internal sealed class TopicMeasurer
{
    /// <summary>What a topic that stands for a note shows: the note's name and icon. Null for a note that is gone.</summary>
    public Func<string, (string Title, string? Icon)?> NoteNamed { get; set; } = _ => null;

    /// <summary>The colours titles are set in: the light's, until a map says it is in the dark.</summary>
    public MapColours Colours
    {
        get;
        set
        {
            if (ReferenceEquals(field, value)) return;
            field = value;
            titles.Clear();
        }
    }

    = MapColours.Light;

    /// <summary>Boxes worked out and not remembered.</summary>
    public int Measured { get; private set; }

    public const double TitleWidth = 300;
    public const double CentreTitleWidth = 360;
    public static readonly Size LargestPicture = new(240, 180);

    /// <summary>
    /// What a picture takes before it has come, so that the map does not
    /// jump far when it does.
    /// </summary>
    public static readonly Size PendingPicture = new(120, 90);

    public const double CheckboxSide = 14;
    public const double SignSide = 12;
    public const double Gap = 4;
    public static readonly EditorFont LabelFont = new(EditorTheme.Prose, 11, FontWeights.Normal);

    /// <summary>Round a label's words, inside its tag.</summary>
    public static readonly Size LabelPadding = new(6, 2);

    /// <summary>The word an outline's row puts before a summary's title, in its type.</summary>
    public const string SummaryWord = "Summary";

    /// <summary>
    /// Everything a box depends on. Fields of a topic that do not show,
    /// such as whether it is folded or where it floats, are left out.
    /// </summary>
    private readonly record struct Key(
        string Title, string Labels, string Markers, MapCheck? Check, bool HasNote, bool HasLink, string? Picture, Size? PictureSize,
        TopicLevel Level, MapLookName Look, bool IsRoot, double? Widest, bool IsSummaryRow, string? NoteTitle, string? NoteIcon,
        bool NoteIsMissing);

    private Dictionary<Key, TopicBox> boxes = [];

    /// <summary>
    /// The boxes asked for since the map was last laid out. Only these are
    /// kept after the next layout, so that every title typed on the way to
    /// the one kept does not stay remembered.
    /// </summary>
    private Dictionary<Key, TopicBox> used = [];

    /// <summary>Titles laid out to be drawn, by what they say and the colour they are in.</summary>
    private readonly Dictionary<(Key, TitleInk), TopicTitle> titles = [];
    private readonly HashSet<(Key, TitleInk)> titlesUsed = [];

    /// <summary>The size of each picture that has come, by its source.</summary>
    private readonly Dictionary<string, Size> pictureSizes = new(StringComparer.Ordinal);

    /// <summary>How many boxes are remembered.</summary>
    public int Remembered => boxes.Count;

    /// <summary>The map was laid out: forget every box it did not ask for.</summary>
    public void KeepOnlyBoxesUsedSinceLastTime()
    {
        boxes = used;
        used = new Dictionary<Key, TopicBox>(boxes.Count);
        // A title is drawn after the layout that measured it, so those of
        // the boxes kept are kept with them.
        foreach (var key in titles.Keys.Where(key => !boxes.ContainsKey(key.Item1)).ToList()) titles.Remove(key);
        titlesUsed.Clear();
    }

    /// <summary>Forget every box: a note was renamed, or the look of the system changed.</summary>
    public void Forget()
    {
        boxes.Clear();
        used.Clear();
        titles.Clear();
        titlesUsed.Clear();
    }

    /// <summary>A picture came, this big. The boxes that showed it are forgotten.</summary>
    public void SetPictureSize(Size size, string source)
    {
        if (pictureSizes.TryGetValue(source, out var known) && known == size) return;
        pictureSizes[source] = size;
        foreach (var key in boxes.Keys.Where(key => key.Picture == source).ToList()) boxes.Remove(key);
        foreach (var key in used.Keys.Where(key => key.Picture == source).ToList()) used.Remove(key);
    }

    // What a topic is

    public static TopicLevel LevelOf(string id, MindMapDocument document, bool outline)
    {
        if (outline) return TopicLevel.Row;
        if (id == document.RootId) return TopicLevel.Centre;
        return document.Topics.GetValueOrDefault(id) is { } topic && topic.Parent == document.RootId && topic.Summary is null
            ? TopicLevel.Main
            : TopicLevel.Other;
    }

    /// <summary>The note a topic stands for: one with no title whose link is to a note.</summary>
    public static string? NoteIdOf(MapTopic topic) =>
        topic.Title.IsEmpty && topic.Href is { } href && Uri.TryCreate(href, UriKind.Absolute, out var address)
            ? Heracles.Model.AppLink.Parse(address)?.NoteId
            : null;

    /// <summary>
    /// What the map shows for a topic that only stands for a note: the
    /// note's name with its icon, "Untitled", or "Missing note" for a note
    /// that is gone. Null for any other topic. The canvas draws it, and a
    /// copy is given it, where nothing can look the note up.
    /// </summary>
    public (string Name, bool IsMissing)? ShownName(MapTopic topic)
    {
        if (NoteIdOf(topic) is not { } noteId) return null;
        if (NoteNamed(noteId) is not { } note) return ("Missing note", true);
        var name = note.Title.Length == 0 ? "Untitled" : note.Title;
        return (string.IsNullOrEmpty(note.Icon) ? name : $"{note.Icon} {name}", false);
    }

    /// <summary>Where a topic's picture comes from.</summary>
    public static string? PictureSource(MapTopic topic) =>
        topic.Image?["attrs"]?["src"]?.StringValue is { Length: > 0 } source ? source : null;

    private Key KeyOf(MapTopic topic, TopicLevel level, MapLookName look, bool isRoot, double? widest)
    {
        var picture = PictureSource(topic);
        Size? loaded = picture is not null && pictureSizes.TryGetValue(picture, out var size) ? size : null;
        var standsFor = NoteIdOf(topic);
        var note = standsFor is null ? null : NoteNamed(standsFor);
        return new Key(
            topic.Title.IsEmpty ? "" : JsonValue.ArrayOf(topic.Title).Text, string.Join("\u001f", topic.Labels), string.Join("\u001f", topic.Markers),
            topic.Check, !topic.Note.IsEmpty, !string.IsNullOrEmpty(topic.Href), picture, loaded, level, look, isRoot, widest,
            IsSummaryRow(topic, level), note?.Title, note?.Icon, standsFor is not null && note is null);
    }

    /// <summary>
    /// A topic's title as it is drawn, wrapped as it was measured: in white
    /// or black on a solid fill, and with "Topic", "Central topic" or the
    /// note's name, in grey, when it has none.
    /// </summary>
    public TopicTitle Title(MapTopic topic, TopicLevel level, MapLookName look, bool isRoot, TitleInk ink = TitleInk.Plain, double? widest = null)
    {
        var key = (KeyOf(topic, level, look, isRoot, widest), ink);
        titlesUsed.Add(key);
        if (titles.TryGetValue(key, out var known)) return known;
        var made = MakeTitle(topic, level, look, isRoot, ink);
        made.Wrap(Box(topic, level, look, isRoot, widest).Text.Width);
        if (titles.Count > 8192) titles.Clear();
        return titles[key] = made;
    }

    private TopicTitle MakeTitle(MapTopic topic, TopicLevel level, MapLookName look, bool isRoot, TitleInk ink)
    {
        var style = MapLook.Named(look).StyleFor(level);
        var colour = ink switch
        {
            TitleInk.White => Colors.White,
            TitleInk.Black => Colors.Black,
            _ => Colours.Label,
        };
        var faint = ink == TitleInk.Plain ? MapColours.Brush(Colours.Tertiary) : MapColours.Brush(colour, 0.6);
        if (!topic.Title.IsEmpty)
        {
            return TopicTitle.Marked(RichText.FromInline(topic.Title), style.Font, MapColours.Brush(colour), Colours, ink == TitleInk.Plain);
        }
        if (ShownName(topic) is { } shown)
        {
            // An icon is an emoji, drawn in colour as in a title.
            return TopicTitle.Marked(new RichText(shown.Name), style.Font, shown.IsMissing ? faint : MapColours.Brush(colour), Colours, ink == TitleInk.Plain);
        }
        return TopicTitle.Plain(isRoot || level == TopicLevel.Centre ? "Central topic" : "Topic", style.Font, faint);
    }

    // Measuring

    public TopicBox Box(MapTopic topic, TopicLevel level, MapLookName look, bool isRoot = false, double? widest = null)
    {
        var key = KeyOf(topic, level, look, isRoot, widest);
        if (boxes.TryGetValue(key, out var known))
        {
            used[key] = known;
            return known;
        }
        Measured++;
        var box = Measure(topic, level, look, isRoot, widest, key.Picture is null ? null : key.PictureSize ?? PendingPicture);
        boxes[key] = box;
        used[key] = box;
        return box;
    }

    /// <summary>
    /// A summary's topic, as a row of the outline: it says what it is,
    /// because the outline draws no bracket.
    /// </summary>
    public static bool IsSummaryRow(MapTopic topic, TopicLevel level) => level == TopicLevel.Row && topic.Summary is not null;

    /// <summary>
    /// A picture's size on the map: as it is, or made smaller to fit the
    /// largest, keeping its proportions.
    /// </summary>
    public static Size Fitted(Size size)
    {
        if (size.IsEmpty || !(size.Width > 0) || !(size.Height > 0) || !double.IsFinite(size.Width) || !double.IsFinite(size.Height))
        {
            return PendingPicture;
        }
        var scale = Math.Min(1, Math.Min(LargestPicture.Width / size.Width, LargestPicture.Height / size.Height));
        return new Size(Math.Round(size.Width * scale, MidpointRounding.AwayFromZero), Math.Round(size.Height * scale, MidpointRounding.AwayFromZero));
    }

    /// <summary>The width of plain words set in a font.</summary>
    public static double WidthOf(string words, EditorFont font) => TopicTitle.Plain(words, font, Brushes.Black).NaturalWidth;

    /// <summary>The tag a label is drawn in, before it is put anywhere.</summary>
    public static Size LabelSize(string label, double widest)
    {
        var height = MapLook.LineHeight(LabelFont) + 2 * LabelPadding.Height;
        return new Size(Math.Min(WidthOf(label, LabelFont) + 2 * LabelPadding.Width, Math.Max(widest, 0)), Math.Ceiling(height));
    }

    /// <summary>
    /// The parts laid out in the design's order: the picture above; then
    /// one line of checkbox, markers, title, note sign and link sign; then
    /// the labels beneath, wrapping; all inside the padding. The line and
    /// the rows of labels start at the leading edge, so that a title reads
    /// from where its labels do; only the centre's are centred, as it is
    /// the middle of the map. A picture is centred over the topic.
    /// </summary>
    private TopicBox Measure(MapTopic topic, TopicLevel level, MapLookName look, bool isRoot, double? widest, Size? picture)
    {
        var style = MapLook.Named(look).StyleFor(level);
        var padding = style.Padding;
        var limit = Math.Max(widest ?? (level == TopicLevel.Centre ? CentreTitleWidth : TitleWidth), 1);
        var line = MapLook.LineHeight(style.Font);
        bool hasNote = !topic.Note.IsEmpty, hasLink = !string.IsNullOrEmpty(topic.Href);
        double? tag = IsSummaryRow(topic, level) ? WidthOf(SummaryWord, style.Font) : null;

        // A row of the outline is given the room left in its pane, and its
        // title wraps in what the other parts of its line leave of that.
        var textLimit = limit;
        if (level == TopicLevel.Row && widest is not null)
        {
            var parts = (tag is { } wide ? wide + Gap : 0) + (topic.Check is not null ? CheckboxSide + Gap : 0)
                + topic.Markers.Length * (line + Gap) + ((hasNote ? 1 : 0) + (hasLink ? 1 : 0)) * (SignSide + Gap);
            textLimit = Math.Max(limit - parts, 40);
        }
        var title = MakeTitle(topic, level, look, isRoot, TitleInk.Plain);
        var textWidth = Math.Min(Math.Max(title.NaturalWidth, 1), textLimit);
        var textHeight = title.Height(textWidth);

        // The one line, as widths from its left; each part is centred on
        // the title's first line.
        var widths = new List<double>();
        var heights = new List<double>();
        void Part(double width, double height)
        {
            widths.Add(width);
            heights.Add(height);
        }
        if (tag is { } tagWidth) Part(tagWidth, line);
        if (topic.Check is not null) Part(CheckboxSide, CheckboxSide);
        foreach (var _ in topic.Markers) Part(line, line);
        var textIndex = widths.Count;
        Part(textWidth, textHeight);
        for (var sign = (hasNote ? 1 : 0) + (hasLink ? 1 : 0); sign > 0; sign--) Part(SignSide, SignSide);
        var lineWidth = widths.Sum() + Gap * (widths.Count - 1);

        Size? pictureSize = picture is { } raw ? Fitted(raw) : null;
        var labelSizes = topic.Labels.Select(label => LabelSize(label, limit)).ToList();
        var content = Math.Max(lineWidth, Math.Max(pictureSize?.Width ?? 0, labelSizes.Count == 0 ? 0 : labelSizes.Max(size => size.Width)));
        // A row of the outline has its pane's room, and its labels share
        // lines across it rather than standing one under another.
        var labelRoom = level == TopicLevel.Row && widest is not null ? Math.Max(content, limit) : content;

        var y = padding.Height;
        Rect? pictureRect = null;
        if (pictureSize is { } shown)
        {
            pictureRect = new Rect(padding.Width + (content - shown.Width) / 2, y, shown.Width, shown.Height);
            y += shown.Height + Gap;
        }
        // The first line's middle: room for the tallest small part.
        var small = heights.Where((_, index) => index != textIndex).DefaultIfEmpty(0).Max();
        var middle = y + Math.Max(line, small) / 2;
        var centres = level == TopicLevel.Centre;
        var x = padding.Width + (centres ? (content - lineWidth) / 2 : 0);
        var parts2 = new List<Rect>();
        for (var index = 0; index < widths.Count; index++)
        {
            var top = index == textIndex ? middle - line / 2 : middle - heights[index] / 2;
            parts2.Add(new Rect(x, top, widths[index], heights[index]));
            x += widths[index] + Gap;
        }
        var at = 0;
        Rect? summaryTag = tag is not null ? parts2[at++] : null;
        Rect? checkbox = topic.Check is not null ? parts2[at++] : null;
        ImmutableArray<Rect> markers = [.. parts2.Skip(at).Take(topic.Markers.Length)];
        at += topic.Markers.Length;
        var text = parts2[at++];
        Rect? noteSign = hasNote ? parts2[at++] : null;
        Rect? linkSign = hasLink ? parts2[at] : null;
        y = parts2.Max(part => part.Bottom);

        // The labels in rows as wide as the topic.
        var labels = ImmutableArray.CreateBuilder<Rect>();
        if (labelSizes.Count > 0)
        {
            var rows = new List<List<Size>> { new() };
            double rowWidth = 0;
            foreach (var size in labelSizes)
            {
                if (rows[^1].Count > 0 && rowWidth + Gap + size.Width > labelRoom)
                {
                    rows.Add([]);
                    rowWidth = 0;
                }
                rowWidth += (rows[^1].Count == 0 ? 0 : Gap) + size.Width;
                rows[^1].Add(size);
            }
            content = Math.Max(content, rows.Max(row => row.Sum(size => size.Width) + Gap * (row.Count - 1)));
            foreach (var row in rows)
            {
                y += Gap;
                var width = row.Sum(size => size.Width) + Gap * (row.Count - 1);
                var rowX = padding.Width + (centres ? (content - width) / 2 : 0);
                foreach (var size in row)
                {
                    labels.Add(new Rect(rowX, y, size.Width, size.Height));
                    rowX += size.Width + Gap;
                }
                y += row.Max(size => size.Height);
            }
        }

        // Never smaller than one line of its type, and its padding.
        return new TopicBox
        {
            Size = new Size(Math.Max(content, line) + 2 * padding.Width, Math.Max(y - padding.Height, line) + 2 * padding.Height),
            SummaryTag = summaryTag,
            Picture = pictureRect,
            Checkbox = checkbox,
            Markers = markers,
            Text = text,
            NoteSign = noteSign,
            LinkSign = linkSign,
            Labels = labels.ToImmutable(),
        };
    }
}
