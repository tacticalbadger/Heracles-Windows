using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Heracles.Model;

namespace Heracles.Pdf;

/// <summary>
/// A PDF's pages, one under another: scrolled, zoomed, selected in and
/// copied from, with its links followed and a found word marked.
///
/// On the Mac this is the system's own PDF view. Windows has none, so the
/// pages are drawn here from pictures the PDF library makes, only those in
/// sight, off the thread that draws. Where a word is on a page, and which
/// letter is under the pointer, are asked of the same library.
/// </summary>
internal sealed class PdfPagesView : ScrollViewer
{
    private readonly PdfCanvas canvas;
    private PdfFile? file;
    private Size[] sizes = [];
    private PdfLayout layout = new([], 1, 0);
    private double scale = 1;
    private bool fitsWidth = true;
    private int pageIndex;
    private bool placing;

    public PdfPagesView()
    {
        canvas = new PdfCanvas(this);
        Content = canvas;
        HorizontalScrollBarVisibility = ScrollBarVisibility.Auto;
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        Focusable = false;
        Background = Brushes.Transparent;
        ScrollChanged += (_, e) =>
        {
            // As wide as the pane, while it is fitted to it.
            if (e.ViewportWidthChange != 0 && fitsWidth) Lay(keepPage: true);
            canvas.InvalidateVisual();
            ReadPage();
        };
    }

    /// <summary>Opens the address of a link the reader clicked. Replaced in tests.</summary>
    public Action<string> OpenAddress { get; set; } = _ => { };

    /// <summary>Told each time the page or the zoom changes, for whoever keeps the place.</summary>
    public Action<PdfPlace> OnPlace { get; set; } = _ => { };

    /// <summary>A click landed in the pages.</summary>
    public Action OnClick { get; set; } = () => { };

    /// <summary>
    /// Pages are drawn off to the side, and shown when they are ready. A
    /// test has them drawn there and then.
    /// </summary>
    internal bool DrawsAtOnce { get; set; }

    internal PdfCanvas Canvas => canvas;

    internal PdfLayout Layout => layout;

    public PdfFile? File => file;

    // Showing a file

    /// <summary>Show a PDF, from its first page and fitted to the width. Null shows nothing.</summary>
    public void Show(PdfFile? shown)
    {
        file = shown;
        sizes = shown is null ? [] : [.. Enumerable.Range(0, shown.PageCount).Select(shown.PageSize)];
        fitsWidth = true;
        pageIndex = 0;
        canvas.Forget();
        Lay(keepPage: false);
        ScrollToVerticalOffset(0);
        ScrollToHorizontalOffset(0);
    }

    public int PageCount => sizes.Length;

    /// <summary>The page the reader is on, from 0: the one at the top of what shows.</summary>
    public int PageIndex => pageIndex;

    /// <summary>How far it is zoomed: 1 is true size.</summary>
    public double Scale => scale;

    public bool FitsWidth => fitsWidth;

    private double Across => ViewportWidth > 0 ? ViewportWidth : ActualWidth > 0 ? ActualWidth : 800;

    /// <summary>Work out where the pages lie, for the zoom there is and the width there is.</summary>
    private void Lay(bool keepPage)
    {
        var page = pageIndex;
        // How far down its page the top of what shows is, as a share of the page.
        var frame = layout.Frame(page);
        var share = keepPage && !frame.IsEmpty && frame.Height > 0 ? Math.Clamp((VerticalOffset - frame.Top) / frame.Height, 0, 1) : 0;
        if (fitsWidth) scale = PdfLayout.FitWidth(sizes, Across);
        layout = new PdfLayout(sizes, scale, Across);
        canvas.Laid();
        if (!keepPage) return;
        var moved = layout.Frame(page);
        if (moved.IsEmpty) return;
        placing = true;
        try { ScrollToVerticalOffset(moved.Top + share * moved.Height - (share == 0 ? PdfLayout.Gap / 2 : 0)); }
        finally { placing = false; }
    }

