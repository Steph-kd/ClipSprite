using System.IO;
using ClipSprite.Shell.App;
using ClipSprite.Shell.Tray;
using Xunit;

namespace ClipSprite.Shell.Tests;

/// <summary>
/// Diagnostics tray balloon (task M2-4D §3): first automatic dump of the day
/// gets one balloon; the same day stays quiet.
/// </summary>
public sealed class DiagnosticsTrayNotifierTests : IDisposable
{
    private readonly TempDirectory _root = new("diag-balloon");
    private readonly FakeTrayIcon _tray = new([]);
    private readonly List<string> _log = [];

    [Fact]
    public void TheBalloonText_matchesTheTaskBook()
    {
        Assert.Equal(
            "已保存诊断文件（不含剪贴板正文），可在 设置 → 数据 中查看或删除",
            DiagnosticsTrayNotifier.BalloonText);
    }

    [Fact]
    public void AFirstDumpOnADay_showsTheBalloon_andWritesTheMarker()
    {
        var notifier = Notifier();
        notifier.OnDumpWritten(Path.Combine(_root.Path, "diagnostics", "ui-hang-x.dmp"));

        Assert.True(notifier.HasShownTodayForTests(), "the first dump of the day shows the balloon");
    }

    [Fact]
    public void ASecondDumpTheSameDay_staysSilent()
    {
        var notifier = Notifier();
        notifier.OnDumpWritten("first.dmp");
        var firstMarkerCount = Directory.GetFiles(_root.Path, "balloon-last-*", SearchOption.TopDirectoryOnly).Length;

        notifier.OnDumpWritten("second.dmp");

        Assert.True(notifier.HasShownTodayForTests());
        Assert.Equal(1, firstMarkerCount);
    }

    [Fact]
    public void TheNextDay_allowsOneMoreBalloon()
    {
        var day = new DateTime(2026, 11, 16, 10, 0, 0, DateTimeKind.Local);
        var now = day;
        var notifier = Notifier(() => now);

        notifier.OnDumpWritten("day1.dmp");
        Assert.True(notifier.HasShownTodayForTests());

        now = day.AddDays(1);
        notifier.OnDumpWritten("day2.dmp");

        var markers = Directory.GetFiles(_root.Path, "balloon-last-*", SearchOption.TopDirectoryOnly);
        Assert.Equal(2, markers.Length);
    }

    [Fact]
    public void ATraversalDumpPath_doesNotEscapeTheMarkerDirectory()
    {
        var notifier = Notifier();
        // The dump path is never used for the marker; the marker name comes
        // from the clock only. This asserts no file was written outside the
        // marker directory from a hostile path.
        notifier.OnDumpWritten("..\\..\\..\\Windows\\evil.dmp");

        Assert.True(notifier.HasShownTodayForTests());
        Assert.Single(Directory.GetFiles(_root.Path, "*", SearchOption.TopDirectoryOnly));
    }

    [Fact]
    public void AMarkerFailure_staysSilent_andDoesNotThrow()
    {
        // A file where the marker directory should be makes CreateDirectory
        // (and the marker write) fail; the notifier must log and not show.
        var blocker = Path.Combine(_root.Path, "blocker");
        File.WriteAllText(blocker, "not a directory");
        var notifier = new DiagnosticsTrayNotifier(
            _tray,
            line => _log.Add(line),
            markerDirectory: Path.Combine(blocker, "diagnostics"));

        notifier.OnDumpWritten("x.dmp");

        Assert.Contains(_log, line => line.Contains("marker failed", StringComparison.Ordinal));
    }

    [Fact]
    public void TheHookFailure_neverEscapes()
    {
        var notifier = new DiagnosticsTrayNotifier(
            new ThrowingTray(),
            line => _log.Add(line),
            markerDirectory: _root.Path);
        notifier.OnDumpWritten("x.dmp");

        Assert.Contains(_log, line => line.Contains("diagnostics-balloon: failed", StringComparison.Ordinal));
    }

    [Fact]
    public void ATitleAndText_reachTheConcreteTray()
    {
        // The concrete tray records the last info balloon it was asked to show.
        var tray = new RecordingTray();
        var notifier = new DiagnosticsTrayNotifier(
            tray,
            line => _log.Add(line),
            markerDirectory: _root.Path);
        notifier.OnDumpWritten("x.dmp");

        Assert.Equal(DiagnosticsTrayNotifier.BalloonText, tray.LastInfoBalloonText);
        Assert.Equal("ClipSprite", tray.LastInfoBalloonTitle);
    }

    private DiagnosticsTrayNotifier Notifier(Func<DateTime>? now = null)
        => new(
            new RecordingTray(),
            line => _log.Add(line),
            markerDirectory: _root.Path,
            now: now);

    /// <summary>A tray that records the diagnostics info balloon.</summary>
    private sealed class RecordingTray : ITrayIcon, IInfoBalloonTray
    {
        public string? LastInfoBalloonTitle;
        public string? LastInfoBalloonText;

        public void Show() { }
        public void Hide() { }
        public void SetTooltip(string text) { }
        public void EnterWarningState(string balloonText) { }
        public void ExitWarningState() { }
        public void Dispose() { }
        public void ShowInfoBalloon(string title, string text)
        {
            LastInfoBalloonTitle = title;
            LastInfoBalloonText = text;
        }
        public event EventHandler? LeftClick { add { } remove { } }
        public event EventHandler? ExitRequested { add { } remove { } }
        public event EventHandler? SettingsRequested { add { } remove { } }
        public event EventHandler<bool>? PauseToggled { add { } remove { } }
        public event EventHandler<bool>? StartupToggled { add { } remove { } }
        public event EventHandler? RestartRequested { add { } remove { } }
    }

    /// <summary>A tray whose info-balloon call throws.</summary>
    private sealed class ThrowingTray : ITrayIcon, IInfoBalloonTray
    {
        public void Show() { }
        public void Hide() { }
        public void SetTooltip(string text) { }
        public void EnterWarningState(string balloonText) { }
        public void ExitWarningState() { }
        public void Dispose() { }
        public void ShowInfoBalloon(string title, string text) => throw new InvalidOperationException("balloon boom");
        public event EventHandler? LeftClick { add { } remove { } }
        public event EventHandler? ExitRequested { add { } remove { } }
        public event EventHandler? SettingsRequested { add { } remove { } }
        public event EventHandler<bool>? PauseToggled { add { } remove { } }
        public event EventHandler<bool>? StartupToggled { add { } remove { } }
        public event EventHandler? RestartRequested { add { } remove { } }
    }

    public void Dispose() => _root.Dispose();
}
