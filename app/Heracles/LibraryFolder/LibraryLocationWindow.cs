using System.Diagnostics;
using System.Windows.Controls;
using System.Windows.Media;

namespace Heracles.LibraryFolder;

/// <summary>
/// File ▸ Library Location…: where the library is kept, how the folder
/// stands, and the choosing of one. When a folder holds another library it
/// asks the design's question instead.
///
/// The window never waits on the folder: choosing and answering run off
/// the thread that draws, and the buttons that start them are off
/// meanwhile. It is not modal: the app can be used behind it. The Mac shows
/// a sheet on the window it was asked for in.
/// </summary>
internal sealed class LibraryLocationWindow : Window
{
    public const string Heading = "Library Location";
    public const string OnThisPCOnly = "On this PC only";
    public const string MadeInsideSays = "The library is kept in a folder named Heracles inside the one you chose.";
    public const string SetAsideSays = "This PC's notes were set aside at:";
    public const string Question = LibraryFolderSync.HoldsAnother;
    public const string AddMineSays = "Add This PC's Notes to It keeps both sets of notes in one library. Nothing is lost.";
    public const string UseThatSays = "Use That Library sets this PC's notes aside in a file and replaces them with the folder's.";
    public const string NeedsAnEmptyFolder =
        "That folder holds other things, and so does the Heracles folder inside it. Choose an empty folder.";
    public const string CannotBeReached = "That folder can't be reached. Nothing was changed.";
    public const string CouldNotBeDone = "That couldn't be done. The folder was left as it was.";
    public const string TrialRun = "This is a trial run. It uses only the folder it was started with.";
    public const string Looking = LibraryFolderSync.Looking;

    public const string ChooseSays = "Choose Folder…";
    public const string ShowSays = "Show in File Explorer";
    public const string StopSays = "Stop Using This Folder";
    public const string AddMineButton = "Add This PC's Notes to It";
    public const string UseThatButton = "Use That Library";

    /// <summary>The one window of its kind that is up, if one is.</summary>
    private static LibraryLocationWindow? shown;

    private readonly LibraryFolderSync sync;
    private readonly StackPanel body = new();

    /// <summary>What came of the last choice or answer, when it was not carried out.</summary>
    private string? notice;

    /// <summary>
    /// How a folder is asked for. The system's own dialog, unless a test
    /// says otherwise: null when the person chose none.
    /// </summary>
    internal Func<Window, string?> AskForFolder { get; set; } = owner =>
    {
        var dialog = new Microsoft.Win32.OpenFolderDialog { Title = "Choose a folder for the library", Multiselect = false };
        return dialog.ShowDialog(owner) == true ? dialog.FolderName : null;
    };

    /// <summary>Show the window over <paramref name="owner"/>, or bring the one that is up to the front.</summary>
    public static void Show(Window? owner, LibraryFolderSync sync)
    {
        if (shown is not null)
        {
            if (shown.WindowState == WindowState.Minimized) shown.WindowState = WindowState.Normal;
            shown.Activate();
            return;
        }
        var window = new LibraryLocationWindow(sync);
        if (owner is { IsVisible: true })
        {
            window.Owner = owner;
            window.WindowStartupLocation = WindowStartupLocation.CenterOwner;
        }
        else
        {
            window.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        }
        // Known as the one that is up from now, so that asking twice shows one.
        shown = window;
        window.Show();
    }

    internal LibraryLocationWindow(LibraryFolderSync sync)
    {
        this.sync = sync;
        Title = Heading;
        // Wide enough for its four buttons side by side: at 540 the third was cut short.
        Width = 640;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;

        var panel = new StackPanel { Margin = new Thickness(22, 20, 22, 20) };
        panel.Children.Add(new TextBlock { Text = Heading, FontSize = 18, FontWeight = FontWeights.Bold, Margin = new Thickness(0, 0, 0, 12) });
        panel.Children.Add(body);
        Content = new Landmark { Child = panel }.Id("LibraryLocation").Named(Heading);

        sync.Changed += Draw;
        Loaded += (_, _) => sync.SheetOpened();
        Closed += (_, _) =>
        {
            if (ReferenceEquals(shown, this)) shown = null;
            sync.Changed -= Draw;
            sync.SheetClosed();
        };
        Draw();
    }

