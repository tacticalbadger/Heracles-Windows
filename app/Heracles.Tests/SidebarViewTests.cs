using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Heracles.Model;
using Heracles.Sidebar;
using Heracles.Tests.Editor;
using Heracles.Workspaces;

namespace Heracles.Tests;

/// <summary>
/// The sidebar's rows under the mouse, with the real view in no window.
/// What Windows tells a row of the mouse is made here and raised on it.
/// </summary>
public sealed class SidebarViewTests
{
    private static MouseButtonEventArgs Button(RoutedEvent what) =>
        new(Mouse.PrimaryDevice, 0, MouseButton.Left) { RoutedEvent = what };

    private static void With(Action<AppModel, Workspace, SidebarView> test) => Sta.Run(() =>
    {
        using var library = new TestLibrary();
        using var model = new AppModel(library.Store, action => action());
        var workspace = new Workspace(model);
        var sidebar = new SidebarView(model, workspace);
        Views.Layout(sidebar, 280, 600);
        test(model, workspace, sidebar);
    });

    private static Note Page(AppModel model, string title) =>
        model.CreateNote(NoteKind.Page, model.Library.Notebooks[0].Note.Id, title) ?? throw new InvalidOperationException("no page");

    [Fact]
    public void ARowIsOpenedWhenTheButtonComesUpOnItAndNotWhenItGoesDown() => With((model, workspace, sidebar) =>
    {
        var board = model.CreateNote(NoteKind.Whiteboard, model.Library.Notebooks[0].Note.Id, "Board")!;
        var page = Page(model, "Budget");
        workspace.Open(board.Id);
        sidebar.Refresh();
        Views.Layout(sidebar, 280, 600);
        var row = sidebar.RowFor("note:" + page.Id);
        Assert.NotNull(row);

        // A press may be the start of a drag: the note is not opened by
        // it, so the board it may be dragged to is still in the pane.
        var down = Button(UIElement.PreviewMouseLeftButtonDownEvent);
        row.RaiseEvent(down);
        Assert.True(down.Handled);
        Assert.Equal(board.Id, workspace.Tree.ActiveNoteId);
        Assert.False(row.IsSelected);

        // Let go on the row, it was a click: the note opens.
        row.RaiseEvent(Button(UIElement.PreviewMouseLeftButtonUpEvent));
        Assert.Equal(page.Id, workspace.Tree.ActiveNoteId);
    });

    [Fact]
    public void AButtonLetGoWithNoPressBeforeItOpensNothing() => With((model, workspace, sidebar) =>
    {
        var first = Page(model, "First");
        var second = Page(model, "Second");
        workspace.Open(first.Id);
        sidebar.Refresh();
        Views.Layout(sidebar, 280, 600);
        // The end of a drag that began somewhere else, say.
        sidebar.RowFor("note:" + second.Id)!.RaiseEvent(Button(UIElement.PreviewMouseLeftButtonUpEvent));
        Assert.Equal(first.Id, workspace.Tree.ActiveNoteId);
    });

    [Fact]
    public void ChoosingARowOpensItsNoteAndChoosingItAgainChangesNothing() => With((model, workspace, sidebar) =>
    {
        var first = Page(model, "First");
        var second = Page(model, "Second");
        workspace.Open(first.Id);
        sidebar.Refresh();
        Views.Layout(sidebar, 280, 600);
        sidebar.Choose(sidebar.RowFor("note:" + second.Id)!);
        Assert.Equal(second.Id, workspace.Tree.ActiveNoteId);
        var tree = workspace.Tree;
        // The rows are made again when the open note changes.
        sidebar.Choose(sidebar.RowFor("note:" + second.Id)!);
        Assert.Same(tree, workspace.Tree);
    });
}
