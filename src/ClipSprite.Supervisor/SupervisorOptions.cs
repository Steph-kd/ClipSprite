using System.Globalization;
using System.IO;
using ClipSprite.Core.Supervision;

namespace ClipSprite.Supervisor;

/// <summary>
/// The supervisor's command line (task M2-4H, H-2):
/// <c>--watch-pid &lt;pid&gt; --heartbeat &lt;path&gt; --exe &lt;path&gt;
/// --max-restarts &lt;n&gt; --window-seconds &lt;s&gt; --marker &lt;path&gt;</c>.
/// </summary>
internal sealed record SupervisorOptions(
    int WatchPid,
    string HeartbeatPath,
    string ExePath,
    int MaxRestarts,
    int WindowSeconds,
    string MarkerPath)
{
    /// <summary>Parses the arguments; null when a required one is missing or invalid.</summary>
    public static SupervisorOptions? Parse(IReadOnlyList<string> arguments)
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

        return new SupervisorOptions(
            watchPid.Value,
            Path.GetFullPath(heartbeat),
            Path.GetFullPath(exe),
            maxRestarts,
            windowSeconds,
            string.IsNullOrWhiteSpace(marker)
                ? Path.Combine(Path.GetDirectoryName(Path.GetFullPath(heartbeat)) ?? ".", SupervisorContract.ExitMarkerFileName)
                : Path.GetFullPath(marker));
    }
}