using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Interop;
using ClipSprite.Platform.Windows.Clipboard;
using Xunit;

namespace ClipSprite.Platform.Tests.Repro;

/// <summary>
/// TASK-M2-4C Step 1: deterministic reproduction attempts for the UI-thread
/// stall analysed in <c>artifacts\audits\task-m2-4c\ROOT-CAUSE.md</c>.
/// </summary>
/// <remarks>
/// <para>
/// The dump shows the UI thread blocked inside
/// <c>UiaCoreProviderApi.RawUiaReturnRawElementProvider</c> while answering
/// <c>WM_GETOBJECT</c>. Two controlled experiments here turn the candidate
/// mechanisms into repeatable facts:
/// </para>
/// <list type="number">
///   <item><description>
///   <b>R1 — self-query crossover</b> (task book §4.1 option 1): a UIA client
///   in this process probes this process's own WPF window while the UI thread
///   pumps messages. Measures whether the client answer comes back within
///   budget and whether the UI thread stays responsive
///   (<c>SendMessageTimeout(WM_NULL, SMTO_ABORTIFHUNG, 2000)</c> — the task
///   book's responsiveness oracle).
///   </description></item>
///   <item><description>
///   <b>R2 — provider blocking injection</b> (task book §4.1 option 3): a
///   window whose <c>WM_GETOBJECT</c> handler is made to block for a known
///   duration. Measures, deterministically, that a cross-thread
///   <c>SendMessageTimeout(WM_GETOBJECT)</c> times out at its deadline and —
///   the load-bearing step — that the same thread's <c>WM_NULL</c> oracle goes
///   unanswerable while the provider answer is stuck: <b>answering
///   WM_GETOBJECT is on the critical path of the whole message thread</b>.
///   </description></item>
/// </list>
/// <para>
/// R2 blocks in managed code instead of inside
/// <c>RawUiaReturnRawElementProvider</c> itself: the mechanism under test is
/// "the WM_GETOBJECT answer runs on the message thread and cannot be
/// interrupted", which is exactly what the dump shows, and a managed block is
/// the controllable stand-in for a native UIA block. The difference is recorded
/// honestly in the repro record rather than smoothed over.
/// </para>
/// <para>
/// These tests are the fixed experiment the task book asks for in Step 1; the
/// narrative record lives in <c>artifacts\audits\task-m2-4c\repro\</c>. They
/// do not assert the production bug reproduces (that is a question about the
/// world, not about this code) — they assert the mechanism.
/// </para>
/// </remarks>
public sealed class UiHangReproTests
{
    private const uint WmGetObject = 0x003D;
    private const uint WmNull = 0x0000;
    private const uint SmtoAbortIfHung = 0x0002;
    private const uint SmtoNormal = 0x0000;
    private const int OracleTimeoutMs = 2000;
    private static readonly IntPtr ObjidClient = new(-4);

    // ------------------------------------------------------------------
    // R1: self-query crossover (§4.1 option 1)
    // ------------------------------------------------------------------

    [Fact]
    public async Task R1_ASelfQueryAgainstOurOwnWpfWindow_ReturnsAndLeavesTheUiThreadResponsive()
    {
        var pump = new WpfPump();
        try
        {
            var handle = pump.CreateWindowWithTextBox();

            // The client side runs on a plain worker thread, as UiaSelectionProbe
            // does in production (its Task.Run probe). The UI thread keeps
            // pumping the whole time.
            var probeTask = Task.Run(() => RunClientProbe(handle));
            var winner = await Task.WhenAny(probeTask, Task.Delay(10_000));

            Assert.Same(probeTask, winner); // the client probe must answer within 10 s
            var probe = await probeTask;

            // The oracle decides responsiveness exactly as the task book
            // prescribes: a WM_NULL with a deadline; ok == 0 means unresponsive.
            var responsive = SendMessageTimeout(
                handle, WmNull, IntPtr.Zero, IntPtr.Zero,
                SmtoAbortIfHung, OracleTimeoutMs, out _);

            Assert.True(responsive != IntPtr.Zero, "UI thread unresponsive after self-query");
            Assert.True(probe.ElapsedMs < 10_000, $"client probe took {probe.ElapsedMs}ms");

            pump.Drain();
        }
        finally
        {
            pump.Dispose();
        }
    }

