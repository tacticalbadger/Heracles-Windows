using System.Globalization;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace Heracles.Emojis;

/// <summary>A picture's place in the panel: which heading it is under, and which of its pictures it is.</summary>
internal readonly record struct EmojiPath(int Section, int Item);

/// <summary>
/// The panel an emoji is chosen from: for a note's icon, a callout's icon,
/// or the text. It holds every emoji this PC can draw.
///
/// A field to look for one by a word, a menu of skin tones, a row of
/// buttons that jump to each group, the pictures under their headings, and
/// at the foot the name of the one pointed at. The keyboard starts in the
/// field: Enter takes the first found, and Down goes into the pictures.
///
/// The Mac's EmojiPickerController. One thing is done another way: a
/// right-click on a picture shows every skin tone of it in the panel
/// itself, where the Mac brings up a menu. A menu of twenty-six rows is
/// taller than many a screen here.
/// </summary>
internal sealed class EmojiPicker : Border
{
    public const int Columns = 8;

    /// <summary>How wide and how tall one picture's place is.</summary>
    public const double Side = 34;

    public const double Edge = 8;

    /// <summary>Eight pictures wide, and wider by the bar that scrolls them.</summary>
    public static Size PanelSize => new(Columns * Side + Edge * 2 + SystemParameters.VerticalScrollBarWidth + 2, 420);

    private static readonly string[] Hands = ["✋", "✋🏻", "✋🏼", "✋🏽", "✋🏾", "✋🏿"];

    private static readonly string[] ToneNames =
    [
        "No skin tone", "Light skin tone", "Medium-light skin tone", "Medium skin tone", "Medium-dark skin tone", "Dark skin tone",
    ];

    private readonly string? current;
    private readonly EmojiCatalog catalog;
    private readonly EmojiMemory memory;

    /// <summary>What was chosen lately, as it was when the panel opened.</summary>
    private readonly IReadOnlyList<string> recent;

    private readonly Action<string?> done;
    private readonly bool canRemove;
    private readonly UniformGrid bar = new() { Rows = 1 };
    private readonly TextBlock hint;
    private readonly HashSet<Button> lit = [];

    /// <summary>The picture whose skin tones are on show, in place of everything else.</summary>
    private EmojiTile? tonesOf;

    /// <summary>How far the pictures were scrolled before one's tones took their place.</summary>
    private double beforeTones;

    /// <summary>How far the pictures are scrolled, or have been asked to be.</summary>
    private double top;

    /// <summary>A section a button jumped to, and where that put the pictures: it stays lit while they stay there.</summary>
    private (int Section, double Top)? jumped;

    private int activeSection;

    public EmojiPurpose Purpose { get; }

    /// <summary>The headings and pictures on show.</summary>
    public IReadOnlyList<EmojiSection> Sections { get; private set; } = [];

    /// <summary>
    /// The section whose heading was last at or above the top of what is
    /// in sight: the one its button is lit for.
    /// </summary>
    public int ActiveSection
    {
        get => activeSection;
        private set
        {
            activeSection = value;
            LightButtons();
        }
    }

    public IReadOnlyList<Button> GroupButtons { get; private set; } = [];

    public TextBox SearchField { get; }

    public ComboBox ToneBox { get; }

    public EmojiGridView Grid { get; }

    public ScrollViewer Scroll { get; }

    public TextBlock NameLabel { get; }

    public Button RemoveButton { get; }

    /// <summary>The way back from one picture's skin tones to every emoji.</summary>
    public Button BackButton { get; }

    /// <summary>
    /// True while the arrow keys move among the pictures. The panel keeps
    /// this itself: with no window there is no keyboard focus to ask about.
    /// </summary>
    public bool KeyboardIsInPictures { get; private set; }

    /// <summary>True while one picture's skin tones are on show.</summary>
    public bool ShowsTones => tonesOf is not null;

    /// <summary>Called when Escape asks for the panel to go away with nothing chosen.</summary>
    public Action? Cancelled { get; set; }

