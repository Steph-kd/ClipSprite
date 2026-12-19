using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using ClipSprite.Platform.Windows.Clipboard;
using ClipSprite.Platform.Windows.Input;
using ClipSprite.Platform.Windows.Overlay;
using ClipSprite.TestSupport;
using Xunit;

namespace ClipSprite.Platform.Tests;

/// <summary>
/// TASK-M2-4C P0-B acceptance: the four self-created window classes must
/// answer <c>WM_GETOBJECT</c> with 0 ("no accessibility provider") directly,
/// never falling through to <c>DefWindowProc</c>, so a UIA client that walks
/// every window on the desktop can never re-enter one of our message threads
/// inside a provider call.
/// </summary>
/// <remarks>
/// <para>
/// Machine-readable acceptance per the task book (§5 P0-B): for each window
/// handle, a cross-thread
/// <c>SendMessageTimeout(hwnd, WM_GETOBJECT, 0, OBJID_CLIENT,
/// SMTO_ABORTIFHUNG | SMTO_NORMAL, 2000, out lr)</c> must return within 2 s
/// with <c>lr == 0</c>. The results of every probe are also written to
/// <c>results.json</c> under the run's scratch root (F-1, M2-4I-R2), never into
/// the frozen <c>artifacts\audits\task-m2-4c\</c> evidence tree.
/// </para>
/// <para>
/// The tray window lives in <c>ClipSprite.Shell</c>; its probe runs in the
/// Shell test suite (<c>TrayWindowWmGetObjectTests</c>) and is merged into the
/// same results file by that test. The three windows here cover every window
/// class <c>ClipSprite.Platform.Windows</c> registers.
/// </para>
/// </remarks>
public sealed class WmGetObjectPolicyTests
{
    private const uint WmGetObject = 0x003D;
    private const uint SmtoAbortIfHung = 0x0002;
    private const uint SmtoNormal = 0x0000;
    private const int ProbeTimeoutMs = 2000;
    private static readonly IntPtr ObjidClient = new(-4);

    // F-1 (M2-4I-R2): per-run scratch path, never the frozen task-m2-4c evidence file.
    private static readonly string ResultsPath =
        Path.Combine(TestWorkspace.For("platform"), "wm-getobject", "results.json");

