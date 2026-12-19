using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using ClipSprite.App;
using ClipSprite.App.Feedback;
using ClipSprite.App.ViewModels;
using ClipSprite.App.Views;
using ClipSprite.Capture;
using ClipSprite.Core.History;
using ClipSprite.Platform.Windows.Overlay;
using ClipSprite.Shell.Feedback;
using ClipSprite.Shell.Settings;
using ClipSprite.Shell.Tests.App;
using ClipSprite.Storage;
using Xunit;

namespace ClipSprite.Shell.Tests.Feedback;

/// <summary>
/// Task M2-4I J-3: a copy the user makes from our own history surface presents
/// feedback on the clicked row's anchor, bypassing the capture-side intent
/// gate without touching the self-write guard, and the feedback appears before
/// the surface closes.
/// </summary>
public sealed class PopupCopyFeedbackTests : IDisposable
{
    private readonly TempDirectory _directory = new("popup-copy-feedback");

    public void Dispose() => _directory.Dispose();

    /// <summary>A surface that records what the host asked of it - never a real HWND.</summary>
    private sealed class RecordingSurface : IFeedbackSurface
    {
        public bool IsVisible { get; private set; }
        public List<(FeedbackPlan Plan, long DurationMs)> Shows { get; } = [];
        public int HideCount { get; private set; }

        public void Show(int generation, FeedbackPlan plan, long totalDurationMs)
        {
            IsVisible = true;
            Shows.Add((plan, totalDurationMs));
        }

        public void CrossFade(int generation, FeedbackPlan plan, long totalDurationMs, long fadeMs) =>
            Show(generation, plan, totalDurationMs);

        public void Hide()
        {
            IsVisible = false;
            HideCount++;
        }

        public void WarmUp()
        {
        }

        public void Dispose() => IsVisible = false;
    }

    private HistoryFixture CreateHistory(int rows = 2)
    {
        var store = new HistoryStore(Path.Combine(_directory.Path, "history.db"), new StorageOptions());
        for (var index = 0; index < rows; index++)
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

        return new HistoryFixture(store, rows);
    }

    private sealed record HistoryFixture(HistoryStore Store, int Rows) : IDisposable
    {
        public void Dispose() => Store.Dispose();
    }

    private static Window HostPanel(HistoryPanel panel)
    {
        // Off screen and non-activating: the panel needs a real HWND for
        // PointToScreen, but nothing may flash over the user's desktop.
        var host = new Window
        {
            Content = panel,
            WindowStartupLocation = WindowStartupLocation.Manual,
            Left = -3000,
            Top = -3000,
            ShowActivated = false,
            ShowInTaskbar = false,
            Width = 420,
            Height = 600,
        };
        host.Show();
        host.UpdateLayout();
        return host;
    }

    private static HistoryPanel CreatePanel(HistoryPopupViewModel model)
    {
        var panel = new HistoryPanel { Embedded = false, Width = 420, Height = 600 };
        panel.DataContext = model;
        return panel;
    }

    private static (HistoryPanel Panel, ListBox List, FrameworkElement Row, Window Host) LayoutPanel(
        HistoryPopupViewModel model)
    {
        var panel = CreatePanel(model);
        var host = HostPanel(panel);
        host.UpdateLayout();
        var list = (ListBox)panel.FindName("ItemList");
        var row = (ListBoxItem)list.ItemContainerGenerator.ContainerFromIndex(0);
        row.UpdateLayout();

        // The row click handler sits on the template's row Border; the
        // ListBoxItem itself would swallow a raised mouse-up as a selection.
        var rowBorder = FindDescendant<Border>(row)
            ?? throw new InvalidOperationException("row border not found");
        return (panel, list, rowBorder, host);
    }

    private static T? FindDescendant<T>(DependencyObject root)
        where T : DependencyObject
    {
        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(root); index++)
        {
            var child = VisualTreeHelper.GetChild(root, index);
            if (child is T found)
            {
                return found;
            }

            if (FindDescendant<T>(child) is { } deeper)
            {
                return deeper;
            }
        }