    /// <summary>
    /// The abandoned-probe shape: when the budget expires the caller walks
    /// away, but the client thread stays inside the provider call. Whichever
    /// way the race lands, the UI thread must stay responsive, and an abandoned
    /// client must still come back once the provider answers.
    /// </summary>
    [Fact]
    public async Task R1b_SelfQueryWithTinyBudget_LeavesTheUiThreadResponsive_WhateverTheRace()
    {
        var pump = new WpfPump();
        try
        {
            var handle = pump.CreateWindowWithTextBox();

            var probeTask = Task.Run(() => RunClientProbe(handle));
            var winner = await Task.WhenAny(probeTask, Task.Delay(150));

            if (winner != probeTask)
            {
                // The deadline expired first: the abandonment shape
                // UiaSelectionProbe implements. The client thread cannot be
                // cancelled once it is inside the COM call; it must still come
                // back on its own against a healthy provider.
                winner = await Task.WhenAny(probeTask, Task.Delay(30_000));
                Assert.Same(probeTask, winner);
                await probeTask;
            }

            Assert.True(SendMessageTimeout(
                handle, WmNull, IntPtr.Zero, IntPtr.Zero,
                SmtoAbortIfHung, OracleTimeoutMs, out _) != IntPtr.Zero,
                "UI thread unresponsive after the self-query window");
            pump.Drain();
        }
        finally
        {
            pump.Dispose();
        }
    }

    // ------------------------------------------------------------------
    // R2: provider blocking injection (§4.1 option 3)
    // ------------------------------------------------------------------

    [Fact]
    public void R2_ABlockedWmGetObjectAnswer_HangsTheWholeMessageThread()
    {
        // The block has to outlast the WM_GETOBJECT probe's own timeout plus
        // the WM_NULL oracle's timeout: otherwise the thread recovers inside
        // the oracle's deadline and the "unresponsive" reading is impossible
        // to take. 8 s > 2 s + 2 s with margin.
        const int providerBlockMs = 8_000;

        var host = new BlockingProviderWindow(providerBlockMs);
        try
        {
            host.Start();
            Assert.True(host.ReadyEvent.Wait(10_000), "test window did not start");
            Assert.False(host.ClassFailed, "RegisterClassEx failed in the test host");
            Assert.NotEqual(IntPtr.Zero, host.Handle);

            // A cross-thread WM_GETOBJECT with the task book's oracle settings:
            // while the provider answer is stuck, this times out at 2 s.
            var stopwatch = Stopwatch.StartNew();
            var ok = SendMessageTimeout(
                host.Handle, WmGetObject, IntPtr.Zero, ObjidClient,
                SmtoAbortIfHung | SmtoNormal, OracleTimeoutMs, out var _);
            stopwatch.Stop();

            Assert.Equal(IntPtr.Zero, ok); // unanswered within the deadline
            Assert.True(
                stopwatch.ElapsedMilliseconds >= OracleTimeoutMs - 200,
                $"returned early after {stopwatch.ElapsedMilliseconds}ms");

            // The load-bearing claim: with the WM_GETOBJECT answer stuck, the
            // window's thread cannot answer WM_NULL either — the whole message
            // thread is externally "hung", exactly as the oracle would report
            // the production stall.
            var oracle = SendMessageTimeout(
                host.Handle, WmNull, IntPtr.Zero, IntPtr.Zero,
                SmtoAbortIfHung, OracleTimeoutMs, out _);
            Assert.Equal(IntPtr.Zero, oracle); // thread is unresponsive

            // After the injected block elapses, the same thread recovers and
            // answers everything, including any queued WM_GETOBJECT.
            var recovered = SpinWaitFor(
                () => SendMessageTimeout(
                    host.Handle, WmNull, IntPtr.Zero, IntPtr.Zero,
                    SmtoAbortIfHung, OracleTimeoutMs, out _) != IntPtr.Zero,
                TimeSpan.FromSeconds(10));

            Assert.True(recovered, "thread did not recover after the provider block ended");
            Assert.True(host.AskedGetObjectCount >= 1, "WM_GETOBJECT never reached the WndProc");
            Assert.True(host.BlockStarted, "WM_GETOBJECT handler never began its block");
        }
        finally
        {
            host.Dispose();
        }
    }

