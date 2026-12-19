using System.IO;
using ClipSprite.Platform.Windows.Diagnostics;
using ClipSprite.Shell.App;
using ClipSprite.Shell.Tray;
using Xunit;

namespace ClipSprite.Shell.Tests.App;

/// <summary>
/// TASK-M2-4C P0-D2 acceptance, reworked by TASK-M2-4H H-1: the watchdog turns
/// a stalled heartbeat into exactly the task book's sequence - one WARN line,
/// one plain-text stall record per stall, a tray warning with the balloon - and
/// turns a recovered heartbeat into an INFO line plus a tray clear. The restart
/// budget (3/hour) is enforced on the Recover path, and every internal failure
/// is swallowed and logged.
/// </summary>
/// <remarks>
/// All tests drive <see cref="UiStallWatchdog.CheckOnce"/> directly on the real
/// clock: the watchdog's own thread and cadence are plumbing around this one
/// tick, and the heartbeat is pulsed (or not) by the test to set up each
/// scenario. The stall writer is the test seam - a counter proves the "once per
/// stall" rule without touching the data root.
/// </remarks>
public sealed class UiStallWatchdogTests
{
    private readonly List<string> _log = new();
    private readonly FakeTrayIcon _tray;
    private readonly string _diagnosticsDir;

    public UiStallWatchdogTests()
    {
        _tray = new FakeTrayIcon(_log);
        _diagnosticsDir = Path.Combine(
            Path.GetTempPath(),
            "task-m2-4h",
            "watchdog-tests",
            Guid.NewGuid().ToString("N"));
    }

    private static UiHeartbeat FreshHeartbeat() => new();

    [Fact]
    public void CheckOnce_BelowThreshold_DoesNothing()
    {
        var heartbeat = FreshHeartbeat();
        heartbeat.Pulse(); // just pulsed: stall ≈ 0
        var reports = 0;
        using var watchdog = new UiStallWatchdog(
            heartbeat, _diagnosticsDir, _tray, _log.Add,
            stallWriter: (_, _, _, _) => { reports++; return "stall-fake.txt"; });

        watchdog.CheckOnce();

        Assert.DoesNotContain(_log, line => line.Contains("ui-thread-stalled", StringComparison.Ordinal));
        Assert.Equal(0, _tray.WarningCount);
        Assert.Equal(0, reports);
    }

    [Fact]
    public void CheckOnce_AtThreshold_WarnsOnceWritesOneReportWarnsTray()
    {
        var heartbeat = FreshHeartbeat();
        var reports = 0;
        var reportPaths = new List<string>();

        // Manufacture the stall BEFORE the watchdog exists: the constructor
        // does not read the clock, so the stall age is whatever the test set up.
        heartbeat.Pulse();
        Thread.Sleep(checked((int)UiStallPolicy.WarnThresholdMs) + 50);

        var watchdog = new UiStallWatchdog(
            heartbeat, _diagnosticsDir, _tray, _log.Add,
            stallWriter: (_, _, _, _) => { reports++; reportPaths.Add("stall-fake.txt"); return "stall-fake.txt"; });
        try
        {
            watchdog.CheckOnce();

            Assert.Contains(_log, line => line.StartsWith("WARN ui-thread-stalled elapsedMs=", StringComparison.Ordinal));
            Assert.Equal(1, reports);
            Assert.Equal(1, _tray.WarningCount);
            Assert.Contains("界面线程无响应", _tray.LastBalloon);
            Assert.Contains(_log, line => line.StartsWith("watchdog: stall report written path=", StringComparison.Ordinal));

            // The WARN line carries the elapsed ms (the task book's format).
            var warn = _log.First(line => line.StartsWith("WARN ui-thread-stalled elapsedMs=", StringComparison.Ordinal));
            var elapsed = long.Parse(warn["WARN ui-thread-stalled elapsedMs=".Length..], System.Globalization.CultureInfo.InvariantCulture);
            Assert.True(elapsed >= UiStallPolicy.WarnThresholdMs, $"warned at {elapsed}ms");

            // A second tick while still stalled: still one report total.
            watchdog.CheckOnce();
            Assert.Equal(1, reports);
            Assert.Equal(1, _log.Count(line => line.StartsWith("WARN ui-thread-stalled", StringComparison.Ordinal)));
        }
        finally
        {
            watchdog.Dispose();
        }
    }

