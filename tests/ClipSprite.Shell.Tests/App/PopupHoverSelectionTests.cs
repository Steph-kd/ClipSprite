using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using ClipSprite.App.ViewModels;
using ClipSprite.App.Views;
using ClipSprite.Core.History;
using ClipSprite.Shell.Settings;
using ClipSprite.Storage;
using Xunit;

namespace ClipSprite.Shell.Tests.App;

/// <summary>
/// D2: the detail pane must be reachable with the mouse alone. Hovering a row
/// moves the selection, leaving the list drops it, and neither ever copies -
/// copying stays on the click.
/// </summary>
public sealed class PopupHoverSelectionTests : IDisposable
{
    private readonly TempDirectory _directory = new("popup-hover");
    private int _copies;

    [Fact]
    public void HoveringARow_selectsIt_andShowsItsDetail()
    {
        var result = StaUi.Run(() =>
        {
            using var fixture = CreateFixture();
            Raise(fixture.Row(1), UIElement.MouseEnterEvent);

            return (
                selected: fixture.Model.SelectedIndex,
                textPanel: State(fixture.Window, "DetailTextPanel"),
                detail: fixture.Model.Detail.Text);
        });

        Assert.Equal(1, result.selected);
        Assert.Equal(Visibility.Visible, result.textPanel);
        Assert.Contains("row 1", result.detail, StringComparison.Ordinal);
    }

    [Fact]
    public void LeavingTheList_dropsTheSelection_andTheDetailGoesBackToEmpty()
    {
        var result = StaUi.Run(() =>
        {
            using var fixture = CreateFixture();
            Raise(fixture.Row(2), UIElement.MouseEnterEvent);
            var whileHovering = fixture.Model.SelectedIndex;
            Raise(fixture.List(), UIElement.MouseLeaveEvent);

            return (
                whileHovering,
                after: fixture.Model.SelectedIndex,
                empty: State(fixture.Window, "DetailEmpty"),
                text: State(fixture.Window, "DetailTextPanel"));
        });

        Assert.Equal(2, result.whileHovering);
        Assert.Equal(-1, result.after);
        Assert.Equal(Visibility.Visible, result.empty);
        Assert.Equal(Visibility.Collapsed, result.text);
    }

    [Fact]
    public void Hovering_neverCopies()
    {
        var copies = StaUi.Run(() =>
        {
            using var fixture = CreateFixture();
            foreach (var index in new[] { 0, 1, 2, 1 })
            {
                Raise(fixture.Row(index), UIElement.MouseEnterEvent);
            }

            Raise(fixture.List(), UIElement.MouseLeaveEvent);
            return fixture.Copies;
        });

        Assert.Equal(0, copies);
    }

    [Fact]
    public void ClickingARow_stillCopies_andClosesThePopup()
    {
        var result = StaUi.Run(() =>
        {
            using var fixture = CreateFixture();
            RaiseClick(fixture.Row(1));

            return (fixture.Copies, fixture.Window.IsVisible);
        });

        // The mirror of Hovering_neverCopies: without the click wiring this
        // assertion could pass vacuously.
        Assert.Equal(1, result.Copies);
        Assert.False(result.IsVisible);
    }

    [Fact]
    public void HoverSelection_showsTheSameDetail_asKeyboardSelection()
    {
        var result = StaUi.Run(() =>
        {
            using var fixture = CreateFixture();

            fixture.Model.SelectedIndex = 0;
            fixture.Model.MoveSelection(2);
            var keyboard = fixture.Model.Detail.Text;

            fixture.Model.SelectedIndex = -1;
            Raise(fixture.Row(2), UIElement.MouseEnterEvent);
            var hover = fixture.Model.Detail.Text;

            return (keyboard, hover);
        });

        Assert.False(string.IsNullOrWhiteSpace(result.keyboard));
        Assert.Equal(result.keyboard, result.hover);
    }

    public void Dispose() => _directory.Dispose();

    private static void Raise(FrameworkElement element, RoutedEvent routedEvent)
        => element.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice, Environment.TickCount)
        {
            RoutedEvent = routedEvent,
        });

    private static void RaiseClick(FrameworkElement element)
        => element.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left)
        {
            RoutedEvent = UIElement.MouseLeftButtonUpEvent,
        });

    // The list and the detail pane now live in the shared HistoryPanel, so the
    // lookup goes through the window's panel rather than the window itself.
    private static Visibility State(HistoryPopupWindow window, string name)
        => ((FrameworkElement)window.Panel.FindName(name)).Visibility;

    private static FrameworkElement? FindDescendant(DependencyObject root, string name)
    {
        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(root); index++)
        {
            var child = VisualTreeHelper.GetChild(root, index);
            if (child is FrameworkElement element && element.Name == name)
            {
                return element;
            }

            var found = FindDescendant(child, name);
            if (found is not null)
            {
                return found;
            }
        }

        return null;
    }

    private Fixture CreateFixture()
    {
        var store = new HistoryStore(Path.Combine(_directory.Path, "history.db"), new StorageOptions());
        for (var index = 0; index < 3; index++)
        {
            store.Upsert(new ClipItem(
                0,
                ClipItemKind.Text,
                "hash-" + index,
                "row " + index,
                5,
                null,
                DateTimeOffset.UtcNow.AddMinutes(-index),
                "row " + index));
        }

        var model = new HistoryPopupViewModel(
            store,
            _ =>
            {
                _copies++;
                return Task.FromResult(true);
            },
            new HistorySettings(10, 2, 80),
            _ => { });

        var window = new HistoryPopupWindow(model)
        {
            ShowActivated = false,
            Left = -4000,
            Top = -4000,
        };

        window.Show();
        model.Refresh();
        window.UpdateLayout();

        return new Fixture(window, model, store, () => _copies);
    }

    private sealed class Fixture(
        HistoryPopupWindow window,
        HistoryPopupViewModel model,
        HistoryStore store,
        Func<int> copies) : IDisposable
    {
        public HistoryPopupWindow Window { get; } = window;

        public HistoryPopupViewModel Model { get; } = model;

        public int Copies => copies();

        public FrameworkElement List() => (FrameworkElement)Window.Panel.FindName("ItemList");

        public FrameworkElement Row(int index)
        {
            var list = (ListBox)Window.Panel.FindName("ItemList");
            var container = list.ItemContainerGenerator.ContainerFromIndex(index) as ListBoxItem;
            Assert.NotNull(container);
            var row = FindDescendant(container!, "RowRoot");
            Assert.NotNull(row);
            return row!;
        }

        public void Dispose()
        {
            Window.Hide();
            Window.Close();
            store.Dispose();
        }
    }
}