    /// <summary>
    /// The unblocked control: the same window with the injection disabled
    /// answers WM_GETOBJECT within the deadline. Without this, R2 could be
    /// read as "SendMessageTimeout always fails", which would make it vacuous.
    /// </summary>
    [Fact]
    public void R2b_Control_TheSameWindowWithoutTheInjection_AnswersWmGetObject()
    {
        var host = new BlockingProviderWindow(0);
        try
        {
            host.Start();
            Assert.True(host.ReadyEvent.Wait(10_000), "test window did not start");
            Assert.False(host.ClassFailed, "RegisterClassEx failed in the test host");
            Assert.NotEqual(IntPtr.Zero, host.Handle);

            var ok = SendMessageTimeout(
                host.Handle, WmGetObject, IntPtr.Zero, ObjidClient,
                SmtoAbortIfHung | SmtoNormal, OracleTimeoutMs, out var result);

            Assert.NotEqual(IntPtr.Zero, ok); // answered within the deadline
            Assert.Equal(1, host.AskedGetObjectCount);

            var alive = SendMessageTimeout(
                host.Handle, WmNull, IntPtr.Zero, IntPtr.Zero,
                SmtoAbortIfHung, OracleTimeoutMs, out _);
            Assert.NotEqual(IntPtr.Zero, alive);
        }
        finally
        {
            host.Dispose();
        }
    }

    private static ClientProbeOutcome RunClientProbe(IntPtr hwnd)
    {
        var stopwatch = Stopwatch.StartNew();
        try
        {
            // The same client entry the production probe uses: FromHandle is the
            // first call UiaSelectionProbe.RunProbe makes, and it is a
            // cross-process COM round trip even when "cross-process" is us.
            var element = System.Windows.Automation.AutomationElement.FromHandle(hwnd);
            _ = element.Current.Name;
            return new ClientProbeOutcome(true, stopwatch.ElapsedMilliseconds, null);
        }
        catch (Exception error)
        {
            return new ClientProbeOutcome(false, stopwatch.ElapsedMilliseconds, error.GetType().Name);
        }
    }

    private readonly record struct ClientProbeOutcome(
        bool Succeeded,
        long ElapsedMs,
        string? FailureType);

    private static bool SpinWaitFor(Func<bool> condition, TimeSpan budget)
    {
        var deadline = Stopwatch.StartNew();
        while (deadline.Elapsed < budget)
        {
            if (condition())
            {
                return true;
            }

            Thread.Sleep(100);
        }

        return condition();
    }

    /// <summary>
    /// A real WPF window (HwndSource) on a dedicated STA thread with a running
    /// dispatcher — the same provider surface the stalled UI thread had.
    /// </summary>
    private sealed class WpfPump : IDisposable
    {
        private readonly Thread _thread;
        private readonly ManualResetEventSlim _ready = new(false);
        private Exception? _failure;
        private System.Windows.Threading.Dispatcher? _dispatcher;
        private HwndSource? _source;
        private bool _drained;

        public WpfPump()
        {
            _thread = new Thread(Run)
            {
                IsBackground = true,
                Name = "repro-wpf-pump",
            };
            _thread.SetApartmentState(ApartmentState.STA);
            _thread.Start();
            if (!_ready.Wait(15_000))
            {
                throw new InvalidOperationException("WPF pump thread failed to start in 15 s.");
            }

            if (_failure is not null)
            {
                throw new InvalidOperationException("WPF pump failed", _failure);
            }
        }

        private void Run()
        {
            try
            {
                // A Dispatcher with no Application: WPF provider plumbing works
                // without an Application object, and one cannot be created here
                // because the test host may already own one.
                _dispatcher = System.Windows.Threading.Dispatcher.CurrentDispatcher;
                _ready.Set();
                System.Windows.Threading.Dispatcher.Run();
            }
            catch (Exception error)
            {
                _failure = error;
                _ready.Set();
            }
        }

        public IntPtr CreateWindowWithTextBox()
        {
            if (_dispatcher is null)
            {
                throw new InvalidOperationException("pump not started");
            }

            IntPtr handle = IntPtr.Zero;
            _dispatcher.Invoke(() =>
            {
                var textBox = new System.Windows.Controls.TextBox
                {
                    Text = "ClipSprite repro selection",
                };
                var host = new HwndSource(
                    0, // class style
                    0, // style: never shown
                    0, // extended style
                    0, 0, 300, 200,
                    "ClipSprite repro window",
                    IntPtr.Zero);
                host.RootVisual = textBox;
                _source = host;
                handle = host.Handle;
            });
            return handle;
        }

        /// <summary>Serves the layout/render work the probe's questions create.</summary>
        public void Drain()
        {
            if (_drained || _source is null)
            {
                return;
            }

            _drained = true;
            _source.Dispatcher.Invoke(() =>
                _ = ((System.Windows.Controls.TextBox)_source!.RootVisual!).ActualHeight);
        }

