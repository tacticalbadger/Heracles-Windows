using System.Globalization;
using System.Windows.Controls;
using System.Windows.Input;
using Heracles.Whiteboard;

namespace Heracles.MindMap;

/// <summary>
/// How a map is being looked at: as a map or as an outline, the whole of it
/// or one branch alone, and what Find marks. None of it is in the document,
/// none of it is a step, and none of it is a reason to save.
/// </summary>
internal sealed class MapViewState
{
    public bool IsOutline;

    /// <summary>The topic shown as if it were the whole map.</summary>
    public string? Branch;
    public bool IsFinding;
    public string FindText = "";

    /// <summary>
    /// The topics Find marks, in the map's order, and the same as a set for
    /// the canvas to ask of every topic it draws.
    /// </summary>
    public List<string> Found = [];
    public HashSet<string> FoundSet = new(StringComparer.Ordinal);
    public int? FoundIndex;
}

// Three ways of looking at a map, none of them stored in it: the outline,
// which is the same map as a list; one branch shown as if it were the whole
// map; and Find, which marks topics and goes to each in turn.
//
// Each changes only what the layout is made from and what the pane shows,
// so the selection, the steps to undo and everything the map holds carry
// across. With a branch alone the layout holds only that branch, so what
// asks the layout, hit testing, Select All, the arrow keys and drops, knows
// nothing else; what asks the document is kept from reaching past the
// branch's own topic here.
internal sealed partial class MindMapController
{
    /// <summary>How far in from the pane's top left the outline's first row is.</summary>
    public const double OutlineInset = 20;

    /// <summary>
    /// The same from the top while a branch is shown alone, whose button is
    /// over the pane's top left.
    /// </summary>
    public const double OutlineInsetUnderButton = 56;

    /// <summary>The wash behind a found topic's text, and behind the one gone to.</summary>
    public const double FoundWash = 0.35;
    public const double CurrentFoundWash = 0.7;

    /// <summary>
    /// Which view shows the map, the branch shown alone, and what Find
    /// marks. None of it is in the document.
    /// </summary>
    public MapViewState ViewState { get; } = new();

    /// <summary>The bar's field for Find in Mind Map, which the bar shows while finding.</summary>
    public TextBox FindField { get; } = new() { Width = 200, MinHeight = 0, VerticalContentAlignment = VerticalAlignment.Center };

    /// <summary>Shown over the pane's top left while a branch is shown alone.</summary>
    public Button WholeMapButton { get; } = new()
    {
        Content = "\u2039 Whole Map", Focusable = false, Visibility = Visibility.Collapsed, Padding = new Thickness(12, 3, 12, 3),
    };

    public bool IsOutline => ViewState.IsOutline;

    public string? Branch => ViewState.Branch;

    public IReadOnlyList<string> Found => ViewState.Found;

    public int? FoundIndex => ViewState.FoundIndex;

    public bool IsFinding => ViewState.IsFinding;

    private bool settingFindText;

    private void SetUpViews()
    {
        FindField.Id("MapFind").Named("Find in Map");
        FindField.TextChanged += (_, _) =>
        {
            // Not once finding is over, when the field is only being emptied.
            if (settingFindText || !IsFinding || FindField.Text == ViewState.FindText) return;
            Find(FindField.Text);
        };
        FindField.PreviewKeyDown += (_, e) =>
        {
            if (FindKey(e.Key, Keyboard.Modifiers)) e.Handled = true;
        };
        FindField.GotKeyboardFocus += (_, _) => FindFieldDidFocus();
        WholeMapButton.Id("MapWholeMap");
        WholeMapButton.Click += (_, _) => Perform(MapCommandKind.ShowWholeMap);
        Canvas.SetLeft(WholeMapButton, 12);
        Canvas.SetTop(WholeMapButton, 12);
        Surface.Floating.Children.Add(WholeMapButton);
    }

    // What the layout is made from

