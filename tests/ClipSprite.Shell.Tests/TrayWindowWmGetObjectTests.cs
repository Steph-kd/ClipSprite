using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using ClipSprite.Shell.Tray;
using ClipSprite.TestSupport;
using Xunit;

namespace ClipSprite.Shell.Tests;

/// <summary>
/// TASK-M2-4C P0-B acceptance for the tray window: the 1×1 hidden tray window
/// must answer <c>WM_GETOBJECT</c> with 0 directly (never via
/// <c>DefWindowProcW</c>), so a UIA client cannot re-enter the tray thread
/// inside a provider call.
/// </summary>
/// <remarks>
/// The probe result is appended to the same results file the Platform suite
/// writes (<c>overlay-wm-getobject\results.json</c>), so one file carries all
/// four windows. The tray is created real (its own thread and message pump):
/// <see cref="ShellNotifyIconTray.Show"/> is the only path that creates the
/// window, so it runs for this one probe and the icon is removed again in
/// Dispose. The environment is a real desktop session.
/// </remarks>
public sealed class TrayWindowWmGetObjectTests
{
    private const uint WmGetObject = 0x003D;
    private const uint SmtoAbortIfHung = 0x0002;
    private const uint SmtoNormal = 0x0000;
    private static readonly IntPtr ObjidClient = new(-4);

    [Fact]
    public void TrayWindow_AnswersWmGetObjectWithZero()
    {
        var tray = new ShellNotifyIconTray();
        try
        {
            tray.Show();

            var handle = tray.WindowHandleForTests;
            Assert.NotEqual(IntPtr.Zero, handle);

            var stopwatch = Stopwatch.StartNew();
            var ok = SendMessageTimeout(
                handle, WmGetObject, IntPtr.Zero, ObjidClient,
                SmtoAbortIfHung | SmtoNormal, 2000, out var lr);
            stopwatch.Stop();

            Assert.NotEqual(IntPtr.Zero, ok);
            Assert.Equal(UIntPtr.Zero, lr);
            Assert.True(stopwatch.ElapsedMilliseconds < 2000, $"took {stopwatch.ElapsedMilliseconds}ms");

            TrayProbeResultsSink.Append(
                new TrayProbeResultsSink.TrayProbeRecord(
                    "tray", handle.ToInt64(), ok != IntPtr.Zero, (ulong)lr,
                    stopwatch.ElapsedMilliseconds, lr == UIntPtr.Zero,
                    ok != IntPtr.Zero && stopwatch.ElapsedMilliseconds < 2000));
        }
        finally
        {
            tray.Dispose();
        }
    }

    [DllImport("user32.dll", EntryPoint = "SendMessageTimeoutW", SetLastError = true)]
    private static extern IntPtr SendMessageTimeout(
        IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam, uint fuFlags, uint uTimeout, out UIntPtr lpdwResult);
}

/// <summary>
/// Shell-side append point for the shared <c>results.json</c>. The Platform
/// suite owns the file format; this sink declares the same property names so
/// both suites read and write one JSON shape.
/// </summary>
internal static class TrayProbeResultsSink
{
    internal sealed record TrayProbeRecord(
        string Window,
        long Hwnd,
        bool CallReturned,
        ulong Lr,
        long ElapsedMs,
        bool LrIsZero,
        bool AnsweredInTime);

    public static void Append(TrayProbeRecord result)
    {
        try
        {
            // F-1 (M2-4I-R2): per-run scratch file, never the frozen task-m2-4c evidence.
            var path = Path.Combine(TestWorkspace.For("shell"), "wm-getobject", "results.json");
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);

            var options = new System.Text.Json.JsonSerializerOptions { WriteIndented = true };
            var list = new List<TrayProbeRecord>();
            if (File.Exists(path))
            {
                var prior = System.Text.Json.JsonSerializer.Deserialize<List<TrayProbeRecord>>(
                    File.ReadAllText(path), options);
                if (prior is not null)
                {
                    list.AddRange(prior);
                }
            }

            list.Add(result);
            File.WriteAllText(
                path,
                System.Text.Json.JsonSerializer.Serialize(list, options),
                new System.Text.UTF8Encoding(false));
        }
        catch (IOException)
        {
            // Evidence writing must never fail a test.
        }
    }

}