    /// <summary><paramref name="choose"/> is handed the emoji, or null for Remove.</summary>
    public EmojiPicker(
        EmojiPurpose purpose, Action<string?> choose, string? current = null, bool canRemove = false, EmojiCatalog? catalog = null,
        EmojiMemory? memory = null)
    {
        Purpose = purpose;
        this.current = current;
        this.canRemove = canRemove;
        this.catalog = catalog ?? EmojiCatalog.System;
        this.memory = memory ?? EmojiMemory.Standard;
        recent = [.. this.memory.Recent];
        done = choose;

        SearchField = new TextBox { VerticalContentAlignment = VerticalAlignment.Center, MinHeight = 0, Height = 28 }
            .Id("EmojiSearch").Named("Search emoji");
        SearchField.TextChanged += (_, _) => Typed();
        SearchField.PreviewKeyDown += (_, e) => e.Handled = FieldKey(e.Key);
        // What a text box here has no word of its own for: what to type in it.
        hint = new TextBlock
        {
            Text = "Search emoji", Opacity = 0.5, IsHitTestVisible = false, VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(10, 0, 0, 0),
        };
        var field = new System.Windows.Controls.Grid();
        field.Children.Add(SearchField);
        field.Children.Add(hint);

        ToneBox = new ComboBox { Width = 66, Height = 28, MinHeight = 0, Margin = new Thickness(6, 0, 0, 0), ToolTip = "Skin tone" }
            .Id("EmojiTone").Named("Skin tone");
        for (var tone = 0; tone < Hands.Length; tone++)
        {
            // What an item holds is the picture itself, not a view of it: the
            // box then draws the chosen one afresh. Handed a view, it shows a
            // copy of the view in the list, which is cut off once the list
            // has been open.
            ToneBox.Items.Add(new ComboBoxItem
            {
                Content = (object?)EmojiGlyphs.Picture(Hands[tone]) ?? Hands[tone], ContentTemplate = HandTemplate, ToolTip = ToneNames[tone],
            }.Id("EmojiTone:" + tone).Named(ToneNames[tone]));
        }
        ToneBox.SelectedIndex = this.memory.Tone;
        ToneBox.SelectionChanged += (_, _) => ToneChosen();

        Grid = new EmojiGridView
        {
            Chosen = Take,
            PointerMoved = RefreshName,
            TonesAsked = ShowTones,
            LeftUpward = LeaveUpward,
            Moved = path =>
            {
                Reveal(path);
                RefreshName();
            },
            Escaped = () => Escape(),
        };
        Grid.Id("EmojiPictures");
        Scroll = new ScrollViewer
        {
            Content = Grid,
            VerticalScrollBarVisibility = ScrollBarVisibility.Visible,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Focusable = false,
            Margin = new Thickness(0, 6, 0, 0),
        };
        Scroll.ScrollChanged += (_, _) => Scrolled();
        Grid.SetViewport(0, PanelSize.Height);

        NameLabel = Ui.Line("", 0.65).Id("EmojiName");
        NameLabel.FontSize = 12;
        RemoveButton = FootButton("Remove", "EmojiRemove", () => done(null));
        RemoveButton.Visibility = canRemove ? Visibility.Visible : Visibility.Collapsed;
        BackButton = FootButton("All Emoji", "EmojiBack", LeaveTones);
        BackButton.Visibility = Visibility.Collapsed;

        var head = new DockPanel { Margin = new Thickness(Edge, 10, Edge, 0) };
        DockPanel.SetDock(ToneBox, Dock.Right);
        head.Children.Add(ToneBox);
        head.Children.Add(field);

        bar.Height = 24;
        bar.Margin = new Thickness(Edge, 8, Edge, 0);

        var foot = new DockPanel { Height = 32, Margin = new Thickness(Edge + 2, 0, Edge, 0) };
        DockPanel.SetDock(RemoveButton, Dock.Right);
        DockPanel.SetDock(BackButton, Dock.Right);
        foot.Children.Add(RemoveButton);
        foot.Children.Add(BackButton);
        foot.Children.Add(NameLabel);

        var panel = new DockPanel();
        DockPanel.SetDock(head, Dock.Top);
        DockPanel.SetDock(bar, Dock.Top);
        DockPanel.SetDock(foot, Dock.Bottom);
        panel.Children.Add(head);
        panel.Children.Add(bar);
        panel.Children.Add(foot);
        panel.Children.Add(Scroll);

        Child = panel;
        Width = PanelSize.Width;
        Height = PanelSize.Height;
        CornerRadius = new CornerRadius(8);
        Ui.AsSurface(this);
        this.Id("EmojiPanel");
        // Escape, wherever in the panel the keyboard is.
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) e.Handled = Escape();
        };
        Reload();
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new LandmarkPeer(this);

    private static Button FootButton(string title, string id, Action press)
    {
        var button = new Button
        {
            Content = title, FontSize = 12, Padding = new Thickness(10, 1, 10, 2), MinHeight = 0, MinWidth = 0, Height = 24,
            Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center,
        }.Id(id);
        button.Click += (_, _) => press();
        return button;
    }

    /// <summary>How the menu of skin tones shows a hand: its picture, twenty high.</summary>
    private static readonly DataTemplate HandTemplate = MakeHandTemplate();

    private static DataTemplate MakeHandTemplate()
    {
        var image = new FrameworkElementFactory(typeof(Image));
        image.SetBinding(Image.SourceProperty, new System.Windows.Data.Binding());
        image.SetValue(HeightProperty, 20.0);
        var template = new DataTemplate { VisualTree = image };
        template.Seal();
        return template;
    }

    /// <summary>Put the keyboard in the field, as it is when the panel opens.</summary>
    public void TakeKeyboard()
    {
        KeyboardIsInPictures = false;
        SearchField.Focus();
    }

    /// <summary>True while something is typed in the field.</summary>
    private bool IsSearching => SearchField.Text.Trim().Length > 0;

    /// <summary>Work out what to show from the field and the tone, and show it.</summary>
    private void Reload()
    {
        hint.Visibility = SearchField.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        if (tonesOf is { } tile)
        {
            List<EmojiTile> tones = [.. tile.Variants.Select(variant => new EmojiTile(variant, tile.Name, []))];
            Sections = [new EmojiSection(EmojiSectionKind.Tones, $"{tile.Name}: skin tones", "", tones)];
        }
        else if (IsSearching)
        {
            Sections = [catalog.Found(SearchField.Text, memory.Tone)];
        }
        else
        {
            Sections = catalog.Sections(Purpose, recent, memory.Tone);
        }
        Grid.Show(Sections, IsCurrent);
        BackButton.Visibility = ShowsTones ? Visibility.Visible : Visibility.Collapsed;
        RemoveButton.Visibility = canRemove && !ShowsTones ? Visibility.Visible : Visibility.Collapsed;
        // The buttons are for the groups. While something is looked for
        // they stay as they are, switched off.
        if (IsSearching || ShowsTones)
        {
            foreach (var button in GroupButtons) button.IsEnabled = false;
            LightButtons();
        }
        else
        {
            BuildBar();
        }
        // What is found is taken with Enter, so the first is marked. So is
        // the first of whatever the arrow keys are among.
        Grid.Select(IsSearching || ShowsTones || KeyboardIsInPictures ? FirstPath : null);
        if (FirstPath is null) KeyboardIsInPictures = false;
        RefreshName();
    }

    private void BuildBar()
    {
        bar.Children.Clear();
        var buttons = new List<Button>();
        for (var index = 0; index < Sections.Count; index++)
        {
            var section = Sections[index];
            var at = index;
            var button = Ui.QuietButton(Ui.Glyph(section.Symbol, 14), () => Show(at), section.Title)
                .Id("EmojiJump:" + section.Title).Named(section.Title);
            button.Padding = new Thickness(0);
            button.HorizontalAlignment = HorizontalAlignment.Stretch;
            button.VerticalAlignment = VerticalAlignment.Stretch;
            buttons.Add(button);
            bar.Children.Add(button);
        }
        GroupButtons = buttons;
        if (activeSection >= buttons.Count) activeSection = 0;
        LightButtons();
    }

    private void LightButtons()
    {
        lit.Clear();
        for (var index = 0; index < GroupButtons.Count; index++)
        {
            var button = GroupButtons[index];
            if (button.Content is not TextBlock glyph) continue;
            if (index == activeSection && !IsSearching && !ShowsTones)
            {
                lit.Add(button);
                glyph.Foreground = Ui.Accent(1);
                glyph.Opacity = 1;
            }
            else
            {
                glyph.ClearValue(TextBlock.ForegroundProperty);
                glyph.Opacity = 0.6;
            }
        }
    }

    /// <summary>True for the button of the section in sight.</summary>
    public bool IsLit(Button button) => lit.Contains(button);

    /// <summary>The first picture there is.</summary>
    private EmojiPath? FirstPath
    {
        get
        {
            for (var section = 0; section < Sections.Count; section++)
            {
                if (Sections[section].Tiles.Count > 0) return new EmojiPath(section, 0);
            }
            return null;
        }
    }

    /// <summary>
    /// True for the icon there is now, in whatever skin tone it or the
    /// picture is.
    /// </summary>
    public bool IsCurrent(EmojiTile tile)
    {
        if (string.IsNullOrEmpty(current)) return false;
        return (catalog.Choice(tile.Text)?.Text ?? tile.Text) == (catalog.Choice(current)?.Text ?? current);
    }

    /// <summary>
    /// The name of the picture pointed at, or of the one the keyboard is
    /// on, or what the panel is for.
    /// </summary>
    private void RefreshName()
    {
        if ((Grid.Pointed ?? Grid.Selected) is not { } path || Grid.TileAt(path) is not { } tile)
        {
            NameLabel.Text = ShowsTones ? "Choose a skin tone" : Purpose.Prompt();
            return;
        }
        var name = tile.Name.Length == 0 ? tile.Text : tile.Name;
        NameLabel.Text = tile.Variants.Count > 0 && !ShowsTones ? name + " (right-click for skin tones)" : name;
    }

    // Choosing

    /// <summary>Take an emoji: it is remembered, and handed over.</summary>
    public void Choose(string emoji)
    {
        memory.Note(emoji);
        done(emoji);
    }

    /// <summary>Take the emoji a picture shows.</summary>
    private void Take(EmojiPath path)
    {
        if (Grid.TileAt(path) is { } tile) Choose(tile.Text);
    }

    private void ToneChosen()
    {
        if (ToneBox.SelectedIndex < 0) return;
        memory.Tone = ToneBox.SelectedIndex;
        Reload();
    }

    /// <summary>
    /// Show every skin tone of a picture, and for two people every pairing,
    /// whatever the tone is set to. False for a picture that has none.
    /// </summary>
    public bool ShowTones(EmojiPath path)
    {
        if (ShowsTones || Grid.TileAt(path) is not { Variants.Count: > 0 } tile) return false;
        beforeTones = top;
        tonesOf = tile;
        Reload();
        ScrollTo(0);
        return true;
    }

    /// <summary>Back from one picture's skin tones to every emoji, where they were.</summary>
    private void LeaveTones()
    {
        if (!ShowsTones) return;
        tonesOf = null;
        Reload();
        ScrollTo(IsSearching ? 0 : beforeTones);
    }

    /// <summary>
    /// Escape: back from a picture's skin tones first, and otherwise away
    /// with the panel.
    /// </summary>
    public bool Escape()
    {
        if (ShowsTones) LeaveTones();
        else Cancelled?.Invoke();
        return true;
    }

    // Scrolling

    private void ScrollTo(double offset)
    {
        top = Math.Max(offset, 0);
        Scroll.ScrollToVerticalOffset(top);
    }

    private double ViewHeight => Scroll.ViewportHeight > 0 ? Scroll.ViewportHeight : PanelSize.Height - 130;

    /// <summary>
    /// Bring a section's heading to the top of what is in sight, or as near
    /// as the end of the pictures allows.
    /// </summary>
    public void Show(int section)
    {
        if (IsSearching || ShowsTones || section < 0 || section >= Sections.Count) return;
        var furthest = Math.Max(Grid.TotalHeight - ViewHeight, 0);
        ScrollTo(Math.Min(Grid.HeadingTop(section), furthest));
        jumped = (section, top);
        ActiveSection = section;
    }

    /// <summary>Bring a picture into sight, with its heading when it is in the first row under one.</summary>
    public void Reveal(EmojiPath path)
    {
        var frame = Grid.FrameOf(path);
        if (frame.IsEmpty) return;
        var above = path.Item < Columns ? frame.Top - EmojiGridView.HeadingHeight : frame.Top;
        if (above < top) ScrollTo(above);
        else if (frame.Bottom > top + ViewHeight) ScrollTo(frame.Bottom - ViewHeight);
    }

    private void Scrolled()
    {
        top = Scroll.VerticalOffset;
        Grid.SetViewport(top, Scroll.ViewportHeight);
        // The pointer has not moved, and what is under it has.
        Grid.FindPointer();
        if (IsSearching || ShowsTones) return;
        if (jumped is { } jump && Math.Abs(jump.Top - top) < 1 && jump.Section < Sections.Count)
        {
            if (ActiveSection != jump.Section) ActiveSection = jump.Section;
            return;
        }
        jumped = null;
        var active = 0;
        for (var section = 0; section < Sections.Count; section++)
        {
            if (Grid.HeadingTop(section) <= top + 1) active = section;
        }
        if (active != ActiveSection) ActiveSection = active;
    }

    // The field

    private void Typed()
    {
        tonesOf = null;
        Reload();
        ScrollTo(0);
    }

    /// <summary>
    /// A key pressed in the field. True when the panel took it: Enter takes
    /// the first found, or the one the arrow keys were left on, and Down
    /// goes into the pictures.
    /// </summary>
    public bool FieldKey(Key key)
    {
        switch (key)
        {
            case Key.Enter:
                if ((IsSearching || ShowsTones) && (Grid.Selected ?? FirstPath) is { } taken && Grid.TileAt(taken) is { } tile)
                {
                    Choose(tile.Text);
                }
                return true;
            case Key.Down:
                if (FirstPath is not { } first) return true;
                KeyboardIsInPictures = true;
                Grid.Focus();
                if (Grid.Selected is null) Grid.Select(first);
                if (Grid.Selected is { } on) Reveal(on);
                RefreshName();
                return true;
            case Key.Escape:
                return Escape();
            default:
                return false;
        }
    }

    /// <summary>Up was pressed in the first row of pictures: back to the field.</summary>
    private void LeaveUpward()
    {
        Grid.Select(IsSearching || ShowsTones ? FirstPath : null);
        KeyboardIsInPictures = false;
        SearchField.Focus();
        RefreshName();
    }
}