    /// <summary>The width the outline is laid out at: the pane's, less 20 each side.</summary>
    public double OutlineWidth
    {
        get
        {
            var pane = Surface.RenderSize.Width;
            return (pane > 1 ? pane : 800) - 2 * OutlineInset;
        }
    }

    /// <summary>
    /// The pane changed size: the outline is laid out again, only when its
    /// width really changed.
    /// </summary>
    internal void PaneWidthMayHaveChanged()
    {
        if (!IsOutline || Layout.OutlineWidth is not { } laid || Math.Abs(laid - OutlineWidth) < 0.5) return;
        Relayout();
    }

    /// <summary>
    /// Before the map is laid out: a branch whose topic has gone, by any
    /// change, is no longer shown, and what Find marks is found again in
    /// the map as it now is. True when the branch went.
    /// </summary>
    private bool ViewsWillLayout()
    {
        var lost = false;
        if (Branch is { } id && (!Document.Topics.ContainsKey(id) || id == Document.RootId))
        {
            ViewState.Branch = null;
            ApplyViewportMode();
            lost = true;
        }
        if (IsFinding) Refind();
        return lost;
    }

    /// <summary>
    /// After the map is laid out, and what is selected has been kept to
    /// what shows, which with a branch alone is nothing outside it: when
    /// the branch went, the whole map is shown as an old map opens.
    /// </summary>
    private void ViewsDidLayout(bool lostBranch)
    {
        if (!lostBranch) return;
        Viewport.PlaceFresh();
        BringSelectionIntoView();
    }

    /// <summary>
    /// The pane as each view wants it: a map zooms and is endless; the
    /// outline is a list that does not zoom. The button back to the whole
    /// map shows while a branch is shown alone.
    /// </summary>
    private void ApplyViewportMode()
    {
        Viewport.AllowsZoom = !IsOutline;
        Viewport.ListInset = IsOutline ? new Size(OutlineInset, Branch is null ? OutlineInset : OutlineInsetUnderButton) : null;
        WholeMapButton.Visibility = Branch is null ? Visibility.Collapsed : Visibility.Visible;
    }

    /// <summary>Another map is shown: as a map, whole, with nothing found.</summary>
    private void ResetViews()
    {
        EndFinding();
        if (!IsOutline && Branch is null) return;
        ViewState.IsOutline = false;
        ViewState.Branch = null;
        ApplyViewportMode();
    }

    /// <summary>
    /// Show a map again as it was left: as a map or an outline, and its
    /// branch alone if that topic is still there. Where the reader was is
    /// put back after this.
    /// </summary>
    public void RestoreViews(bool isOutline, string? branch)
    {
        ViewState.IsOutline = isOutline;
        ViewState.Branch = branch is not null && Document.Topics.ContainsKey(branch) && branch != Document.RootId ? branch : null;
        ApplyViewportMode();
        Relayout();
        Changed?.Invoke();
    }

    /// <summary>Move as little as brings the first topic selected into view.</summary>
    public void BringSelectionIntoView()
    {
        if (Layout.Order.FirstOrDefault(selection.Contains) is { } id && Layout.Frames.TryGetValue(id, out var frame)) Viewport.Show(frame);
    }

    // The outline

    /// <summary>
    /// The outline, or back to the map. The outline's first row is at its
    /// top left; the map is fitted as an old map opens. The selection
    /// stays, and is brought into view; a title being typed keeps its caret.
    /// </summary>
    public void SetOutline(bool on)
    {
        if (on == IsOutline) return;
        ViewState.IsOutline = on;
        ApplyViewportMode();
        Relayout();
        Viewport.PlaceFresh();
        BringSelectionIntoView();
        Changed?.Invoke();
    }

    /// <summary>
    /// A topic can be dropped, pasted or made floating where it stays in
    /// sight: not in the outline, which goes by rows, and not with a branch
    /// alone, of which floating topics are no part.
    /// </summary>
    public bool LetsTopicsFloat => !Layout.IsOutline && Branch is null;

