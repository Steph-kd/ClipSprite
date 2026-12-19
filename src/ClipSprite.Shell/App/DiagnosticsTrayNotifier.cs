using ClipSprite.Shell.Tray;

namespace ClipSprite.Shell.App;

/// <summary>
/// The tray balloon for the first automatic dump of the day (task M2-4D §3).
/// </summary>
/// <remarks>
/// Fires at most once per local calendar day: the first successful automatic
/// dump write shows the balloon, later ones the same day stay silent. The
/// marker file lives in the data root's <c>diagnostics</c> directory, named
/// <c>balloon-last-yyyyMMdd</c>, so a restart on the same day stays quiet too.
/// </remarks>
public sealed class DiagnosticsTrayNotifier
{
    /// <summary>The balloon text, verbatim from the task book §3.</summary>
    public const string BalloonText = "已保存诊断文件（不含剪贴板正文），可在 设置 → 数据 中查看或删除";

    private readonly ITrayIcon _tray;
    private readonly Action<string> _log;
    private readonly Func<DateTime> _now;
    private readonly string _markerDirectory;

    /// <summary>Creates the notifier.</summary>
    /// <param name="tray">The tray to show the balloon on.</param>
    /// <param name="log">The log sink.</param>
    /// <param name="markerDirectory">
    /// Where the once-per-day marker lives; normally
    /// <c>&lt;dataRoot&gt;\diagnostics</c>.
    /// </param>
    /// <param name="now">Test seam over the clock (local time).</param>
    public DiagnosticsTrayNotifier(
        ITrayIcon tray,
        Action<string> log,
        string? markerDirectory = null,
        Func<DateTime>? now = null)
    {
        _tray = tray ?? throw new ArgumentNullException(nameof(tray));
        _log = log ?? throw new ArgumentNullException(nameof(log));
        _markerDirectory = markerDirectory ?? string.Empty;
        _now = now ?? (() => DateTime.Now);
    }

    /// <summary>
    /// Called after an automatic dump write. Shows the balloon on the first
    /// success of the local day; silently accepts the rest. Without a marker
    /// directory nothing is shown at all — prefer fewer balloons over
    /// repeated ones (task M2-4D-R2 §3).
    /// </summary>
    public void OnDumpWritten(string dumpPath)
    {
        try
        {
            if (string.IsNullOrEmpty(_markerDirectory))
            {
                _log("diagnostics-balloon: marker-directory-missing, silent");
                return;
            }

            var today = _now().ToString("yyyyMMdd", System.Globalization.CultureInfo.InvariantCulture);
            var marker = Path.Combine(_markerDirectory, "balloon-last-" + today);
            try
            {
                Directory.CreateDirectory(_markerDirectory);
                if (File.Exists(marker))
                {
                    _log("diagnostics-balloon: already shown today, silent");
                    return;
                }

                File.WriteAllText(marker, today);
            }
            catch (Exception markerError)
            {
                // A failing marker must not spam balloons on every dump:
                // fail silent-and-logged, no balloon this time.
                _log("diagnostics-balloon: marker failed " + markerError.GetType().Name + ": " + markerError.Message);
                return;
            }

            ShowBalloon();
        }
        catch (Exception error)
        {
            _log("diagnostics-balloon: failed " + error.GetType().Name + ": " + error.Message);
        }
    }

    /// <summary>Shows the balloon. Separate for tests; does not touch the marker.</summary>
    public void ShowBalloon()
    {
        // The balloon rides the tray's NIF_INFO channel without touching the
        // warning state; trays advertise it through IInfoBalloonTray.
        if (_tray is IInfoBalloonTray capable)
        {
            capable.ShowInfoBalloon("ClipSprite", BalloonText);
            _log("diagnostics-balloon: shown");
        }
        else
        {
            _log("diagnostics-balloon: tray does not support info balloons");
        }
    }

    /// <summary>True when the day marker for today exists. Test seam.</summary>
    public bool HasShownTodayForTests()
    {
        var today = _now().ToString("yyyyMMdd", System.Globalization.CultureInfo.InvariantCulture);
        return File.Exists(Path.Combine(_markerDirectory, "balloon-last-" + today));
    }
}
