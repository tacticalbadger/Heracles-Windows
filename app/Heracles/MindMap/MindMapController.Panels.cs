using System.Globalization;
using System.Windows.Controls;
using System.Windows.Input;
using Heracles.Editor;
using Heracles.Emojis;
using Heracles.Model;

namespace Heracles.MindMap;

// The panels the menu's items show beside a topic: the emoji panel for a
// marker, the fields for labels and a link, and the system's dialog for a
// picture; and what each hands over, which is one step.
//
// A panel acts on the topics it was opened for, fixed then, and on nothing
// else: it is closed with nothing done when one of them goes, when another
// map is shown and when the pane goes. A topic just made and still empty
// when its panel opens lives while the panel is open, with its step kept
// open, so that what the panel gives it is the same step; when the panel
// closes having given it nothing, it goes, as it would at Escape.
internal sealed partial class MindMapController
{
    /// <summary>The biggest picture file read.</summary>
    public const long LargestPictureFile = 64 * 1024 * 1024;

    /// <summary>The longest link a topic takes.</summary>
    public const int LongestLink = 2_000;

    /// <summary>
    /// Shows a panel beside a rectangle of the map, and gives back what
    /// takes it away. It is told when the panel has gone by itself: Escape,
    /// or a click elsewhere. Tests put their own in its place.
    /// </summary>
    internal Func<FrameworkElement, Rect, Action, Action>? ShowPanelBeside { get; set; }

    /// <summary>What takes away the panel that is open. Null with none open.</summary>
    private Action? closeOpenPanel;

    /// <summary>The panel that is open, for whoever looks: a test, or a check.</summary>
    internal FrameworkElement? OpenPanel { get; private set; }

    /// <summary>
    /// The topics the panel that is open acts on, fixed when it opened:
    /// what it hands over never goes to another selection. Null with no
    /// panel open.
    /// </summary>
    private HashSet<string>? panelTargets;

    /// <summary>
    /// A topic just made and still empty, kept with its step open while its
    /// panel is: given something, it stays; given nothing, it goes.
    /// </summary>
    private string? panelTopic;

    /// <summary>
    /// A panel's own choice is going into the map: it lands before the
    /// panel closes, and is not what settles it.
    /// </summary>
    private bool isApplyingPanel;

    /// <summary>
    /// Where the emoji chosen lately and the skin tone are kept, and the
    /// emoji there are: the app's own, unless a test says otherwise.
    /// </summary>
    internal EmojiMemory EmojiMemory { get; set; } = EmojiMemory.Standard;
    internal EmojiCatalog EmojiCatalog { get; set; } = EmojiCatalog.System;

