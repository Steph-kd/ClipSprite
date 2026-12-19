using System.Diagnostics;
using System.Globalization;
using System.IO;
using ClipSprite.Core.Supervision;

namespace ClipSprite.Shell.App;

/// <summary>
/// The app's side of the supervisor contract (task M2-4H, H-2): it starts the
/// supervisor, keeps the heartbeat file current, publishes the live
/// auto-restart switch, and signals a normal exit.
/// </summary>
/// <remarks>
/// <para>
/// Everything here never throws. The supervisor is an escape hatch for a frozen
/// UI; an escape hatch that can take the app down at start-up would be worse
/// than none, so a failure is logged and the app continues unsupervised.
/// </para>
/// <para>
/// A process the supervisor relaunched carries <c>--supervisor-pid</c> and must
/// not start a second supervisor - the one that restarted it is already
/// watching its new pid.
/// </para>
/// </remarks>
public sealed class SupervisorClient : IDisposable
{
    /// <summary>Heartbeat write cadence, in ms (task book H-2).</summary>
    public const int HeartbeatIntervalMs = 1_000;

    private readonly string _diagnosticsDirectory;
    private readonly Action<string> _log;
    private Process? _supervisor;
    private bool _disposed;

    /// <summary>Creates the client for one data root.</summary>
    /// <param name="dataRoot">The data root whose <c>diagnostics</c> directory holds the files.</param>
    /// <param name="log">The log sink.</param>
    public SupervisorClient(string dataRoot, Action<string> log)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(dataRoot);
        _diagnosticsDirectory = Path.Combine(dataRoot, "diagnostics");
        _log = log ?? throw new ArgumentNullException(nameof(log));
    }

    /// <summary>The heartbeat file the supervisor polls.</summary>
    public string HeartbeatPath => Path.Combine(_diagnosticsDirectory, SupervisorContract.HeartbeatFileName);

    /// <summary>The marker written when the app exits on purpose.</summary>
    public string ExitMarkerPath => Path.Combine(_diagnosticsDirectory, SupervisorContract.ExitMarkerFileName);

    /// <summary>The file carrying the live <c>supervisor.autoRestart</c> switch.</summary>
    public string AutoRestartPath => Path.Combine(_diagnosticsDirectory, SupervisorContract.AutoRestartFileName);

    /// <summary>The request file a manual restart writes.</summary>
    public string RestartRequestPath => Path.Combine(_diagnosticsDirectory, SupervisorContract.RestartRequestFileName);

    /// <summary>Writes the first heartbeat and clears stale signals from the last run.</summary>
    public void Prepare()
    {
        try
        {
            Directory.CreateDirectory(_diagnosticsDirectory);
            // A marker left by the previous run would make the supervisor exit
            // on its first tick.
            DeleteQuietly(ExitMarkerPath);
            DeleteQuietly(RestartRequestPath);
            DeleteQuietly(HeartbeatPath + HeartbeatFile.TempSuffix);
            Pulse();
        }
        catch (Exception error)
        {
            _log("supervisor: prepare failed " + error.GetType().Name + ": " + error.Message);
        }
    }

    /// <summary>Writes one heartbeat now (the UI thread's 1000 ms timer calls this).</summary>
    public void Pulse()
    {
        if (_disposed)
        {
            return;
        }

        _ = HeartbeatFile.TryWrite(HeartbeatPath, Environment.TickCount64, DateTimeOffset.UtcNow);
    }

    /// <summary>Publishes the live auto-restart switch for the supervisor to read.</summary>
    public void PublishAutoRestart(bool enabled)
    {
        try
        {
            Directory.CreateDirectory(_diagnosticsDirectory);
            File.WriteAllText(AutoRestartPath, enabled ? "true" : "false");
        }
        catch (Exception error)
        {
            _log("supervisor: auto-restart publish failed " + error.GetType().Name + ": " + error.Message);
        }
    }

    /// <summary>
    /// Starts the supervisor unless one is already watching this process.
    /// </summary>
    /// <param name="alreadySupervised">True when launched with <c>--supervisor-pid</c>.</param>
    /// <param name="executablePath">The app executable, passed as <c>--exe</c>.</param>
    /// <param name="autoRestart">The startup value of <c>supervisor.autoRestart</c>.</param>
    public void Start(bool alreadySupervised, string executablePath, bool autoRestart)
    {
        PublishAutoRestart(autoRestart);

        if (alreadySupervised)
        {
            _log("supervisor: reusing the supervisor that restarted this process");
            return;
        }

        var supervisorPath = ResolveSupervisorPath(executablePath);
        if (supervisorPath is null)
        {
            // Single-file fallback: ClipSprite.exe itself supports --watch-pid
            // before loading WPF, keeping distribution to a single executable.
            if (!File.Exists(executablePath))
            {
                _log("supervisor: not-found (running unsupervised)");
                return;
            }

            supervisorPath = executablePath;
        }

        try
        {
            var startInfo = new ProcessStartInfo
            {
                FileName = supervisorPath,
                Arguments = SupervisorContract.WatchPidSwitch + " " +
                    Environment.ProcessId.ToString(CultureInfo.InvariantCulture) + " " +
                    SupervisorContract.HeartbeatSwitch + " \"" + HeartbeatPath + "\" " +
                    SupervisorContract.ExeSwitch + " \"" + executablePath + "\" " +
                    SupervisorContract.MaxRestartsSwitch + " " +
                    SupervisorContract.MaxRestartsPerWindow.ToString(CultureInfo.InvariantCulture) + " " +
                    SupervisorContract.WindowSecondsSwitch + " " +
                    SupervisorContract.WindowSeconds.ToString(CultureInfo.InvariantCulture) + " " +
                    SupervisorContract.MarkerSwitch + " \"" + ExitMarkerPath + "\"",
                UseShellExecute = false,
                CreateNoWindow = true,
                WorkingDirectory = Path.GetDirectoryName(supervisorPath) ?? ".",
            };

            _supervisor = Process.Start(startInfo);
            _log("supervisor: started pid=" +
                (_supervisor?.Id ?? 0).ToString(CultureInfo.InvariantCulture) +
                " watching=" + Environment.ProcessId.ToString(CultureInfo.InvariantCulture));
        }
        catch (Exception error)
        {
            _log("supervisor: start failed " + error.GetType().Name + ": " + error.Message);
        }
    }

    /// <summary>
    /// Signals a normal exit: the supervisor stops watching and leaves without
    /// restarting anything.
    /// </summary>
    public void SignalExit()
    {
        try
        {
            Directory.CreateDirectory(_diagnosticsDirectory);
            File.WriteAllText(
                ExitMarkerPath,
                DateTimeOffset.Now.ToString("o", CultureInfo.InvariantCulture) + Environment.NewLine);
            _log("supervisor: exit marker written");
        }
        catch (Exception error)
        {
            _log("supervisor: exit marker failed " + error.GetType().Name + ": " + error.Message);
        }
    }

    /// <summary>
    /// Asks the supervisor for a manual restart (tray 「重启 ClipSprite」,
    /// task M2-4H H-10). The caller then runs the normal exit sequence; the
    /// supervisor waits for the pid to go and relaunches without
    /// <c>--restarted-by-supervisor</c>, so the new process counts as a manual
    /// start and plays the opening animation.
    /// </summary>
    public bool RequestManualRestart()
    {
        try
        {
            Directory.CreateDirectory(_diagnosticsDirectory);
            File.WriteAllText(
                RestartRequestPath,
                SupervisorContract.RestartRequestManual + Environment.NewLine);
            _log("supervisor: manual restart requested");
            return true;
        }
        catch (Exception error)
        {
            _log("supervisor: manual restart request failed " + error.GetType().Name + ": " + error.Message);
            return false;
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _supervisor?.Dispose();
        _supervisor = null;
    }

    /// <summary>
    /// <c>ClipSprite.Supervisor.exe</c> beside the app, or null when the build
    /// did not ship it.
    /// </summary>
    internal static string? ResolveSupervisorPath(string executablePath)
    {
        var directory = Path.GetDirectoryName(executablePath);
        if (string.IsNullOrEmpty(directory))
        {
            directory = AppContext.BaseDirectory;
        }

        var candidate = Path.Combine(directory, "ClipSprite.Supervisor.exe");
        return File.Exists(candidate) ? candidate : null;
    }

    private void DeleteQuietly(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (Exception)
        {
            // A stale signal is survivable: the next tick overwrites it.
        }
    }
}