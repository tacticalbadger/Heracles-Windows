using System.Reflection;
using System.Text;
using System.Windows.Media;
using Typography.TextLayout;
using EmojiData = global::Emoji.Wpf.EmojiData;
using EmojiTypeface = global::Emoji.Wpf.EmojiTypeface;

namespace Heracles.Emojis;

/// <summary>
/// Whether this PC has a picture for an emoji, and the picture.
///
/// Unicode's list is newer than any system's pictures, and Windows draws
/// emoji in one colour wherever WPF sets text. So the pictures are those of
/// the library the app already draws emoji with (Emoji.Wpf, over the
/// system's emoji font), and it is that library which is asked: what it
/// lays out as one picture is offered, and nothing else. That is not the
/// same as what Windows itself can show. The library draws flags, which the
/// font has none of, and for a few emoji the font has (a kiss between a
/// woman and a man, and the like) it draws nothing at all.
///
/// The library keeps what it has worked out in tables that are not safe to
/// use from two threads at once. Everything here is for the thread the
/// windows are on.
/// </summary>
internal static class EmojiGlyphs
{
    /// <summary>
    /// How tall the library draws an emoji, for a font size of one: a
    /// picture of it is this many times as tall as the text it stands in.
    /// </summary>
    public const double LineHeight = 1.33;

    // In the order written: each of these needs the one before it.
    private static readonly EmojiTypeface Face = EmojiData.Typeface;
    private static readonly Func<string, IList<UnscaledGlyphPlan>>? Layout = FindLayout();
    private static readonly ResourceDictionary? Flags = FindFlags();
    private static readonly int Cell = Width("😀");
    private static readonly Dictionary<string, ImageSource?> Pictures = new(StringComparer.Ordinal);

    /// <summary>
    /// How the font lays a text out: its glyphs, and how far each moves the
    /// pen. The library works this out for itself and does not offer it, so
    /// it is reached for by name. Null when a later version of the library
    /// has it under another name: then only missing glyphs are told (the
    /// library's own public answer), and a test says so.
    /// </summary>
    private static Func<string, IList<UnscaledGlyphPlan>>? FindLayout()
    {
        var method = typeof(EmojiTypeface).GetMethod(
            "MakeGlyphPlanList", BindingFlags.Instance | BindingFlags.NonPublic, binder: null, [typeof(string)], modifiers: null);
        if (method is null || method.ReturnType != typeof(IList<UnscaledGlyphPlan>)) return null;
        return method.CreateDelegate<Func<string, IList<UnscaledGlyphPlan>>>(Face);
    }

    /// <summary>
    /// The flags the library draws itself, where the font has none: Windows
    /// has never had flags in its emoji font. Null where the font has them.
    /// </summary>
    private static ResourceDictionary? FindFlags()
    {
        if (!EmojiData.EnableWindowsStyleFlags) return null;
        return Face.HasWin11Emoji ? new global::Emoji.Wpf.Win11Flags() : new global::Emoji.Wpf.Win10Flags();
    }

    /// <summary>True when the font's layout can be read. See <see cref="FindLayout"/>.</summary>
    public static bool ReadsLayout => Layout is not null;

    private static int Width(string text) => Layout is null ? 0 : Layout(text).Sum(glyph => (int)glyph.AdvanceX);

    /// <summary>True when the first character is one of the letters a country's flag is spelled with.</summary>
    private static bool BeginsWithAFlagLetter(string text) =>
        Rune.DecodeFromUtf16(text, out var first, out _) == System.Buffers.OperationStatus.Done && first.Value is >= 0x1F1E6 and <= 0x1F1FF;

    /// <summary>True for the black flag followed by tags, which is how the flag of a part of a country is spelled.</summary>
    private static bool IsATaggedFlag(string text) =>
        Rune.DecodeFromUtf16(text, out var first, out var used) == System.Buffers.OperationStatus.Done && first.Value == 0x1F3F4
        && Rune.DecodeFromUtf16(text.AsSpan(used), out var second, out _) == System.Buffers.OperationStatus.Done
        && second.Value is >= 0xE0020 and <= 0xE007F;