    /// <summary>
    /// Asks for a picture file and hands over the one chosen, or null. The
    /// system's dialog, unless a test says otherwise.
    /// </summary>
    internal Action<Action<string?>> ChoosePictureFile { get; set; } = done =>
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Choose a Picture",
            Filter = "Pictures|*.png;*.jpg;*.jpeg;*.gif;*.webp;*.heic;*.tiff;*.tif;*.bmp",
            Multiselect = false,
        };
        done(dialog.ShowDialog() == true ? dialog.FileName : null);
    };

    private Action DefaultShowPanel(FrameworkElement panel, Rect onMap, Action closedByItself)
    {
        var part = new Rect(Viewport.InPane(onMap.TopLeft), Viewport.InPane(onMap.BottomRight));
        var popup = PanelPopup.Show(panel, Surface, part, closedByItself);
        return popup.Close;
    }

    // Showing and closing

    /// <summary>Show a panel for these topics beside a rectangle of the map.</summary>
    private void ShowPanel(FrameworkElement panel, IEnumerable<string> targets, Rect beside)
    {
        // One panel at a time. The one going is let go of first, so that
        // its closing is not taken for this one's.
        var previous = closeOpenPanel;
        closeOpenPanel = null;
        previous?.Invoke();
        panelTargets = [.. targets];
        OpenPanel = panel;
        Action? close = null;
        close = (ShowPanelBeside ?? DefaultShowPanel)(panel, beside, () =>
        {
            // The panel went by itself: only if it is still the one open.
            if (ReferenceEquals(OpenPanel, panel)) ClosePanel();
        });
        // A panel closed while it was being shown has nothing to close.
        if (ReferenceEquals(OpenPanel, panel)) closeOpenPanel = close;
    }

    /// <summary>
    /// Take away the panel that is open, with nothing more done, and settle
    /// a topic just made that waited for it.
    /// </summary>
    public void ClosePanel()
    {
        var close = closeOpenPanel;
        closeOpenPanel = null;
        panelTargets = null;
        OpenPanel = null;
        close?.Invoke();
        ReleasePanelTopic();
    }

    /// <summary>
    /// Whatever is about to change the map or begin a step settles a panel
    /// that is open first: it closes, and a topic held for it that has
    /// nothing goes with its step, so that what comes next is a step of its
    /// own on a history that is as it was. Called from the few places every
    /// route passes through.
    /// </summary>
    internal void SettlePanel()
    {
        if (isApplyingPanel || (panelTargets is null && panelTopic is null && closeOpenPanel is null)) return;
        ClosePanel();
    }

    /// <summary>
    /// A map changed or read in again: a panel for a topic that has gone is
    /// closed, and does nothing.
    /// </summary>
    private void ClosePanelIfItsTopicsAreGone()
    {
        if (panelTopic is { } held && !Document.Topics.ContainsKey(held))
        {
            panelTopic = null;
            EndStep();
        }
        if (panelTargets is null || panelTargets.All(Document.Topics.ContainsKey)) return;
        ClosePanel();
    }

    /// <summary>
    /// A panel's topics, while it is still the panel open and every one of
    /// them is still on the map. A panel closed already does nothing.
    /// </summary>
    private HashSet<string>? LivePanelTargets(IReadOnlyCollection<string> targets)
    {
        if (!IsEditable || targets.Count == 0 || panelTargets is null || !panelTargets.SetEquals(targets)
            || !targets.All(Document.Topics.ContainsKey))
        {
            return null;
        }
        return [.. targets];
    }

    /// <summary>
    /// The caret is in a topic just made, in the step made for it, and it
    /// has nothing yet: the typing ends and the topic is kept, selected,
    /// with its step open until its panel closes. False otherwise, and
    /// nothing is done.
    /// </summary>
    private bool HoldNewTopicForPanel()
    {
        if (HoldNewTopic() is not { } id) return false;
        panelTopic = id;
        return true;
    }

    /// <summary>
    /// The caret is in a topic just made, in the step made for it, and it
    /// has nothing yet: the typing ends and the topic is kept, selected,
    /// with its step open, for a panel or a note. Null otherwise, and
    /// nothing is done.
    /// </summary>
    private string? HoldNewTopic()
    {
        if (Typing is not { } id || !typingIsNew || !typingOwnsStep || !IsStepBegun
            || Document.Topics.GetValueOrDefault(id) is not { HasNothing: true })
        {
            return null;
        }
        StopTyping();
        Select([id]);
        return id;
    }

    /// <summary>
    /// The panel closed: the topic that waited for it stays if it was given
    /// something, and goes with its step if not.
    /// </summary>
    private void ReleasePanelTopic()
    {
        if (panelTopic is not { } id) return;
        panelTopic = null;
        SettleHeldTopic(id);
    }

    /// <summary>
    /// What a panel or a note held a topic just made for is over: the topic
    /// stays if it was given something, and goes with its step if not. True
    /// when it was taken away.
    /// </summary>
    private bool SettleHeldTopic(string id)
    {
        if (Document.Topics.GetValueOrDefault(id) is not { HasNothing: true } topic || !IsEditable)
        {
            EndStep();
            return false;
        }
        string? previous = null;
        var at = Layout.Order.IndexOf(id);
        if (at >= 0) previous = at > 0 ? Layout.Order[at - 1] : topic.Parent;
        // What was before it is selected only if nothing else has been
        // selected meanwhile.
        var wasAlone = selection.Count == 1 && selection.Contains(id);
        if (!RevertStep()) ChangeWithinStep(map => map.Remove([id]));
        if (wasAlone) Select(previous is null ? [] : [previous]);
        return true;
    }

    /// <summary>
    /// Change the map for a panel: inside the step of the topic that waited
    /// for it, or as a step of its own.
    /// </summary>
    private void ChangeForPanel(Action<MindMapDocument> work)
    {
        isApplyingPanel = true;
        try
        {
            if (panelTopic is { } held && Document.Topics.ContainsKey(held) && IsStepBegun) ChangeWithinStep(work);
            else Change(work);
        }
        finally
        {
            isApplyingPanel = false;
        }
    }

    // Markers

    /// <summary>Give every one of some topics the emoji chosen, beside a rectangle of the map.</summary>
    public void ShowMarkerPicker(IReadOnlyCollection<string> ids, Rect beside)
    {
        List<string> targets = [.. ids];
        var picker = new EmojiPicker(
            EmojiPurpose.Text,
            emoji =>
            {
                if (emoji is not null && LivePanelTargets(targets) is { } live)
                {
                    ChangeForPanel(map => map.Update(live, topic => topic.Markers.Contains(emoji) ? topic : topic with { Markers = topic.Markers.Add(emoji) }));
                }
                ClosePanel();
            },
            catalog: EmojiCatalog, memory: EmojiMemory);
        picker.Cancelled = ClosePanel;
        ShowPanel(picker, targets, beside);
        picker.TakeKeyboard();
    }

    /// <summary>
    /// A click on a topic's marker: the picker, showing that marker, puts
    /// another in its place or takes it away.
    /// </summary>
    public void ShowMarkerPicker(int replacing, string id, Rect beside)
    {
        if (Document.Topics.GetValueOrDefault(id) is not { } shown || replacing < 0 || replacing >= shown.Markers.Length) return;
        ClosePanel();
        var old = shown.Markers[replacing];
        var picker = new EmojiPicker(
            EmojiPurpose.Text,
            emoji =>
            {
                if (LivePanelTargets([id]) is not null)
                {
                    Change(map => map.Update([id], topic =>
                    {
                        // The marker it was shown for, if it is still there.
                        if (replacing >= topic.Markers.Length || topic.Markers[replacing] != old) return topic;
                        if (emoji is not null && (emoji == old || !topic.Markers.Contains(emoji))) return topic with { Markers = topic.Markers.SetItem(replacing, emoji) };
                        // Removed, or changed to one the topic has already.
                        return topic with { Markers = topic.Markers.RemoveAt(replacing) };
                    }));
                }
                ClosePanel();
            },
            current: old, canRemove: true, catalog: EmojiCatalog, memory: EmojiMemory);
        picker.Cancelled = ClosePanel;
        ShowPanel(picker, [id], beside);
        picker.TakeKeyboard();
    }

    // Labels

    /// <summary>
    /// One topic selected: its labels, which what is handed over replaces.
    /// Several: an empty field, whose labels are added to each topic's own.
    /// The map's labels are offered beneath.
    /// </summary>
    public void ShowLabelField()
    {
        var topics = SelectedTopicsInOrder;
        if (topics.Count == 0 || !Layout.Frames.TryGetValue(topics[0], out var frame)) return;
        var offered = Document.Topics.Values.SelectMany(topic => topic.Labels).Distinct()
            .Order(StringComparer.Create(CultureInfo.CurrentCulture, CompareOptions.NumericOrdering | CompareOptions.IgnoreCase)).ToList();
        IReadOnlyList<string> shown = topics.Count == 1 ? Document.Topics[topics[0]].Labels : [];
        var field = new MapLabelField(shown, offered, text =>
        {
            if (LivePanelTargets(topics) is { } live) ApplyLabels(text, live);
            ClosePanel();
        })
        {
            Cancelled = ClosePanel,
        };
        ShowPanel(field, topics, frame);
        field.TakeKeyboard();
    }

    /// <summary>What the label field hands over, for the topics selected.</summary>
    public void SetLabels(string text) => ApplyLabels(text, SelectedTopicSet);

    /// <summary>
    /// Split at commas, trimmed, with no empties and no repeats, as one
    /// step: for one topic, its labels; for several, added to each one's
    /// own.
    /// </summary>
    private void ApplyLabels(string text, IReadOnlyCollection<string> topics)
    {
        if (topics.Count == 0) return;
        var labels = new List<string>();
        foreach (var part in text.Split(','))
        {
            var label = part.Trim();
            if (label.Length > 0 && !labels.Contains(label)) labels.Add(label);
        }
        var adding = topics.Count > 1;
        ChangeForPanel(map => map.Update(topics, topic => topic with
        {
            Labels = adding ? [.. topic.Labels, .. labels.Where(label => !topic.Labels.Contains(label))] : [.. labels],
        }));
    }

    // A link

    /// <summary>The link of the one topic selected, to change.</summary>
    public void ShowLinkField()
    {
        if (SelectedTopic is not { } id || !Layout.Frames.TryGetValue(id, out var frame)) return;
        var field = new MapLinkField(Document.Topics[id].Href ?? "", text =>
        {
            if (LivePanelTargets([id]) is null)
            {
                ClosePanel();
                return true;
            }
            if (!ApplyLink(text, id)) return false;
            ClosePanel();
            return true;
        })
        {
            Cancelled = ClosePanel,
        };
        ShowPanel(field, [id], frame);
        field.TakeKeyboard();
    }

    /// <summary>
    /// What the link field hands over, for the one topic selected. False
    /// for what is no link, which sets nothing.
    /// </summary>
    public bool SetLink(string text) => IsEditable && SelectedTopic is { } id && ApplyLink(text, id);

    /// <summary>
    /// A web or mail address, or a link to a note, as one step; nothing
    /// takes the link away. False for anything else, which sets nothing.
    /// </summary>
    private bool ApplyLink(string text, string id)
    {
        var trimmed = text.Trim();
        if (trimmed.Length == 0)
        {
            ChangeForPanel(map => map.Update([id], topic => topic with { Href = null }));
            return true;
        }
        if (TopicLink(trimmed) is not { } link) return false;
        ChangeForPanel(map => map.Update([id], topic => topic with { Href = link }));
        return true;
    }

    /// <summary>
    /// A link a topic can carry: an http, https or mailto address; a domain
    /// or a path with a dot in it and no scheme, which is taken to be
    /// https; or a link to a note, as Copy Link makes. Null for every other
    /// scheme, a script, a file, data or one nobody knows, and for a link
    /// longer than any address a person types.
    /// </summary>
    public static string? TopicLink(string text)
    {
        var trimmed = text.Trim();
        if (trimmed.Length > LongestLink || BlockEditorController.CleanAddress(trimmed) is not { } clean || clean.Length > LongestLink
            || !Uri.TryCreate(clean, UriKind.Absolute, out var url))
        {
            return null;
        }
        // "https://" was put before it: only for what looks like a domain.
        if (clean != trimmed) return trimmed.Contains('.') && url.Host.Length > 0 ? clean : null;
        return url.Scheme.ToLowerInvariant() switch
        {
            "http" or "https" => url.Host.Length > 0 ? clean : null,
            "mailto" => clean.Length > "mailto:".Length ? clean : null,
            AppLink.Scheme => AppLink.Parse(url) is not null ? clean : null,
            _ => null,
        };
    }

    // A picture

    /// <summary>
    /// Ask for a picture file for the one topic selected. The dialog is
    /// this topic's panel while it is up.
    /// </summary>
    public void ChoosePicture()
    {
        if (SelectedTopic is not { } id) return;
        panelTargets = [id];
        ChoosePictureFile(path =>
        {
            if (path is not null && LivePanelTargets([id]) is not null && PictureFile(path) is { } picture) ApplyPicture(picture.Data, picture.Mime, id);
            ClosePanel();
        });
    }

    /// <summary>
    /// A picture file's bytes and kind, when it is a picture no bigger than
    /// the largest read. Its size is asked before it is read.
    /// </summary>
    public static (byte[] Data, string Mime)? PictureFile(string path)
    {
        try
        {
            if (BlockEditorController.ImageType(path) is not { } mime || new FileInfo(path) is not { Exists: true } file
                || file.Length > LargestPictureFile)
            {
                return null;
            }
            var data = File.ReadAllBytes(path);
            return data.LongLength <= LargestPictureFile ? (data, mime) : null;
        }
        catch (Exception fault) when (fault is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
        {
            return null;
        }
    }

    /// <summary>
    /// Store a picture through the app, as a page's picture is stored, and
    /// make it the one topic selected's, as one step. It is loaded for
    /// drawing as every picture is, and the map laid out again when it
    /// comes.
    /// </summary>
    public void SetPicture(byte[] data, string mime)
    {
        if (IsEditable && SelectedTopic is { } id) ApplyPicture(data, mime, id);
    }

    private void ApplyPicture(byte[] data, string mime, string id)
    {
        askingEditor ??= new BlockEditorController();
        if (Host?.EditorHost?.StoreImage(askingEditor, data, mime) is not { } source) return;
        var image = ImageNode(source);
        ChangeForPanel(map => map.Update([id], topic => topic with { Image = image }));
    }

    /// <summary>The node a picture is kept as, on a topic as in a page.</summary>
    public static JsonValue ImageNode(string source) => JsonValue.ObjectOf(
        ("type", JsonValue.Of("image")),
        ("attrs", JsonValue.ObjectOf(("src", JsonValue.Of(source)), ("alt", JsonValue.Null), ("title", JsonValue.Null))));
}

