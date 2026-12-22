using System.Windows.Media;
using Heracles.Editor;
using Heracles.Whiteboard;

namespace Heracles.MindMap;

/// <summary>
/// Which of a map's kinds of topic one is, which settles its type, its
/// padding and how its look draws it.
/// </summary>
internal enum TopicLevel
{
    Centre,
    Main,
    Other,

    /// <summary>A row of the outline.</summary>
    Row,
}

/// <summary>What a topic is filled with, of its colour.</summary>
internal enum TopicFill
{
    None,
    Wash,
    Pale,
    Solid,
}

internal enum TopicEdge
{
    None,
    Box,
    Underline,
}

/// <summary>How a look draws one level of topic.</summary>
internal readonly record struct TopicStyle(EditorFont Font, TopicFill Fill, TopicEdge Edge, Size Padding, double Corner);

/// <summary>
/// One of the five looks a map can have: how the centre, a main topic and
/// every other topic are drawn, and its lines.
///
/// Type and padding are the same in every look, as the design's measures
/// give them, so that changing the look changes how a map is drawn and not
/// where its topics are.
/// </summary>
/// <param name="Lines">
/// The lines where the shape leaves the choice: a mind map and a tree to a
/// side. An org chart's and a list's are square in every look.
/// </param>
/// <param name="UsesColor">False for Ink, which draws in the text's colour alone.</param>
internal readonly record struct MapLook(MapLookName Name, MapLineKind Lines, double LineWidth, bool UsesColor)
{
    public static MapLook Named(MapLookName name) => name switch
    {
        MapLookName.Boxes => new MapLook(name, MapLineKind.Elbow, 1.5, true),
        MapLookName.Soft => new MapLook(name, MapLineKind.Curve, 2, true),
        MapLookName.Bold => new MapLook(name, MapLineKind.Curve, 3.5, true),
        MapLookName.Ink => new MapLook(name, MapLineKind.Curve, 1.5, false),
        _ => new MapLook(name, MapLineKind.Curve, 2, true),
    };

    /// <summary>What a look is called in a menu.</summary>
    public static string Title(MapLookName name) => name.ToString();

    private static readonly EditorFont CentreFont = new(EditorTheme.Prose, 20, FontWeights.SemiBold);
    private static readonly EditorFont MainFont = new(EditorTheme.Prose, 15, FontWeights.Medium);
    private static readonly EditorFont OtherFont = new(EditorTheme.Prose, 13, FontWeights.Normal);
    private static readonly EditorFont RowFont = new(EditorTheme.Prose, 14, FontWeights.Normal);

    /// <summary>The type of each level, the same in every look.</summary>
    public static EditorFont FontFor(TopicLevel level) => level switch
    {
        TopicLevel.Centre => CentreFont,
        TopicLevel.Main => MainFont,
        TopicLevel.Row => RowFont,
        _ => OtherFont,
    };

    /// <summary>The height of every line set in a font, the same whatever marks and emoji are on it.</summary>
    public static double LineHeight(EditorFont font) => Math.Ceiling(font.Size * font.Family.LineSpacing);

    /// <summary>
    /// The room between a topic's edge and what is in it, the same in every
    /// look. A row of the outline has an ordinary topic's.
    /// </summary>
    public static Size PaddingFor(TopicLevel level) => level switch
    {
        TopicLevel.Centre => new Size(18, 12),
        TopicLevel.Main => new Size(12, 7),
        _ => new Size(6, 4),
    };

    public TopicStyle StyleFor(TopicLevel level)
    {
        var (fill, edge, corner) = (Name, level) switch
        {
            // The outline's rows are text alone in every look.
            (_, TopicLevel.Row) => (TopicFill.None, TopicEdge.None, 0.0),
            (MapLookName.Classic, TopicLevel.Centre) => (TopicFill.Solid, TopicEdge.None, 14),
            (MapLookName.Classic, TopicLevel.Main) => (TopicFill.Wash, TopicEdge.None, 8),
            (MapLookName.Classic, _) => (TopicFill.None, TopicEdge.Underline, 0),
            (MapLookName.Boxes, TopicLevel.Centre) => (TopicFill.Solid, TopicEdge.None, 4),
            (MapLookName.Boxes, _) => (TopicFill.None, TopicEdge.Box, 4),
            (MapLookName.Soft, TopicLevel.Centre) => (TopicFill.Solid, TopicEdge.None, 18),
            (MapLookName.Soft, TopicLevel.Main) => (TopicFill.Pale, TopicEdge.None, 14),
            (MapLookName.Soft, _) => (TopicFill.Pale, TopicEdge.None, 10),
            (MapLookName.Bold, TopicLevel.Centre) => (TopicFill.Solid, TopicEdge.None, 10),
            (MapLookName.Bold, TopicLevel.Main) => (TopicFill.Solid, TopicEdge.None, 8),
            (MapLookName.Bold, _) => (TopicFill.None, TopicEdge.Underline, 0),
            (MapLookName.Ink, TopicLevel.Centre) => (TopicFill.None, TopicEdge.Box, 14),
            (MapLookName.Ink, TopicLevel.Main) => (TopicFill.None, TopicEdge.Box, 8),
            _ => (TopicFill.None, TopicEdge.Underline, 0),
        };
        return new TopicStyle(FontFor(level), fill, edge, PaddingFor(level), corner);
    }
}

