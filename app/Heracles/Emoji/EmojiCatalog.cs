using System.Buffers;
using System.Globalization;
using System.Text;
using System.Text.Json;

// The folder is Emoji, as on the Mac. The namespace cannot be: "Emoji" is
// already the core's record of one, and the namespace of the library that
// draws them (see GlobalUsings.cs).
namespace Heracles.Emojis;

/// <summary>What an emoji is being chosen for.</summary>
internal enum EmojiPurpose
{
    NoteIcon,
    CalloutIcon,
    Text,
}

internal static class EmojiPurposes
{
    private static readonly string[] ForANote =
    [
        "📝", "📓", "📔", "📒", "📚", "📖", "🗒️", "📄", "📌", "📎", "🔖", "✏️",
        "💼", "📊", "📈", "🗂️", "📁", "🧾", "💡", "🎯", "✅", "⏰", "📅", "🔧",
        "🏠", "🧭", "✈️", "🚗", "🍳", "🛒", "💰", "🎁", "🎵", "🎬", "🏃", "🌱",
        "⭐", "🔥", "❤️", "⚠️", "❓", "🔒", "🚀", "🌍", "☀️", "🌙", "🧪", "🐛",
    ];

    private static readonly string[] ForACallout = ["💡", "📌", "⚠️", "❗", "✅", "❓", "🔥", "⭐", "📝", "🎯", "🚀", "🐛"];

    /// <summary>
    /// What the panels offered before they held every emoji, in the order
    /// they had it. Nobody who chose from them has to go looking.
    /// </summary>
    public static IReadOnlyList<string> Suggested(this EmojiPurpose purpose) => purpose switch
    {
        EmojiPurpose.NoteIcon => ForANote,
        EmojiPurpose.CalloutIcon => ForACallout,
        _ => [],
    };

    /// <summary>What the foot of the panel says while no emoji is pointed at.</summary>
    public static string Prompt(this EmojiPurpose purpose) => purpose == EmojiPurpose.Text ? "Choose an emoji" : "Choose an icon";
}

/// <summary>
/// One picture in the panel: what is shown and chosen, and what it is
/// called. <paramref name="Variants"/> is the emoji with no skin tone, then
/// in every tone and pairing it comes in; empty for one that has none.
/// </summary>
internal sealed record EmojiTile(string Text, string Name, IReadOnlyList<string> Variants)
{
    public bool Equals(EmojiTile? other) =>
        other is not null && Text == other.Text && Name == other.Name && Variants.SequenceEqual(other.Variants);

    public override int GetHashCode() => HashCode.Combine(Text, Name, Variants.Count);
}

internal enum EmojiSectionKind
{
    Recent,
    Suggested,
    Found,
    Group,

    /// <summary>One emoji in every skin tone it comes in: what a right-click on its picture shows.</summary>
    Tones,
}

/// <summary>
/// A heading in the panel and the pictures under it.
/// <paramref name="Symbol"/> is what is on the button that jumps to it, from
/// the system's icon font.
/// </summary>
internal sealed record EmojiSection(EmojiSectionKind Kind, string Title, string Symbol, IReadOnlyList<EmojiTile> Tiles);

/// <summary>
/// The emoji this PC can offer: the core's list, which is Unicode's, without
/// those there is no picture for here. It also finds the emoji in a line of
/// text, so that a note draws in colour exactly what the panel offers.
/// </summary>
internal sealed class EmojiCatalog
{
    /// <summary>
    /// The selector that asks for a character to be drawn as a picture,
    /// which some keyboards type and some leave out. By number: it cannot
    /// be seen in a file.
    /// </summary>
    private const char Selector = (char)0xFE0F;

    /// <summary>The mark that makes a keycap of a digit.</summary>
    private const char Keycap = (char)0x20E3;

    /// <summary>
    /// Every emoji and every tone of one, without the selector, to the
    /// choice it belongs to.
    /// </summary>
    private readonly Dictionary<string, CoreEmoji> choices = new(StringComparer.Ordinal);