        public void Dispose()
        {
            try
            {
                _dispatcher?.InvokeShutdown();
                _thread.Join(5_000);
                _source?.Dispose();
            }
            catch (Exception)
            {
                // Teardown must not mask the experiment's result.
            }
        }
    }

    /// <summary>
    /// A self-built window (RegisterClassEx, own WndProc) whose
    /// <c>WM_GETOBJECT</c> handler can be made to block for a fixed duration —
    /// the controlled stand-in for a provider stuck inside
    /// <c>RawUiaReturnRawElementProvider</c>.
    /// </summary>
    private sealed class BlockingProviderWindow : IDisposable
    {
        private const uint WmClose = 0x0010;
        private const uint WmDestroy = 0x0002;

        private readonly NativeMethods.WndProcDelegate _windowProcedure;
        private readonly string _className;
        private readonly IntPtr _instance;
        private readonly int _blockMs;
        private readonly Thread _thread;
        private readonly ManualResetEventSlim _ready = new(false);
        private readonly ManualResetEventSlim _quit = new(false);
        private IntPtr _handle;

        public volatile bool BlockStarted;
        public volatile bool ClassFailed;
        public volatile int AskedGetObjectCount;

        public BlockingProviderWindow(int blockMs)
        {
            _blockMs = blockMs;
            _instance = NativeMethods.GetModuleHandle(null);
            _className = "ClipSpriteRepro_" + Guid.NewGuid().ToString("N");
            _windowProcedure = WindowProcedure;
            _thread = new Thread(Run)
            {
                IsBackground = true,
                Name = "repro-provider-host",
            };
            _thread.SetApartmentState(ApartmentState.STA);
        }

        public IntPtr Handle => Volatile.Read(ref _handle);

        public ManualResetEventSlim ReadyEvent => _ready;

        public void Start() => _thread.Start();

        private void Run()
        {
            var namePointer = Marshal.StringToHGlobalUni(_className);
            try
            {
                var windowClass = new NativeMethods.WNDCLASSEXW
                {
                    cbSize = (uint)Marshal.SizeOf<NativeMethods.WNDCLASSEXW>(),
                    lpfnWndProc = Marshal.GetFunctionPointerForDelegate(_windowProcedure),
                    hInstance = _instance,
                    lpszClassName = namePointer,
                };
                if (NativeMethods.RegisterClassEx(ref windowClass) == 0)
                {
                    ClassFailed = true;
                    _ready.Set();
                    return;
                }
            }
            finally
            {
                Marshal.FreeHGlobal(namePointer);
            }

            _handle = NativeMethods.CreateWindowEx(
                0,
                _className,
                "ClipSprite repro provider",
                0, // never shown
                0, 0, 0, 0,
                IntPtr.Zero,
                IntPtr.Zero,
                _instance,
                IntPtr.Zero);
            _ready.Set();

            while (!_quit.IsSet)
            {
                var got = NativeMethods.GetMessage(out var message, IntPtr.Zero, 0, 0);
                if (got <= 0)
                {
                    break; // WM_QUIT or an error ends the loop.
                }

                _ = NativeMethods.TranslateMessage(ref message);
                _ = NativeMethods.DispatchMessage(ref message);
            }
        }

        private IntPtr WindowProcedure(IntPtr hWnd, uint message, IntPtr wParam, IntPtr lParam)
        {
            switch (message)
            {
                case WmGetObject:
                    AskedGetObjectCount++;
                    if (_blockMs > 0)
                    {
                        BlockStarted = true;
                        Thread.Sleep(_blockMs);
                    }

                    return NativeMethods.DefWindowProc(hWnd, message, wParam, lParam);

                case WmClose:
                    _ = NativeMethods.DestroyWindow(hWnd);
                    return IntPtr.Zero;

                case WmDestroy:
                    NativeMethods.PostQuitMessage(0);
                    return IntPtr.Zero;

                default:
                    return NativeMethods.DefWindowProc(hWnd, message, wParam, lParam);
            }
        }

        public void Dispose()
        {
            if (Handle != IntPtr.Zero)
            {
                _ = NativeMethods.PostMessage(Handle, WmClose, IntPtr.Zero, IntPtr.Zero);
            }

            _quit.Set();
            _thread.Join(5_000);
        }
    }

    [DllImport("user32.dll", EntryPoint = "SendMessageTimeoutW", SetLastError = true)]
    private static extern IntPtr SendMessageTimeout(
        IntPtr hWnd,
        uint msg,
        IntPtr wParam,
        IntPtr lParam,
        uint fuFlags,
        uint uTimeout,
        out UIntPtr lpdwResult);
}
