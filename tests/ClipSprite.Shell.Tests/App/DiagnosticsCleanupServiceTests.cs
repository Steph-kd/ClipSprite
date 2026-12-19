using System.IO;
using ClipSprite.Core.Diagnostics;
using ClipSprite.Shell.App;
using Xunit;

namespace ClipSprite.Shell.Tests.App;

/// <summary>
/// Diagnostics cleanup service (task M2-4D §3): triggers, background
/// execution, exception swallowing.
/// </summary>
public sealed class DiagnosticsCleanupServiceTests : IDisposable
{
    private readonly TempDirectory _root = new("diag-cleanup");
    private readonly List<string> _log = [];

    private string DiagnosticsDir => Path.Combine(_root.Path, "diagnostics");
    private string LogsDir => Path.Combine(_root.Path, "logs");

    [Fact]
    public void AStartupRun_deletesAnOldDump_andKeepsEverythingElse()
    {
        Directory.CreateDirectory(DiagnosticsDir);
        var old = Path.Combine(DiagnosticsDir, "ui-hang-old.dmp");
        File.WriteAllText(old, "x");
        File.SetLastWriteTimeUtc(old, DateTime.UtcNow - TimeSpan.FromDays(8));

        var service = NewService();
        service.ScheduleStartupRun();
        service.WaitForIdleForTests();

        Assert.True(File.Exists(old) is false, "the 8-day-old dump should be gone");
        Assert.Contains(_log, line => line.Contains("deleted=1", StringComparison.Ordinal));
    }

    [Fact]
    public void AStartupRun_withNothingOld_deletesNothing()
    {
        Directory.CreateDirectory(DiagnosticsDir);
        Directory.CreateDirectory(LogsDir);
        File.WriteAllText(Path.Combine(DiagnosticsDir, "ui-hang-new.dmp"), "x");
        File.WriteAllText(Path.Combine(LogsDir, "app.log"), "x");

        var service = NewService();
        service.ScheduleStartupRun();
        service.WaitForIdleForTests();

        Assert.Contains(_log, line => line.Contains("nothing to delete", StringComparison.Ordinal));
        Assert.Single(Directory.GetFiles(DiagnosticsDir));
        Assert.Single(Directory.GetFiles(LogsDir));
    }

    [Fact]
    public void NotifyDumpWritten_schedulesARun_thatFires()
    {
        Directory.CreateDirectory(DiagnosticsDir);
        var path = Path.Combine(DiagnosticsDir, "ui-hang-now.dmp");
        File.WriteAllText(path, "x");

        var service = NewService();
        service.NotifyDumpWritten(path, success: true);
        service.WaitForIdleForTests();

        // Nothing is old enough to delete, but the run happened.
        Assert.Contains(_log, line => line.Contains("diagnostics-cleanup:", StringComparison.Ordinal));
        Assert.True(File.Exists(path));
    }

    [Fact]
    public void NotifyDumpWritten_raisesTheHook_withThePath()
    {
        string? hookedPath = null;
        bool? hookedSuccess = null;
        Directory.CreateDirectory(DiagnosticsDir);
        var path = Path.Combine(DiagnosticsDir, "ui-hang-hook.dmp");
        File.WriteAllText(path, "x");

        var service = new DiagnosticsCleanupService(
            DiagnosticsDir,
            LogsDir,
            () => new DiagnosticsRetentionOptions(),
            line => _log.Add(line),
            dumpWrittenHook: (p, s) => { hookedPath = p; hookedSuccess = s; });
        service.NotifyDumpWritten(path, success: true);
        service.WaitForIdleForTests();

        Assert.Equal(path, hookedPath);
        Assert.True(hookedSuccess);
    }

    [Fact]
    public void NotifyDumpWritten_withFailure_skipsTheHook()
    {
        var hookCalls = 0;
        var service = new DiagnosticsCleanupService(
            DiagnosticsDir,
            LogsDir,
            () => new DiagnosticsRetentionOptions(),
            line => _log.Add(line),
            dumpWrittenHook: (_, _) => hookCalls++);
        service.NotifyDumpWritten("E:\\nowhere\\x.dmp", success: false);
        service.WaitForIdleForTests();

        Assert.Equal(0, hookCalls);
    }

