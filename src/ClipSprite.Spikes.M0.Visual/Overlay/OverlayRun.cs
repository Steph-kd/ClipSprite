using System.Diagnostics;
using System.Runtime.InteropServices;
using ClipSprite.Platform.Windows.Overlay;

namespace ClipSprite.Spikes.M0.Visual.Overlay;

/// <summary>Everything the two route implementations need to know.</summary>
internal sealed record OverlayRunConfig(
    string Route,
    double Seconds,
    string OutDir,
    int Samples,
    int TargetWidth,
    int TargetHeight,
    int HaloInflatePx,
    bool ClickProbe,
    bool FocusCheck,
    string? SpritePath = null)
{
    /// <summary>The feedback rectangle, centred on the primary monitor.</summary>
    internal static PhysicalRect TargetOnPrimaryMonitor(int width, int height)
    {
        var screenWidth = OverlayNativeMethods.GetSystemMetrics(OverlayNativeMethods.SM_CXSCREEN);
        var screenHeight = OverlayNativeMethods.GetSystemMetrics(OverlayNativeMethods.SM_CYSCREEN);

        return new PhysicalRect((screenWidth - width) / 2, (screenHeight - height) / 2, width, height);
    }
}

/// <summary>Readings taken from the live desktop, shared by both routes.</summary>
internal static class OverlayProbe
{
    internal static Dictionary<string, object?> ReadWindowFlags(IntPtr hwnd)
    {
        var exStyle = OverlayNativeMethods.ReadExtendedStyle(hwnd);

        return new Dictionary<string, object?>
        {
            ["hwnd"] = hwnd.ToInt64(),
            ["exStyleHex"] = "0x" + exStyle.ToString("X8", System.Globalization.CultureInfo.InvariantCulture),
            ["hasLayered"] = (exStyle & OverlayNativeMethods.WS_EX_LAYERED) != 0,
            ["hasTransparent"] = (exStyle & OverlayNativeMethods.WS_EX_TRANSPARENT) != 0,
            ["hasToolWindow"] = (exStyle & OverlayNativeMethods.WS_EX_TOOLWINDOW) != 0,
            ["hasTopmost"] = (exStyle & OverlayNativeMethods.WS_EX_TOPMOST) != 0,
            ["hasNoActivate"] = (exStyle & OverlayNativeMethods.WS_EX_NOACTIVATE) != 0,
            ["isVisible"] = OverlayNativeMethods.IsWindowVisible(hwnd),
            ["ownerHandle"] = OverlayNativeMethods.GetWindow(hwnd, OverlayNativeMethods.GW_OWNER).ToInt64(),
            ["dwmCloaked"] = OverlayNativeMethods.IsCloaked(hwnd),
            ["altTabRule"] = "visible && unowned && uncloaked && !WS_EX_TOOLWINDOW && !WS_EX_NOACTIVATE",
            ["inAltTabCandidateSet"] = OverlayNativeMethods.IsInAltTabCandidateSet(hwnd),
            ["taskbarButtonReason"] = "WS_EX_TOOLWINDOW set and no owner: the shell creates no taskbar button",
        };
    }

    internal static Dictionary<string, object?> ReadForeground(string label)
    {
        var hwnd = OverlayNativeMethods.GetForegroundWindow();
        OverlayNativeMethods.GetWindowThreadProcessId(hwnd, out var pid);

        return new Dictionary<string, object?>
        {
            ["hwnd"] = hwnd.ToInt64(),
            ["pid"] = pid,
            ["title"] = OverlayNativeMethods.ReadWindowTitle(hwnd),
        };
    }