/// <summary>
/// The colours a map is drawn in, in the light and in the dark. The Mac
/// names the system's own, which follow the window; these are the ones
/// Windows' own text and surfaces have.
/// </summary>
internal sealed class MapColours
{
    public bool IsDark { get; }

    /// <summary>The paper a map lies on: the whiteboard's.</summary>
    public Color Paper { get; }

    /// <summary>Text, and what is drawn in its colour.</summary>
    public Color Label { get; }

    public Color Secondary { get; }

    public Color Tertiary { get; }

    /// <summary>The faint fill of a label's tag.</summary>
    public Color Quaternary { get; }

    public Color Separator { get; }

    public Color Link { get; }

    public Color Code { get; }

    private MapColours(bool dark)
    {
        IsDark = dark;
        Paper = BoardPalette.Paper(dark);
        Label = dark ? Colors.White : Color.FromArgb(0xE4, 0, 0, 0);
        Secondary = dark ? Color.FromArgb(0xC5, 0xFF, 0xFF, 0xFF) : Color.FromArgb(0x9E, 0, 0, 0);
        Tertiary = dark ? Color.FromArgb(0x87, 0xFF, 0xFF, 0xFF) : Color.FromArgb(0x72, 0, 0, 0);
        Quaternary = dark ? Color.FromArgb(0x26, 0xFF, 0xFF, 0xFF) : Color.FromArgb(0x1A, 0, 0, 0);
        Separator = dark ? Color.FromArgb(0x3D, 0xFF, 0xFF, 0xFF) : Color.FromArgb(0x33, 0, 0, 0);
        Link = dark ? Color.FromRgb(0x99, 0xEB, 0xFF) : Color.FromRgb(0x00, 0x3E, 0x92);
        Code = dark ? Color.FromRgb(0xFF, 0x99, 0xA4) : Color.FromRgb(0xC4, 0x2B, 0x1C);
    }

    public static MapColours Light { get; } = new(false);

    public static MapColours Dark { get; } = new(true);

    public static MapColours For(bool dark) => dark ? Dark : Light;

    /// <summary>One of the nine colours a topic can have.</summary>
    public Color Of(BoardColor colour) => BoardPalette.Of(colour, IsDark);

    /// <summary>The system's accent colour.</summary>
    public static Color Accent => SystemColors.AccentColor;

    /// <summary>
    /// One colour laid over another at an alpha, as one opaque colour: what
    /// is behind a topic hides what passes behind it.
    /// </summary>
    public static Color Blend(Color under, Color over, double alpha)
    {
        byte Mix(byte low, byte high) => (byte)Math.Round(low * (1 - alpha) + high * alpha);
        return Color.FromRgb(Mix(under.R, over.R), Mix(under.G, over.G), Mix(under.B, over.B));
    }

    /// <summary>
    /// The text on a solid fill: black on a light colour and white on a
    /// dark one, by the relative luminance of the colour's light.
    /// </summary>
    public static Color TextOn(Color fill)
    {
        static double Linear(byte value)
        {
            var share = value / 255.0;
            return share <= 0.04045 ? share / 12.92 : Math.Pow((share + 0.055) / 1.055, 2.4);
        }
        var luminance = 0.2126 * Linear(fill.R) + 0.7152 * Linear(fill.G) + 0.0722 * Linear(fill.B);
        return luminance > 0.6 ? Colors.Black : Colors.White;
    }

    private static readonly Dictionary<(Color, int), Brush> Brushes = [];

    /// <summary>A brush of a colour, kept once made: a map asks for the same few again and again.</summary>
    public static Brush Brush(Color colour, double opacity = 1)
    {
        var key = (colour, (int)Math.Round(opacity * 1000));
        lock (Brushes)
        {
            if (Brushes.TryGetValue(key, out var kept)) return kept;
            if (Brushes.Count > 512) Brushes.Clear();
            var brush = new SolidColorBrush(colour) { Opacity = opacity };
            brush.Freeze();
            return Brushes[key] = brush;
        }
    }
}