    /// <summary>What an emoji can begin with, for looking through text.</summary>
    private readonly HashSet<char> starts = [];

    /// <summary>The longest emoji there is, in the units a string counts in.</summary>
    private readonly int longest;

    public IReadOnlyList<EmojiGroup> Groups { get; }

    private static readonly Lazy<EmojiCatalog> OfThisPc = new(() => new EmojiCatalog(EmojiGlyphs.SystemDraws));

    /// <summary>
    /// The catalog of this PC. Worked out the first time it is asked for:
    /// some four thousand emoji are put to the font.
    /// </summary>
    public static EmojiCatalog System => OfThisPc.Value;

    /// <summary>Unicode's whole list, as the core has it, without what <paramref name="draws"/> says no to.</summary>
    public EmojiCatalog(Func<string, bool> draws)
        : this(CoreApi.EmojiLibrary(), draws)
    {
    }

    public EmojiCatalog(IReadOnlyList<EmojiGroup> groups, Func<string, bool> draws)
    {
        var kept = new List<EmojiGroup>();
        foreach (var group in groups)
        {
            var emoji = new List<CoreEmoji>();
            foreach (var listed in group.Emoji)
            {
                if (!draws(listed.Text)) continue;
                var choice = listed;
                // Five tones or none: a menu of tones with one missing
                // would say something the panel cannot do.
                if (!choice.Tones.All(draws)) choice = choice with { Tones = [], MixedTones = [] };
                choice = choice with { MixedTones = [.. choice.MixedTones.Where(draws)] };
                emoji.Add(choice);
                foreach (var form in Forms(choice))
                {
                    var plain = Plain(form);
                    if (plain.Length == 0) continue;
                    choices[plain] = choice;
                    starts.Add(plain[0]);
                    longest = Math.Max(longest, form.Length);
                }
            }
            if (emoji.Count > 0) kept.Add(new EmojiGroup(group.Name, [.. emoji]));
        }
        Groups = kept;
    }

    private static IEnumerable<string> Forms(CoreEmoji emoji) => [emoji.Text, .. emoji.Tones, .. emoji.MixedTones];

    private static string Plain(string text) => text.Replace(Selector.ToString(), "", StringComparison.Ordinal);

    /// <summary>The choice an emoji is, or is a skin tone of.</summary>
    public CoreEmoji? Choice(string text) => choices.GetValueOrDefault(Plain(text));

    /// <summary>
    /// An emoji as it is shown and chosen in a skin tone: 0 for none, 1 to
    /// 5 from light to dark.
    /// </summary>
    public string Shown(CoreEmoji emoji, int tone) => tone >= 1 && tone <= emoji.Tones.Length ? emoji.Tones[tone - 1] : emoji.Text;

    public EmojiTile Tile(CoreEmoji emoji, int tone) => new(
        Shown(emoji, tone), emoji.Name, emoji.Tones.Length == 0 ? [] : [emoji.Text, .. emoji.Tones, .. emoji.MixedTones]);

    /// <summary>
    /// The emoji that fit what was typed, the best first: the core's
    /// search, without what this PC cannot draw. One character typed that
    /// is in no list and is no letter or digit is offered as it was typed,
    /// so that any sign the keyboard or the system's panel can make can be
    /// chosen.
    /// </summary>
    public IReadOnlyList<CoreEmoji> Search(string query)
    {
        var typed = query.Trim();
        if (typed.Length == 0) return [];
        var found = CoreApi.EmojiSearch(typed).Select(emoji => Choice(emoji.Text)).OfType<CoreEmoji>().ToList();
        if (found.Count == 0 && IsOneSign(typed)) return [new CoreEmoji(typed, "", [], "", [], [])];
        return found;
    }

    private static bool IsOneSign(string typed)
    {
        if (new StringInfo(typed).LengthInTextElements != 1) return false;
        if (Rune.DecodeFromUtf16(typed, out var first, out _) != OperationStatus.Done) return false;
        return !Rune.IsLetter(first) && !Rune.IsNumber(first) && !(first.IsAscii && typed.Length == 1);
    }