    /// <summary>
    /// Moves the cursor over the overlay's centre, double-clicks, and reports
    /// where the click landed. The cursor is restored afterwards.
    /// </summary>
    /// <remarks>
    /// Three independent readings are taken, because each alone has a hole:
    /// which window the mouse messages were delivered to (decisive, but only if
    /// the backdrop is the one under the cursor), what <c>WindowFromPoint</c>
    /// says (a cheap check that does not inject input), and whether the
    /// foreground window changed at all.
    /// </remarks>
    internal static Dictionary<string, object?> ClickThrough(
        IntPtr overlayHwnd,
        BackdropWindow backdrop,
        PhysicalRect placed,
        int nchitTestHitsBefore)
    {
        var focusBefore = ReadForeground("before");
        var cursorBefore = default(OverlayNativeMethods.POINT);
        var hadCursor = OverlayNativeMethods.GetCursorPos(out cursorBefore);

        backdrop.ClearMessages();
        BackdropWindow.ClicksReachingOverlay = 0;

        var centreX = placed.Left + (placed.Width / 2);
        var centreY = placed.Top + (placed.Height / 2);

        OverlayNativeMethods.SetCursorPos(centreX, centreY);
        Thread.Sleep(120);

        var fromPoint = OverlayNativeMethods.WindowFromPoint(new OverlayNativeMethods.POINT(centreX, centreY));

        var sent = SendDoubleClick();

        // The backdrop lives on this thread, so the mouse messages it receives
        // are queued behind whatever this thread is doing. Without this pump the
        // delivery check would always read zero, which would look exactly like
        // a failed passthrough.
        Thread.Sleep(250);
        OverlayNativeMethods.PumpMessages(200);

        var focusAfter = ReadForeground("after");
        var messages = backdrop.ReceivedMouseMessages.ToArray();

        if (hadCursor)
        {
            OverlayNativeMethods.SetCursorPos(cursorBefore.X, cursorBefore.Y);
        }

        return new Dictionary<string, object?>
        {
            ["probePointX"] = centreX,
            ["probePointY"] = centreY,
            ["eventsInjected"] = sent,
            ["windowFromPointHandle"] = fromPoint.ToInt64(),
            ["windowFromPointIsOverlay"] = fromPoint == overlayHwnd,
            ["backdropHandle"] = backdrop.Handle.ToInt64(),
            ["windowFromPointIsBackdrop"] = fromPoint == backdrop.Handle,
            ["messagesDeliveredToBackdrop"] = messages.Select(m => "0x" + m.ToString("X4", System.Globalization.CultureInfo.InvariantCulture)).ToArray(),
            ["backdropMessageCount"] = messages.Length,
            ["clickCount"] = messages.Count(m =>
                m == OverlayNativeMethods.WM_LBUTTONDOWN || m == OverlayNativeMethods.WM_LBUTTONDBLCLK),
            ["messagesReachingOverlay"] = BackdropWindow.ClicksReachingOverlay,
            ["nchitTestHitsIncrement"] = CountNchitTestHits() - nchitTestHitsBefore,
            ["foregroundBefore"] = focusBefore,
            ["foregroundAfter"] = focusAfter,
            ["foregroundPidChanged"] = (uint)focusBefore["pid"]! != (uint)focusAfter["pid"]!,
            ["foregroundBecameOverlay"] = (long)focusAfter["hwnd"]! == overlayHwnd.ToInt64(),
            ["cursorRestored"] = hadCursor,
        };
    }

    /// <summary>Hit-test messages the overlay's own hook has seen, across routes.</summary>
    internal static int NchitTestHits;

    private static int CountNchitTestHits() => Volatile.Read(ref NchitTestHits);

    /// <summary>
    /// Reports why this desktop cannot produce overlay evidence, or
    /// <c>null</c> when it can.
    /// </summary>
    /// <remarks>
    /// A locked workstation is the dangerous case: nothing this process draws is
    /// composited to the captured screen, DWM throttles the frame loop, and the
    /// resulting metrics are ordinary-looking numbers with no trace of the
    /// problem. The first attempt at this run produced 64.5 fps with a
    /// single-luma-level scanline and a 972-byte "screenshot" before anyone
    /// noticed, so the check belongs in the tool rather than in the reader.
    /// </remarks>
    internal static string? DetectLockState()
    {
        if (Process.GetProcessesByName("LogonUI").Length > 0)
        {
            return "a LogonUI process is running, which means the workstation is locked";
        }

        var foreground = OverlayNativeMethods.GetForegroundWindow();
        if (foreground == IntPtr.Zero)
        {
            return "there is no foreground window, which is what a locked or signed-out desktop reports";
        }

        var title = OverlayNativeMethods.ReadWindowTitle(foreground);
        if (title.Contains("锁屏", StringComparison.Ordinal) ||
            title.Contains("Lock screen", StringComparison.OrdinalIgnoreCase) ||
            title.Contains("Sign in", StringComparison.OrdinalIgnoreCase))
        {
            return $"the foreground window is the lock screen (title \"{title}\")";
        }

        return null;
    }

    /// <summary>
    /// Samples the foreground window on a background thread for the length of a
    /// run, and reports whether the overlay ever became it.
    /// </summary>
    /// <remarks>
    /// A before/after pair alone cannot answer "did the overlay steal focus":
    /// the user can switch windows mid-run and the two readings then differ for
    /// a reason that has nothing to do with us, while a brief activation of the
    /// overlay would leave no trace at all. Sampling the live foreground every
    /// few milliseconds is the only reading that can say the overlay was never
    /// foreground - and if some other window took over partway, the samples
    /// name it instead of leaving a bare before/after mismatch to explain.
    /// </remarks>
    internal sealed class ForegroundWatch : IDisposable
    {
        private readonly IntPtr overlayHwnd;
        private readonly Thread thread;
        private volatile bool stop;
        private int samples;
        private int overlayWasForeground;
        private int distinctRealPids;
        private string lastRealTitle = string.Empty;

        internal ForegroundWatch(IntPtr overlayHwnd)
        {
            this.overlayHwnd = overlayHwnd;
            thread = new Thread(Loop) { IsBackground = true, Name = "foreground-watch" };
        }

        internal void Start() => thread.Start();

