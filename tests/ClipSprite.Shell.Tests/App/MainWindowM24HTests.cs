using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using ClipSprite.App;
using ClipSprite.App.ViewModels;
using ClipSprite.Core.History;
using ClipSprite.App.Views;
using ClipSprite.Shell.Settings;
using ClipSprite.Sprites;
using ClipSprite.Storage;
using Xunit;

namespace ClipSprite.Shell.Tests.App;

/// <summary>
/// Task M2-4H, the settings window's new surface: H-6 (one preview dock above
/// the scrolling area), H-8 (the embedded history panel and its font size),
/// H-9 (the accent pencil) and H-10 (the auto-restart switch).
/// </summary>
public sealed class MainWindowM24HTests : IDisposable
{
    private readonly TempDirectory _directory = new("mainwindow-m24h");

    public void Dispose() => _directory.Dispose();

    [Fact]
    public void ThePreviewSitsOutsideTheScrollingArea_andBothPagesShareIt()
    {
        var state = StaUi.Run(() =>
        {
            var window = CreateWindow();
            var dock = (Border)window.FindName("PreviewDock");
            var scroll = (ScrollViewer)window.FindName("PageScroll");
            var halo = (FeedbackPreview)window.FindName("HaloPreview");
            var sprite = (FeedbackPreview)window.FindName("SpritePreview");

            window.ShowSection("halo");
            window.UpdateLayout();
            var haloPoint = halo.TranslatePoint(new Point(0, 0), window);
            var haloVisibility = (halo.Visibility, sprite.Visibility);

            window.ShowSection("sprite");
            window.UpdateLayout();
            var spritePoint = sprite.TranslatePoint(new Point(0, 0), window);
            var spriteVisibility = (halo.Visibility, sprite.Visibility);

            return (
                dockInsideScroll: IsDescendant(scroll, dock),
                width: halo.Width,
                height: halo.Height,
                haloPoint,
                spritePoint,
                haloVisibility,
                spriteVisibility);
        });

        // H-6: the settings scroll on their own; the preview never scrolls away.
        Assert.False(state.dockInsideScroll);

        Assert.Equal(360, state.width);
        Assert.Equal(200, state.height);

        // Both pages show the same dock cell, so switching does not move it.
        Assert.Equal(state.haloPoint, state.spritePoint);
        Assert.Equal((Visibility.Visible, Visibility.Collapsed), state.haloVisibility);
        Assert.Equal((Visibility.Collapsed, Visibility.Visible), state.spriteVisibility);
    }

    [Fact]
    public void ThePreviewCarriesNoAnnotationText()
    {
        var texts = StaUi.Run(() =>
        {
            var window = CreateWindow();
            var halo = (FeedbackPreview)window.FindName("HaloPreview");
            return Descendants(halo)
                .OfType<TextBlock>()
                .Select(block => block.Text)
                .Where(text => !string.IsNullOrWhiteSpace(text))
                .ToArray();
        });

        // H-6: a preview is a picture of the real overlay, not a caption.
        Assert.Empty(texts);
    }

    [Fact]
    public void TheHistoryPageHostsTheSamePanelThePopupDoes()
    {
        var state = StaUi.Run(() =>
        {
            using var fixture = CreateHistory();
            var window = CreateWindow(fixture.Model);
            window.ShowSection("history");
            window.UpdateLayout();

            var panel = (HistoryPanel)window.FindName("HistoryPanelEmbedded");
            return (
                visible: panel.Visibility,
                width: panel.Width,
                actualWidth: panel.ActualWidth,
                hostWidth: ((System.Windows.FrameworkElement)panel.Parent).ActualWidth,
                embedded: panel.Embedded,
                sharesTheViewModel: ReferenceEquals(panel.DataContext, fixture.Model),
                rows: fixture.Model.Items.Count);
        });

        Assert.Equal(Visibility.Visible, state.visible);

        // H-8: the panel stretches to its card instead of keeping the popup's
        // 420 px width. The settings window is 640 wide with a 158 px nav, so
        // the page's content column is 378 px: a 420 px panel overflowed it and
        // the 清空 / 复制 / 删除 column was clipped by the card's right edge.
        Assert.True(double.IsNaN(state.width));
        Assert.Equal(state.hostWidth, state.actualWidth, 1);
        Assert.True(state.embedded);
        Assert.True(state.sharesTheViewModel);
        Assert.True(state.rows > 0);
    }