    [Fact]
    public void AnOptionsFactory_thatThrows_isSwallowed_andLogged()
    {
        var service = new DiagnosticsCleanupService(
            DiagnosticsDir,
            LogsDir,
            () => throw new InvalidOperationException("boom"),
            line => _log.Add(line));
        service.ScheduleStartupRun();
        service.WaitForIdleForTests();

        Assert.Contains(_log, line => line.Contains("run-failed InvalidOperationException", StringComparison.Ordinal));
    }

    [Fact]
    public void TwoSchedules_inARow_collapseIntoOneRun()
    {
        Directory.CreateDirectory(DiagnosticsDir);
        var service = NewService();
        service.ScheduleStartupRun();
        service.ScheduleStartupRun();
        service.WaitForIdleForTests();

        Assert.Equal(1, _log.Count(line => line.Contains("diagnostics-cleanup:", StringComparison.Ordinal)));
    }

    [Fact]
    public void ARun_withOldDumps_usesTheCurrentOptions()
    {
        Directory.CreateDirectory(DiagnosticsDir);
        Directory.CreateDirectory(LogsDir);
        var dump = Path.Combine(DiagnosticsDir, "ui-hang-9days.dmp");
        File.WriteAllText(dump, "x");
        File.SetLastWriteTimeUtc(dump, DateTime.UtcNow - TimeSpan.FromDays(9));
        var logFile = Path.Combine(LogsDir, "app-20days.log");
        File.WriteAllText(logFile, "x");
        File.SetLastWriteTimeUtc(logFile, DateTime.UtcNow - TimeSpan.FromDays(20));

        var service = NewService();
        service.ScheduleStartupRun();
        service.WaitForIdleForTests();

        Assert.True(File.Exists(dump) is false, "a 9-day-old dump exceeds the 7-day age");
        Assert.True(File.Exists(logFile) is false, "a 20-day-old log exceeds the 14-day age");
    }

    [Fact]
    public void RunOnce_static_returnsTheResult_counts()
    {
        Directory.CreateDirectory(DiagnosticsDir);
        for (var i = 0; i < 12; i++)
        {
            var path = Path.Combine(DiagnosticsDir, "ui-hang-" + i.ToString("00", System.Globalization.CultureInfo.InvariantCulture) + ".dmp");
            File.WriteAllText(path, new string('x', 100 + i));
            File.SetLastWriteTimeUtc(path, DateTime.UtcNow - TimeSpan.FromHours(2 * i));
        }

        var result = DiagnosticsCleanupService.RunOnce(
            new DiagnosticsRetentionOptions(),
            DiagnosticsDir,
            LogsDir,
            _ => { });

        Assert.Equal(2, result.Deleted);
        Assert.True(result.FreedBytes > 0);
        Assert.Empty(result.Failures);
    }

    [Fact]
    public void ADisabledRetention_deletesNothing_butStillRuns()
    {
        Directory.CreateDirectory(DiagnosticsDir);
        var old = Path.Combine(DiagnosticsDir, "ui-hang-ancient.dmp");
        File.WriteAllText(old, "x");
        File.SetLastWriteTimeUtc(old, DateTime.UtcNow - TimeSpan.FromDays(400));

        var service = NewService(enabled: false);
        service.ScheduleStartupRun();
        service.WaitForIdleForTests();

        Assert.True(File.Exists(old), "disabled retention deletes nothing");
        Assert.Contains(_log, line => line.Contains("nothing to delete", StringComparison.Ordinal));
    }

    private DiagnosticsCleanupService NewService(bool enabled = true)
        => new(
            DiagnosticsDir,
            LogsDir,
            () => new DiagnosticsRetentionOptions(Enabled: enabled),
            line => _log.Add(line));

    public void Dispose() => _root.Dispose();
}