    /// <summary>Draw the window as the folder stands now. In a trial run the question is of its one folder.</summary>
    internal void Draw()
    {
        body.Children.Clear();
        if (sync.IsAsking) DrawTheQuestion();
        else DrawTheLocation();
    }

    // Where the library is kept

    private void DrawTheLocation()
    {
        body.Children.Add(PathLine(sync.Folder ?? OnThisPCOnly, "LibraryLocationPath"));
        AddTheState();
        if (sync.Trial) body.Children.Add(Words(TrialRun, "LibraryLocationTrial"));
        if (sync.MadeInside is not null) body.Children.Add(Words(MadeInsideSays, "LibraryLocationMadeInside"));
        if (sync.SetAside is { } aside)
        {
            body.Children.Add(Words(SetAsideSays, "LibraryLocationSetAsideSays"));
            var where = PathLine(aside, "LibraryLocationSetAside");
            where.FontFamily = new FontFamily("Cascadia Mono, Consolas");
            where.FontSize = 12;
            body.Children.Add(where);
        }
        AddTheNotice();

        var buttons = new DockPanel { Margin = new Thickness(0, 6, 0, 0), LastChildFill = false };
        // Always in reach: the window can be put away while the folder is slow.
        var done = MakeButton("Done", "LibraryLocationDone", Close);
        done.IsDefault = true;
        done.IsCancel = true;
        DockPanel.SetDock(done, Dock.Right);
        buttons.Children.Add(done);
        var choose = MakeButton(ChooseSays, "LibraryLocationChoose", ChooseFolder);
        choose.IsEnabled = sync.CanChoose;
        buttons.Children.Add(choose);
        if (sync.Folder is { } folder)
        {
            var show = MakeButton(ShowSays, "LibraryLocationShow", () => ShowInExplorer(folder));
            show.IsEnabled = !sync.IsBusy;
            buttons.Children.Add(show);
            var stop = MakeButton(StopSays, "LibraryLocationStop", () =>
            {
                notice = null;
                sync.Stop();
                Draw();
            });
            stop.IsEnabled = sync.CanChoose;
            buttons.Children.Add(stop);
        }
        body.Children.Add(buttons);
    }

    // The question

    private void DrawTheQuestion()
    {
        if ((sync.Pending?.Folder ?? sync.Folder) is { } folder) body.Children.Add(PathLine(folder, "LibraryLocationPath"));
        var question = Words(Question, "LibraryLocationQuestion");
        question.FontWeight = FontWeights.SemiBold;
        body.Children.Add(question);
        body.Children.Add(Words(AddMineSays, "LibraryLocationAddMineSays"));
        body.Children.Add(Words(UseThatSays, "LibraryLocationUseThatSays"));
        if (sync.IsBusy) AddTheState();
        AddTheNotice();

        var buttons = new DockPanel { Margin = new Thickness(0, 6, 0, 0), LastChildFill = false };
        // Putting the window away while an answer runs neither stops nor
        // forgets it: the sidebar's line, and the window opened again, say
        // what is happening. Escape puts it away.
        var done = MakeButton("Done", "LibraryLocationDone", Close);
        done.IsCancel = true;
        buttons.Children.Add(done);
        var cancel = MakeButton("Cancel", "LibraryLocationCancel", () => Answer(FolderAnswer.Cancel));
        cancel.IsEnabled = sync.CanCancel;
        buttons.Children.Add(cancel);
        var addMine = MakeButton(AddMineButton, "LibraryLocationAddMine", () => Answer(FolderAnswer.AddMine));
        addMine.IsDefault = true;
        addMine.IsEnabled = sync.CanAnswer;
        addMine.Margin = new Thickness(8, 0, 0, 0);
        DockPanel.SetDock(addMine, Dock.Right);
        buttons.Children.Add(addMine);
        var useThat = MakeButton(UseThatButton, "LibraryLocationUseThat", () => Answer(FolderAnswer.UseThat));
        useThat.IsEnabled = sync.CanAnswer;
        useThat.Margin = new Thickness(0);
        DockPanel.SetDock(useThat, Dock.Right);
        buttons.Children.Add(useThat);
        body.Children.Add(buttons);
    }