/// <summary>
/// The field for labels: the topic's labels with commas between them, and
/// the map's labels offered beneath as buttons that add to it.
/// </summary>
internal sealed class MapLabelField : Border
{
    public TextBox Field { get; } = new() { MinHeight = 0, Height = 28, VerticalContentAlignment = VerticalAlignment.Center };

    /// <summary>The labels used anywhere on the map, sorted, once each.</summary>
    public IReadOnlyList<string> Offered { get; }

    /// <summary>Called when Escape asks for the panel to go away with nothing done.</summary>
    public Action? Cancelled { get; set; }

    private readonly Action<string> done;

    public MapLabelField(IReadOnlyList<string> labels, IReadOnlyList<string> offered, Action<string> done)
    {
        Offered = offered;
        this.done = done;
        Width = 300;
        Padding = new Thickness(10);
        Ui.AsSurface(this);
        Field.Text = string.Join(", ", labels);
        Field.Id("MapLabels").Named("Labels, with commas between them");
        Field.ToolTip = "Labels, with commas between them";
        Field.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter)
            {
                Commit();
                e.Handled = true;
            }
            else if (e.Key == Key.Escape)
            {
                Cancelled?.Invoke();
                e.Handled = true;
            }
        };
        var stack = new StackPanel();
        stack.Children.Add(Field);
        if (offered.Count > 0)
        {
            // The buttons are laid in rows, as many to a row as fit.
            var buttons = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
            foreach (var label in offered)
            {
                var button = Ui.QuietButton(label, () => Offer(label)).Id("MapLabelOffer:" + label);
                button.Margin = new Thickness(0, 0, 6, 4);
                button.Padding = new Thickness(8, 1, 8, 1);
                button.MaxWidth = 280;
                buttons.Children.Add(button);
            }
            stack.Children.Add(buttons);
        }
        Child = stack;
    }

    public void TakeKeyboard()
    {
        Field.Focus();
        Field.CaretIndex = Field.Text.Length;
    }

    /// <summary>Hand the text over, as Enter does.</summary>
    public void Commit() => done(Field.Text);

    /// <summary>Add one of the map's labels to what the field holds, once.</summary>
    public void Offer(string label)
    {
        var labels = Field.Text.Split(',').Select(part => part.Trim()).Where(part => part.Length > 0).ToList();
        if (!labels.Contains(label)) labels.Add(label);
        Field.Text = string.Join(", ", labels);
        Field.CaretIndex = Field.Text.Length;
    }
}

