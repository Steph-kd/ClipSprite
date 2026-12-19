using System.IO;
using ClipSprite.Core.Supervision;
using ClipSprite.Shell.App;
using Xunit;

namespace ClipSprite.Shell.Tests.App;

/// <summary>
/// Task M2-4H H-2, the app's side of the contract: the file names both
/// processes agree on, the heartbeat cadence, and the two signals the app can
/// leave for the supervisor. Nothing here starts a real supervisor.
/// </summary>
public sealed class SupervisorClientTests : IDisposable
{
    private readonly string _root = Path.Combine(
        Path.GetTempPath(),
        "task-m2-4h",
        "supervisor-client",
        Guid.NewGuid().ToString("N"));

    private readonly List<string> _log = [];

    private string DiagnosticsDir => Path.Combine(_root, "diagnostics");

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_root))
            {
                Directory.Delete(_root, recursive: true);
            }
        }
        catch (Exception)
        {
            // A leftover temp directory must not fail a test run.
        }
    }

    [Fact]
    public void EveryPathSitsInTheDataRootDiagnosticsFolder()
    {
        using var client = new SupervisorClient(_root, _log.Add);

        Assert.Equal(Path.Combine(DiagnosticsDir, SupervisorContract.HeartbeatFileName), client.HeartbeatPath);
        Assert.Equal(Path.Combine(DiagnosticsDir, SupervisorContract.ExitMarkerFileName), client.ExitMarkerPath);
        Assert.Equal(Path.Combine(DiagnosticsDir, SupervisorContract.AutoRestartFileName), client.AutoRestartPath);
        Assert.Equal(Path.Combine(DiagnosticsDir, SupervisorContract.RestartRequestFileName), client.RestartRequestPath);
        Assert.Equal(1000, SupervisorClient.HeartbeatIntervalMs);
    }

    [Fact]
    public void PrepareWritesTheFirstHeartbeatWithoutAnyTimer()
    {
        using var client = new SupervisorClient(_root, _log.Add);

        client.Prepare();

        Assert.True(HeartbeatFile.TryReadTick(client.HeartbeatPath, out var tick));
        Assert.True(tick > 0);
    }

    [Fact]
    public void PrepareClearsTheSignalsThePreviousRunLeftBehind()
    {
        Directory.CreateDirectory(DiagnosticsDir);
        using var client = new SupervisorClient(_root, _log.Add);
        File.WriteAllText(client.ExitMarkerPath, "stale");
        File.WriteAllText(client.RestartRequestPath, "manual");

        client.Prepare();

        // A stale exit marker would make the new supervisor quit on its first
        // tick, which is the one failure that would leave the app unsupervised
        // until the user restarts it by hand.
        Assert.False(File.Exists(client.ExitMarkerPath));
        Assert.False(File.Exists(client.RestartRequestPath));
    }

    [Fact]
    public void PulseAdvancesTheHeartbeat()
    {
        using var client = new SupervisorClient(_root, _log.Add);
        client.Prepare();
        Assert.True(HeartbeatFile.TryReadTick(client.HeartbeatPath, out var first));

        Thread.Sleep(30);
        client.Pulse();

        Assert.True(HeartbeatFile.TryReadTick(client.HeartbeatPath, out var second));
        Assert.True(second >= first);
    }

    [Theory]
    [InlineData(true, "true")]
    [InlineData(false, "false")]
    public void PublishAutoRestartWritesTheLiveSwitch(bool value, string expected)
    {
        using var client = new SupervisorClient(_root, _log.Add);

        client.PublishAutoRestart(value);

        Assert.Equal(expected, File.ReadAllText(client.AutoRestartPath));
    }

    [Fact]
    public void TheExitSignalIsAnEmptyMarkerFile()
    {
        using var client = new SupervisorClient(_root, _log.Add);

        client.SignalExit();

        Assert.True(File.Exists(client.ExitMarkerPath));
    }

    [Fact]
    public void AManualRestartRequestCarriesTheManualToken()
    {
        using var client = new SupervisorClient(_root, _log.Add);

        client.RequestManualRestart();

        Assert.Equal(
            SupervisorContract.RestartRequestManual,
            File.ReadAllText(client.RestartRequestPath).Trim());
    }

    [Fact]
    public void NothingThrowsWhenThePathsCannotBeUsed()
    {
        // A file where the diagnostics directory should be: every write inside
        // it fails, and the client must swallow that rather than take the app
        // down at start-up.
        File.WriteAllText(_root, "not a directory");
        using var client = new SupervisorClient(_root, _log.Add);

        client.Prepare();
        client.Pulse();
        client.PublishAutoRestart(true);
        client.SignalExit();
        client.RequestManualRestart();
    }

    [Fact]
    public void ASupervisedProcessStartsNoSecondSupervisor_andSaysSo()
    {
        using var client = new SupervisorClient(_root, _log.Add);

        client.Start(alreadySupervised: true, executablePath: Path.Combine(_root, "ClipSprite.App.exe"), autoRestart: true);

        Assert.Contains(_log, line => line.Contains("reusing the supervisor", StringComparison.Ordinal));
    }

    [Fact]
    public void WithoutASupervisorExecutableTheAppRunsUnsupervised_andSaysSo()
    {
        using var client = new SupervisorClient(_root, _log.Add);

        client.Start(alreadySupervised: false, executablePath: Path.Combine(_root, "ClipSprite.App.exe"), autoRestart: true);

        Assert.Null(SupervisorClient.ResolveSupervisorPath(Path.Combine(_root, "ClipSprite.App.exe")));
        Assert.Contains(_log, line => line.Contains("not-found", StringComparison.Ordinal));
    }

    [Fact]
    public void TheSupervisorIsLookedForBesideTheApplication()
    {
        var app = Path.Combine(_root, "ClipSprite.App.exe");
        Directory.CreateDirectory(_root);
        File.WriteAllText(app, string.Empty);
        File.WriteAllText(Path.Combine(_root, "ClipSprite.Supervisor.exe"), string.Empty);

        Assert.Equal(
            Path.Combine(_root, "ClipSprite.Supervisor.exe"),
            SupervisorClient.ResolveSupervisorPath(app));
    }
}