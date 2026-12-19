using System.IO;
using ClipSprite.Shell.App;
using ClipSprite.Shell.Tray;
using Xunit;

namespace ClipSprite.Shell.Tests;

/// <summary>
/// Task M2-4D-R2 §5: the once-per-day balloon marker must be written to the
/// directory the app passes in, and a missing marker directory must never
/// fall back to "always show".
/// </summary>
public sealed class DiagnosticsTrayNotifierR2Tests : IDisposable
{
    private readonly TempDirectory _root = new("diag-balloon-r2");
    private readonly List<string> _log = [];

    /// <summary>A tray that counts the diagnostics info balloons it was asked to show.</summary>
    private sealed class RecordingTray : ITrayIcon, IInfoBalloonTray
    {
        public int InfoBalloonCount { get; private set; }

        public void Show() { }
        public void Hide() { }
        public void SetTooltip(string text) { }
        public void EnterWarningState(string balloonText) { }
        public void ExitWarningState() { }
        public void Dispose() { }
        public void ShowInfoBalloon(string title, string text) => InfoBalloonCount++;
        public event EventHandler? LeftClick { add { } remove { } }
        public event EventHandler? ExitRequested { add { } remove { } }
        public event EventHandler? SettingsRequested { add { } remove { } }
        public event EventHandler<bool>? PauseToggled { add { } remove { } }
        public event EventHandler<bool>? StartupToggled { add { } remove { } }
        public event EventHandler? RestartRequested { add { } remove { } }
    }

    [Fact]
    public void SecondDumpSameDayDoesNotShowBalloon()
    {
        var markerDir = Path.Combine(_root.Path, "diagnostics");
        var tray = new RecordingTray();
        var notifier = new DiagnosticsTrayNotifier(
            tray, line => _log.Add(line), markerDirectory: markerDir);

        notifier.OnDumpWritten(Path.Combine(markerDir, "first.dmp"));
        notifier.OnDumpWritten(Path.Combine(markerDir, "second.dmp"));

        Assert.Equal(1, tray.InfoBalloonCount);
        Assert.True(notifier.HasShownTodayForTests());
        var today = DateTime.Now.ToString("yyyyMMdd", System.Globalization.CultureInfo.InvariantCulture);
        Assert.True(File.Exists(Path.Combine(markerDir, "balloon-last-" + today)));
    }

    [Fact]
    public void MarkerDirectoryMissingDoesNotShowBalloon()
    {
        // No markerDirectory passed (the pre-R2 production wiring bug):
        // prefer fewer balloons — log marker-directory-missing, show nothing.
        var tray = new RecordingTray();
        var notifier = new DiagnosticsTrayNotifier(
            tray, line => _log.Add(line), markerDirectory: null);

        notifier.OnDumpWritten("x.dmp");

        Assert.Equal(0, tray.InfoBalloonCount);
        Assert.Contains(_log, line => line.Contains("marker-directory-missing", StringComparison.Ordinal));
    }

    public void Dispose() => _root.Dispose();
}