/// <summary>The field for a link: the topic's link, to change or take away.</summary>
internal sealed class MapLinkField : Border
{
    public TextBox Field { get; } = new() { MinHeight = 0, Height = 28, Width = 260, VerticalContentAlignment = VerticalAlignment.Center };

    public Button Remove { get; }

    /// <summary>Called when Escape asks for the panel to go away with nothing done.</summary>
    public Action? Cancelled { get; set; }

    /// <summary>Given the text; false when it is no link, and the field stays.</summary>
    private readonly Func<string, bool> done;

    public MapLinkField(string address, Func<string, bool> done)
    {
        this.done = done;
        Padding = new Thickness(10);
        Ui.AsSurface(this);
        Field.Text = address;
        Field.Id("MapLink").Named("A web address, or a link copied with Copy Link");
        Field.ToolTip = "A web address, or a link copied with Copy Link";
        Field.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter)
            {
                Commit();
                e.Handled = true;
            }
            else if (e.Key == Key.Escape)
            {
                Cancelled?.Invoke();
                e.Handled = true;
            }
        };
        Remove = new Button { Content = "Remove", IsEnabled = address.Length > 0, Margin = new Thickness(6, 0, 0, 0), Padding = new Thickness(10, 2, 10, 2) }
            .Id("MapLinkRemove");
        Remove.Click += (_, _) => done("");
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(Field);
        row.Children.Add(Remove);
        Child = row;
    }

    public void TakeKeyboard()
    {
        Field.Focus();
        Field.SelectAll();
    }

    /// <summary>
    /// Hand the text over, as Enter does. A text that is no link sets
    /// nothing, and is selected for another try.
    /// </summary>
    public bool Commit()
    {
        if (done(Field.Text)) return true;
        Field.SelectAll();
        return false;
    }
}