    [Fact]
    public void WmGetObjectResultsPath_IsUnderArtifactsTmp()
    {
        Assert.StartsWith(
            Path.Combine(TestWorkspace.RepositoryRoot, "artifacts", "tmp"),
            ResultsPath,
            StringComparison.OrdinalIgnoreCase);
        Assert.False(TestWorkspace.IsAuditPath(ResultsPath));
        Assert.EndsWith("results.json", ResultsPath, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void OverlayWindow_AnswersWmGetObjectWithZero()
    {
        var window = new LayeredOverlayWindow("m24c-getobject-overlay");
        try
        {
            Assert.NotEqual(IntPtr.Zero, window.Handle);
            var result = Probe(window.Handle, "overlay");

            Assert.True(result.AnsweredInTime, $"{result.Summary}: timed out after {ProbeTimeoutMs}ms");
            Assert.Equal(UIntPtr.Zero, result.Lr);

            WriteResults([result]);
        }
        finally
        {
            window.Dispose();
        }
    }

    /// <summary>
    /// P0-B companion proof: the WM_GETOBJECT change must not break rendering.
    /// A real frame is presented through the production path
    /// (<see cref="LayeredOverlayWindow.Show"/> → <c>UpdateLayeredWindow</c>),
    /// the window must report itself visible, and a WM_GETOBJECT probe against
    /// the same, now-visible overlay must still answer 0 in time. On a locked
    /// desktop the frame is presented but not observable on screen, so visual
    /// confirmation is recorded as UNCOVERED in the task evidence; the render
    /// pipeline proof here is machine-checked.
    /// </summary>
    [Fact]
    public void OverlayWindow_StillRendersAndAnswersWmGetObjectWithZeroAfterShow()
    {
        var window = new LayeredOverlayWindow("m24c-getobject-overlay-render");
        try
        {
            // One opaque 64x64 BGRA frame, production premultiplied layout.
            var frame = new byte[64 * 64 * 4];
            for (var i = 0; i < frame.Length; i += 4)
            {
                frame[i] = 0xFF; // B
                frame[i + 3] = 0xFF; // A (premultiplied alpha)
            }

            window.Show(new PhysicalRect(10, 10, 64, 64), frame, 64, 64);

            var rendered = window.IsVisible;
            var result = Probe(window.Handle, "overlay-after-show");

            Assert.True(rendered, "overlay did not become visible after Show (UpdateLayeredWindow path)");
            Assert.True(result.AnsweredInTime, $"{result.Summary}: timed out after {ProbeTimeoutMs}ms");
            Assert.Equal(UIntPtr.Zero, result.Lr);

            WriteResults([result with { Window = "overlay-after-show(render-verified)" }]);
        }
        finally
        {
            window.Hide();
            window.Dispose();
        }
    }

    [Fact]
    public void ClipboardMessageWindow_AnswersWmGetObjectWithZero()
    {
        using var window = new ClipboardMessageWindow();
        Assert.NotEqual(IntPtr.Zero, window.Handle);

        var result = Probe(window.Handle, "clipboard-message");

        Assert.True(result.AnsweredInTime, $"{result.Summary}: timed out after {ProbeTimeoutMs}ms");
        Assert.Equal(UIntPtr.Zero, result.Lr);

        WriteResults([result]);
    }

    [Fact]
    public async Task RawInputSinkWindow_AnswersWmGetObjectWithZero()
    {
        // The sink creates its window on the pumping thread, so start the loop
        // on a worker thread and probe from here (cross-thread is the point).
        using var source = new RawInputSource(RawInputWindowKind.MessageOnly);
        var pump = Task.Run(source.RunMessageLoop);
        try
        {
            Assert.True(source.WaitUntilReady(TimeSpan.FromSeconds(5)), "raw input window did not start");
            Assert.NotEqual(IntPtr.Zero, source.Handle);

            var result = Probe(source.Handle, "rawinput");

            Assert.True(result.AnsweredInTime, $"{result.Summary}: timed out after {ProbeTimeoutMs}ms");
            Assert.Equal(UIntPtr.Zero, result.Lr);

            WriteResults([result]);
        }
        finally
        {
            source.RequestStop();
            await pump.WaitAsync(TimeSpan.FromSeconds(5));
        }
    }

    /// <summary>
    /// One probe per window, with elapsed time recorded: "answered" means the
    /// call returned within the deadline, and the answer itself must be 0.
    /// </summary>
    private static WmGetObjectProbeResult Probe(IntPtr hwnd, string window)
    {
        var stopwatch = Stopwatch.StartNew();
        var ok = SendMessageTimeout(
            hwnd, WmGetObject, IntPtr.Zero, ObjidClient,
            SmtoAbortIfHung | SmtoNormal, ProbeTimeoutMs, out var lr);
        stopwatch.Stop();

        return new WmGetObjectProbeResult(
            window,
            hwnd.ToInt64(),
            ok != IntPtr.Zero,
            (ulong)lr,
            stopwatch.ElapsedMilliseconds,
            ok != IntPtr.Zero && lr == UIntPtr.Zero,
            ok != IntPtr.Zero && stopwatch.ElapsedMilliseconds < ProbeTimeoutMs);
    }

    /// <summary>
    /// Appends one probe result to the shared results file. Shell-side probes
    /// write through the same helper, so the file holds every window in one
    /// JSON array; a probe that arrives before the file exists creates it.
    /// </summary>
    internal static void WriteResults(IReadOnlyList<WmGetObjectProbeResult> results)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(ResultsPath)!);
            var existing = new List<WmGetObjectProbeResult>();
            if (File.Exists(ResultsPath))
            {
                var prior = JsonSerializer.Deserialize<List<WmGetObjectProbeResult>>(
                    File.ReadAllText(ResultsPath));
                if (prior is not null)
                {
                    existing.AddRange(prior);
                }
            }

            existing.AddRange(results);
            File.WriteAllText(
                ResultsPath,
                JsonSerializer.Serialize(existing, new JsonSerializerOptions { WriteIndented = true }),
                new UTF8Encoding(false));
        }
        catch (IOException)
        {
            // Evidence writing must never fail a test.
        }
    }


    internal sealed record WmGetObjectProbeResult(
        string Window,
        long Hwnd,
        bool CallReturned,
        ulong Lr,
        long ElapsedMs,
        bool LrIsZero,
        bool AnsweredInTime)
    {
        public string Summary => $"{Window}: ok={CallReturned} lr={Lr} elapsed={ElapsedMs}ms";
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