    [Fact]
    public void TheDetailFontSizeHasSixSteps_andMovesOnlyTheDetailPane()
    {
        var state = StaUi.Run(() =>
        {
            using var fixture = CreateHistory();
            var window = CreateWindow(fixture.Model);
            var slider = (Slider)window.FindName("DetailFontSlider");
            var panel = (HistoryPanel)window.FindName("HistoryPanelEmbedded");
            var list = (ListBox)panel.FindName("ItemList");

            var steps = (slider.Minimum, slider.Maximum, slider.TickFrequency, slider.IsSnapToTickEnabled);
            var rowFontBefore = RowFontSize(list);

            slider.Value = 5;
            window.UpdateLayout();

            var largest = panel.DetailFontSize;
            slider.Value = 0;
            var smallest = panel.DetailFontSize;

            return (steps, largest, smallest, rowFontBefore, rowFontAfter: RowFontSize(list));
        });

        Assert.Equal((0.0, 5.0, 1.0, true), state.steps);
        Assert.Equal(SettingsDefaults.DetailFontSizes[^1], state.largest);
        Assert.Equal(SettingsDefaults.DetailFontSizes[0], state.smallest);

        // H-8: only the detail pane follows the setting; the rows keep their
        // own size so the list geometry - and the popup's - does not move.
        Assert.Equal(state.rowFontBefore, state.rowFontAfter);
    }

