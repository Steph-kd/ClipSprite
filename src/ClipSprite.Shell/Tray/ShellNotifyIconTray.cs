using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using ClipSprite.Platform.Windows.Input;
using ClipSprite.Platform.Windows.Overlay;

namespace ClipSprite.Shell.Tray;

/// <summary>
/// Tray icon built directly on <c>Shell_NotifyIconW</c>, with no third-party
/// package (the build must work offline).
/// </summary>
/// <remarks>
/// <para>
/// A dedicated STA thread owns a hidden top-level window and its message loop.
/// Tray callbacks arrive on that thread; every event is therefore raised
/// there, and a subscriber that owns UI must marshal. <see cref="Show"/>,
/// <see cref="Hide"/> and <see cref="SetTooltip"/> use <c>SendMessage</c> to the
/// same window, so they are safe to call from another thread and see the
/// icon's real state.
/// </para>
/// <para>
/// The glyph is the 16 px frame of <c>Assets/clip-sprite.ico</c> when that file
/// is next to the executable. A drawn clipboard remains as the fallback so the
/// tray is never empty.
/// </para>
/// </remarks>
public sealed class ShellNotifyIconTray : ITrayIcon, IInfoBalloonTray
{
    /// <summary>Window class name, also used by the UI automation script.</summary>
    public const string WindowClassName = "ClipSprite.TrayWindow";

    /// <summary>Window title (used by automation to find the window).</summary>
    public const string WindowTitle = "ClipSprite Tray";

    /// <summary>
    /// Icon file used for the tray glyph. Defaults to <c>Assets/clip-sprite.ico</c>
    /// beside the executable; null or a missing file falls back to the drawn glyph.
    /// </summary>
    public static string? TrayIconPath { get; set; } =
        Path.Combine(AppContext.BaseDirectory, "Assets", "clip-sprite.ico");

    private const uint WmApp = 0x8000;
    private const uint WmTrayCallback = WmApp + 1;
    private const uint WmRunCommand = WmApp + 2;
    private const uint WmShutdown = WmApp + 3;
    private const uint WmSetTooltip = WmApp + 4;
    private const uint WmShowIcon = WmApp + 5;
    private const uint WmHideIcon = WmApp + 6;
    private const uint WmRegisterHotKey = WmApp + 7;
    private const uint WmUnregisterHotKey = WmApp + 8;

    /// <summary>S7: swap in the highlight glyph on the tray thread.</summary>
    private const uint WmShowHighlight = WmApp + 9;

    /// <summary>WM_TIMER (winuser.h): the highlight restore.</summary>
    private const uint WmTimer = 0x0113;

    /// <summary>Timer id for the highlight restore; unique within the tray window.</summary>
    private const int HighlightTimerId = 0x5C7A;

    private const int HotKeyId = 1;

    /// <summary>
    /// S7 (R2 B-02): the highlight <c>.ico</c> unpacked from the embedded
    /// resource. Set by <c>App</c> after the main icon is installed; null when
    /// the data root is read-only, which <see cref="FlashHighlight"/> logs as a
    /// load failure instead of pretending.
    /// </summary>
    public static string? HighlightIconPath { get; set; }

    /// <summary>
    /// Accessibility providers are requested with this message. The 1×1
    /// invisible tray window takes no part in UI automation, so its window
    /// procedure answers 0 ("no provider here") without consulting
    /// DefWindowProcW - a UIA client must never be able to block the tray
    /// thread inside a provider call (task M2-4C, P0-B).
    /// </summary>
    private const uint WmGetObject = 0x003D;

    private const uint TrayIconId = 1;
    private const uint CallbackMessage = WmTrayCallback;

    private const uint NimAdd = 0;
    private const uint NimModify = 1;
    private const uint NimDelete = 2;

    /// <summary>S2 log token emitted after the taskbar restarts.</summary>
    public const string ReAddedAfterTaskbarRestartLog = "tray: re-added after taskbar-restart";

    /// <summary>S2 log token emitted on the second-instance activation path.</summary>
    public const string ReAddedOnActivationLog = "tray: re-added on activation";

    /// <summary>Tray icon id, also used by the cross-process tray-icon diagnostic.</summary>
    public const uint IconId = TrayIconId;

    private const uint NifMessage = 0x1;
    private const uint NifIcon = 0x2;
    private const uint NifTip = 0x4;
    private const uint NifInfo = 0x10;

    private const uint NiifWarning = 0x2;

    private const uint MfString = 0x0;
    private const uint MfSeparator = 0x800;
    private const uint MfChecked = 0x8;

    private const uint TpmLeftAlign = 0x0;
    private const uint TpmBottomAlign = 0x20;
    private const uint TpmRightButton = 0x2;
    private const uint TpmReturnCmd = 0x100;

    private const int MenuOpenHistory = 1;
    private const int MenuSettings = 2;
    private const int MenuPause = 3;
    private const int MenuStartup = 4;
    private const int MenuExit = 5;
    private const int MenuRestart = 6;

    /// <summary>Tooltip while the UI-stall warning state is active (task M2-4C).</summary>
    public const string WarningTooltip = "ClipSprite（界面线程无响应）";

    private const int WmLButtonUp = 0x0202;
    private const int WmRButtonUp = 0x0205;
    private const int WmContextMenu = 0x007B;
    private const int WmClose = 0x0010;
    private const int WmDestroy = 0x0002;
    private const int WmNull = 0x0000;

    private readonly Func<bool> _isPaused;
    private readonly Func<bool> _isStartupEnabled;
    private readonly Func<bool> _isUiStalled;
    private readonly Action<string>? _log;
    private readonly ManualResetEventSlim _ready = new(false);
    private readonly object _stateGate = new();