    /// <summary>
    /// True when all of <paramref name="emoji"/> is drawn here as one
    /// picture.
    /// </summary>
    public static bool SystemDraws(string emoji)
    {
        // Nothing, or only the marks that join emoji and ask for a picture:
        // the font has a glyph for those, a blank one as wide as an emoji.
        if (emoji.All(character => character is (char)0xFE0F or (char)0x200D)) return false;
        var isFlag = BeginsWithAFlagLetter(emoji) || IsATaggedFlag(emoji);
        // A flag the library has a drawing of. The font would spell it out.
        if (isFlag && Flags is { } flags && flags.Contains(emoji)) return true;
        // Any other flag is letters side by side, unless the font has flags.
        if (isFlag && !Face.HasFlagGlyphs) return false;
        if (Layout is null) return Face.CanRender(emoji);
        return IsOnePicture([.. Layout(emoji).Select(glyph => (glyph.glyphIndex, (int)glyph.AdvanceX))], Face.ZwjGlyph, Cell);
    }

    /// <summary>
    /// Whether a text, as the font laid it out, is one picture.
    /// <paramref name="plan"/> is each glyph and how far it moves the pen,
    /// <paramref name="joiner"/> the glyph of the joiner that sequences are
    /// made with, and <paramref name="cell"/> how wide one emoji is.
    ///
    /// A sequence the font does not know keeps its joiner, or comes out as
    /// its parts each in the room of one: two emoji wide or more. Glyphs
    /// are not counted: two people in two skin tones are two glyphs, one
    /// laid over the other, and a family is its people moved together, one
    /// and four fifths wide at most. What ends where it began is drawn as
    /// nothing, and what is much narrower than an emoji is a letter.
    /// </summary>
    internal static bool IsOnePicture(IReadOnlyList<(ushort Glyph, int Advance)> plan, ushort joiner, int cell)
    {
        if (plan.Count == 0 || cell <= 0) return false;
        var width = 0;
        foreach (var (glyph, advance) in plan)
        {
            if (glyph == 0 || glyph == joiner) return false;
            width += advance;
        }
        return width > cell * 0.5 && width < cell * 1.95;
    }

    /// <summary>
    /// The picture of an emoji, in colour, to draw at any size. Null when
    /// there is nothing to draw. A picture is made once and kept: making
    /// one takes about a thousandth of a second.
    /// </summary>
    public static ImageSource? Picture(string emoji)
    {
        if (emoji.Length == 0) return null;
        if (Pictures.TryGetValue(emoji, out var kept)) return kept;
        // Somebody who scrolls through every emoji has seen them all. The
        // pictures in sight are held by what shows them.
        if (Pictures.Count >= 1500) Pictures.Clear();
        var image = new DrawingImage();
        global::Emoji.Wpf.Image.SetSource(image, emoji);
        ImageSource? picture = image.Drawing is null || image.Width <= 0 || image.Height <= 0 ? null : image;
        if (picture is not null && image.CanFreeze) image.Freeze();
        Pictures[emoji] = picture;
        return picture;
    }

    /// <summary>
    /// An emoji as something to put in a window, in colour, for text of a
    /// size. One emoji this PC draws is its picture. Anything else (two
    /// emoji, a letter from an older version of the app) is left to the
    /// library's own text, which knows the emoji of an older list and would
    /// draw a newer one as its parts.
    /// </summary>
    public static FrameworkElement Shown(string text, double size)
    {
        if (EmojiCatalog.System.Choice(text) is not null && Picture(text) is { } picture)
        {
            var height = Math.Round(size * LineHeight);
            return new System.Windows.Controls.Image
            {
                Source = picture,
                Height = height,
                Width = height * picture.Width / picture.Height,
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Center,
            };
        }
        return new global::Emoji.Wpf.TextBlock
        {
            Text = text,
            FontSize = size,
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Center,
        };
    }
}