    // What the panel shows

    /// <summary>
    /// The headings and pictures of the panel when nothing is being looked
    /// for: what was chosen lately, what is suggested for this use, then
    /// every group.
    /// </summary>
    public IReadOnlyList<EmojiSection> Sections(EmojiPurpose purpose, IReadOnlyList<string> recent, int tone)
    {
        var sections = new List<EmojiSection>();
        if (recent.Count > 0)
        {
            // As they were chosen: a tone picked once stays that tone.
            List<EmojiTile> lately =
            [
                .. recent.Select(text => Choice(text) is { } choice
                    ? new EmojiTile(text, choice.Name, Tile(choice, 0).Variants)
                    : new EmojiTile(text, "", [])),
            ];
            sections.Add(new EmojiSection(EmojiSectionKind.Recent, "Recent", Symbols.Recent, lately));
        }
        List<EmojiTile> suggested =
        [
            .. purpose.Suggested().Select(text => Choice(text) is { } choice ? Tile(choice, tone) : new EmojiTile(text, "", [])),
        ];
        if (suggested.Count > 0) sections.Add(new EmojiSection(EmojiSectionKind.Suggested, "Suggested", Symbols.Suggested, suggested));
        foreach (var group in Groups)
        {
            sections.Add(new EmojiSection(
                EmojiSectionKind.Group, group.Name, Symbols.For(group.Name), [.. group.Emoji.Select(emoji => Tile(emoji, tone))]));
        }
        return sections;
    }

    /// <summary>The one section of a search, which says how much was found.</summary>
    public EmojiSection Found(string query, int tone)
    {
        List<EmojiTile> tiles = [.. Search(query).Select(emoji => Tile(emoji, tone))];
        return new EmojiSection(EmojiSectionKind.Found, tiles.Count == 0 ? "No emoji found" : $"{tiles.Count} found", Symbols.Found, tiles);
    }

    /// <summary>
    /// The symbols that stand for the sections, in the system's icon font
    /// (Segoe Fluent Icons, Segoe MDL2 Assets before Windows 11). By number:
    /// they are characters no editor shows.
    /// </summary>
    private static class Symbols
    {
        public static readonly string Recent = Glyph(0xE823);
        public static readonly string Suggested = Glyph(0xE734);
        public static readonly string Found = Glyph(0xE721);

        private static string Glyph(int code) => ((char)code).ToString();

        /// <summary>The symbol that stands for one of Unicode's groups.</summary>
        public static string For(string group) => Glyph(group switch
        {
            "Smileys & Emotion" => 0xE76E,
            "People & Body" => 0xE716,
            "Animals & Nature" => 0xED53,
            "Food & Drink" => 0xED56,
            "Travel & Places" => 0xE804,
            "Activities" => 0xED55,
            "Objects" => 0xEA80,
            "Symbols" => 0xED58,
            "Flags" => 0xE7C1,
            // A group a later Unicode adds.
            _ => 0xE8FD,
        });
    }

    // In a note's text

    /// <summary>
    /// Whether a line of text may hold an emoji, told cheaply. Digits and
    /// the like begin keycap emoji and little else: they do not count unless
    /// the mark that makes a keycap is there too.
    /// </summary>
    public bool MayHold(string text)
    {
        foreach (var character in text)
        {
            if (character == Keycap || (character > 0xFF && starts.Contains(character))) return true;
        }
        return false;
    }

    /// <summary>
    /// Where the emoji in a line of text are: each one whole, the longest
    /// that fits, with or without the selector that asks for a picture.
    /// Only emoji this PC can draw are found. The rest is left as text.
    /// </summary>
    public IEnumerable<(int Start, int Length)> Runs(string text)
    {
        var at = 0;
        while (at < text.Length)
        {
            var length = starts.Contains(text[at]) ? LengthAt(text, at) : 0;
            if (length > 0)
            {
                yield return (at, length);
                at += length;
            }
            else
            {
                at++;
            }
        }
    }