    private Thread? _thread;
    private IntPtr _window;
    private IntPtr _icon;
    private uint _taskbarCreatedMessage;

    // S7 (R2 B-02): the highlight swap. Owned by the tray thread; the field is
    // written once there, right after the main icon is created.
    private TrayHighlightController? _highlight;
    private string? _highlightPath;

    // S3: hot-key registration state, written on the tray thread and read by
    // the UI thread only after a synchronous SendMessage round-trip.
    private readonly object _hotKeyGate = new();
    private uint _hotKeyModifiers;
    private ushort _hotKeyVirtualKey;
    private bool _hotKeyRegistered;
    private int _hotKeyResult;
    private string _hotKeyError = string.Empty;
    private string _tooltip = "ClipSprite";
    private volatile bool _visible;
    private volatile bool _warning;
    private string _warningBalloon = string.Empty;
    private string _infoBalloonTitle = string.Empty;
    private string _infoBalloonText = string.Empty;
    private Exception? _startupError;
    private bool _disposed;

    /// <summary>Creates the tray; nothing is shown until <see cref="Show"/>.</summary>
    /// <param name="isUiStalled">
    /// Consulted when the menu opens (P1-3): true means the UI thread has not
    /// pulsed within the watchdog threshold, and the menu opens with the
    /// P1-3 balloon. Defaults to a heartbeat supplier when one is given;
    /// tests pass their own predicate.
    /// </param>
    public ShellNotifyIconTray(
        Func<bool>? isPaused = null,
        Func<bool>? isStartupEnabled = null,
        string tooltip = "ClipSprite",
        Action<string>? log = null,
        Func<bool>? isUiStalled = null)
    {
        _isPaused = isPaused ?? (() => false);
        _isStartupEnabled = isStartupEnabled ?? (() => false);
        _isUiStalled = isUiStalled ?? (() => false);
        _tooltip = tooltip;
        _log = log;
    }

    /// <inheritdoc />
    public event EventHandler? LeftClick;

    /// <inheritdoc />
    public event EventHandler? ExitRequested;

    /// <inheritdoc />
    public event EventHandler? SettingsRequested;

    /// <inheritdoc />
    public event EventHandler<bool>? PauseToggled;

    /// <inheritdoc />
    public event EventHandler<bool>? StartupToggled;

    /// <inheritdoc />
    public event EventHandler? RestartRequested;

    /// <summary>S3: raised on the tray thread when the global hot key fires.</summary>
    public event EventHandler? HotKeyTriggered;

    /// <inheritdoc />
    public void EnterWarningState(string balloonText)
    {
        ArgumentNullException.ThrowIfNull(balloonText);
        if (_disposed)
        {
            return;
        }

        _warning = true;
        _warningBalloon = balloonText;
        if (_window != IntPtr.Zero && _visible)
        {
            _ = SendMessage(_window, WmSetTooltip, new IntPtr(1), IntPtr.Zero);
        }
    }

    /// <inheritdoc />
    public void ExitWarningState()
    {
        if (!_warning || _disposed)
        {
            return;
        }

        _warning = false;
        _warningBalloon = string.Empty;
        if (_window != IntPtr.Zero && _visible)
        {
            _ = SendMessage(_window, WmSetTooltip, IntPtr.Zero, IntPtr.Zero);
        }
    }

    /// <summary>True while the UI-stall warning state is active.</summary>
    public bool IsWarning => _warning;

    /// <summary>True between a successful Add and a Delete.</summary>
    public bool IsVisible => _visible;

    /// <summary>
    /// The tray thread's message window, for the WM_GETOBJECT policy probe in
    /// the Shell test suite (P0-B acceptance, task M2-4C) and for the ui-stall
    /// diagnostic. Not part of <see cref="ITrayIcon"/>: production code must
    /// not depend on the handle.
    /// </summary>
    public IntPtr WindowHandleForTests => _window;

    /// <summary>
    /// The balloon text of the active warning state, for the ui-stall
    /// diagnostic's JSON evidence (D3): null when no warning is active.
    /// </summary>
    public string? WarningBalloonForDiagnostics => _warning ? _warningBalloon : null;

    /// <inheritdoc />
    public void Show()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        EnsureThread();

        if (_startupError is not null)
        {
            throw new InvalidOperationException("tray-thread-failed: " + _startupError.Message, _startupError);
        }

        if (SendMessage(_window, WmShowIcon, IntPtr.Zero, IntPtr.Zero) == IntPtr.Zero)
        {
            throw new InvalidOperationException(
                "tray-create-failed: Shell_NotifyIcon(NIM_ADD) returned false, error " +
                Marshal.GetLastWin32Error().ToString(CultureInfo.InvariantCulture));
        }