    private void ReadPage()
    {
        if (placing || sizes.Length == 0) return;
        // The page that holds the line a little way down what shows.
        var current = Math.Max(layout.PageAt(VerticalOffset + Math.Min(ViewportHeight / 3, 120)), 0);
        if (current == pageIndex) return;
        pageIndex = current;
        OnPlace(Place);
    }

    // The page

    /// <summary>Go to a page, from 0. A page past either end is that end.</summary>
    public void GoToPage(int index)
    {
        if (sizes.Length == 0) return;
        index = Math.Clamp(index, 0, sizes.Length - 1);
        pageIndex = index;
        placing = true;
        try { ScrollToVerticalOffset(Math.Max(layout.Frame(index).Top - PdfLayout.Gap / 2, 0)); }
        finally { placing = false; }
        canvas.InvalidateVisual();
        OnPlace(Place);
    }

    /// <summary>
    /// Go to the page whose number was typed, from 1. A number past either
    /// end goes to that end, and what is not a number changes nothing.
    /// </summary>
    public void GoToPage(string typed)
    {
        if (sizes.Length == 0 || !long.TryParse(typed.Trim(), out var number)) return;
        // Held to the pages there are before anything is done with it.
        GoToPage((int)(Math.Clamp(number, 1, sizes.Length) - 1));
    }

    // Zoom

    public void ZoomIn() => Zoom(PdfLayout.Step);

    public void ZoomOut() => Zoom(1 / PdfLayout.Step);

    private void Zoom(double factor)
    {
        if (sizes.Length == 0) return;
        SetScale(scale * factor);
    }

    public void SetScale(double wanted)
    {
        if (sizes.Length == 0) return;
        scale = PdfLayout.Held(wanted);
        fitsWidth = false;
        Lay(keepPage: true);
        OnPlace(Place);
    }

    /// <summary>Back to as wide as the pane, and following it as it is resized.</summary>
    public void FitWidth()
    {
        fitsWidth = true;
        Lay(keepPage: true);
        OnPlace(Place);
    }

    protected override void OnPreviewMouseWheel(MouseWheelEventArgs e)
    {
        // With Ctrl held the wheel zooms, as everywhere on Windows.
        if ((Keyboard.Modifiers & ModifierKeys.Control) != 0 && sizes.Length > 0)
        {
            Zoom(e.Delta > 0 ? 1.1 : 1 / 1.1);
            e.Handled = true;
            return;
        }
        base.OnPreviewMouseWheel(e);
    }

    // The place

    public PdfPlace Place => new(pageIndex, fitsWidth ? null : scale);

    /// <summary>Put the reader back where they were. A page past the end of this PDF is its last.</summary>
    public void Restore(PdfPlace place)
    {
        if (place.Scale is { } kept && sizes.Length > 0) SetScale(kept);
        else FitWidth();
        GoToPage(place.PageIndex);
    }

    // A found word

    /// <summary>Mark a place a word was found, and bring it into sight.</summary>
    public void Show(PdfRun found)
    {
        canvas.Found = found;
        if (file is null || found.Page < 0 || found.Page >= sizes.Length) return;
        var frames = file.Frames(found.Page, found.Start, found.Count);
        if (frames.Count == 0)
        {
            GoToPage(found.Page);
            return;
        }
        var where = layout.Shown(found.Page, frames[0]);
        pageIndex = found.Page;
        // Only moved when it is not in sight already, and then to a third of the way down.
        if (where.Top < VerticalOffset || where.Bottom > VerticalOffset + ViewportHeight)
        {
            placing = true;
            try { ScrollToVerticalOffset(Math.Max(where.Top - Math.Max(ViewportHeight / 3, 40), 0)); }
            finally { placing = false; }
        }
        if (where.Left < HorizontalOffset || where.Right > HorizontalOffset + ViewportWidth)
        {
            ScrollToHorizontalOffset(Math.Max(where.Left - 40, 0));
        }
        canvas.InvalidateVisual();
        OnPlace(Place);
    }

    public void ForgetFound() => canvas.Found = null;

    // Links