    [Fact]
    public void CheckOnce_ReportWriterFails_LogsSkipLineWithReason()
    {
        var heartbeat = FreshHeartbeat();
        heartbeat.Pulse();
        Thread.Sleep(checked((int)UiStallPolicy.WarnThresholdMs) + 50);

        var watchdog = new UiStallWatchdog(
            heartbeat, _diagnosticsDir, _tray, _log.Add,
            stallWriter: (_, _, _, _) => null);
        try
        {
            watchdog.CheckOnce();

            Assert.Contains(_log, line => line.StartsWith("WARN ui-stall-report-skipped reason=write-failed", StringComparison.Ordinal));
            Assert.DoesNotContain(_log, line => line.StartsWith("watchdog: stall report written", StringComparison.Ordinal));
        }
        finally
        {
            watchdog.Dispose();
        }
    }

    [Fact]
    public void CheckOnce_ReportWriterThrows_IsSwallowedAndLogged()
    {
        var heartbeat = FreshHeartbeat();
        heartbeat.Pulse();
        Thread.Sleep(checked((int)UiStallPolicy.WarnThresholdMs) + 50);

        var watchdog = new UiStallWatchdog(
            heartbeat, _diagnosticsDir, _tray, _log.Add,
            stallWriter: (_, _, _, _) => throw new IOException("disk gone"));
        try
        {
            // Must not throw: H-1's contract is "never takes the process down".
            watchdog.CheckOnce();

            Assert.Contains(_log, line => line.StartsWith("WARN ui-stall-report-skipped reason=IOException", StringComparison.Ordinal));
        }
        finally
        {
            watchdog.Dispose();
        }
    }

    [Fact]
    public void CheckOnce_RealWriter_WritesOneStallFileWithTheFourFixedLines()
    {
        var heartbeat = FreshHeartbeat();
        heartbeat.Pulse();
        Thread.Sleep(checked((int)UiStallPolicy.WarnThresholdMs) + 50);

        using var watchdog = new UiStallWatchdog(heartbeat, _diagnosticsDir, _tray, _log.Add);
        watchdog.CheckOnce();

        var files = Directory.GetFiles(_diagnosticsDir, "stall-*.txt");
        var file = Assert.Single(files);
        var lines = File.ReadAllLines(file);

        Assert.Equal(4, lines.Length);
        Assert.StartsWith("time=", lines[0], StringComparison.Ordinal);
        Assert.Equal("reason=ui-thread-stalled", lines[1]);
        Assert.StartsWith("stalledMs=", lines[2], StringComparison.Ordinal);
        Assert.StartsWith("threads=", lines[3], StringComparison.Ordinal);
    }

    [Fact]
    public void CheckOnce_WarnedThenRecovered_LogsInfoAndClearsTray()
    {
        var heartbeat = FreshHeartbeat();
        heartbeat.Pulse();
        Thread.Sleep(checked((int)UiStallPolicy.WarnThresholdMs) + 50);

        var watchdog = new UiStallWatchdog(
            heartbeat, _diagnosticsDir, _tray, _log.Add,
            stallWriter: (_, _, _, _) => "stall-fake.txt");
        try
        {
            watchdog.CheckOnce(); // warns
            heartbeat.Pulse();    // the UI thread came back
            watchdog.CheckOnce(); // sees the fresh pulse

            Assert.Contains(_log, line => line.StartsWith("INFO ui-thread-recovered elapsedMs=", StringComparison.Ordinal));
            Assert.Equal(1, _tray.ExitWarningCount);
        }
        finally
        {
            watchdog.Dispose();
        }
    }

