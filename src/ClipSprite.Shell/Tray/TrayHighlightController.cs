using System.Diagnostics;
using System.Globalization;

namespace ClipSprite.Shell.Tray;

/// <summary>
/// S7 (task M2-4F, reworked by R2 B-02): the tray icon's brief highlight.
/// </summary>
/// <remarks>
/// <para>
/// The previous round only posted a "show icon" message and logged a
/// highlight: the glyph never changed. This class owns the real swap - it
/// loads the highlight icon once, hands its handle to the caller's
/// <c>NIM_MODIFY</c>, schedules the restore, and puts the original handle back.
/// </para>
/// <para>
/// The Win32 calls (load, modify, timer, destroy) are injected as delegates so
/// the state machine is testable without a window, a tray thread or Explorer:
/// the production wiring lives in <see cref="ShellNotifyIconTray"/> and passes
/// <c>LoadImageW</c>, <c>Shell_NotifyIconW(NIM_MODIFY)</c>, <c>SetTimer</c> and
/// <c>DestroyIcon</c>. Nothing here pretends to succeed: a missing asset or a
/// failed load logs <c>tray: highlight-load-failed</c> and returns false.
/// </para>
/// </remarks>
internal sealed class TrayHighlightController : IDisposable
{
    /// <summary>Logged when the highlight cannot be loaded; never a fake success.</summary>
    internal const string LoadFailedLog = "tray: highlight-load-failed";

    private readonly string? _path;
    private readonly IntPtr _originalIcon;
    private readonly Action<IntPtr> _setIcon;
    private readonly Func<string, IntPtr> _loader;
    private readonly Action<IntPtr> _destroyer;
    private readonly Action<string>? _log;
    private IntPtr _highlightIcon;
    private Stopwatch? _clock;

    /// <param name="path">The highlight <c>.ico</c>, or null when none is deployed.</param>
    /// <param name="originalIcon">The handle the tray uses when not highlighting.</param>
    /// <param name="setIcon">Applies a handle to the tray icon (NIM_MODIFY).</param>
    /// <param name="loader">Loads the <c>.ico</c> (LoadImageW in production).</param>
    /// <param name="destroyer">Frees a highlight handle (DestroyIcon in production).</param>
    /// <param name="log">Log sink.</param>
    public TrayHighlightController(
        string? path,
        IntPtr originalIcon,
        Action<IntPtr> setIcon,
        Func<string, IntPtr> loader,
        Action<IntPtr> destroyer,
        Action<string>? log = null)
    {
        ArgumentNullException.ThrowIfNull(setIcon);
        ArgumentNullException.ThrowIfNull(loader);
        ArgumentNullException.ThrowIfNull(destroyer);
        _path = path;
        _originalIcon = originalIcon;
        _setIcon = setIcon;
        _loader = loader;
        _destroyer = destroyer;
        _log = log;
    }

    /// <summary>True between a successful <see cref="Highlight"/> and its restore.</summary>
    public bool IsActive { get; private set; }

    /// <summary>The handle currently installed as the tray icon's highlight.</summary>
    internal IntPtr HighlightIcon => _highlightIcon;

    /// <summary>
    /// Swaps in the highlight glyph and asks <paramref name="scheduleRestore"/>
    /// (SetTimer in production) to call <see cref="Restore"/> later.
    /// </summary>
    /// <returns>
    /// True only when the glyph was loaded and applied; false - after logging -
    /// when there is no asset or the load failed. False means nothing changed.
    /// </returns>
    public bool Highlight(int durationMs, Action<int> scheduleRestore)
    {
        ArgumentNullException.ThrowIfNull(scheduleRestore);
        if (string.IsNullOrEmpty(_path) || !File.Exists(_path))
        {
            _log?.Invoke(LoadFailedLog + " reason=no-asset");
            return false;
        }

        if (_highlightIcon == IntPtr.Zero)
        {
            _highlightIcon = _loader(_path);
            if (_highlightIcon == IntPtr.Zero)
            {
                _log?.Invoke(LoadFailedLog + " reason=load-returned-zero path=" + _path);
                return false;
            }
        }

        _setIcon(_highlightIcon);
        IsActive = true;
        _clock = Stopwatch.StartNew();
        scheduleRestore(durationMs);
        _log?.Invoke("tray: highlight " + durationMs.ToString(CultureInfo.InvariantCulture) + "ms");
        return true;
    }

    /// <summary>Puts the original glyph back. No-op when nothing was swapped in.</summary>
    public void Restore()
    {
        if (!IsActive)
        {
            return;
        }

        IsActive = false;
        _setIcon(_originalIcon);
        var elapsed = _clock?.ElapsedMilliseconds ?? 0;
        _clock = null;
        _log?.Invoke("tray: highlight-restored after=" + elapsed.ToString(CultureInfo.InvariantCulture) + "ms");
    }

    /// <summary>Frees the highlight handle. The icon itself belongs to the tray.</summary>
    public void Dispose()
    {
        if (_highlightIcon == IntPtr.Zero)
        {
            return;
        }

        try
        {
            _destroyer(_highlightIcon);
        }
        catch (Exception)
        {
            // Teardown; a failed destroy must not stop the tray from exiting.
        }

        _highlightIcon = IntPtr.Zero;
        IsActive = false;
    }
}