    /// <summary>
    /// Follow a link of the PDF: to a page of it, or to an address on the
    /// web or for mail, as a note's links are, and nothing else. A PDF can
    /// hold any address at all.
    /// </summary>
    internal void Follow(PdfLink link)
    {
        if (link.PageIndex is { } page)
        {
            GoToPage(page);
            return;
        }
        if (link.Address is { } address && MayOpen(address)) OpenAddress(address);
    }

    /// <summary>Whether a link in a PDF is followed out of the app.</summary>
    public static bool MayOpen(string address) =>
        Uri.TryCreate(address, UriKind.Absolute, out var parsed) && NavigationPolicy.Decide(parsed) == NavigationDecision.OpenExternally;
}

/// <summary>What the pages are drawn on, and what takes the mouse and the keys over them.</summary>
internal sealed class PdfCanvas : FrameworkElement
{
    private readonly PdfPagesView view;
    private readonly Dictionary<int, (BitmapSource Picture, double PixelsPerPoint)> pictures = [];
    private readonly HashSet<int> asked = [];
    private int generation;
    private PdfRun? found;

    /// <summary>The two ends of what is selected: a page and a letter each. The anchor is where the drag began.</summary>
    private (int Page, int Letter)? anchor;
    private (int Page, int Letter)? head;
    private PdfLink? pressedLink;
    private Point pressedAt;
    private bool dragged;