/// <summary>
/// The pictures, under their headings. Only those in sight are made: there
/// are nearly two thousand, and a picture costs a moment to draw. Where
/// each one is, made or not, is arithmetic.
///
/// Everything the mouse and the keyboard can do here is a method that takes
/// a point or a key. The handlers only turn events into those calls.
/// </summary>
internal sealed class EmojiGridView : FrameworkElement
{
    public const double HeadingHeight = 24;

    /// <summary>Room under the last row of a section.</summary>
    private const double Gap = 6;

    private readonly VisualCollection children;
    private readonly Dictionary<EmojiPath, EmojiTileView> tiles = [];
    private readonly Dictionary<int, TextBlock> headings = [];
    private double[] headingTops = [];
    private Func<EmojiTile, bool> isCurrent = _ => false;
    private double viewTop;
    private double viewHeight;
    private EmojiPath? pressed;

    public IReadOnlyList<EmojiSection> Sections { get; private set; } = [];

    /// <summary>The picture the keyboard is on.</summary>
    public EmojiPath? Selected { get; private set; }

    /// <summary>The picture the pointer is over.</summary>
    public EmojiPath? Pointed { get; private set; }

    /// <summary>How tall all the pictures are together.</summary>
    public double TotalHeight { get; private set; }

    /// <summary>How many pictures are made: those in sight, and a row or two beyond.</summary>
    public int MadeCount => tiles.Count;

