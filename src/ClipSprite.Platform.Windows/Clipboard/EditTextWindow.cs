using System.Runtime.InteropServices;
using ClipSprite.Platform.Windows.Input;

namespace ClipSprite.Platform.Windows.Clipboard;

/// <summary>
/// A plain system <c>EDIT</c> control used to produce <b>real</b> copy gestures.
/// </summary>
/// <remarks>
/// The point of this class is that <c>Ctrl+C</c> is handled by USER32's own edit
/// control code, not by us calling <c>SetClipboardData</c>. That is the only way
/// to observe what a real copy does to the clipboard (notification count,
/// sequence number, owner).
///
/// The control is a <b>top-level</b> window, not a child: <c>SetFocus</c> only
/// works from the thread that owns the window, and the spike's scenario thread
/// is not the one pumping messages. A top-level window receives keyboard focus
/// by being activated, so no cross-thread <c>SetFocus</c> is needed - which is
/// exactly why the first version of this class (child control) could be
/// activated without ever receiving the injected keystroke.
///
/// Created on the thread that calls the constructor; that thread must pump
/// messages for the control to process the injected keys.
/// </remarks>
public sealed class EditTextWindow : IDisposable
{
    /// <summary>
    /// Deadline for <see cref="Copy"/>. Long enough for a healthy owner to
    /// finish a clipboard write, short enough that a wedged one cannot stall a
    /// scenario run.
    /// </summary>
    public const int DefaultCopyTimeoutMilliseconds = 2000;

    private const uint EditStyle =
        NativeMethods.WS_POPUP | NativeMethods.WS_VISIBLE | NativeMethods.WS_BORDER |
        NativeMethods.ES_MULTILINE | NativeMethods.ES_AUTOVSCROLL;

    private bool _disposed;

    public EditTextWindow()
    {
        var instance = NativeMethods.GetModuleHandle(null);

        // No WS_EX_TOOLWINDOW: Windows refuses to activate tool windows, and an
        // unactivated window never receives the injected keystroke.
        Handle = NativeMethods.CreateWindowEx(
            0,
            "EDIT",
            "ClipSprite M0 copy host",
            EditStyle,
            80,
            80,
            640,
            240,
            IntPtr.Zero,
            IntPtr.Zero,
            instance,
            IntPtr.Zero);

        if (Handle == IntPtr.Zero)
        {
            throw new InvalidOperationException(
                "CreateWindowEx(EDIT) failed with error " + Marshal.GetLastWin32Error().ToString(System.Globalization.CultureInfo.InvariantCulture));
        }
    }

    /// <summary>The edit control (it is also the top-level window).</summary>
    public IntPtr Handle { get; }

    /// <summary>Kept for callers that talk to the text control explicitly.</summary>
    public IntPtr EditHandle => Handle;

    /// <summary>Replaces the control text (WM_SETTEXT).</summary>
    public void SetText(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        _ = NativeMethods.SendMessage(Handle, NativeMethods.WM_SETTEXT, IntPtr.Zero, text);
    }

    /// <summary>Selects the whole text (EM_SETSEL 0, -1).</summary>
    public void SelectAll()
    {
        _ = NativeMethods.SendMessagePtr(Handle, NativeMethods.EM_SETSEL, IntPtr.Zero, new IntPtr(-1));
    }

    /// <summary>Text length in characters (WM_GETTEXTLENGTH), for diagnostics.</summary>
    public int GetTextLength() =>
        (int)NativeMethods.SendMessagePtr(Handle, NativeMethods.WM_GETTEXTLENGTH, IntPtr.Zero, IntPtr.Zero);

    /// <summary>Current selection as (start, end) (EM_GETSEL), for diagnostics.</summary>
    public (int Start, int End) GetSelection()
    {
        var packed = (long)NativeMethods.SendMessagePtr(Handle, NativeMethods.EM_GETSEL, IntPtr.Zero, IntPtr.Zero);
        return ((int)(packed & 0xFFFF), (int)((packed >> 16) & 0xFFFF));
    }