    /// <summary>
    /// A key in the outline with no caret, or null for one that is the
    /// map's as everywhere: Enter, Delete, Alt with the arrows, a slash and
    /// letters.
    /// </summary>
    private bool? OutlineKey(Key key, ModifierKeys modifiers)
    {
        if (!Layout.IsOutline) return null;
        switch (key, modifiers)
        {
            case (Key.Down, ModifierKeys.None) or (Key.Up, ModifierKeys.None):
                GoToRow(key == Key.Down ? 1 : -1);
                break;
            case (Key.Right, ModifierKeys.None):
                // Right unfolds.
                if (IsEditable && SelectedTopic is { } folded && Document.Topics[folded].Folded) Change(map => map.SetFolded([folded], false));
                break;
            case (Key.Left, ModifierKeys.None):
                // Left folds, and then goes to the parent.
                if (SelectedTopic is not { } id) return true;
                if (IsEditable && id != Document.RootId && !Document.Topics[id].Folded && Document.ChildOrder.ContainsKey(id))
                {
                    Change(map => map.SetFolded([id], true));
                }
                else if (Document.Topics[id].Parent is { } parent && Layout.Frames.TryGetValue(parent, out var frame))
                {
                    Select([parent]);
                    Viewport.Show(frame);
                }
                break;
            case (Key.Tab, ModifierKeys.None) or (Key.Tab, ModifierKeys.Shift):
                // Tab in, Shift+Tab out.
                if (SelectedTopic is { } row) MoveRow(row, outward: modifiers == ModifierKeys.Shift);
                break;
            default:
                return null;
        }
        return true;
    }

    /// <summary>
    /// The row a step before or after the selection: after the last of it
    /// going down, before the first going up, and the first or the last row
    /// with nothing selected.
    /// </summary>
    private void GoToRow(int step)
    {
        var rows = Layout.Order;
        if (rows.Count == 0) return;
        int at;
        if (step > 0)
        {
            var last = rows.FindLastIndex(selection.Contains);
            at = last < 0 ? 0 : Math.Min(last + 1, rows.Count - 1);
        }
        else
        {
            var first = rows.FindIndex(selection.Contains);
            at = first < 0 ? rows.Count - 1 : Math.Max(first - 1, 0);
        }
        Select([rows[at]]);
        if (Layout.Frames.TryGetValue(rows[at], out var frame)) Viewport.Show(frame);
    }

    /// <summary>
    /// Whether a row can move in under the one above, or out after its
    /// parent, staying inside what is shown: the root shown never moves,
    /// and nothing moves out of it.
    /// </summary>
    public bool CanMoveRow(string id, bool outward)
    {
        if (!IsEditable || !Document.Topics.TryGetValue(id, out var topic) || id == Branch) return false;
        return !outward || topic.Parent != Branch;
    }

    /// <summary>
    /// Tab and Shift+Tab on a row, with or without the caret in it: a step,
    /// and the row stays in view. Typing goes on in it.
    /// </summary>
    public void MoveRow(string id, bool outward)
    {
        if (!CanMoveRow(id, outward)) return;
        Change(map =>
        {
            if (outward) map.Outdent(id);
            else map.Indent(id);
        });
        if (Layout.Frames.TryGetValue(id, out var frame)) Viewport.Show(frame);
    }

    // One branch alone

    /// <summary>Show one topic and what is under it as if it were the whole map.</summary>
    public void ShowBranch(string id)
    {
        if (!Document.Topics.ContainsKey(id) || id == Document.RootId) return;
        ViewState.Branch = id;
        ApplyViewportMode();
        Relayout();
        Viewport.PlaceFresh();
        BringSelectionIntoView();
        Changed?.Invoke();
    }

    public void ShowWholeMap()
    {
        if (Branch is null) return;
        ViewState.Branch = null;
        ApplyViewportMode();
        Relayout();
        Viewport.PlaceFresh();
        BringSelectionIntoView();
        Changed?.Invoke();
    }

    // Find