    public Action<EmojiPath> Chosen { get; init; } = _ => { };

    public Action PointerMoved { get; init; } = () => { };

    /// <summary>A picture was asked for its skin tones. True when it has any.</summary>
    public Func<EmojiPath, bool> TonesAsked { get; init; } = _ => false;

    /// <summary>Up was pressed in the first row.</summary>
    public Action LeftUpward { get; init; } = () => { };

    /// <summary>The keyboard moved to another picture.</summary>
    public Action<EmojiPath> Moved { get; init; } = _ => { };

    public Action Escaped { get; init; } = () => { };

    public EmojiGridView()
    {
        children = new VisualCollection(this);
        Focusable = true;
        FocusVisualStyle = null;
    }

    protected override int VisualChildrenCount => children.Count;

    protected override Visual GetVisualChild(int index) => children[index];

    /// <summary>All of it answers to the mouse, not only where a picture is.</summary>
    protected override HitTestResult HitTestCore(PointHitTestParameters parameters) => new PointHitTestResult(this, parameters.HitPoint);

    /// <summary>Something a screen reader, and the end-to-end checks, can find the pictures in.</summary>
    protected override AutomationPeer OnCreateAutomationPeer() => new LandmarkPeer(this);

    // What is where

    /// <summary>Show other pictures. Nothing is selected or pointed at afterwards.</summary>
    public void Show(IReadOnlyList<EmojiSection> sections, Func<EmojiTile, bool> current)
    {
        Sections = sections;
        isCurrent = current;
        headingTops = new double[sections.Count];
        var y = 0.0;
        for (var section = 0; section < sections.Count; section++)
        {
            headingTops[section] = y;
            y += HeadingHeight + Rows(section) * EmojiPicker.Side + Gap;
        }
        TotalHeight = y;
        children.Clear();
        tiles.Clear();
        headings.Clear();
        Selected = null;
        Pointed = null;
        pressed = null;
        InvalidateMeasure();
    }