    /// <summary>
    /// The state's line, or while a choice or an answer looks at the
    /// folder, a line that says so.
    /// </summary>
    private void AddTheState()
    {
        string? line = sync.IsLooking ? Looking : sync.Folder is not null || sync.State is not FolderState.Off ? sync.Line : null;
        if (line is null) return;
        var state = Words(line, "LibraryLocationState");
        state.Opacity = 0.7;
        body.Children.Add(state);
    }

    private void AddTheNotice()
    {
        if (notice is not null) body.Children.Add(Words(notice, "LibraryLocationNotice"));
    }

    // Doing

    private static TextBlock Words(string text, string id) => new TextBlock
    {
        Text = text,
        TextWrapping = TextWrapping.Wrap,
        Margin = new Thickness(0, 0, 0, 8),
    }.Id(id).Named(text);

    /// <summary>
    /// A path, which can be selected. It is shown whole, on as many lines
    /// as it takes: a path on Windows is long, and one cut short at the
    /// window's edge said nothing of the folder itself. (The Mac cuts it
    /// in the middle, which no text box here does.)
    /// </summary>
    private static TextBox PathLine(string text, string id) => new TextBox
    {
        Text = text,
        IsReadOnly = true,
        BorderThickness = new Thickness(0),
        Background = Brushes.Transparent,
        Padding = new Thickness(0),
        MinHeight = 0,
        TextWrapping = TextWrapping.Wrap,
        Margin = new Thickness(0, 0, 0, 8),
    }.Id(id).Named("Where the library is kept");

    private static Button MakeButton(string text, string id, Action click)
    {
        var button = new Button { Content = text, MinWidth = 88, Margin = new Thickness(0, 0, 8, 0) }.Id(id);
        button.Click += (_, _) => click();
        return button;
    }

    internal async void Answer(FolderAnswer answer)
    {
        notice = null;
        try
        {
            notice = await sync.Answer(answer) switch
            {
                FolderAnswered.Failed => CouldNotBeDone,
                FolderAnswered.Chose chose => Notice(chose.Choice),
                _ => null,
            };
        }
        catch (Exception error) when (error is not (OutOfMemoryException or StackOverflowException))
        {
            Log.Error("folder: an answer could not be carried out", error);
            notice = CouldNotBeDone;
        }
        Draw();
    }

    /// <summary>What the window says of a choice that was not carried out, or null.</summary>
    public static string? Notice(FolderChoice choice) => choice switch
    {
        FolderChoice.NeedsAnEmptyFolder => NeedsAnEmptyFolder,
        FolderChoice.CannotBeReached => CannotBeReached,
        _ => null,
    };

    internal async void ChooseFolder()
    {
        if (AskForFolder(this) is not { } folder) return;
        notice = null;
        try
        {
            // Null when another choice or answer was already running: it says what came of it.
            if (await sync.Choose(folder) is not { } choice) return;
            notice = Notice(choice);
        }
        catch (Exception error) when (error is not (OutOfMemoryException or StackOverflowException))
        {
            Log.Error("folder: a choice could not be carried out", error);
            notice = CannotBeReached;
        }
        Draw();
    }

    private static void ShowInExplorer(string folder)
    {
        try { Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{folder}\"") { UseShellExecute = false })?.Dispose(); }
        catch (Exception error) when (error is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            Log.Error("folder: File Explorer could not be opened", error);
        }
    }
}