        /// <summary>Frames in which the overlay was the foreground window.</summary>
        internal int OverlayWasForeground => Volatile.Read(ref overlayWasForeground);

        internal Dictionary<string, object?> Result()
        {
            if (!thread.Join(TimeSpan.FromSeconds(2)))
            {
                stop = true;
                _ = thread.Join(TimeSpan.FromSeconds(2));
            }

            return new Dictionary<string, object?>
            {
                ["samples"] = Volatile.Read(ref samples),
                ["overlayWasForegroundEver"] = OverlayWasForeground > 0,
                ["overlayForegroundSamples"] = OverlayWasForeground,
                ["distinctForegroundPids"] = Volatile.Read(ref distinctRealPids),
                ["lastNonOverlayForegroundTitle"] = lastRealTitle,
                ["note"] = "the foreground window was sampled on a background thread throughout the run; "
                    + "a before/after pair cannot distinguish our window taking focus from the user switching windows",
            };
        }

        private void Loop()
        {
            var seen = new HashSet<uint>();

            while (!stop)
            {
                var hwnd = OverlayNativeMethods.GetForegroundWindow();
                OverlayNativeMethods.GetWindowThreadProcessId(hwnd, out var pid);
                _ = Interlocked.Increment(ref samples);

                if (hwnd == overlayHwnd)
                {
                    _ = Interlocked.Increment(ref overlayWasForeground);
                }
                else if (pid != 0)
                {
                    lastRealTitle = OverlayNativeMethods.ReadWindowTitle(hwnd);
                    if (seen.Add(pid))
                    {
                        _ = Interlocked.Increment(ref distinctRealPids);
                    }
                }

                Thread.Sleep(10);
            }
        }

        public void Dispose() => stop = true;
    }

    /// <summary>
    /// Sends <c>WM_NCHITTEST</c> to the overlay directly and records what the
    /// handler returns.
    /// </summary>
    /// <remarks>
    /// A real click never reaches this window when <c>WS_EX_TRANSPARENT</c> is
    /// set - the system excludes it from hit-testing before any message is
    /// produced - so "the handler answers HTTRANSPARENT" cannot be observed by
    /// clicking. Asking it directly is the only way to show the rule the
    /// overlay would apply, and the click-probe above separately shows the
    /// system actually letting the click through.
    /// </remarks>
    internal static Dictionary<string, object?> DirectHitTest(IntPtr hwnd, int x, int y)
    {
        var before = CountNchitTestHits();

        // WM_NCHITTEST carries screen coordinates packed into lParam.
        var packed = new IntPtr((y << 16) | (x & 0xFFFF));
        var returned = OverlayNativeMethods.SendMessage(hwnd, OverlayNativeMethods.WM_NCHITTEST, IntPtr.Zero, packed);

        var after = CountNchitTestHits();
        var value = returned.ToInt64();

        return new Dictionary<string, object?>
        {
            ["sentMessage"] = "WM_NCHITTEST",
            ["pointX"] = x,
            ["pointY"] = y,
            ["returned"] = value,
            ["returnedName"] = value == OverlayNativeMethods.HTTRANSPARENT ? "HTTRANSPARENT" : $"other-{value}",
            ["isTransparent"] = value == OverlayNativeMethods.HTTRANSPARENT,
            ["handlerInvocationDelta"] = after - before,
        };
    }

    private static int SendDoubleClick()
    {
        var inputs = new OverlayNativeMethods.INPUT[4];
        var size = Marshal.SizeOf<OverlayNativeMethods.INPUT>();

        for (var i = 0; i < 4; i++)
        {
            inputs[i].type = OverlayNativeMethods.INPUT_MOUSE;
            inputs[i].mi.dwFlags = (i % 2 == 0)
                ? OverlayNativeMethods.MOUSEEVENTF_LEFTDOWN
                : OverlayNativeMethods.MOUSEEVENTF_LEFTUP;
        }

        var sent = OverlayNativeMethods.SendInput(4, inputs, size);
        return (int)sent;
    }

    /// <summary>Nearest-rank percentile, so p95 of 20 samples is the 19th.</summary>
    internal static double Percentile(IReadOnlyList<double> samples, double percentile)
    {
        if (samples.Count == 0)
        {
            return double.NaN;
        }

        var sorted = samples.OrderBy(v => v).ToArray();
        var rank = (int)Math.Ceiling(percentile / 100.0 * sorted.Length) - 1;
        return sorted[Math.Clamp(rank, 0, sorted.Length - 1)];
    }

    internal static double WorkingSetMb() =>
        Process.GetCurrentProcess().WorkingSet64 / (1024.0 * 1024.0);

    /// <summary>Median absolute value of a sample set, used for FPS timing only.</summary>
    internal static double Median(IReadOnlyList<double> samples)
    {
        if (samples.Count == 0)
        {
            return double.NaN;
        }

        var sorted = samples.OrderBy(v => v).ToArray();
        return sorted[sorted.Length / 2];
    }
}
