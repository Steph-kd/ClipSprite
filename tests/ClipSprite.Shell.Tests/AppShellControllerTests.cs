using System.IO;
using ClipSprite.Shell.App;
using ClipSprite.Shell.Settings;
using Xunit;

namespace ClipSprite.Shell.Tests;

public sealed class AppShellControllerTests
{
    private readonly List<string> _log = new();

    private AppShellController Build(
        ClipSpriteSettings? settings = null,
        RecordingCapture? capture = null)
    {
        return new AppShellController(
            capture ?? new RecordingCapture(_log),
            new RecordingDisposable(_log, "history"),
            new FakeTrayIcon(_log),
            new FakeSettingsStore(),
            settings ?? SettingsDefaults.Current,
            new FakeSingleInstanceChannel(_log),
            _log.Add,
            TimeSpan.FromSeconds(2));
    }

    [Fact]
    public void ExitRunsTheFiveAdrStepsInOrder()
    {
        var controller = Build();

        controller.RequestExit();

        Assert.Equal(
            new[] { "capture-stop", "capture-wait", "history", "tray", "mutex" },
            _log.Where(line => line is "capture-stop" or "capture-wait" or "history" or "tray" or "mutex"));
        Assert.Contains("exit-complete: all 5 steps succeeded", _log);
    }

    [Fact]
    public void RequestExitIsIdempotent()
    {
        var log = new List<string>();
        var capture = new RecordingCapture(log);
        var history = new RecordingDisposable(log, "history");
        var tray = new FakeTrayIcon(log);
        var mutex = new FakeSingleInstanceChannel(log);

        var controller = new AppShellController(
            capture, history, tray, new FakeSettingsStore(), SettingsDefaults.Current, mutex, log.Add);

        controller.RequestExit();
        controller.RequestExit();
        controller.Dispose();

        Assert.Equal(1, capture.StopCount);
        Assert.Equal(1, history.DisposeCount);
        Assert.Equal(1, tray.DisposeCount);
        Assert.Equal(1, mutex.DisposeCount);
        Assert.True(controller.IsExiting);
    }

    [Fact]
    public void IdleTimeoutIsLoggedAndTheRemainingStepsStillRun()
    {
        var capture = new RecordingCapture(_log) { Timeout = true };
        var history = new RecordingDisposable(_log, "history");
        var controller = new AppShellController(
            capture, history, new FakeTrayIcon(_log), new FakeSettingsStore(),
            SettingsDefaults.Current, new FakeSingleInstanceChannel(_log), _log.Add);

        controller.RequestExit();

        Assert.Equal(1, history.DisposeCount);
        Assert.Contains("exit-step-2: timeout after 2000 ms", _log);
        Assert.Contains("tray", _log);
        Assert.Contains("mutex", _log);
    }

    [Fact]
    public void AFailingStepDoesNotStopLaterSteps()
    {
        var capture = new RecordingCapture(_log) { ThrowOnStop = true };
        var history = new RecordingDisposable(_log, "history");
        var controller = new AppShellController(
            capture, history, new FakeTrayIcon(_log), new FakeSettingsStore(),
            SettingsDefaults.Current, new FakeSingleInstanceChannel(_log), _log.Add);

        controller.RequestExit();

        Assert.Equal(1, history.DisposeCount);
        Assert.Contains("tray", _log);
        Assert.Contains("mutex", _log);
        Assert.Contains(_log, line => line.StartsWith("exit-step-1:capture-stop failed", StringComparison.Ordinal));
        Assert.Contains("exit-complete: 1 step(s) failed", _log);
    }

    [Fact]
    public void ExitCompletedIsRaisedOnce()
    {
        var controller = Build();
        var count = 0;
        controller.ExitCompleted += (_, _) => count++;

        controller.RequestExit();
        controller.RequestExit();

        Assert.Equal(1, count);
    }

    [Fact]
    public void MinimizeSettingHidesInsteadOfExiting()
    {
        var controller = Build();

        var action = controller.OnWindowClosing(isSystemSessionEnding: false);

        Assert.Equal(CloseAction.Hide, action);
        Assert.False(controller.IsExiting);
        Assert.DoesNotContain("tray", _log);
    }

    [Fact]
    public void ExitSettingRunsTheExitSequence()
    {
        var controller = Build(SettingsDefaults.Current with
        {
            App = new AppSettings(CloseBehavior.Exit, false),
        });

        var action = controller.OnWindowClosing(isSystemSessionEnding: false);

        Assert.Equal(CloseAction.Exit, action);
        Assert.True(controller.IsExiting);
        Assert.Contains("capture-stop", _log);
    }

    [Fact]
    public void SessionEndingAlwaysExits()
    {
        var controller = Build();

        Assert.Equal(CloseAction.Exit, controller.OnWindowClosing(isSystemSessionEnding: true));
        Assert.True(controller.IsExiting);
    }

    [Fact]
    public void UpdateSettingsReplacesTheSnapshotAndPersists()
    {
        var store = new FakeSettingsStore();
        var controller = new AppShellController(
            new RecordingCapture(_log),
            new RecordingDisposable(_log, "history"),
            new FakeTrayIcon(_log),
            store,
            SettingsDefaults.Current,
            null,
            _log.Add);

        var updated = SettingsDefaults.Current with
        {
            Capture = new CaptureSettings(Paused: true, StrictMode: false),
            App = new AppSettings(CloseBehavior.Exit, true),
        };

        controller.UpdateSettings(updated);

        Assert.Equal(updated, controller.Settings);
        Assert.Equal(updated, store.Current);
        Assert.Equal(1, store.SaveCount);
    }

    [Fact]
    public void ASaveFailureIsLoggedAndTheSnapshotStillChanges()
    {
        var store = new FakeSettingsStore
        {
            SaveFailure = new IOException("disk full"),
        };
        var controller = new AppShellController(
            new RecordingCapture(_log),
            new RecordingDisposable(_log, "history"),
            new FakeTrayIcon(_log),
            store,
            SettingsDefaults.Current,
            null,
            _log.Add);

        var paused = SettingsDefaults.Current with
        {
            Capture = new CaptureSettings(Paused: true, StrictMode: false),
        };

        controller.UpdateSettings(paused);

        Assert.Equal(paused, controller.Settings);
        Assert.Contains(_log, line => line.StartsWith("settings-save-failed:IOException", StringComparison.Ordinal));
    }

    [Fact]
    public void DisposeExitsOnlyOnce()
    {
        var log = new List<string>();
        var capture = new RecordingCapture(log);
        var controller = new AppShellController(
            capture, new RecordingDisposable(log, "history"), new FakeTrayIcon(log),
            new FakeSettingsStore(), SettingsDefaults.Current, null, log.Add);

        controller.Dispose();
        controller.Dispose();
        controller.RequestExit();

        Assert.Equal(1, capture.StopCount);
    }
}
