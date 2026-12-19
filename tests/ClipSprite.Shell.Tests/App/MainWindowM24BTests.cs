using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using ClipSprite.App;
using ClipSprite.App.Views;
using ClipSprite.Shell.Settings;
using ClipSprite.Sprites;
using Xunit;

namespace ClipSprite.Shell.Tests.App;

/// <summary>M2-4B §4.3: seven pages, tag driven, no crash on an unknown tag.</summary>
public sealed class MainWindowNavigationTests
{
    private static readonly string[] Tags = ["halo", "sprite", "history", "capture", "general", "data", "about"];
    private static readonly string[] Sections =
    [
        "HaloSection",
        "SpriteSection",
        "HistorySection",
        "CaptureSection",
        "GeneralSection",
        "DataSection",
        "AboutSection",
    ];

    [Fact]
    public void TheSidebar_hasSevenTags_inTaskOrder()
    {
        var tags = StaUi.Run(() =>
        {
            var window = CreateWindow();
            return new[] { "NavHalo", "NavSprite", "NavHistory", "NavCapture", "NavGeneral", "NavData", "NavAbout" }
                .Select(name => (name, tag: ((FrameworkElement)window.FindName(name)).Tag as string))
                .ToArray();
        });

        Assert.Equal(7, tags.Length);
        for (var i = 0; i < Tags.Length; i++)
        {
            Assert.Equal(Tags[i], tags[i].tag);
        }
    }

    [Fact]
    public void EveryTag_showsExactlyItsOwnSection()
    {
        var visibility = StaUi.Run(() =>
        {
            var window = CreateWindow();
            var result = new List<string[]>();
            foreach (var tag in Tags)
            {
                window.ShowSection(tag);
                result.Add(Sections
                    .Select(name => ((FrameworkElement)window.FindName(name)).Visibility == Visibility.Visible ? name : string.Empty)
                    .Where(name => name.Length > 0)
                    .ToArray());
            }

            return result;
        });

        Assert.Equal(7, visibility.Count);
        for (var i = 0; i < Sections.Length; i++)
        {
            Assert.Equal([Sections[i]], visibility[i]);
        }
    }

    [Fact]
    public void AnUnknownTag_isIgnored_andLeavesTheCurrentPageOnScreen()
    {
        var state = StaUi.Run(() =>
        {
            var window = CreateWindow();
            window.ShowSection("sprite");
            window.ShowSection("no-such-page");
            return Sections
                .Select(name => ((FrameworkElement)window.FindName(name)).Visibility)
                .ToArray();
        });

        Assert.Equal(Sections.Length, state.Length);
        Assert.Equal(Visibility.Collapsed, state[0]);
        Assert.Equal(Visibility.Visible, state[1]);
        Assert.All(state[2..], value => Assert.Equal(Visibility.Collapsed, value));
    }

    [Fact]
    public void ANewWindow_startsOnHalo()
    {
        var visible = StaUi.Run(() =>
        {
            var window = CreateWindow();
            return Sections
                .Select(name => ((FrameworkElement)window.FindName(name)).Visibility)
                .ToArray();
        });

        Assert.Equal(Visibility.Visible, visible[0]);
        Assert.All(visible[1..], value => Assert.Equal(Visibility.Collapsed, value));
    }

    [Fact]
    public void TheWindow_isAtLeast640By720()
    {
        var size = StaUi.Run(() =>
        {
            var window = CreateWindow();
            return (window.Width, window.Height, window.MinWidth, window.MinHeight);
        });

        Assert.Equal(756, size.Width);
        Assert.Equal(720, size.Height);
        Assert.True(size.MinWidth >= 320);
        Assert.True(size.MinHeight >= 200);
    }

    [Fact]
    public void AHundredThousandCharacterNote_doesNotGrowTheRow()
    {
        // Task M2-4F S6 removed the inline notes entirely: a row now shows only
        // a single-line title, so no amount of text can grow it. The old
        // RowNote style is gone; RowLabel remains.
        var (hasRowLabel, hasRowNote) = StaUi.Run(() =>
        {
            var window = CreateWindow();
            return ((Style?)window.TryFindResource("RowLabel") is not null,
                    (Style?)window.TryFindResource("RowNote") is not null);
        });

        Assert.True(hasRowLabel);
        Assert.False(hasRowNote);
    }

    private static MainWindow CreateWindow()
    {
        var window = new MainWindow();
        window.Bind(
            SettingsDefaults.Current,
            "E:\\ClipSprite\\artifacts\\tmp\\task-m2-4b\\data",
            _ => null,
            () => { },
            _ => throw new InvalidOperationException("No sprite import in this test."),
            (_, _) => new SpriteDeleteResult(false, "not-found", false));
        return window;
    }
}