    public PdfCanvas(PdfPagesView view)
    {
        this.view = view;
        Focusable = true;
        FocusVisualStyle = null;
        Cursor = Cursors.Arrow;
        ContextMenu = new ContextMenu();
        ContextMenuOpening += (_, _) =>
        {
            ContextMenu.Items.Clear();
            ContextMenu.Items.Add(Ui.Item("Copy", Copy, "Ctrl+C", enabled: CanCopy));
            ContextMenu.Items.Add(Ui.Item("Select All", SelectAll, "Ctrl+A", enabled: view.PageCount > 0));
        };
        CommandBindings.Add(new CommandBinding(ApplicationCommands.Copy, (_, _) => Copy(), (_, e) => e.CanExecute = CanCopy));
        CommandBindings.Add(new CommandBinding(ApplicationCommands.SelectAll, (_, _) => SelectAll(), (_, e) => e.CanExecute = view.PageCount > 0));
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new PdfPagesPeer(this, view);

    public PdfRun? Found
    {
        get => found;
        set
        {
            found = value;
            InvalidateVisual();
        }
    }

    /// <summary>Another file is shown: nothing drawn or selected is of it.</summary>
    public void Forget()
    {
        generation++;
        pictures.Clear();
        asked.Clear();
        anchor = head = null;
        found = null;
    }

    /// <summary>The pages lie somewhere else now.</summary>
    public void Laid()
    {
        InvalidateMeasure();
        InvalidateVisual();
    }

    protected override Size MeasureOverride(Size available) => view.Layout.Extent;

    // Drawing

    private (int First, int Last) InSight()
    {
        var top = view.VerticalOffset;
        var height = view.ViewportHeight > 0 ? view.ViewportHeight : 900;
        return view.Layout.PagesBetween(top - 200, top + height + 200);
    }

    protected override void OnRender(DrawingContext drawing)
    {
        var layout = view.Layout;
        // All of it takes the mouse, between the pages too.
        drawing.DrawRectangle(Brushes.Transparent, null, new Rect(layout.Extent));
        if (view.File is not { } file || layout.PageCount == 0) return;
        var (first, last) = InSight();
        var perPoint = layout.Scale * PdfLayout.TrueSize * VisualTreeHelper.GetDpi(this).PixelsPerDip;
        var edge = new Pen(Ui.Hairline, 1);
        for (var index = first; index <= last; index++)
        {
            var frame = layout.Frame(index);
            drawing.DrawRectangle(Brushes.White, edge, frame);
            if (pictures.TryGetValue(index, out var have))
            {
                // One drawn for another zoom stands in until its own is ready.
                drawing.DrawImage(have.Picture, frame);
                if (Math.Abs(have.PixelsPerPoint - perPoint) > 0.001) Ask(file, index, perPoint);
            }
            else
            {
                Ask(file, index, perPoint);
            }
            Mark(drawing, file, index);
        }
        // Pages far out of sight give up their pictures.
        foreach (var index in pictures.Keys.Where(index => index < first - 2 || index > last + 2).ToList()) pictures.Remove(index);
    }

    private void Ask(PdfFile file, int index, double perPoint)
    {
        if (view.DrawsAtOnce)
        {
            if (file.Render(index, perPoint) is { } now) pictures[index] = (now, perPoint);
            return;
        }
        if (!asked.Add(index)) return;
        var asking = generation;
        Task.Run(() => file.Render(index, perPoint)).ContinueWith(
            drawn =>
            {
                Dispatcher.BeginInvoke(() =>
                {
                    if (asking != generation) return;
                    asked.Remove(index);
                    if (drawn.Status != TaskStatus.RanToCompletion || drawn.Result is not { } picture) return;
                    pictures[index] = (picture, perPoint);
                    InvalidateVisual();
                });
            },
            TaskScheduler.Default);
    }

    /// <summary>Over a page: what is selected on it, and the word that was found.</summary>
    private void Mark(DrawingContext drawing, PdfFile file, int index)
    {
        var layout = view.Layout;
        if (SelectedOn(index) is { } selected && selected.Count > 0)
        {
            var wash = Ui.Accent(0.3);
            foreach (var frame in file.Frames(index, selected.Start, selected.Count)) drawing.DrawRectangle(wash, null, layout.Shown(index, frame));
        }
        if (found is { } run && run.Page == index)
        {
            var ink = new SolidColorBrush(Colors.Gold) { Opacity = 0.45 };
            foreach (var frame in file.Frames(index, run.Start, run.Count))
            {
                drawing.DrawRoundedRectangle(ink, null, Rect.Inflate(layout.Shown(index, frame), 2, 1), 2, 2);
            }
        }
    }

    // Selecting

    private ((int Page, int Letter) From, (int Page, int Letter) To)? Ordered
    {
        get
        {
            if (anchor is not { } one || head is not { } other) return null;
            var before = one.Page < other.Page || (one.Page == other.Page && one.Letter <= other.Letter);
            return before ? (one, other) : (other, one);
        }
    }

    /// <summary>The letters selected on a page: where they start, and how many.</summary>
    private (int Start, int Count)? SelectedOn(int index)
    {
        if (Ordered is not { } range || view.File is not { } file || index < range.From.Page || index > range.To.Page) return null;
        var start = index == range.From.Page ? range.From.Letter : 0;
        var end = index == range.To.Page ? range.To.Letter + 1 : file.LetterCount(index);
        return (start, Math.Max(end - start, 0));
    }

    /// <summary>The words selected, a page's after the page's before it.</summary>
    public string SelectedText
    {
        get
        {
            if (Ordered is not { } range || view.File is not { } file) return "";
            var parts = new List<string>();
            for (var index = range.From.Page; index <= range.To.Page; index++)
            {
                if (SelectedOn(index) is { Count: > 0 } on) parts.Add(file.Text(index, on.Start, on.Count));
            }
            return string.Join("\r\n", parts);
        }
    }

    /// <summary>A PDF that forbids copying is not copied from here either.</summary>
    public bool CanCopy => view.File is { AllowsCopying: true } && SelectedText.Length > 0;

    public void SelectAll()
    {
        if (view.File is not { } file || view.PageCount == 0) return;
        anchor = (0, 0);
        var last = view.PageCount - 1;
        head = (last, Math.Max(file.LetterCount(last) - 1, 0));
        InvalidateVisual();
    }

    private void Copy()
    {
        if (!CanCopy) return;
        try { Clipboard.SetText(SelectedText); }
        catch (System.Runtime.InteropServices.COMException) { Log.Info("clipboard: could not be written"); }
    }

    /// <summary>The page under a point, and the place on it in points. Null between pages.</summary>
    private (int Page, Point OnPage)? Place(Point point)
    {
        var layout = view.Layout;
        var index = layout.PageAt(point.Y);
        if (index < 0 || !layout.Frame(index).Contains(point)) return null;
        return (index, layout.OnPage(index, point));
    }

    /// <summary>The letter at a point, or the nearest on its page. Null where there is no page, or no text.</summary>
    private (int Page, int Letter)? LetterAt(Point point, double within)
    {
        if (view.File is not { } file || Place(point) is not { } place) return null;
        var letter = file.LetterAt(place.Page, place.OnPage, within);
        return letter < 0 ? null : (place.Page, letter);
    }

    // What the mouse does, as calls that take a point: the handlers below
    // only turn events into these, and the tests call them.

    /// <summary>The button went down at a point.</summary>
    internal void Press(Point point, int clicks = 1)
    {
        view.OnClick();
        pressedAt = point;
        dragged = false;
        pressedLink = view.File is { } file && Place(point) is { } place ? file.LinkAt(place.Page, place.OnPage) : null;
        var at = LetterAt(point, 6);
        if (clicks >= 2 && at is { } letter && view.File is { } words)
        {
            // Twice: the word there.
            var text = words.Text(letter.Page, 0, words.LetterCount(letter.Page));
            var start = letter.Letter;
            var end = letter.Letter;
            while (start > 0 && start - 1 < text.Length && !char.IsWhiteSpace(text[start - 1])) start--;
            while (end + 1 < text.Length && !char.IsWhiteSpace(text[end + 1])) end++;
            anchor = (letter.Page, start);
            head = (letter.Page, end);
        }
        else
        {
            anchor = at;
            head = null;
        }
        InvalidateVisual();
    }

    /// <summary>The pointer moved with the button down.</summary>
    internal void Drag(Point point)
    {
        if ((point - pressedAt).Length < 3 && !dragged) return;
        dragged = true;
        // A drag that began off the text begins at the first text it reaches.
        anchor ??= LetterAt(pressedAt, 40) ?? LetterAt(point, 40);
        if (LetterAt(point, 40) is { } at) head = at;
        InvalidateVisual();
    }

    /// <summary>The button was let go. A click that went nowhere, on a link, follows it.</summary>
    internal void Release()
    {
        if (!dragged && pressedLink is { } link)
        {
            anchor = head = null;
            view.Follow(link);
        }
        pressedLink = null;
        InvalidateVisual();
    }

    /// <summary>What the pointer is over: text to select, a link to follow, or neither.</summary>
    internal Cursor CursorAt(Point point)
    {
        if (view.File is not { } file || Place(point) is not { } place) return Cursors.Arrow;
        if (file.LinkAt(place.Page, place.OnPage) is { } link && (link.PageIndex is not null || (link.Address is { } to && PdfPagesView.MayOpen(to))))
        {
            return Cursors.Hand;
        }
        return file.LetterAt(place.Page, place.OnPage, 4) >= 0 ? Cursors.IBeam : Cursors.Arrow;
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        Focus();
        Press(e.GetPosition(this), e.ClickCount);
        CaptureMouse();
        e.Handled = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        var point = e.GetPosition(this);
        if (IsMouseCaptured) Drag(point);
        else Cursor = CursorAt(point);
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        if (!IsMouseCaptured) return;
        ReleaseMouseCapture();
        Release();
        e.Handled = true;
    }
}

/// <summary>What a screen reader, and the checks, are told of a PDF's pages.</summary>
internal sealed class PdfPagesPeer(PdfCanvas canvas, PdfPagesView view) : FrameworkElementAutomationPeer(canvas)
{
    protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Document;

    protected override string GetClassNameCore() => nameof(PdfPagesView);

    protected override string GetNameCore() => view.PageCount == 1 ? "PDF, 1 page" : $"PDF, {view.PageCount} pages";

    /// <summary>Where the reader is, and what is selected: "page 2 of 3, 124%".</summary>
    protected override string GetItemStatusCore()
    {
        if (view.PageCount == 0) return "";
        var says = $"page {view.PageIndex + 1} of {view.PageCount}, {Math.Round(view.Scale * 100)}%";
        if (view.FitsWidth) says += ", fitted to the width";
        if (canvas.Found is { } found) says += $", found on page {found.Page + 1}";
        return says;
    }

    protected override bool IsControlElementCore() => true;

    protected override bool IsContentElementCore() => true;
}