    /// <summary>
    /// Asks the edit control to copy its selection (WM_COPY).
    /// </summary>
    /// <remarks>
    /// <para>
    /// The clipboard work is still done by USER32's edit code - the same code
    /// that runs for Ctrl+C - so the notification, sequence number and owner are
    /// the real ones. This path exists because SetForegroundWindow is refused
    /// when another application owns the foreground, and an unactivated window
    /// never receives an injected keystroke.
    /// </para>
    /// <para>
    /// The message carries a deadline. <c>SendMessage</c> on a window whose
    /// owner is blocked inside <c>OpenClipboard</c>/<c>SetClipboardData</c> does
    /// not return until that owner finishes: task 0.2A measured a 26-minute
    /// hang on exactly this call. <c>SendMessageTimeout</c> with
    /// <c>SMTO_ABORTIFHUNG</c> bounds it, and the failure is reported to the
    /// caller instead of stalling the scenario.
    /// </para>
    /// </remarks>
    /// <param name="timeoutMilliseconds">Deadline for the control to answer.</param>
    /// <returns>
    /// True when the control answered within the deadline and reported that it
    /// filled the clipboard; false on timeout or refusal.
    /// </returns>
    public bool Copy(int timeoutMilliseconds = DefaultCopyTimeoutMilliseconds)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(timeoutMilliseconds);

        var answered = NativeMethods.SendMessageTimeout(
            Handle,
            NativeMethods.WM_COPY,
            IntPtr.Zero,
            IntPtr.Zero,
            NativeMethods.SMTO_ABORTIFHUNG | NativeMethods.SMTO_BLOCK,
            (uint)timeoutMilliseconds,
            out var messageResult);

        return answered != IntPtr.Zero && messageResult != UIntPtr.Zero;
    }

    /// <summary>
    /// Brings the control to the foreground so that it owns keyboard focus.
    /// </summary>
    /// <returns>
    /// True only when Windows accepted the activation. The caller must not inject
    /// keystrokes otherwise: they would land in whatever application happens to
    /// own focus.
    /// </returns>
    public bool TryActivate()
    {
        // Windows only lets a process take the foreground if it "deserves" it, and a
        // console tool that has never been clicked does not. Attaching to the thread
        // that currently owns the foreground lifts that restriction for the duration
        // of the call, which is the documented way to do this without a keyboard hook.
        var foreground = InputNativeMethods.GetForegroundWindow();
        var foregroundThread = foreground == IntPtr.Zero ? 0 : NativeMethods.GetWindowThreadProcessId(foreground, out _);
        var currentThread = InputNativeMethods.GetCurrentThreadId();

        var attached = foregroundThread != 0 && foregroundThread != currentThread &&
                       NativeMethods.AttachThreadInput(currentThread, foregroundThread, true);

        try
        {
            if (!NativeMethods.SetForegroundWindow(Handle))
            {
                return false;
            }

            _ = NativeMethods.SetFocus(Handle);
            return true;
        }
        finally
        {
            if (attached)
            {
                _ = NativeMethods.AttachThreadInput(currentThread, foregroundThread, false);
            }
        }
    }

    /// <summary>
    /// Makes the window topmost without activating it. Used by the human
    /// stimulus (S2b) so the operator can see the "press Ctrl+C" window while
    /// typing; the copy itself is still produced by the user's gesture, not by
    /// this window taking the foreground.
    /// </summary>
    public void SetTopmost()
    {
        _ = NativeMethods.SetWindowPos(
            Handle,
            NativeMethods.HWND_TOPMOST,
            0,
            0,
            0,
            0,
            NativeMethods.SWP_NOMOVE | NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOACTIVATE);
    }

    /// <summary>
    /// Removes and translates/dispatches every pending message for this window
    /// from the calling thread's queue. The human stimulus loop uses it instead
    /// of a blocking wait so it can poll the hook for the operator's chord.
    /// </summary>
    public void DrainMessages()
    {
        while (NativeMethods.PeekMessage(out var message, Handle, 0, 0, 1 /* PM_REMOVE */))
        {
            _ = NativeMethods.TranslateMessage(ref message);
            _ = NativeMethods.DispatchMessage(ref message);
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;

        if (Handle != IntPtr.Zero && NativeMethods.IsWindow(Handle))
        {
            _ = NativeMethods.DestroyWindow(Handle);
        }
    }
}