    private int Rows(int section) => (Sections[section].Tiles.Count + EmojiPicker.Columns - 1) / EmojiPicker.Columns;

    /// <summary>Where a section's heading begins.</summary>
    public double HeadingTop(int section) => section >= 0 && section < headingTops.Length ? headingTops[section] : 0;

    private double TilesTop(int section) => headingTops[section] + HeadingHeight;

    public EmojiTile? TileAt(EmojiPath path) =>
        path.Section >= 0 && path.Section < Sections.Count && path.Item >= 0 && path.Item < Sections[path.Section].Tiles.Count
            ? Sections[path.Section].Tiles[path.Item]
            : null;

    /// <summary>Where a picture is, made or not. Empty for one there is not.</summary>
    public Rect FrameOf(EmojiPath path)
    {
        if (TileAt(path) is null) return Rect.Empty;
        return new Rect(
            EmojiPicker.Edge + path.Item % EmojiPicker.Columns * EmojiPicker.Side,
            TilesTop(path.Section) + path.Item / EmojiPicker.Columns * EmojiPicker.Side,
            EmojiPicker.Side, EmojiPicker.Side);
    }

    /// <summary>The picture at a point, or null on a heading or beside the pictures.</summary>
    public EmojiPath? PathAt(Point point)
    {
        var column = (int)Math.Floor((point.X - EmojiPicker.Edge) / EmojiPicker.Side);
        if (column < 0 || column >= EmojiPicker.Columns) return null;
        for (var section = 0; section < Sections.Count; section++)
        {
            var from = TilesTop(section);
            if (point.Y < from) return null;
            var row = (int)Math.Floor((point.Y - from) / EmojiPicker.Side);
            if (row >= Rows(section)) continue;
            var item = row * EmojiPicker.Columns + column;
            return item < Sections[section].Tiles.Count ? new EmojiPath(section, item) : null;
        }
        return null;
    }

    /// <summary>The view of a picture, while it is made.</summary>
    public EmojiTileView? ViewFor(EmojiPath path) => tiles.GetValueOrDefault(path);

    // Making what is in sight

    /// <summary>What part of the pictures can be seen. The scroll view they are in says.</summary>
    public void SetViewport(double top, double height)
    {
        if (Math.Abs(top - viewTop) < 0.5 && Math.Abs(height - viewHeight) < 0.5) return;
        viewTop = top;
        viewHeight = height;
        InvalidateMeasure();
    }

