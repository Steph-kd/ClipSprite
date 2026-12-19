using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using ClipSprite.App.ViewModels;
using ClipSprite.App.Views;
using ClipSprite.Core.History;
using ClipSprite.Shell.Settings;
using ClipSprite.Storage;
using Xunit;

namespace ClipSprite.Shell.Tests.App;

/// <summary>
/// Task M2-4J F-1: pinning the history popup means "I am still picking rows",
/// so a copy must not close it. The unpinned popup still closes on the first
/// copy, and a pinned one still closes when the user closes it.
/// </summary>
public sealed class PopupPinCloseTests : IDisposable
{
    private readonly TempDirectory _directory = new("popup-pin-close");

    public void Dispose() => _directory.Dispose();

    [Fact]
    public void PinnedPopup_staysOpen_afterCopy()
    {
        var result = StaUi.Run(() =>
        {
            using var fixture = CreateFixture();
            ClickPin(fixture.Window);

            for (var index = 0; index < 3; index++)
            {
                fixture.Model.CopyAsync(fixture.Model.Items[index]).GetAwaiter().GetResult();
            }

            return (copies: fixture.Copies(), visible: fixture.Window.IsVisible);
        });

        Assert.Equal(3, result.copies);
        Assert.True(result.visible, "the pinned popup closed on a copy");
    }

    [Fact]
    public void UnpinnedPopup_hides_afterCopy()
    {
        var result = StaUi.Run(() =>
        {
            using var fixture = CreateFixture();

            fixture.Model.CopyAsync(fixture.Model.Items[0]).GetAwaiter().GetResult();

            return (copies: fixture.Copies(), visible: fixture.Window.IsVisible);
        });

        Assert.Equal(1, result.copies);
        Assert.False(result.visible, "an unpinned popup must close so the user can paste");
    }

    [Fact]
    public void PinnedPopup_stillHides_onUserClose()
    {
        var result = StaUi.Run(() =>
        {
            using var fixture = CreateFixture();
            ClickPin(fixture.Window);
            fixture.Model.CopyAsync(fixture.Model.Items[0]).GetAwaiter().GetResult();

            var afterCopy = fixture.Window.IsVisible;
            ClickClose(fixture.Window);

            return (afterCopy, afterClose: fixture.Window.IsVisible);
        });

        Assert.True(result.afterCopy, "the pinned popup should still be open after the copy");
        Assert.False(result.afterClose, "the close button must close a pinned popup");
    }

    private static void ClickPin(HistoryPopupWindow window)
    {
        var toggle = Assert.IsType<ToggleButton>(window.Panel.HeaderMiddle);
        toggle.IsChecked = true;
        toggle.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent, toggle));
    }

    private static void ClickClose(HistoryPopupWindow window)
    {
        var button = Assert.IsType<Button>(window.Panel.HeaderEnd);
        button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent, button));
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

        var copies = 0;
        var model = new HistoryPopupViewModel(
            store,
            _ =>
            {
                copies++;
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

        return new Fixture(window, model, store, () => copies);
    }

    private sealed class Fixture(
        HistoryPopupWindow window,
        HistoryPopupViewModel model,
        HistoryStore store,
        Func<int> copies) : IDisposable
    {
        public HistoryPopupWindow Window { get; } = window;

        public HistoryPopupViewModel Model { get; } = model;

        public int Copies() => copies();

        public void Dispose()
        {
            Window.Hide();
            Window.Close();
            store.Dispose();
        }
    }
}