        return null;
    }

    private static MouseButtonEventArgs MouseUp() => new(
        Mouse.PrimaryDevice,
        Environment.TickCount,
        MouseButton.Left)
    {
        RoutedEvent = UIElement.MouseLeftButtonUpEvent,
    };

    /// <summary>
    /// Lets the copy's async continuation (and everything it raises) run: the
    /// await resumes on the dispatcher, not inside the raised event.
    /// </summary>
    private static void PumpFor(TimeSpan time)
    {
        // Sleep + invoke loop: each Invoke at Background priority drains every
        // due timer tick and posted continuation before it returns.
        var deadline = DateTime.UtcNow + time;
        while (DateTime.UtcNow < deadline)
        {
            Thread.Sleep(20);
            Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.Background);
        }
    }

    private static ClipSpriteSettings Settings(bool halo = true, bool sprite = true) => SettingsDefaults.Current with
    {
        Feedback = SettingsDefaults.Current.Feedback with
        {
            HaloEnabled = halo,
            SpriteEnabled = sprite,
            TotalDurationMs = 1200,
        },
    };

    [Fact]
    public void Popup_copy_presents_feedback_with_the_row_anchor()
    {
        var surface = new RecordingSurface();
        var log = new List<string>();
        var host = new FeedbackHost(
            () => Settings(),
            () => false,
            _directory.Path,
            log.Add,
            surface);

        var state = StaUi.Run(() =>
        {
            using var fixture = CreateHistory();
            var model = new HistoryPopupViewModel(
                fixture.Store,
                _ => Task.FromResult(true),
                new HistorySettings(10, 2, 80),
                _ => { });
            model.Refresh();

            var (panel, list, row, hostWindow) = LayoutPanel(model);

            // The anchor is the row's screen rectangle, read before anything closes.
            var origin = row.PointToScreen(new Point(0, 0));
            var dpi = VisualTreeHelper.GetDpi(row);
            var expected = new PhysicalRect(
                (int)Math.Round(origin.X),
                (int)Math.Round(origin.Y),
                (int)Math.Round(row.ActualWidth * dpi.DpiScaleX),
                (int)Math.Round(row.ActualHeight * dpi.DpiScaleY));

            HistoryCopyRequest? received = null;
            model.CopySucceeded += request =>
            {
                received = request;
                host.PresentUserCopy(request.Anchor, request.Source);
            };

            row.RaiseEvent(MouseUp());
            PumpFor(TimeSpan.FromMilliseconds(300));

            hostWindow.Close();
            return (expected, request: (HistoryCopyRequest?)received, surface.Shows.Count);
        });

        Assert.Single(surface.Shows);
        Assert.True(state.request.HasValue);
        Assert.Equal(HistoryCopySource.PopupRow, state.request!.Value.Source);
        Assert.Equal(state.expected, state.request.Value.Anchor);
        Assert.True(surface.Shows[0].Plan.ShowWindow);
        Assert.Contains(log, line => line.StartsWith("feedback: show source=popup-copy anchor=(", StringComparison.Ordinal));
    }

    [Fact]
    public void Popup_copy_feedback_bypasses_the_intent_gate()
    {
        var surface = new RecordingSurface();
        var log = new List<string>();
        var host = new FeedbackHost(
            () => Settings(),
            () => false,
            _directory.Path,
            log.Add,
            surface);

        // The capture path correctly silences the copy's own clipboard write:
        // the self-write is what keeps the history at one row.
        var selfWrite = host.Handle(new CaptureEvent(
            CaptureDisposition.SkippedSelfWrite,
            0,
            "hash",
            "self-owner",
            1,
            FeedbackEligible: false,
            HasCopyIntent: true));
        Assert.Equal(FeedbackPlan.Silent, selfWrite);
        Assert.Empty(surface.Shows);

        var plan = StaUi.Run(() => host.PresentUserCopy(
            new PhysicalRect(100, 200, 300, 24),
            HistoryCopySource.PopupRow));

        // The user's click still earns its celebration: the gate never runs.
        Assert.True(plan.ShowWindow);
        Assert.Single(surface.Shows);
        Assert.Contains(log, line => line.StartsWith("feedback: show source=popup-copy", StringComparison.Ordinal));
        Assert.DoesNotContain(log, line => line.Contains("suppressed echo"));
    }

    [Fact]
    public void Popup_copy_feedback_is_silent_when_paused()
    {
        var surface = new RecordingSurface();
        var log = new List<string>();
        var host = new FeedbackHost(
            () => Settings(),
            () => true,
            _directory.Path,
            log.Add,
            surface);

        var plan = StaUi.Run(() => host.PresentUserCopy(
            new PhysicalRect(100, 200, 300, 24),
            HistoryCopySource.PopupRow));

        Assert.Equal(FeedbackPlan.Silent, plan);
        Assert.Empty(surface.Shows);
        Assert.Contains(log, line => line.Contains("feedback: silent reason=paused source=popup-copy"));
    }

    [Fact]
    public void Popup_copy_does_not_insert_a_second_history_row()
    {
        var state = StaUi.Run(() =>
        {
            using var fixture = CreateHistory(rows: 1);
            var model = new HistoryPopupViewModel(
                fixture.Store,
                _ => Task.FromResult(true),
                new HistorySettings(10, 2, 80),
                _ => { });
            model.Refresh();
            var before = fixture.Store.GetRecent(50).Count;

            var (panel, list, row, hostWindow) = LayoutPanel(model);

            HistoryCopyRequest? received = null;
            model.CopySucceeded += request => received = request;
            var closed = false;
            model.CloseRequested += (_, _) => closed = true;

            row.RaiseEvent(MouseUp());
            PumpFor(TimeSpan.FromMilliseconds(300));
            var after = fixture.Store.GetRecent(50).Count;

            hostWindow.Close();
            return (before, after, request: received, closed);
        });

        Assert.Equal(1, state.before);
        // The copy itself writes the clipboard through the self-write-guarded
        // path and inserts nothing; the presenter inserts even less.
        Assert.Equal(1, state.after);
        Assert.True(state.request.HasValue);
        Assert.True(state.closed);
    }

    [Fact]
    public void Embedded_panel_copy_presents_the_same_feedback()
    {
        var surface = new RecordingSurface();
        var log = new List<string>();
        var host = new FeedbackHost(
            () => Settings(),
            () => false,
            _directory.Path,
            log.Add,
            surface);

        var state = StaUi.Run(() =>
        {
            using var fixture = CreateHistory();
            var model = new HistoryPopupViewModel(
                fixture.Store,
                _ => Task.FromResult(true),
                new HistorySettings(10, 2, 80),
                _ => { });
            model.Refresh();

            var (panel, list, row, hostWindow) = LayoutPanel(model);
            panel.Embedded = true;
            hostWindow.UpdateLayout();

            HistoryCopyRequest? received = null;
            model.CopySucceeded += request =>
            {
                received = request;
                host.PresentUserCopy(request.Anchor, request.Source);
            };

            row.RaiseEvent(MouseUp());
            PumpFor(TimeSpan.FromMilliseconds(300));
            hostWindow.Close();
            return received;
        });

        Assert.True(state.HasValue);
        Assert.Equal(HistoryCopySource.EmbeddedRow, state!.Value.Source);
        Assert.Single(surface.Shows);
        Assert.Contains(log, line => line.Contains("kind=EmbeddedRow"));
    }

    [Fact]
    public void A_self_write_right_after_a_user_copy_does_not_dismiss_the_feedback()
    {
        var surface = new RecordingSurface();
        var log = new List<string>();
        var host = new FeedbackHost(
            () => Settings(),
            () => false,
            _directory.Path,
            log.Add,
            surface);

        StaUi.Run(() =>
        {
            host.PresentUserCopy(
                new PhysicalRect(100, 200, 300, 24),
                HistoryCopySource.PopupRow);

            // The copy's own clipboard write comes back around right away.
            host.Handle(new CaptureEvent(
                CaptureDisposition.SkippedSelfWrite,
                0,
                "hash",
                "self-owner",
                1,
                FeedbackEligible: false,
                HasCopyIntent: true));
        });

        // The celebration the click earned stays up for its whole animation.
        Assert.Single(surface.Shows);
        Assert.Equal(0, surface.HideCount);
    }

    [Fact]
    public void Popup_copy_feedback_precedes_close()
    {
        var order = StaUi.Run(() =>
        {
            using var fixture = CreateHistory(rows: 1);
            var model = new HistoryPopupViewModel(
                fixture.Store,
                _ => Task.FromResult(true),
                new HistorySettings(10, 2, 80),
                _ => { });
            model.Refresh();

            var (panel, list, row, hostWindow) = LayoutPanel(model);
            var events = new List<string>();
            model.CopySucceeded += _ => events.Add("feedback");
            model.CloseRequested += (_, _) => events.Add("close");

            row.RaiseEvent(MouseUp());
            PumpFor(TimeSpan.FromMilliseconds(300));
            hostWindow.Close();
            return events.ToArray();
        });

        Assert.Equal(new[] { "feedback", "close" }, order);
    }
}