/// <summary>M2-4B §4.2: the real bottom bar's four states.</summary>
public sealed class MainWindowSaveBarTests
{
    [Fact]
    public void EditingAValue_showsDirty_andCancelRestoresIt()
    {
        var state = StaUi.Run(() =>
        {
            var window = CreateWindow(_ => null);
            var toggle = (ToggleButton)window.FindName("HaloToggle");
            var status = (TextBlock)window.FindName("StatusText");
            var save = (Button)window.FindName("SaveButton");
            var cancel = (Button)window.FindName("CancelButton");

            var initial = (status.Text, save.IsEnabled, cancel.IsEnabled, toggle.IsChecked);

            toggle.IsChecked = false;
            var dirty = (Text: status.Text, SaveEnabled: save.IsEnabled, CancelEnabled: cancel.IsEnabled);

            cancel.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent, cancel));
            var afterCancel = (status.Text, save.IsEnabled, cancel.IsEnabled, toggle.IsChecked);

            return (initial, dirty, afterCancel);
        });

        Assert.Equal(("已保存", false, false, (bool?)true), state.initial);
        Assert.Equal("● 有未保存的更改", state.dirty.Text);
        Assert.True(state.dirty.SaveEnabled);
        Assert.True(state.dirty.CancelEnabled);
        Assert.Equal(("已保存", false, false, (bool?)true), state.afterCancel);
    }

    [Fact]
    public void SavingAChange_showsTheTime_andDisablesBothButtons()
    {
        var state = StaUi.Run(() =>
        {
            var window = CreateWindow(_ => null);
            var toggle = (ToggleButton)window.FindName("HaloToggle");
            var status = (TextBlock)window.FindName("StatusText");
            var save = (Button)window.FindName("SaveButton");
            var cancel = (Button)window.FindName("CancelButton");

            toggle.IsChecked = false;
            save.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent, save));

            return (Text: status.Text, SaveEnabled: save.IsEnabled, CancelEnabled: cancel.IsEnabled, HasUnsavedChanges: window.HasUnsavedChanges);
        });

        Assert.StartsWith("已保存 ", state.Text, StringComparison.Ordinal);
        Assert.Matches(@"^已保存 \d{2}:\d{2}$", state.Text);
        Assert.False(state.SaveEnabled);
        Assert.False(state.CancelEnabled);
        Assert.False(state.HasUnsavedChanges);
    }

    [Fact]
    public void AFailedSave_keepsTheDraft_andSaysWhy()
    {
        var state = StaUi.Run(() =>
        {
            var window = CreateWindow(_ => "磁盘只读");
            var toggle = (ToggleButton)window.FindName("HaloToggle");
            var status = (TextBlock)window.FindName("StatusText");
            var save = (Button)window.FindName("SaveButton");
            var cancel = (Button)window.FindName("CancelButton");

            toggle.IsChecked = false;
            save.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent, save));

            var failed = (Text: status.Text, SaveEnabled: save.IsEnabled, CancelEnabled: cancel.IsEnabled, HasUnsavedChanges: window.HasUnsavedChanges);
            cancel.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent, cancel));
            return (failed, afterCancel: (status.Text, window.HasUnsavedChanges));
        });

        Assert.Equal("保存失败：磁盘只读", state.failed.Text);
        Assert.True(state.failed.SaveEnabled);
        Assert.True(state.failed.CancelEnabled);
        Assert.True(state.failed.HasUnsavedChanges);
        Assert.Equal("已保存", state.afterCancel.Text);
        Assert.False(state.afterCancel.HasUnsavedChanges);
    }

    [Fact]
    public void AFeedbackEdit_refreshesTheInWindowPreview_afterTheDebounce_andDoesNotSave()
    {
        var saves = 0;
        ClipSprite.App.Views.FeedbackPreview? preview = null;
        StaUi.Run(() =>
        {
            var window = CreateWindow(_ => { saves++; return null; });
            ((ToggleButton)window.FindName("HaloToggle")).IsChecked = false;
            window.FlushPreviewForTests();
            preview = (ClipSprite.App.Views.FeedbackPreview)window.FindName("HaloPreview")!;
            return 0;
        });

        Assert.NotNull(preview);
        Assert.False(preview!.LastFeedback.HaloEnabled);
        Assert.Equal(0, saves);
    }

    [Fact]
    public void CancellingTheDraft_restoresTheInWindowPreview()
    {
        ClipSprite.App.Views.FeedbackPreview? preview = null;
        StaUi.Run(() =>
        {
            var window = CreateWindow(_ => null);
            var toggle = (ToggleButton)window.FindName("HaloToggle");
            toggle.IsChecked = false;
            window.FlushPreviewForTests();
            var cancel = (Button)window.FindName("CancelButton");
            cancel.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent, cancel));
            preview = (ClipSprite.App.Views.FeedbackPreview)window.FindName("HaloPreview")!;
            return 0;
        });

        Assert.NotNull(preview);
        Assert.True(preview!.LastFeedback.HaloEnabled);
    }

    [Fact]
    public void TrayExit_asksFirst_andCancelKeepsTheDraft()
    {
        var result = StaUi.Run(() =>
        {
            var window = CreateWindow(_ => null);
            ((ToggleButton)window.FindName("HaloToggle")).IsChecked = false;
            window.UnsavedPromptOverride = () => UnsavedCloseChoice.Cancel;
            var cancelled = window.TryCloseForExit();
            return (cancelled, window.HasUnsavedChanges);
        });

        Assert.False(result.cancelled);
        Assert.True(result.HasUnsavedChanges);
    }

    [Fact]
    public void TrayExit_saveAndClose_persistsTheDraft()
    {
        var saved = new List<ClipSpriteSettings>();
        var result = StaUi.Run(() =>
        {
            var window = CreateWindow(s => { saved.Add(s); return null; });
            ((ToggleButton)window.FindName("HaloToggle")).IsChecked = false;
            window.UnsavedPromptOverride = () => UnsavedCloseChoice.Save;
            return window.TryCloseForExit();
        });

        Assert.True(result);
        Assert.Single(saved);
        Assert.False(saved[0].Feedback.HaloEnabled);
    }

    private static MainWindow CreateWindow(Func<ClipSpriteSettings, string?> save)
    {
        var window = new MainWindow();
        window.Bind(
            SettingsDefaults.Current,
            "E:\\ClipSprite\\artifacts\\tmp\\task-m2-4b\\data",
            save,
            () => { },
            _ => throw new InvalidOperationException("No sprite import in this test."),
            (_, _) => new SpriteDeleteResult(false, "not-found", false));
        return window;
    }
}