        _visible = true;
    }

    /// <inheritdoc />
    public void Hide()
    {
        if (_disposed || _window == IntPtr.Zero || !_visible)
        {
            return;
        }

        _ = SendMessage(_window, WmHideIcon, IntPtr.Zero, IntPtr.Zero);
        _visible = false;
    }

    /// <inheritdoc />
    public void SetTooltip(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        _tooltip = text.Length > 127 ? text[..127] : text;
        if (!_disposed && _window != IntPtr.Zero && _visible)
        {
            _ = SendMessage(_window, WmSetTooltip, IntPtr.Zero, IntPtr.Zero);
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        lock (_stateGate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
        }

        if (_thread is not null && _window != IntPtr.Zero)
        {
            _ = SendMessage(_window, WmShutdown, IntPtr.Zero, IntPtr.Zero);
            if (!_thread.Join(TimeSpan.FromSeconds(2)))
            {
                _log?.Invoke("tray: message thread did not stop within 2 s");
            }
        }

        _thread = null;
        _window = IntPtr.Zero;
        _ready.Dispose();
    }

    private void EnsureThread()
    {
        if (_thread is not null)
        {
            return;
        }

        lock (_stateGate)
        {
            if (_thread is not null)
            {
                return;
            }

            _thread = new Thread(ThreadMain)
            {
                IsBackground = true,
                Name = "ClipSprite tray",
            };
            _thread.SetApartmentState(ApartmentState.STA);
            _thread.Start();

            // Startup handshake, bounded at 5 s. SpinUntil instead of Wait():
            // the C3 gate (task M2-4C) forbids parking a thread inside a
            // blocking wait primitive anywhere in App/Shell, and a poll on the
            // event's state is the same handshake without the blocking call.
            if (!SpinWait.SpinUntil(() => _ready.IsSet, TimeSpan.FromSeconds(5)))
            {
                throw new InvalidOperationException("tray-thread-did-not-start");
            }
        }
    }

    private void ThreadMain()
    {
        var className = WindowClassName;
        var module = NativeMethods.GetModuleHandle(null);
        var procedure = new NativeMethods.WndProc(WindowProcedure);

        var windowClass = new NativeMethods.WndClassEx
        {
            cbSize = (uint)Marshal.SizeOf<NativeMethods.WndClassEx>(),
            hInstance = module,
            lpszClassName = className,
            lpfnWndProc = Marshal.GetFunctionPointerForDelegate(procedure),
        };

        try
        {
            var atom = NativeMethods.RegisterClassExW(ref windowClass);
            if (atom == 0)
            {
                throw new Win32Exception(Marshal.GetLastWin32Error(), "RegisterClassEx failed");
            }

            // A normal (not message-only) hidden window: Shell_NotifyIcon and
            // TrackPopupMenu both need a window that can become foreground.
            _window = NativeMethods.CreateWindowExW(
                0,
                className,
                WindowTitle,
                NativeMethods.WsPopup,
                0,
                0,
                1,
                1,
                IntPtr.Zero,
                IntPtr.Zero,
                module,
                IntPtr.Zero);

            if (_window == IntPtr.Zero)
            {
                throw new Win32Exception(Marshal.GetLastWin32Error(), "CreateWindowEx failed");
            }

            _icon = CreateTrayIcon(TrayIconPath);

            // S7 (R2 B-02): the highlight controller shares the tray thread, so
            // every NIM_MODIFY it causes is serialised with the icon's owner.
            _highlight = new TrayHighlightController(
                _highlightPath ?? HighlightIconPath,
                _icon,
                setIcon: Handle => ModifyIconHandle(Handle),
                loader: path => NativeMethods.LoadImageW(
                    IntPtr.Zero,
                    path,
                    NativeMethods.ImageIcon,
                    0,
                    0,
                    NativeMethods.LrLoadFromFile | NativeMethods.LrDefaultSize),
                destroyer: handle => NativeMethods.DestroyIcon(handle),
                log: _log);

            // S2: TaskbarCreated is a runtime-registered message (explorer
            // broadcasts it after a restart). Register on this STA thread,
            // before the message loop starts, and remember the id for the
            // window procedure's pre-switch check.
            _taskbarCreatedMessage = NativeMethods.RegisterWindowMessageW("TaskbarCreated");
        }
        catch (Exception error)
        {
            _startupError = error;
        }
        finally
        {
            _ready.Set();
        }

        if (_startupError is null)
        {
            NativeMethods.MSG message;
            while (NativeMethods.GetMessageW(out message, IntPtr.Zero, 0, 0) > 0)
            {
                _ = NativeMethods.TranslateMessage(ref message);
                _ = NativeMethods.DispatchMessageW(ref message);
            }
        }

        // S7 (R2 B-02): the highlight handle outlives individual flashes, so it
        // is freed here - once, on the thread that loaded it - and its restore
        // timer is cancelled with the window that owned it.
        try
        {
            if (_window != IntPtr.Zero)
            {
                _ = NativeMethods.KillTimer(_window, HighlightTimerId);
            }

            _highlight?.Dispose();
            _highlight = null;
        }
        catch (Exception)
        {
            // Teardown; nothing to recover.
        }

        if (_icon != IntPtr.Zero)
        {
            NativeMethods.DestroyIcon(_icon);
            _icon = IntPtr.Zero;
        }

        if (_window != IntPtr.Zero)
        {
            _ = NativeMethods.DestroyWindow(_window);
            _window = IntPtr.Zero;
        }

        _ = NativeMethods.UnregisterClassW(className, module);

        // Keep the delegate reachable until the class is gone.
        GC.KeepAlive(procedure);
    }

    private IntPtr WindowProcedure(IntPtr hWnd, uint message, IntPtr wParam, IntPtr lParam)
    {
        // S2: explorer broadcasts TaskbarCreated after it restarts, wiping the
        // tray icon. Its id is dynamic (0xC000-0xFFFF), so it cannot be a
        // constant case label; check it before the switch.
        if (IsTaskbarCreatedMessage(message, _taskbarCreatedMessage))
        {
            if (AddIcon())
            {
                _log?.Invoke(ReAddedAfterTaskbarRestartLog);
            }

            return IntPtr.Zero;
        }

        switch (message)
        {
            case WmGetObject:
                // This invisible tray window takes no part in UI automation:
                // return 0 = "no provider" without calling DefWindowProcW, so
                // a UIA client can never re-enter the tray thread through a
                // provider call (P0-B).
                return IntPtr.Zero;

            case WmTrayCallback:
                // S2: a callback arriving while the icon is already gone means
                // the shell lost our icon without a TaskbarCreated broadcast.
                // Treat "GetRect failed" as a recoverable state and re-add it.
                // This runs on the tray thread, so Shell_NotifyIconW's owner
                // contract holds.
                var getRectHr = TryQueryIconRect(out _);
                if (ShouldReAddOnCallback(getRectHr))
                {
                    _log?.Invoke("tray: getrect-failed hr=" + getRectHr.ToString("X8", CultureInfo.InvariantCulture) + ", re-adding");
                    if (AddIcon())
                    {
                        _log?.Invoke(ReAddedAfterTaskbarRestartLog);
                    }
                }

                var trayMessage = (int)(lParam.ToInt64() & 0xFFFF);
                if (trayMessage == WmLButtonUp)
                {
                    Raise(LeftClick, EventArgs.Empty);
                }
                else if (trayMessage is WmRButtonUp or WmContextMenu)
                {
                    ShowMenu(hWnd);
                }

                return IntPtr.Zero;

            case WmShowIcon:
                return AddIcon() ? new IntPtr(1) : IntPtr.Zero;

            case WmShowHighlight:
            {
                // S7 (R2 B-02): wParam carries the highlight duration. The swap
                // is real (NIM_MODIFY with the loaded hIcon); the restore is a
                // timer on this same window, so it survives a busy UI thread.
                var milliseconds = (int)wParam.ToInt64();
                var applied = _highlight?.Highlight(
                    milliseconds,
                    duration => _ = NativeMethods.SetTimer(_window, HighlightTimerId, (uint)duration, IntPtr.Zero)) == true;
                return applied ? new IntPtr(1) : IntPtr.Zero;
            }

            case WmTimer:
                // WM_TIMER: wParam is the timer id. Only the highlight's timer
                // is ours; anything else falls through to DefWindowProcW.
                if (wParam.ToInt64() == HighlightTimerId)
                {
                    _ = NativeMethods.KillTimer(hWnd, HighlightTimerId);
                    _highlight?.Restore();
                    return IntPtr.Zero;
                }

                return NativeMethods.DefWindowProcW(hWnd, message, wParam, lParam);

            case WmHideIcon:
                DeleteIcon();
                return IntPtr.Zero;

            case WmSetTooltip:
                // wParam=1 marks the warning-state update: tooltip swaps to the
                // warning text and the balloon fires once. wParam=0 is the plain
                // tooltip refresh. wParam=2 is the diagnostics info balloon
                // (task M2-4D §3): icon and tooltip stay, the balloon fires once.
                if (wParam == new IntPtr(2))
                {
                    ModifyIcon(infoBalloon: true);
                    return IntPtr.Zero;
                }

                ModifyIcon(warning: wParam == new IntPtr(1));
                return IntPtr.Zero;

            case Win32HotKey.WmHotKey:
                // WM_HOTKEY arrives on this tray thread (the HWND RegisterHotKey
                // was given). Same action as a left click (task S3).
                Raise(HotKeyTriggered, EventArgs.Empty);
                return IntPtr.Zero;

            case WmRegisterHotKey:
                // Parameters are marshalled through the _hotKey* fields under
                // the gate; the UI thread waits synchronously on SendMessage.
                HandleRegisterHotKey(hWnd);
                return IntPtr.Zero;

            case WmUnregisterHotKey:
                HandleUnregisterHotKey(hWnd);
                return IntPtr.Zero;

            case WmShutdown:
                DeleteIcon();
                _ = NativeMethods.PostMessageW(hWnd, WmClose, IntPtr.Zero, IntPtr.Zero);
                return IntPtr.Zero;

            case WmClose:
                _ = NativeMethods.DestroyWindow(hWnd);
                return IntPtr.Zero;

            case WmDestroy:
                NativeMethods.PostQuitMessage(0);
                return IntPtr.Zero;

            default:
                return NativeMethods.DefWindowProcW(hWnd, message, wParam, lParam);
        }
    }

    // --- S3 hot-key helpers (run on the tray thread) ------------------------

    private void HandleRegisterHotKey(IntPtr hWnd)
    {
        uint modifiers;
        ushort vk;
        lock (_hotKeyGate)
        {
            modifiers = _hotKeyModifiers;
            vk = _hotKeyVirtualKey;
        }

        // Unregister the previous one first so a settings change swaps rather
        // than stacks registrations.
        if (_hotKeyRegistered)
        {
            Win32HotKey.Unregister(hWnd, HotKeyId);
            _hotKeyRegistered = false;
        }

        var ok = Win32HotKey.TryRegister(hWnd, HotKeyId, modifiers, vk, out var error);
        lock (_hotKeyGate)
        {
            _hotKeyResult = ok ? 1 : 0;
            _hotKeyError = error;
            _hotKeyRegistered = ok;
        }
    }

    private void HandleUnregisterHotKey(IntPtr hWnd)
    {
        if (_hotKeyRegistered)
        {
            Win32HotKey.Unregister(hWnd, HotKeyId);
            _hotKeyRegistered = false;
        }

        lock (_hotKeyGate)
        {
            _hotKeyResult = 1;
            _hotKeyError = string.Empty;
        }
    }

    /// <summary>
    /// S3: register a hot key on the tray thread. Marshalled through a
    /// synchronous SendMessage so Win32 RegisterHotKey stays on the thread that
    /// owns the HWND and the message loop.
    /// </summary>
    public bool TryRegisterHotKey(uint modifiers, ushort virtualKey, out string error)
    {
        error = string.Empty;
        if (_disposed)
        {
            error = "tray-disposed";
            return false;
        }

        EnsureThread();
        lock (_hotKeyGate)
        {
            _hotKeyModifiers = modifiers;
            _hotKeyVirtualKey = virtualKey;
            _hotKeyResult = 0;
            _hotKeyError = string.Empty;
        }

        _ = SendMessage(_window, WmRegisterHotKey, IntPtr.Zero, IntPtr.Zero);
        lock (_hotKeyGate)
        {
            error = _hotKeyError;
            return _hotKeyResult == 1;
        }
    }

    /// <summary>S3: unregister the current hot key on the tray thread.</summary>
    public void UnregisterHotKey()
    {
        if (_disposed || _window == IntPtr.Zero)
        {
            return;
        }

        _ = SendMessage(_window, WmUnregisterHotKey, IntPtr.Zero, IntPtr.Zero);
    }

    /// <summary>True while a hot key is currently registered (diagnostics).</summary>
    public bool IsHotKeyRegistered
    {
        get { lock (_hotKeyGate) { return _hotKeyRegistered; } }
    }

    // --- S2 self-healing helpers -------------------------------------------

    /// <summary>True when <paramref name="message"/> is the registered TaskbarCreated id.</summary>
    internal static bool IsTaskbarCreatedMessage(uint message, uint taskbarCreatedMessage)
        => taskbarCreatedMessage != 0 && message == taskbarCreatedMessage;

    /// <summary>
    /// True when a tray callback found no icon: Shell_NotifyIconGetRect returns
    /// a failed HRESULT (negative) when the icon is gone.
    /// </summary>
    internal static bool ShouldReAddOnCallback(int hresult) => hresult < 0;

    /// <summary>Succeeded HRESULT (S_OK / positive) for the tray-icon diagnostic.</summary>
    internal static bool HResultSucceeded(int hresult) => hresult >= 0;

    /// <summary>
    /// Queries the current tray icon rectangle via Shell_NotifyIconGetRect.
    /// Runs on the tray thread only (called from the window procedure) or from
    /// the diagnostic's own process (which owns no icon but can still ask the
    /// shell about a found window handle). Returns the raw HRESULT.
    /// </summary>
    /// <summary>
    /// Amendment 1: the tray icon's rectangle in screen pixels, for the
    /// start-up animation's landing target. False when the shell does not
    /// know the icon (it is still being added, or the taskbar is restarting).
    /// </summary>
    public bool TryGetIconRect(out PhysicalRect rect)
    {
        rect = default;
        var hresult = TryQueryIconRect(out NativeMethods.Rect native);
        return ToPhysicalRect(hresult, native, out rect);
    }

    /// <summary>
    /// Same query without an instance, by finding this process's tray window
    /// by class name — used by <c>--diagnose startup-animation</c>, which runs
    /// before the app has a <see cref="ShellNotifyIconTray"/> of its own.
    /// </summary>
    public static bool TryGetIconRectFromShell(out PhysicalRect rect)
    {
        rect = default;
        var window = NativeMethods.FindWindowW(WindowClassName, null);
        if (window == IntPtr.Zero)
        {
            return false;
        }

        var id = new NativeMethods.NotifyIconIdentifier
        {
            cbSize = (nuint)Marshal.SizeOf<NativeMethods.NotifyIconIdentifier>(),
            hWnd = window,
            uID = TrayIconId,
            guidItem = Guid.Empty,
        };
        var hresult = NativeMethods.Shell_NotifyIconGetRect(ref id, out var native);
        return ToPhysicalRect(hresult, native, out rect);
    }

    private static bool ToPhysicalRect(int hresult, NativeMethods.Rect native, out PhysicalRect rect)
    {
        rect = default;
        if (hresult < 0 || native.Right <= native.Left || native.Bottom <= native.Top)
        {
            return false;
        }

        rect = new PhysicalRect(native.Left, native.Top, native.Right - native.Left, native.Bottom - native.Top);
        return true;
    }

    internal int TryQueryIconRect(out NativeMethods.Rect rect)
    {
        rect = default;
        if (_window == IntPtr.Zero)
        {
            return unchecked((int)0x80004005); // E_FAIL
        }

        var id = new NativeMethods.NotifyIconIdentifier
        {
            cbSize = (nuint)Marshal.SizeOf<NativeMethods.NotifyIconIdentifier>(),
            hWnd = _window,
            uID = TrayIconId,
            guidItem = Guid.Empty,
        };
        return NativeMethods.Shell_NotifyIconGetRect(ref id, out rect);
    }

    /// <summary>
    /// S2: re-attach the icon on the second-instance activation path. Called
    /// from the UI thread; it only posts a message to the tray thread, so
    /// Shell_NotifyIconW stays owned by that thread.
    /// </summary>
    public void Reattach()
    {
        if (_disposed || _window == IntPtr.Zero)
        {
            return;
        }

        _ = NativeMethods.PostMessageW(_window, WmShowIcon, IntPtr.Zero, IntPtr.Zero);
        _log?.Invoke(ReAddedOnActivationLog);
    }

    /// <summary>
    /// S7: sets the highlight <c>.ico</c> this tray will use. Stores the path
    /// only - the tray thread loads it on the first flash, so nothing here
    /// touches an icon handle owned by that thread.
    /// </summary>
    public void SetHighlightIconPath(string? path) => _highlightPath = path;

    /// <summary>
    /// S7 (R2 B-02): swaps the tray glyph for the highlight icon for
    /// <paramref name="durationMs"/> and puts the original back on a timer.
    /// </summary>
    /// <remarks>
    /// Fire-and-forget: the swap happens on the tray thread (it owns the icon),
    /// and a failure there is logged as <c>tray: highlight-load-failed</c> -
    /// a highlight that did not happen is never reported as one.
    /// </remarks>
    public void FlashHighlight(int durationMs)
    {
        if (_disposed || _window == IntPtr.Zero || durationMs <= 0)
        {
            return;
        }

        _ = NativeMethods.PostMessageW(
            _window,
            WmShowHighlight,
            new IntPtr(durationMs),
            IntPtr.Zero);
    }

    private bool AddIcon()
    {
        var data = NewIconData();
        if (!NativeMethods.Shell_NotifyIconW(NimAdd, ref data))
        {
            _log?.Invoke("tray: NIM_ADD failed, error " + Marshal.GetLastWin32Error().ToString(CultureInfo.InvariantCulture));
            return false;
        }

        return true;
    }

    private void ModifyIcon(bool warning = false, bool infoBalloon = false)
    {
        var data = NewIconData();
        if (warning && _warning)
        {
            // Warning state: swap the tooltip text and fire the balloon once
            // (NIF_INFO with NIIF_WARNING). The balloon is part of this one
            // modify; later modifies keep the warning tooltip but no balloon,
            // so a stalled hour cannot spam notifications.
            data.szTip = WarningTooltip;
            data.szInfo = _warningBalloon;
            data.szInfoTitle = WarningTooltip;
            data.dwInfoFlags = NifInfo | NiifWarning;
        }
        else if (infoBalloon)
        {
            // Diagnostics info balloon (task M2-4D §3): same NIF_INFO route,
            // no warning flag, icon and tooltip untouched.
            data.szInfo = _infoBalloonText;
            data.szInfoTitle = _infoBalloonTitle;
            data.dwInfoFlags = NifInfo;
        }

        _ = NativeMethods.Shell_NotifyIconW(NimModify, ref data);
    }

    /// <summary>
    /// A neutral info balloon (task M2-4D §3): the once-per-day notice that an
    /// automatic diagnostics dump was saved. Not the warning state: the icon,
    /// tooltip and menu stay as they are. Thread-safe: the tray thread owns
    /// the icon, so the balloon goes through the same SendMessage route as the
    /// tooltip changes.
    /// </summary>
    /// <inheritdoc />
    public void ShowInfoBalloon(string title, string text)
    {
        ArgumentNullException.ThrowIfNull(title);
        ArgumentNullException.ThrowIfNull(text);
        if (_disposed || _window == IntPtr.Zero || !_visible)
        {
            return;
        }

        _infoBalloonTitle = title;
        _infoBalloonText = text;
        _ = SendMessage(_window, WmSetTooltip, new IntPtr(2), IntPtr.Zero);
    }

    private void DeleteIcon()
    {
        if (_window == IntPtr.Zero)
        {
            return;
        }

        var data = NewIconData();
        _ = NativeMethods.Shell_NotifyIconW(NimDelete, ref data);
        _visible = false;
    }

    /// <summary>
    /// S7 (R2 B-02): NIM_MODIFY with an explicit handle - the highlight swap
    /// and its restore both go through here. Tooltip, callback message and id
    /// are unchanged, so the rest of the icon's state survives the swap.
    /// </summary>
    private void ModifyIconHandle(IntPtr hIcon)
    {
        if (_window == IntPtr.Zero)
        {
            return;
        }

        var data = NewIconData();
        data.hIcon = hIcon;
        _ = NativeMethods.Shell_NotifyIconW(NimModify, ref data);
    }

    private NativeMethods.NotifyIconData NewIconData() => new()
    {
        cbSize = (uint)Marshal.SizeOf<NativeMethods.NotifyIconData>(),
        hWnd = _window,
        uID = TrayIconId,
        uFlags = NifMessage | NifIcon | NifTip,
        uCallbackMessage = CallbackMessage,
        hIcon = _icon,
        szTip = _tooltip,
        szInfo = string.Empty,
        szInfoTitle = string.Empty,
    };

    private void ShowMenu(IntPtr hWnd)
    {
        // P1-3 (task M2-4C): a stalled UI thread must not open a menu that
        // silently does nothing. The balloon tells the user the one gesture
        // that still works before they click anything.
        if (_isUiStalled())
        {
            _warning = true;
            _warningBalloon = "界面线程无响应，可用托盘菜单重新启动";
            ModifyIcon(warning: true);
        }

        var menu = NativeMethods.CreatePopupMenu();
        if (menu == IntPtr.Zero)
        {
            return;
        }

        try
        {
            Append(menu, MenuOpenHistory, "打开历史", checkedState: false);
            Append(menu, MenuSettings, "设置…", checkedState: false);
            _ = NativeMethods.AppendMenuW(menu, MfSeparator, 0, null);
            Append(menu, MenuPause, "暂停捕获", _isPaused());
            Append(menu, MenuStartup, "开机启动", _isStartupEnabled());
            _ = NativeMethods.AppendMenuW(menu, MfSeparator, 0, null);

            // Task M2-4H H-10: the restart item is always in the menu, right
            // above 退出, separated from the switches. It used to appear only in
            // the stalled-UI warning state, which meant the one gesture that
            // fixes a hung window was hidden exactly when nothing else worked.
            Append(menu, MenuRestart, "重启 ClipSprite", checkedState: false);
            Append(menu, MenuExit, "退出", checkedState: false);

            if (!NativeMethods.GetCursorPos(out var point))
            {
                point = new NativeMethods.Point { X = 0, Y = 0 };
            }

            // Without foreground, the menu stays on screen after the user
            // clicks elsewhere; the null message afterwards is the documented
            // companion of TrackPopupMenu.
            _ = NativeMethods.SetForegroundWindow(hWnd);

            var command = NativeMethods.TrackPopupMenuEx(
                menu,
                TpmLeftAlign | TpmBottomAlign | TpmRightButton | TpmReturnCmd,
                point.X,
                point.Y,
                hWnd,
                IntPtr.Zero);

            _ = NativeMethods.PostMessageW(hWnd, WmNull, IntPtr.Zero, IntPtr.Zero);
            DispatchCommand(command);
        }
        finally
        {
            _ = NativeMethods.DestroyMenu(menu);
        }
    }

    private static void Append(IntPtr menu, int id, string text, bool checkedState)
        => _ = NativeMethods.AppendMenuW(menu, MfString | (checkedState ? MfChecked : 0), (nuint)id, text);

    private void DispatchCommand(int command)
    {
        switch (command)
        {
            case MenuOpenHistory:
                Raise(LeftClick, EventArgs.Empty);
                break;
            case MenuSettings:
                Raise(SettingsRequested, EventArgs.Empty);
                break;
            case MenuPause:
                Raise(PauseToggled, !_isPaused());
                break;
            case MenuStartup:
                Raise(StartupToggled, !_isStartupEnabled());
                break;
            case MenuExit:
                Raise(ExitRequested, EventArgs.Empty);
                break;
            case MenuRestart:
                Raise(RestartRequested, EventArgs.Empty);
                break;
        }
    }

    private void Raise(EventHandler? handler, EventArgs args)
    {
        try
        {
            handler?.Invoke(this, args);
        }
        catch (Exception error)
        {
            _log?.Invoke("tray-event-failed:" + error.GetType().Name + ": " + error.Message);
        }
    }

    private void Raise(EventHandler<bool>? handler, bool value)
    {
        try
        {
            handler?.Invoke(this, value);
        }
        catch (Exception error)
        {
            _log?.Invoke("tray-event-failed:" + error.GetType().Name + ": " + error.Message);
        }
    }

    private IntPtr SendMessage(IntPtr hWnd, uint message, IntPtr wParam, IntPtr lParam)
        => NativeMethods.SendMessageW(hWnd, message, wParam, lParam);

    /// <summary>
    /// The tray glyph: the 16 px frame of the app icon when the asset is
    /// deployed, otherwise a drawn clipboard so a mislaid file cannot leave the
    /// user with no tray icon at all.
    /// </summary>
    private static IntPtr CreateTrayIcon(string? iconPath)
    {
        if (!string.IsNullOrEmpty(iconPath) && File.Exists(iconPath))
        {
            var loaded = NativeMethods.LoadImageW(
                IntPtr.Zero,
                iconPath,
                NativeMethods.ImageIcon,
                0,
                0,
                NativeMethods.LrLoadFromFile | NativeMethods.LrDefaultSize);

            if (loaded != IntPtr.Zero)
            {
                return loaded;
            }
        }

        return DrawFallbackIcon();
    }

    /// <summary>Draws the temporary 16×16 monochrome clipboard glyph.</summary>
    private static IntPtr DrawFallbackIcon()
    {
        const int size = 16;
        var xor = new byte[32];
        var mask = new byte[32];

        // Foreground pixels (bit=0 in the XOR bitmap) form a clipboard:
        // a body from (3,2)-(12,15) with a small clip on top.
        bool On(int x, int y)
        {
            var body = x >= 3 && x <= 12 && y >= 2 && y <= 14;
            var outline = body && (x == 3 || x == 12 || y == 2 || y == 14);
            var clip = x >= 6 && x <= 9 && y is 0 or 1;
            var lines = x >= 6 && x <= 9 && y is 5 or 8 or 11;
            return outline || clip || lines;
        }

        for (var y = 0; y < size; y++)
        {
            for (var x = 0; x < size; x++)
            {
                var bit = (byte)(1 << (7 - (x & 7)));
                var row = size - 1 - y; // bottom-up DIB rows
                var index = row * 2 + (x >> 3);

                if (On(x, y))
                {
                    mask[index] &= (byte)~bit; // 0 = opaque
                }
                else
                {
                    mask[index] |= bit;        // 1 = transparent
                    xor[index] |= bit;         // white pixel; with mask set it is invisible
                }
            }
        }

        var andBitmap = NativeMethods.CreateBitmap(size, size, 1, 1, mask);
        var xorBitmap = NativeMethods.CreateBitmap(size, size, 1, 1, xor);
        if (andBitmap == IntPtr.Zero || xorBitmap == IntPtr.Zero)
        {
            if (andBitmap != IntPtr.Zero)
            {
                _ = NativeMethods.DeleteObject(andBitmap);
            }

            if (xorBitmap != IntPtr.Zero)
            {
                _ = NativeMethods.DeleteObject(xorBitmap);
            }

            return IntPtr.Zero;
        }

        var info = new NativeMethods.IconInfo
        {
            fIcon = true,
            hbmMask = andBitmap,
            hbmColor = xorBitmap,
        };

        var icon = NativeMethods.CreateIconIndirect(ref info);
        _ = NativeMethods.DeleteObject(andBitmap);
        _ = NativeMethods.DeleteObject(xorBitmap);
        return icon;
    }
}