    /// <summary>Find in Mind Map: the bar shows its field, and the keyboard goes to it.</summary>
    public void BeginFinding()
    {
        ViewState.IsFinding = true;
        Changed?.Invoke();
        if (FindField.IsKeyboardFocusWithin)
        {
            FindField.SelectAll();
            return;
        }
        // The bar puts the field in the window as it hears of the change;
        // the keyboard goes to it once it is there.
        if (FindField.IsLoaded) FindField.Focus();
        else FindField.Loaded += FocusOnceLoaded;
    }

    private void FocusOnceLoaded(object sender, RoutedEventArgs e)
    {
        FindField.Loaded -= FocusOnceLoaded;
        if (IsFinding) FindField.Focus();
    }

    /// <summary>The find field has the keyboard.</summary>
    public bool FindFieldHasKeyboard => FindField.IsKeyboardFocusWithin;

    /// <summary>
    /// Mark every topic whose title, labels or note hold the text, without
    /// regard to case or accents, in the map's order. Nothing for no text.
    /// </summary>
    public void Find(string text)
    {
        ViewState.IsFinding = true;
        if (FindField.Text != text)
        {
            settingFindText = true;
            FindField.Text = text;
            settingFindText = false;
        }
        ViewState.FindText = text;
        ViewState.FoundIndex = null;
        Refind();
        Surface.InvalidateMap();
        Changed?.Invoke();
    }

    /// <summary>
    /// Find the same text again in the map as it now is, keeping the one
    /// gone to if it is still found.
    /// </summary>
    private void Refind()
    {
        var text = ViewState.FindText.Trim();
        var current = FoundIndex is { } at && at < Found.Count ? Found[at] : null;
        List<string> now = text.Length == 0 ? [] : [.. FindOrder().Where(id => Holds(text, id))];
        if (!now.SequenceEqual(ViewState.Found))
        {
            ViewState.Found = now;
            ViewState.FoundSet = now.ToHashSet(StringComparer.Ordinal);
            Surface.InvalidateMap();
        }
        var index = current is null ? -1 : now.IndexOf(current);
        ViewState.FoundIndex = index < 0 ? null : index;
    }

    /// <summary>
    /// Every topic Find looks in, folded or not, in the outline's order:
    /// the root shown and what is under it, and then the floating topics
    /// when the whole map is shown.
    /// </summary>
    private List<string> FindOrder()
    {
        var order = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        List<string> tops = Branch is { } branch ? [branch] : [Document.RootId, .. Document.Floating];
        foreach (var top in tops)
        {
            if (!Document.Topics.ContainsKey(top)) continue;
            var stack = new Stack<string>();
            stack.Push(top);
            while (stack.Count > 0)
            {
                var id = stack.Pop();
                if (!seen.Add(id)) continue;
                order.Add(id);
                List<string> under = [.. (Document.ChildOrder.TryGetValue(id, out var children) ? children : []).Where(Document.Topics.ContainsKey)];
                var rows = MapLayout.OutlineRows(under, Document);
                for (var at = rows.Count - 1; at >= 0; at--) stack.Push(rows[at]);
            }
        }
        return order;
    }

    /// <summary>
    /// Whether a topic's title, as it is drawn, one of its labels, or its
    /// note's words hold the text.
    /// </summary>
    private bool Holds(string text, string id)
    {
        if (!Document.Topics.TryGetValue(id, out var topic)) return false;
        bool Has(string words) =>
            CultureInfo.InvariantCulture.CompareInfo.IndexOf(words, text, CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace) >= 0;
        var title = topic.Title.IsEmpty ? Measurer.ShownName(topic)?.Name ?? "" : MindMapDocument.PlainText(topic.Title);
        return Has(title) || topic.Labels.Any(Has) || (!topic.Note.IsEmpty && Has(BoardDocument.PlainText(topic.Note)));
    }