    private void Make()
    {
        var from = viewTop - 2 * EmojiPicker.Side;
        var to = viewTop + Math.Max(viewHeight, EmojiPicker.Side) + 2 * EmojiPicker.Side;
        var wanted = new HashSet<EmojiPath>();
        var wantedHeadings = new HashSet<int>();
        for (var section = 0; section < Sections.Count; section++)
        {
            if (headingTops[section] + HeadingHeight >= from && headingTops[section] <= to) wantedHeadings.Add(section);
            var first = Math.Max((int)Math.Floor((from - TilesTop(section)) / EmojiPicker.Side), 0);
            var last = Math.Min((int)Math.Floor((to - TilesTop(section)) / EmojiPicker.Side), Rows(section) - 1);
            var count = Sections[section].Tiles.Count;
            for (var item = first * EmojiPicker.Columns; item < Math.Min((last + 1) * EmojiPicker.Columns, count); item++)
            {
                wanted.Add(new EmojiPath(section, item));
            }
        }
        foreach (var path in tiles.Keys.Where(path => !wanted.Contains(path)).ToList())
        {
            children.Remove(tiles[path]);
            tiles.Remove(path);
        }
        foreach (var section in headings.Keys.Where(section => !wantedHeadings.Contains(section)).ToList())
        {
            children.Remove(headings[section]);
            headings.Remove(section);
        }
        foreach (var path in wanted)
        {
            if (tiles.ContainsKey(path)) continue;
            var tile = Sections[path.Section].Tiles[path.Item];
            var at = path;
            var view = new EmojiTileView(tile)
            {
                IsCurrent = isCurrent(tile), IsChosen = Selected == path, IsUnderPointer = Pointed == path, Invoked = () => Chosen(at),
                TonesAsked = tile.Variants.Count > 0 ? () => TonesAsked(at) : null,
            };
            tiles[path] = view;
            children.Add(view);
        }
        foreach (var section in wantedHeadings)
        {
            if (headings.ContainsKey(section)) continue;
            var heading = new TextBlock { Text = Sections[section].Title, FontSize = 12, FontWeight = FontWeights.Medium, Opacity = 0.65 };
            headings[section] = heading;
            children.Add(heading);
        }
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        Make();
        var side = new Size(EmojiPicker.Side, EmojiPicker.Side);
        foreach (var view in tiles.Values) view.Measure(side);
        var full = EmojiPicker.Columns * EmojiPicker.Side + EmojiPicker.Edge * 2;
        var width = double.IsInfinity(availableSize.Width) ? full : Math.Min(availableSize.Width, full);
        foreach (var heading in headings.Values) heading.Measure(new Size(Math.Max(width - EmojiPicker.Edge * 2, 0), HeadingHeight));
        return new Size(width, TotalHeight);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        foreach (var (path, view) in tiles) view.Arrange(FrameOf(path));
        foreach (var (section, heading) in headings)
        {
            var height = Math.Min(heading.DesiredSize.Height, HeadingHeight);
            heading.Arrange(new Rect(
                EmojiPicker.Edge + 2, headingTops[section] + (HeadingHeight - height) / 2 + 1,
                Math.Max(finalSize.Width - EmojiPicker.Edge * 2 - 2, 0), height));
        }
        return finalSize;
    }

    // The keyboard's picture, and the pointer's

    public void Select(EmojiPath? path)
    {
        if (path == Selected) return;
        if (Selected is { } old && tiles.TryGetValue(old, out var was)) was.IsChosen = false;
        Selected = path is { } wanted && TileAt(wanted) is not null ? path : null;
        if (Selected is { } now && tiles.TryGetValue(now, out var view)) view.IsChosen = true;
    }

    /// <summary>The pointer is at a point, or (null) has left.</summary>
    public void PointerAt(Point? point)
    {
        var path = point is { } at ? PathAt(at) : null;
        if (path == Pointed) return;
        if (Pointed is { } old && tiles.TryGetValue(old, out var was)) was.IsUnderPointer = false;
        Pointed = path;
        if (path is { } now && tiles.TryGetValue(now, out var view)) view.IsUnderPointer = true;
        PointerMoved();
    }

    /// <summary>Look again at what is under the pointer, after the pictures moved under it.</summary>
    public void FindPointer()
    {
        if (IsMouseOver) PointerAt(Mouse.GetPosition(this));
    }

    // The mouse. A click is a button's: down and up on the same picture.

    public void Press(Point point) => pressed = PathAt(point);

    public void Release(Point point)
    {
        var was = pressed;
        pressed = null;
        if (was is { } path && PathAt(point) == path) Chosen(path);
    }