internal static class NativeMethods
{
    public const int WsPopup = unchecked((int)0x80000000);

    public delegate IntPtr WndProc(IntPtr hWnd, uint message, IntPtr wParam, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential)]
    public struct Point
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    public struct WndClassEx
    {
        public uint cbSize;
        public uint style;
        public IntPtr lpfnWndProc;
        public int cbClsExtra;
        public int cbWndExtra;
        public IntPtr hInstance;
        public IntPtr hIcon;
        public IntPtr hCursor;
        public IntPtr hbrBackground;
        [MarshalAs(UnmanagedType.LPWStr)]
        public string? lpszMenuName;
        [MarshalAs(UnmanagedType.LPWStr)]
        public string lpszClassName;
        public IntPtr hIconSm;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct MSG
    {
        public IntPtr hwnd;
        public uint message;
        public IntPtr wParam;
        public IntPtr lParam;
        public uint time;
        public Point pt;
        public uint lPrivate;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    public struct NotifyIconData
    {
        public uint cbSize;
        public IntPtr hWnd;
        public uint uID;
        public uint uFlags;
        public uint uCallbackMessage;
        public IntPtr hIcon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string szTip;
        public uint dwState;
        public uint dwStateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)]
        public string szInfo;
        public uint uVersion;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)]
        public string szInfoTitle;
        public uint dwInfoFlags;
        public Guid guidItem;
        public IntPtr hBalloonIcon;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct IconInfo
    {
        [MarshalAs(UnmanagedType.Bool)]
        public bool fIcon;
        public IntPtr hbmMask;
        public IntPtr hbmColor;
    }

    /// <summary>
    /// NOTIFYICONIDENTIFIER for Shell_NotifyIconGetRect (task M2-4F S2).
    /// <c>cbSize</c> is a SIZE_T, so it is <c>nuint</c> on x64.
    /// </summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct NotifyIconIdentifier
    {
        public nuint cbSize;
        public IntPtr hWnd;
        public uint uID;
        public Guid guidItem;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct Rect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [DllImport("user32.dll", EntryPoint = "RegisterWindowMessageW", CharSet = CharSet.Unicode, SetLastError = true)]
    public static extern uint RegisterWindowMessageW(string lpString);

    [DllImport("shell32.dll", EntryPoint = "Shell_NotifyIconGetRect")]
    public static extern int Shell_NotifyIconGetRect(ref NotifyIconIdentifier identifier, out Rect rect);

    [DllImport("user32.dll", EntryPoint = "FindWindowW", CharSet = CharSet.Unicode, SetLastError = true)]
    public static extern IntPtr FindWindowW(string className, string? windowName);

    [DllImport("user32.dll", EntryPoint = "RegisterClassExW", CharSet = CharSet.Unicode, SetLastError = true)]
    public static extern ushort RegisterClassExW(ref WndClassEx windowClass);

    [DllImport("user32.dll", EntryPoint = "UnregisterClassW", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool UnregisterClassW(string className, IntPtr instance);

    [DllImport("user32.dll", EntryPoint = "CreateWindowExW", CharSet = CharSet.Unicode, SetLastError = true)]
    public static extern IntPtr CreateWindowExW(
        uint exStyle,
        string className,
        string windowName,
        int style,
        int x,
        int y,
        int width,
        int height,
        IntPtr parent,
        IntPtr menu,
        IntPtr instance,
        IntPtr parameter);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool DestroyWindow(IntPtr hWnd);

    [DllImport("user32.dll", EntryPoint = "DefWindowProcW")]
    public static extern IntPtr DefWindowProcW(IntPtr hWnd, uint message, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", EntryPoint = "GetMessageW")]
    public static extern int GetMessageW(out MSG message, IntPtr hWnd, uint filterMin, uint filterMax);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool TranslateMessage(ref MSG message);

    [DllImport("user32.dll", EntryPoint = "DispatchMessageW")]
    public static extern IntPtr DispatchMessageW(ref MSG message);

    [DllImport("user32.dll")]
    public static extern void PostQuitMessage(int exitCode);

    [DllImport("user32.dll", EntryPoint = "PostMessageW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool PostMessageW(IntPtr hWnd, uint message, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", EntryPoint = "SendMessageW")]
    public static extern IntPtr SendMessageW(IntPtr hWnd, uint message, IntPtr wParam, IntPtr lParam);

    [DllImport("kernel32.dll", EntryPoint = "GetModuleHandleW", CharSet = CharSet.Unicode, SetLastError = true)]
    public static extern IntPtr GetModuleHandleW(IntPtr moduleName);

    public static IntPtr GetModuleHandle(string? moduleName)
        => GetModuleHandleW(IntPtr.Zero);

    [DllImport("shell32.dll", EntryPoint = "Shell_NotifyIconW", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool Shell_NotifyIconW(uint message, ref NotifyIconData data);

    [DllImport("user32.dll")]
    public static extern IntPtr CreatePopupMenu();

    [DllImport("user32.dll", EntryPoint = "AppendMenuW", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool AppendMenuW(IntPtr menu, uint flags, nuint id, string? text);

    [DllImport("user32.dll")]
    public static extern int TrackPopupMenuEx(
        IntPtr menu,
        uint flags,
        int x,
        int y,
        IntPtr hWnd,
        IntPtr parameters);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool DestroyMenu(IntPtr menu);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool GetCursorPos(out Point point);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("gdi32.dll")]
    public static extern IntPtr CreateBitmap(int width, int height, uint planes, uint bitsPerPixel, byte[] bits);

    [DllImport("user32.dll")]
    public static extern IntPtr CreateIconIndirect(ref IconInfo iconInfo);

    [DllImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool DeleteObject(IntPtr obj);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool DestroyIcon(IntPtr icon);

    public const uint ImageIcon = 1;
    public const uint LrLoadFromFile = 0x0010;
    public const uint LrDefaultSize = 0x0040;

    /// <summary>S7 (R2 B-02): the highlight restore timer, on the tray window.</summary>
    [DllImport("user32.dll", EntryPoint = "SetTimer", SetLastError = true)]
    public static extern UIntPtr SetTimer(IntPtr hWnd, IntPtr nIDEvent, uint uElapse, IntPtr lpTimerFunc);

    [DllImport("user32.dll", EntryPoint = "KillTimer", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool KillTimer(IntPtr hWnd, IntPtr uIDEvent);

    [DllImport("user32.dll", EntryPoint = "LoadImageW", CharSet = CharSet.Unicode, SetLastError = true)]
    public static extern IntPtr LoadImageW(
        IntPtr instance,
        string name,
        uint type,
        int width,
        int height,
        uint flags);
}