    /// <summary>
    /// Go to the next topic found, or the one before, round from the last
    /// to the first. What is open is settled first, as for a command.
    /// </summary>
    public void FindNext(bool backward = false)
    {
        OthersHandOver();
        CloseMenu();
        CloseNote();
        SettlePanel();
        EndTyping();
        if (Found.Count == 0) return;
        var count = Found.Count;
        var index = FoundIndex is { } at ? ((at + (backward ? -1 : 1)) % count + count) % count : backward ? count - 1 : 0;
        ViewState.FoundIndex = index;
        GoTo(Found[index]);
        Changed?.Invoke();
    }

    /// <summary>
    /// Unfold what hides a topic, select it and bring it into view. The
    /// unfolding is no step and is not saved by itself: it is the reader's
    /// way of looking, until the next change saves the map as it is. On a
    /// map in the trash it is never saved, as nothing is.
    /// </summary>
    private void GoTo(string id)
    {
        var hidden = new List<string>();
        foreach (var above in Document.AncestorsOf(id))
        {
            if (Document.Topics.GetValueOrDefault(above)?.Folded == true) hidden.Add(above);
            if (above == Branch) break;
        }
        if (hidden.Count > 0)
        {
            ChangeQuietly(map =>
            {
                foreach (var above in hidden) map.Topics[above] = map.Topics[above] with { Folded = false };
            });
        }
        Select([id]);
        if (Layout.Frames.TryGetValue(id, out var frame)) Viewport.Show(frame);
        Surface.InvalidateMap();
    }

    /// <summary>
    /// Done, or Escape in the field: nothing is marked, and the keyboard,
    /// if the field had it, goes back to the canvas, where the topic gone
    /// to last is selected.
    /// </summary>
    public void EndFinding()
    {
        var hadKeyboard = FindFieldHasKeyboard;
        var wasFinding = IsFinding || Found.Count > 0;
        ViewState.IsFinding = false;
        ViewState.FindText = "";
        if (wasFinding)
        {
            ViewState.Found = [];
            ViewState.FoundSet = new HashSet<string>(StringComparer.Ordinal);
            ViewState.FoundIndex = null;
            Surface.InvalidateMap();
        }
        if (FindField.Text.Length > 0)
        {
            settingFindText = true;
            FindField.Text = "";
            settingFindText = false;
        }
        if (hadKeyboard) Surface.Focus();
        if (wasFinding) Changed?.Invoke();
    }

    /// <summary>
    /// The wash behind a topic's text: one found, and stronger for the one
    /// gone to. Null for the rest.
    /// </summary>
    public double? FindWash(string id)
    {
        if (!ViewState.FoundSet.Contains(id)) return null;
        var current = FoundIndex is { } at && at < Found.Count ? Found[at] : null;
        return current == id ? CurrentFoundWash : FoundWash;
    }

    /// <summary>What the bar says beside the field.</summary>
    public string FoundCount
    {
        get
        {
            if (ViewState.FindText.Trim().Length == 0) return "";
            if (Found.Count == 0) return "No matches";
            if (FoundIndex is { } index) return $"{index + 1} of {Found.Count}";
            return Found.Count == 1 ? "1 match" : $"{Found.Count} matches";
        }
    }

    /// <summary>
    /// A key typed in the find field, before the field sees it: Enter goes
    /// to the next, Shift+Enter to the one before, Escape is Done, and Tab
    /// keeps the keyboard in the field. Every other key is the field's own.
    /// False for a key the field is to have.
    /// </summary>
    public bool FindKey(Key key, ModifierKeys modifiers)
    {
        var plain = (modifiers & ~ModifierKeys.Shift) == 0;
        switch (key)
        {
            case Key.Enter:
                if (!plain) return false;
                FindNext(backward: (modifiers & ModifierKeys.Shift) != 0);
                return true;
            case Key.Escape:
                if (modifiers != ModifierKeys.None) return false;
                EndFinding();
                return true;
            case Key.Tab:
                return plain;
            default:
                return false;
        }
    }

    /// <summary>
    /// The field took the keyboard: the map is about to be worked on, as
    /// when the canvas takes it.
    /// </summary>
    private void FindFieldDidFocus()
    {
        OthersHandOver();
        Host?.MindMapDidFocus(this);
    }
}