    /// <summary>A click with the other button: the picture's skin tones. True when it has any.</summary>
    public bool OtherPress(Point point) => PathAt(point) is { } path && TonesAsked(path);

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        Press(e.GetPosition(this));
        CaptureMouse();
        e.Handled = true;
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        ReleaseMouseCapture();
        Release(e.GetPosition(this));
        e.Handled = true;
    }

    protected override void OnMouseRightButtonUp(MouseButtonEventArgs e)
    {
        OtherPress(e.GetPosition(this));
        e.Handled = true;
    }

    protected override void OnMouseMove(MouseEventArgs e) => PointerAt(e.GetPosition(this));

    protected override void OnMouseLeave(MouseEventArgs e) => PointerAt(null);

    // The keyboard

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (KeyPressed(e.Key)) e.Handled = true;
    }

    /// <summary>
    /// A key pressed while the keyboard is among the pictures. True when it
    /// was taken: the arrows move, Enter and Space choose, the menu key asks
    /// for the picture's skin tones, and Up in the first row leaves.
    /// </summary>
    public bool KeyPressed(Key key)
    {
        switch (key)
        {
            case Key.Enter or Key.Space:
                if (Selected is { } chosen) Chosen(chosen);
                return true;
            case Key.Escape:
                Escaped();
                return true;
            case Key.Apps:
                if (Selected is { } asked) TonesAsked(asked);
                return true;
            case Key.Left or Key.Right or Key.Up or Key.Down:
                if (Selected is not { } here)
                {
                    return true;
                }
                if (Next(here, key) is { } next)
                {
                    Select(next);
                    Moved(next);
                }
                else if (key == Key.Up)
                {
                    LeftUpward();
                }
                return true;
            default:
                return false;
        }
    }

    private int? SectionBefore(int section)
    {
        for (var index = section - 1; index >= 0; index--)
        {
            if (Sections[index].Tiles.Count > 0) return index;
        }
        return null;
    }

    private int? SectionAfter(int section)
    {
        for (var index = section + 1; index < Sections.Count; index++)
        {
            if (Sections[index].Tiles.Count > 0) return index;
        }
        return null;
    }

    /// <summary>The picture an arrow key leads to from another, or null when there is none that way.</summary>
    private EmojiPath? Next(EmojiPath here, Key key)
    {
        const int Columns = EmojiPicker.Columns;
        var count = Sections[here.Section].Tiles.Count;
        var column = here.Item % Columns;
        switch (key)
        {
            case Key.Right:
                if (here.Item + 1 < count) return here with { Item = here.Item + 1 };
                return SectionAfter(here.Section) is { } after ? new EmojiPath(after, 0) : null;
            case Key.Left:
                if (here.Item > 0) return here with { Item = here.Item - 1 };
                return SectionBefore(here.Section) is { } before ? new EmojiPath(before, Sections[before].Tiles.Count - 1) : null;
            case Key.Down:
                if (here.Item + Columns < count) return here with { Item = here.Item + Columns };
                // A last row that is not full: its last picture.
                if (here.Item / Columns < (count - 1) / Columns) return here with { Item = count - 1 };
                return SectionAfter(here.Section) is { } below
                    ? new EmojiPath(below, Math.Min(column, Sections[below].Tiles.Count - 1))
                    : null;
            case Key.Up:
                if (here.Item >= Columns) return here with { Item = here.Item - Columns };
                if (SectionBefore(here.Section) is not { } above) return null;
                var last = Sections[above].Tiles.Count - 1;
                return new EmojiPath(above, Math.Min(last / Columns * Columns + column, last));
            default:
                return null;
        }
    }
}

/// <summary>
/// An emoji drawn in its place, lit when the pointer or the keyboard is on
/// it, and marked when it is the icon there is now. To a screen reader, and
/// to the end-to-end checks, it is a button that says its name.
/// </summary>
internal sealed class EmojiTileView : FrameworkElement
{
    private static readonly Brush Lit = Ui.Accent(0.18);
    private static readonly Brush Marked = Ui.Accent(0.3);
    private static readonly Pen Ring = MakeRing();

    private bool isChosen;
    private bool isUnderPointer;
    private bool isCurrent;

    private static Pen MakeRing()
    {
        var pen = new Pen(Ui.Accent(1), 1.5);
        pen.Freeze();
        return pen;
    }

    public EmojiTile Tile { get; }

    /// <summary>What pressing it does, for a screen reader's "invoke".</summary>
    public Action Invoked { get; init; } = () => { };

    /// <summary>What a right-click on it does, for a screen reader's "expand". Null for one with no skin tones.</summary>
    public Action? TonesAsked { get; init; }

    /// <summary>True while the keyboard is on it.</summary>
    public bool IsChosen
    {
        get => isChosen;
        set => Set(ref isChosen, value);
    }

    public bool IsUnderPointer
    {
        get => isUnderPointer;
        set => Set(ref isUnderPointer, value);
    }

    /// <summary>True for the icon there is now.</summary>
    public bool IsCurrent
    {
        get => isCurrent;
        set => Set(ref isCurrent, value);
    }

    public EmojiTileView(EmojiTile tile)
    {
        Tile = tile;
        Width = EmojiPicker.Side;
        Height = EmojiPicker.Side;
        AutomationProperties.SetAutomationId(this, "Emoji:" + tile.Text);
        AutomationProperties.SetName(this, tile.Name.Length == 0 ? tile.Text : tile.Name);
    }

    private void Set(ref bool field, bool value)
    {
        if (field == value) return;
        field = value;
        InvalidateVisual();
    }

    protected override HitTestResult HitTestCore(PointHitTestParameters parameters) => new PointHitTestResult(this, parameters.HitPoint);

    protected override AutomationPeer OnCreateAutomationPeer() => new EmojiTilePeer(this);

