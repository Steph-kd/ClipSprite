using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;

namespace ClipSprite.Core.Supervision;

/// <summary>
/// Shared out-of-process supervisor watch loop so both the standalone
/// <c>ClipSprite.Supervisor.exe</c> and a single-file <c>ClipSprite.exe</c>
/// (launched with <c>--watch-pid</c>) run identical logic without duplicating
/// a second ~36 MB self-contained runtime.
/// </summary>
public static class SupervisorHost
{
    public static bool IsRequested(IReadOnlyList<string> args)
    {
        for (var i = 0; i < args.Count; i++)
        {
            if (string.Equals(args[i], SupervisorContract.WatchPidSwitch, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    public static int Run(IReadOnlyList<string> args)
    {
        var options = ParseOptions(args);
        return options is null ? 2 : Run(options);
    }

    private sealed record SupervisorOptions(
        int WatchPid,
        string HeartbeatPath,
        string ExePath,
        int MaxRestarts,
        int WindowSeconds,
        string MarkerPath);

    private static SupervisorOptions? ParseOptions(IReadOnlyList<string> arguments)
    {
        int? watchPid = null;
        string? heartbeat = null;
        string? exe = null;
        string? marker = null;
        var maxRestarts = SupervisorContract.MaxRestartsPerWindow;
        var windowSeconds = SupervisorContract.WindowSeconds;

        for (var index = 0; index < arguments.Count; index++)
        {
            var argument = arguments[index];
            switch (argument)
            {
                case SupervisorContract.WatchPidSwitch when index + 1 < arguments.Count:
                    if (int.TryParse(arguments[index + 1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var pid) &&
                        pid > 0)
                    {
                        watchPid = pid;
                    }

                    index += 1;
                    break;

                case SupervisorContract.HeartbeatSwitch when index + 1 < arguments.Count:
                    heartbeat = arguments[index + 1];
                    index += 1;
                    break;

                case SupervisorContract.ExeSwitch when index + 1 < arguments.Count:
                    exe = arguments[index + 1];
                    index += 1;
                    break;

                case SupervisorContract.MarkerSwitch when index + 1 < arguments.Count:
                    marker = arguments[index + 1];
                    index += 1;
                    break;

                case SupervisorContract.MaxRestartsSwitch when index + 1 < arguments.Count:
                    if (int.TryParse(arguments[index + 1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var max) &&
                        max >= 0)
                    {
                        maxRestarts = max;
                    }

                    index += 1;
                    break;

                case SupervisorContract.WindowSecondsSwitch when index + 1 < arguments.Count:
                    if (int.TryParse(arguments[index + 1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var seconds) &&
                        seconds > 0)
                    {
                        windowSeconds = seconds;
                    }

                    index += 1;
                    break;
            }
        }

        if (watchPid is null || string.IsNullOrWhiteSpace(heartbeat) || string.IsNullOrWhiteSpace(exe))
        {
            return null;
        }

        var fullHeartbeat = Path.GetFullPath(heartbeat);
        return new SupervisorOptions(
            watchPid.Value,
            fullHeartbeat,
            Path.GetFullPath(exe),
            maxRestarts,
            windowSeconds,
            string.IsNullOrWhiteSpace(marker)
                ? Path.Combine(Path.GetDirectoryName(fullHeartbeat) ?? ".", SupervisorContract.ExitMarkerFileName)
                : Path.GetFullPath(marker));
    }

    private static int Run(SupervisorOptions options)
    {
        using var mutex = new Mutex(initiallyOwned: false, MutexName(options.ExePath), out _);
        var owned = false;
        try
        {
            owned = mutex.WaitOne(0);
        }
        catch (AbandonedMutexException)
        {
            owned = true;
        }

        if (!owned)
        {
            return 0;
        }

        try
        {
            return Watch(options);
        }
        finally
        {
            mutex.ReleaseMutex();
        }
    }

    private static int Watch(SupervisorOptions options)
    {
        var diagnosticsDirectory = Path.GetDirectoryName(options.HeartbeatPath)
            ?? Path.GetDirectoryName(options.ExePath)
            ?? ".";
        var restartRequestPath = Path.Combine(diagnosticsDirectory, SupervisorContract.RestartRequestFileName);
        var autoRestartPath = Path.Combine(diagnosticsDirectory, SupervisorContract.AutoRestartFileName);

        var process = TryOpen(options.WatchPid);
        if (process is null)
        {
            return 0;
        }

        var lastKnownTick = Environment.TickCount64;
        var freshUntilMs = 0L;
        var restarts = new List<long>(4);
        var detectedReported = false;
        var giveUpReported = false;

        while (true)
        {
            Thread.Sleep(SupervisorContract.PollIntervalMs);

            var now = Environment.TickCount64;
            var alive = !process.HasExited;
            var exitRequested = File.Exists(options.MarkerPath);
            var restartRequested = File.Exists(restartRequestPath);
            var autoRestart = ReadAutoRestart(autoRestartPath);

            if (HeartbeatFile.TryReadTick(options.HeartbeatPath, out var tick) && tick > lastKnownTick)
            {
                lastKnownTick = tick;
            }

            var heartbeatAge = now < freshUntilMs ? 0 : now - lastKnownTick;
            var inWindow = SupervisorPolicy.CountInWindow(restarts, now, options.WindowSeconds);

            var decision = SupervisorPolicy.Decide(
                alive,
                heartbeatAge,
                autoRestart,
                restartRequested,
                exitRequested,
                inWindow,
                options.MaxRestarts,
                SupervisorContract.StallThresholdMs);

            switch (decision.Action)
            {
                case SupervisorAction.None:
                    detectedReported = false;
                    if (inWindow < options.MaxRestarts)
                    {
                        giveUpReported = false;
                    }

                    break;

                case SupervisorAction.Detected:
                    if (!detectedReported)
                    {
                        detectedReported = true;
                        WriteReport(
                            diagnosticsDirectory,
                            SupervisorContract.DetectedReportPrefix,
                            decision.Reason,
                            options.WatchPid,
                            heartbeatAge,
                            inWindow,
                            mode: "detect-only");
                    }

                    break;

                case SupervisorAction.GiveUp:
                    if (!giveUpReported)
                    {
                        giveUpReported = true;
                        WriteGiveUp(diagnosticsDirectory, options.WatchPid, heartbeatAge, inWindow, options.MaxRestarts);
                    }

                    break;

                case SupervisorAction.Restart:
                {
                    var manual = decision.Reason == SupervisorPolicy.ReasonRestartRequested;
                    TryDelete(restartRequestPath);
                    if (!manual)
                    {
                        restarts.Add(now);
                    }

                    if (!StopWatched(process, manual))
                    {
                        WriteGiveUp(
                            diagnosticsDirectory,
                            options.WatchPid,
                            heartbeatAge,
                            restarts.Count,
                            options.MaxRestarts,
                            reason: SupervisorPolicy.ReasonStalled,
                            extra: "kill=failed");
                        return 4;
                    }

                    WriteReport(
                        diagnosticsDirectory,
                        SupervisorContract.RestartReportPrefix,
                        decision.Reason,
                        options.WatchPid,
                        heartbeatAge,
                        restarts.Count,
                        mode: manual ? "manual" : "auto");

                    var restarted = TryStart(options);
                    if (restarted is null)
                    {
                        WriteGiveUp(
                            diagnosticsDirectory,
                            options.WatchPid,
                            heartbeatAge,
                            restarts.Count,
                            options.MaxRestarts);
                        return 3;
                    }

                    process.Dispose();
                    process = restarted;
                    options = options with { WatchPid = restarted.Id };
                    lastKnownTick = Environment.TickCount64;
                    freshUntilMs = lastKnownTick + SupervisorContract.FreshHeartbeatGraceMs;
                    detectedReported = false;
                    break;
                }

                case SupervisorAction.ExitNormal:
                case SupervisorAction.ExitSignal:
                    TryDelete(restartRequestPath);
                    process.Dispose();
                    return 0;
            }
        }
    }

    private static bool StopWatched(Process process, bool graceful)
    {
        try
        {
            if (process.HasExited)
            {
                return true;
            }

            if (graceful)
            {
                _ = process.WaitForExit(SupervisorContract.GracefulExitMs);
            }

            for (var attempt = 0; attempt < 3 && !process.HasExited; attempt++)
            {
                process.Kill(entireProcessTree: false);
                _ = process.WaitForExit(5_000);
            }
        }
        catch (Exception)
        {
            // The process may exit between the checks.
        }

        return process.HasExited;
    }

    private static Process? TryStart(SupervisorOptions options)
    {
        try
        {
            var startInfo = new ProcessStartInfo
            {
                FileName = options.ExePath,
                Arguments = SupervisorContract.RestartedBySupervisorSwitch +
                    " " + SupervisorContract.SupervisorPidSwitch +
                    " " + Environment.ProcessId.ToString(CultureInfo.InvariantCulture),
                UseShellExecute = false,
                WorkingDirectory = Path.GetDirectoryName(options.ExePath) ?? ".",
            };
            return Process.Start(startInfo);
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static Process? TryOpen(int pid)
    {
        try
        {
            var process = Process.GetProcessById(pid);
            return process.HasExited ? null : process;
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static bool ReadAutoRestart(string path)
    {
        try
        {
            if (!File.Exists(path))
            {
                return true;
            }

            var text = File.ReadAllText(path).Trim();
            return !text.Equals("false", StringComparison.OrdinalIgnoreCase) &&
                   !text.Equals("0", StringComparison.Ordinal);
        }
        catch (Exception)
        {
            return true;
        }
    }

    private static void WriteReport(
        string directory,
        string prefix,
        string reason,
        int pid,
        long heartbeatAgeMs,
        int restartCount,
        string mode)
    {
        var path = Path.Combine(
            directory,
            prefix + DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + ".txt");

        WriteText(path,
        [
            "time=" + DateTimeOffset.Now.ToString("o", CultureInfo.InvariantCulture),
            "reason=" + reason,
            "pid=" + pid.ToString(CultureInfo.InvariantCulture),
            "heartbeatAgeMs=" + Math.Max(0, heartbeatAgeMs).ToString(CultureInfo.InvariantCulture),
            "restartCount=" + restartCount.ToString(CultureInfo.InvariantCulture),
            "mode=" + mode,
        ]);
    }

    private static void WriteGiveUp(
        string directory,
        int pid,
        long heartbeatAgeMs,
        int restarts,
        int maxRestarts,
        string reason = SupervisorPolicy.ReasonBudgetSpent,
        string? extra = null)
    {
        var lines = new List<string>
        {
            "time=" + DateTimeOffset.Now.ToString("o", CultureInfo.InvariantCulture),
            "reason=" + reason,
            "pid=" + pid.ToString(CultureInfo.InvariantCulture),
            "heartbeatAgeMs=" + Math.Max(0, heartbeatAgeMs).ToString(CultureInfo.InvariantCulture),
            "restarts=" + restarts.ToString(CultureInfo.InvariantCulture),
            "maxRestarts=" + maxRestarts.ToString(CultureInfo.InvariantCulture),
        };

        if (extra is not null)
        {
            lines.Add(extra);
        }

        WriteText(Path.Combine(directory, SupervisorContract.GiveUpFileName), lines);
    }

    private static void WriteText(string path, IEnumerable<string> lines)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path) ?? ".");
            File.WriteAllLines(path, lines, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        }
        catch (Exception)
        {
            // Never die because a diagnostic notice failed.
        }
    }

    private static void TryDelete(string path)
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
            // Left for the next tick.
        }
    }

    private static string MutexName(string exePath)
    {
        var normalized = Path.GetFullPath(exePath).ToUpperInvariant();
        var hash = 14695981039346656037UL;
        foreach (var value in Encoding.UTF8.GetBytes(normalized))
        {
            hash ^= value;
            hash *= 1099511628211UL;
        }

        return "Local\\ClipSprite.Supervisor." + hash.ToString("x16", CultureInfo.InvariantCulture);
    }
}