    [Fact]
    public void CheckOnce_RecoverAction_ObeysTheHourlyBudget()
    {
        var heartbeat = FreshHeartbeat();
        var offers = new List<int>();
        heartbeat.Pulse();
        Thread.Sleep(checked((int)UiStallPolicy.WarnThresholdMs) + 50);

        var watchdog = new UiStallWatchdog(
            heartbeat, _diagnosticsDir, _tray, _log.Add,
            stallWriter: (_, _, _, _) => "stall-fake.txt",
            restartOffered: offers.Add);
        try
        {
            // Warn once, then keep the stall going: each tick beyond the warn
            // is a Recover decision, budget-capped at 3 per rolling hour.
            watchdog.CheckOnce(); // Warn
            for (var i = 0; i < UiStallPolicy.RestartLimitPerHour + 2; i++)
            {
                watchdog.CheckOnce();
            }

            Assert.Equal(UiStallPolicy.RestartLimitPerHour, offers.Count);
            Assert.Contains(_log, line => line.StartsWith("watchdog: restart escape offered offers=1", StringComparison.Ordinal));
            Assert.Contains(_log, line => line.StartsWith("watchdog: restart escape offered offers=3", StringComparison.Ordinal));
        }
        finally
        {
            watchdog.Dispose();
        }
    }

    [Fact]
    public void CheckOnce_DoesNotThrowWhenTheTrayThrows()
    {
        var heartbeat = FreshHeartbeat();
        heartbeat.Pulse();
        Thread.Sleep(checked((int)UiStallPolicy.WarnThresholdMs) + 50);

        var throwingTray = new ThrowingTray();
        var watchdog = new UiStallWatchdog(
            heartbeat, _diagnosticsDir, throwingTray, _log.Add,
            stallWriter: (_, _, _, _) => "stall-fake.txt");
        try
        {
            // Must not throw: the warn still lands, the tray failure is logged.
            watchdog.CheckOnce();

            Assert.Contains(_log, line => line.StartsWith("WARN ui-thread-stalled", StringComparison.Ordinal));
            Assert.Contains(_log, line => line.StartsWith("watchdog-tray-warn-failed:", StringComparison.Ordinal));
        }
        finally
        {
            watchdog.Dispose();
        }
    }

    [Fact]
    public void StartAndDispose_ThreadLifecycleIsClean()
    {
        var heartbeat = FreshHeartbeat();
        heartbeat.Pulse();
        using var watchdog = new UiStallWatchdog(
            heartbeat, _diagnosticsDir, _tray, _log.Add,
            stallWriter: (_, _, _, _) => "stall-fake.txt",
            checkInterval: TimeSpan.FromMilliseconds(30));

        watchdog.Start();
        watchdog.Start(); // idempotent
        Thread.Sleep(120); // a few ticks on the real thread
        watchdog.Dispose();
        watchdog.Dispose(); // idempotent

        Assert.Contains(_log, line => line.StartsWith("watchdog: started intervalMs=30", StringComparison.Ordinal));
    }

    [Fact]
    public void DescribeThreads_CountsThreadsWithoutSuspendingThem()
    {
        // H-1: the summary must be readable without touching thread state; a
        // failure degrades to a token and never throws.
        var summary = UiStallWatchdog.DescribeThreads(Environment.CurrentManagedThreadId);

        Assert.StartsWith("count=", summary, StringComparison.Ordinal);
        Assert.Contains(";ui=", summary, StringComparison.Ordinal);
    }

    private sealed class ThrowingTray : ITrayIcon
    {
#pragma warning disable CS0067
        public event EventHandler? LeftClick;
        public event EventHandler? ExitRequested;
        public event EventHandler? SettingsRequested;
        public event EventHandler<bool>? PauseToggled;
        public event EventHandler<bool>? StartupToggled;
        public event EventHandler? RestartRequested;
#pragma warning restore CS0067

        public void Show() => throw new InvalidOperationException("tray down");
        public void Hide() { }
        public void SetTooltip(string text) { }
        public void EnterWarningState(string balloonText) => throw new InvalidOperationException("tray down");
        public void ExitWarningState() { }
        public void Dispose() { }
    }
}