    protected override void OnRender(DrawingContext drawing)
    {
        var bounds = new Rect(1, 1, EmojiPicker.Side - 2, EmojiPicker.Side - 2);
        if (IsChosen || IsUnderPointer) drawing.DrawRoundedRectangle(IsChosen ? Marked : Lit, null, bounds, 6, 6);
        if (IsCurrent) drawing.DrawRoundedRectangle(null, Ring, bounds, 6, 6);
        if (EmojiGlyphs.Picture(Tile.Text) is { } picture)
        {
            // As tall as text of size 21, and never wider than its place: a
            // family is drawn wider than one emoji here.
            var height = 28.0;
            var width = height * picture.Width / picture.Height;
            var most = EmojiPicker.Side - 4;
            if (width > most)
            {
                height *= most / width;
                width = most;
            }
            drawing.DrawImage(picture, new Rect((EmojiPicker.Side - width) / 2, (EmojiPicker.Side - height) / 2, width, height));
            return;
        }
        // A sign there is no picture of: as text sets it.
        var text = new FormattedText(
            Tile.Text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
            new Typeface(new FontFamily("Segoe UI Symbol, Segoe UI"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal), 20,
            TextElement.GetForeground(this), VisualTreeHelper.GetDpi(this).PixelsPerDip);
        drawing.DrawText(text, new Point((EmojiPicker.Side - text.Width) / 2, (EmojiPicker.Side - text.Height) / 2));
    }
}

/// <summary>What a screen reader is told of a picture: a button, with a name, that can be pressed.</summary>
internal sealed class EmojiTilePeer(EmojiTileView owner) : FrameworkElementAutomationPeer(owner), IInvokeProvider, IExpandCollapseProvider
{
    protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Button;

    protected override string GetClassNameCore() => nameof(EmojiTileView);

    protected override bool IsControlElementCore() => true;

    protected override bool IsContentElementCore() => true;

    public override object? GetPattern(PatternInterface patternInterface) => patternInterface switch
    {
        PatternInterface.Invoke => this,
        // "Expand" is what a right-click does: the picture's skin tones.
        PatternInterface.ExpandCollapse when owner.TonesAsked is not null => this,
        _ => base.GetPattern(patternInterface),
    };

    public void Invoke()
    {
        if (!IsEnabled()) throw new ElementNotEnabledException();
        // Not while the one who asked is waiting for an answer: what a
        // choice does (closing the panel, typing in a note) takes its time.
        owner.Dispatcher.BeginInvoke(DispatcherPriority.Input, () => owner.Invoked());
    }

    public ExpandCollapseState ExpandCollapseState => ExpandCollapseState.Collapsed;

    public void Expand()
    {
        if (!IsEnabled()) throw new ElementNotEnabledException();
        owner.Dispatcher.BeginInvoke(DispatcherPriority.Input, () => owner.TonesAsked?.Invoke());
    }

    public void Collapse()
    {
        // Its tones are shown in its place: there is nothing here to close.
    }
}

/// <summary>
/// A small panel shown beside part of a view: it goes away at a click
/// anywhere else in the window, when the window is left or moved, and when
/// it is told to.
///
/// It is not left to the popup to go away by itself (StaysOpen off). A
/// popup that does lets go the moment something inside it opens a list of
/// its own, and the menu of skin tones is such a list.
/// </summary>
internal sealed class PanelPopup
{
    private readonly Popup popup;
    private readonly Window? window;
    private readonly Action? closed;

    private PanelPopup(FrameworkElement panel, UIElement by, Rect? part, Action? closed)
    {
        this.closed = closed;
        window = Window.GetWindow(by);
        popup = new Popup
        {
            Child = panel,
            PlacementTarget = by,
            Placement = PlacementMode.Bottom,
            PlacementRectangle = part is { IsEmpty: false } rect ? rect : Rect.Empty,
            StaysOpen = true,
            AllowsTransparency = true,
        };
        popup.Closed += (_, _) => Closed();
        if (window is not null)
        {
            window.PreviewMouseDown += Away;
            window.PreviewMouseWheel += Away;
            window.Deactivated += Away;
            window.LocationChanged += Away;
            window.SizeChanged += Away;
            window.Closed += Away;
        }
    }

    /// <summary>
    /// Show <paramref name="panel"/> under <paramref name="by"/>, or under
    /// <paramref name="part"/> of it. <paramref name="closed"/> is called
    /// when it has gone, however it went.
    /// </summary>
    public static PanelPopup Show(FrameworkElement panel, UIElement by, Rect? part = null, Action? closed = null)
    {
        var shown = new PanelPopup(panel, by, part, closed);
        shown.popup.IsOpen = true;
        return shown;
    }

    public bool IsOpen => popup.IsOpen;

    public void Close() => popup.IsOpen = false;

    private void Away(object? sender, EventArgs e) => Close();

    private void Closed()
    {
        if (window is not null)
        {
            window.PreviewMouseDown -= Away;
            window.PreviewMouseWheel -= Away;
            window.Deactivated -= Away;
            window.LocationChanged -= Away;
            window.SizeChanged -= Away;
            window.Closed -= Away;
        }
        closed?.Invoke();
    }
}