    [Fact]
    public void TheDetailFontSizeIsPersistedInTheDraft()
    {
        ClipSpriteSettings? saved = null;
        var state = StaUi.Run(() =>
        {
            var window = CreateWindow(save: settings => { saved = settings; return null; });
            var slider = (Slider)window.FindName("DetailFontSlider");
            slider.Value = 4;
            var dirty = window.HasUnsavedChanges;

            var save = (Button)window.FindName("SaveButton");
            save.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent, save));

            return (dirty, window.CurrentSettings.History.DetailFontSize);
        });

        Assert.True(state.dirty);
        Assert.Equal(SettingsDefaults.DetailFontSizes[4], state.Item2);
        Assert.Equal(SettingsDefaults.DetailFontSizes[4], saved?.History.DetailFontSize);
    }

    [Fact]
    public void TheAccentSlotsCarryPencils_andTheWheelCarriesNone()
    {
        var state = StaUi.Run(() =>
        {
            var window = CreateWindow();
            var panel = (StackPanel)window.FindName("AccentSwatchesPanel");
            var buttons = panel.Children.OfType<Button>().ToArray();
            var custom = buttons[^1];
            var customContent = custom.Content;

            // K-4: each of the six slots carries its own pencil; the wheel does
            // not carry anything but its own colour-wheel thumbnail.
            var slotPencils = buttons.Take(buttons.Length - 1)
                .Select(button => ((Grid)button.Content).Children.OfType<Button>().Single())
                .ToArray();
            var ids = slotPencils.Select(pencil =>
                System.Windows.Automation.AutomationProperties.GetAutomationId(pencil)).ToArray();
            var names = slotPencils.Select(pencil =>
                System.Windows.Automation.AutomationProperties.GetName(pencil)).ToArray();
            var helps = slotPencils.Select(pencil =>
                System.Windows.Automation.AutomationProperties.GetHelpText(pencil)).ToArray();

            var first = slotPencils[0];
            var before = first.Opacity;
            var slot = (Button)((Grid)first.Parent).Parent;
            slot.RaiseEvent(new System.Windows.Input.MouseEventArgs(
                System.Windows.Input.Mouse.PrimaryDevice,
                Environment.TickCount)
            {
                RoutedEvent = UIElement.MouseEnterEvent,
            });
            var hovered = first.Opacity;

            return (
                slotCount: buttons.Length - 1,
                ids,
                names,
                helps,
                wheelHasPencil: customContent is Grid grid && grid.Children.OfType<Button>().Any(),
                pencilWidth: first.Width,
                before,
                hovered);
        });

        Assert.Equal(6, state.slotCount);
        Assert.Equal(
            new[] { "accent-edit-0", "accent-edit-1", "accent-edit-2", "accent-edit-3", "accent-edit-4", "accent-edit-5" },
            state.ids);
        Assert.All(state.names, name => Assert.Matches(@"编辑主题色 第\d位", name!));
        Assert.All(state.helps, help => Assert.Equal("打开取色窗口，修改这一格的颜色", help));
        Assert.False(state.wheelHasPencil);
        Assert.Equal(20, state.pencilWidth);
        Assert.Equal(0, state.before);
        Assert.Equal(1, state.hovered);
    }

    [Fact]
    public void TheAccentAndTheHaloColourAreIndependent()
    {
        var state = StaUi.Run(() =>
        {
            var window = CreateWindow();
            var beforeHalo = window.CurrentSettings.Feedback.HaloColorArgb;
            var beforeAccent = window.CurrentSettings.App.AccentColor;

            var panel = (StackPanel)window.FindName("AccentSwatchesPanel");
            var buttons = panel.Children.OfType<Button>().ToArray();
            var secondSlotPencil = ((Grid)buttons[1].Content).Children.OfType<Button>().Single();

            window.ColorPickerOverride = (_, _) => 0xFF123456;
            secondSlotPencil.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent, secondSlotPencil));

            return (
                beforeHalo,
                beforeAccent,
                halo: window.CurrentSettings.Feedback.HaloColorArgb,
                accent: window.CurrentSettings.App.AccentColor,
                slots: window.CurrentSettings.App.AccentSlots,
                index: window.CurrentSettings.App.AccentSlotIndex);
        });

        // H-9 / K-4: the two colours are separate settings, and editing the
        // second slot moved only the accent.
        Assert.Equal(state.beforeHalo, state.halo);
        Assert.NotEqual(state.beforeAccent, state.accent);
        Assert.Equal("#123456", state.accent);
        Assert.Equal(1, state.index);
        Assert.Equal("#123456", state.slots.Split('|')[1]);
    }

    [Fact]
    public void TheAutoRestartSwitchStartsOn_andIsWrittenIntoTheDraft()
    {
        var state = StaUi.Run(() =>
        {
            var window = CreateWindow();
            var box = (ToggleButton)window.FindName("AutoRestartBox");
            var initial = (box.IsChecked, window.CurrentSettings.Supervisor.AutoRestart);

            box.IsChecked = false;
            var afterOff = window.CurrentSettings.Supervisor.AutoRestart;

            box.IsChecked = true;
            var afterOn = window.CurrentSettings.Supervisor.AutoRestart;

            return (initial, afterOff, afterOn);
        });

        Assert.Equal(((bool?)true, true), state.initial);
        Assert.False(state.afterOff);
        Assert.True(state.afterOn);
    }

    [Fact]
    public void TurningAutoRestartOff_isAnUnsavedChange()
    {
        var state = StaUi.Run(() =>
        {
            var window = CreateWindow();
            var before = window.HasUnsavedChanges;
            ((ToggleButton)window.FindName("AutoRestartBox")).IsChecked = false;
            return (before, after: window.HasUnsavedChanges);
        });

        Assert.False(state.before);
        Assert.True(state.after);
    }

    private static bool IsDescendant(DependencyObject? ancestor, DependencyObject? node)
    {
        for (var current = node; current is not null; current = ParentOf(current))
        {
            if (ReferenceEquals(current, ancestor))
            {
                return true;
            }
        }

        return false;
    }

    private static DependencyObject? ParentOf(DependencyObject node)
    {
        if (node is FrameworkElement element && element.Parent is not null)
        {
            return element.Parent;
        }

        return VisualTreeHelper.GetParent(node) ?? LogicalTreeHelper.GetParent(node);
    }

    private static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(root); index++)
        {
            var child = VisualTreeHelper.GetChild(root, index);
            yield return child;
            foreach (var deeper in Descendants(child))
            {
                yield return deeper;
            }
        }
    }

    private static double RowFontSize(ListBox list)
    {
        var container = list.ItemContainerGenerator.ContainerFromIndex(0) as ListBoxItem;
        if (container is null)
        {
            return -1;
        }

        var text = Descendants(container).OfType<TextBlock>().FirstOrDefault();
        return text?.FontSize ?? -1;
    }

    private HistoryFixture CreateHistory()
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
            _ => Task.FromResult(true),
            new HistorySettings(10, 2, 80),
            _ => { });
        model.Refresh();

        return new HistoryFixture(store, model);
    }

    private sealed record HistoryFixture(HistoryStore Store, HistoryPopupViewModel Model) : IDisposable
    {
        public void Dispose() => Store.Dispose();
    }

    private MainWindow CreateWindow(
        HistoryPopupViewModel? historyPanel = null,
        Func<ClipSpriteSettings, string?>? save = null)
    {
        var window = new MainWindow();
        window.Bind(
            SettingsDefaults.Current,
            _directory.Path,
            save ?? (_ => null),
            () => { },
            _ => throw new InvalidOperationException("No sprite import in this test."),
            (_, _) => new SpriteDeleteResult(false, "not-found", false),
            historyPanel: historyPanel);
        return window;
    }
}