    /// <summary>How long the emoji that begins at a place in a text is, or 0 when none does.</summary>
    private int LengthAt(string text, int at)
    {
        // A selector the emoji does not need may follow it, or stand inside it.
        var most = Math.Min(longest + 2, text.Length - at);
        Span<char> plain = stackalloc char[most];
        var known = choices.GetAlternateLookup<ReadOnlySpan<char>>();
        for (var length = most; length > 0; length--)
        {
            // Never cut a character in two.
            var end = at + length;
            if (end < text.Length && char.IsLowSurrogate(text[end]) && char.IsHighSurrogate(text[end - 1])) continue;
            var count = 0;
            foreach (var character in text.AsSpan(at, length))
            {
                if (character != Selector) plain[count++] = character;
            }
            if (count > 0 && known.ContainsKey(plain[..count])) return length;
        }
        return 0;
    }
}

/// <summary>
/// What the panel remembers between one opening and the next: what was
/// chosen lately, and the skin tone. They are the person's on this PC and
/// not part of their notes, so they are kept in a file of the app's own and
/// not in the library.
/// </summary>
internal sealed class EmojiMemory
{
    public const int Limit = 24;

    private static EmojiMemory? standard;

    /// <summary>The app's own. A test run puts one that keeps nothing in its place.</summary>
    public static EmojiMemory Standard
    {
        get => standard ??= new EmojiMemory(AppPaths.EmojiPath);
        set => standard = value;
    }

    private List<string> recent = [];
    private int tone;

    /// <summary>The file it is all kept in, or null when it is kept nowhere.</summary>
    public string? KeptAt { get; }

    /// <summary>The emoji chosen lately, as they were chosen, the last first.</summary>
    public IReadOnlyList<string> Recent => recent;

    /// <summary>0 for no skin tone, 1 to 5 from light to dark.</summary>
    public int Tone
    {
        get => tone;
        set
        {
            tone = value is >= 0 and <= 5 ? value : 0;
            Save();
        }
    }

    /// <summary>
    /// With no file to keep them in, things are remembered for as long as
    /// this is held: a test, or a picture of the panel.
    /// </summary>
    public EmojiMemory(string? keptAt)
    {
        KeptAt = keptAt;
        Load();
    }

    /// <summary>An emoji was chosen.</summary>
    public void Note(string emoji)
    {
        recent = [.. recent.Where(kept => kept != emoji).Prepend(emoji).Take(Limit)];
        Save();
    }

    private void Load()
    {
        if (KeptAt is null || !File.Exists(KeptAt)) return;
        try
        {
            using var document = JsonDocument.Parse(File.ReadAllText(KeptAt));
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return;
            // Something else's idea of a list is not taken for one.
            if (root.TryGetProperty("recent", out var list) && list.ValueKind == JsonValueKind.Array)
            {
                recent =
                [
                    .. list.EnumerateArray()
                        .Where(item => item.ValueKind == JsonValueKind.String)
                        .Select(item => item.GetString() ?? "")
                        .Where(text => text.Length > 0)
                        .Take(Limit),
                ];
            }
            if (root.TryGetProperty("tone", out var kept) && kept.ValueKind == JsonValueKind.Number
                && kept.TryGetInt32(out var value) && value is >= 0 and <= 5)
            {
                tone = value;
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
        {
            // A file that cannot be read is a panel that remembers nothing yet.
        }
    }

    private void Save()
    {
        if (KeptAt is null) return;
        try
        {
            if (Path.GetDirectoryName(KeptAt) is { Length: > 0 } folder) Directory.CreateDirectory(folder);
            using var stream = new MemoryStream();
            using (var writer = new Utf8JsonWriter(stream))
            {
                writer.WriteStartObject();
                writer.WriteStartArray("recent");
                foreach (var emoji in recent) writer.WriteStringValue(emoji);
                writer.WriteEndArray();
                writer.WriteNumber("tone", tone);
                writer.WriteEndObject();
            }
            File.WriteAllBytes(KeptAt, stream.ToArray());
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Log.Info("emoji: what was chosen could not be kept: " + error.Message);
        }
    }
}
