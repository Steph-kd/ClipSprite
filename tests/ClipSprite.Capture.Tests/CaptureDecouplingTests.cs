using System.IO;
using System.Threading;
using ClipSprite.Core.Clipboard;
using Xunit;

namespace ClipSprite.Capture.Tests;

/// <summary>
/// Task M2-4H H-4: a frozen window must not stop the clipboard from being
/// recorded.
/// </summary>
/// <remarks>
/// In 0.1.7 the notification handler marshalled its work onto the UI thread, so
/// a stalled message loop silently dropped every copy made during the stall.
/// The capture path now reads, stores and trims on whatever thread the
/// notification arrives on, and the UI only draws feedback afterwards.
/// </remarks>
public sealed class CaptureDecouplingTests
{
    [Fact]
    public async Task FiveWritesDuringABlockedUiThreadAllLandInTheDatabase()
    {
        using var harness = new CaptureHarness(new CaptureOptions(TimeSpan.FromMilliseconds(60)));
        using var blocked = new BlockedUiThread(TimeSpan.FromMilliseconds(1500));

        var expected = new List<string>();
        for (var index = 0; index < 5; index++)
        {
            var text = "stalled-write-" + index;
            expected.Add(text);
            harness.Reader.Handler = () => Reads.Allow(text);
            harness.Service.OnClipboardUpdate();

            // Further apart than the debounce, like a human copying things
            // while the window is frozen.
            await Task.Delay(150);
        }

        await harness.Service.WaitForIdleAsync(TimeSpan.FromSeconds(10));

        // The UI thread is still inside its block while the rows were written.
        Assert.False(blocked.HasReturned, "the UI thread must still be blocked when the rows appear");

        Assert.Equal(5, harness.Store.GetDiagnostics().ItemCount);

        var stored = harness.Store.GetRecent(10).Select(item => item.Content ?? item.Preview).ToList();
        foreach (var text in expected)
        {
            Assert.Contains(text, stored);
        }

        Assert.Equal(5, harness.Events.Count(e => e.Disposition == CaptureDisposition.Captured));
    }

    [Fact]
    public void TheCapturePathNeverTouchesAWindowsDispatcher()
    {
        foreach (var file in Directory.GetFiles(RepoSourcePath("src", "ClipSprite.Capture"), "*.cs"))
        {
            var text = File.ReadAllText(file);

            Assert.DoesNotContain("Dispatcher", text, StringComparison.Ordinal);
            Assert.DoesNotContain("System.Windows", text, StringComparison.Ordinal);
            Assert.DoesNotContain("Application.Current", text, StringComparison.Ordinal);
        }
    }

    /// <summary>An STA thread with a stuck message loop, standing in for a frozen window.</summary>
    private sealed class BlockedUiThread : IDisposable
    {
        private readonly Thread _thread;
        private volatile bool _returned;

        public BlockedUiThread(TimeSpan blockFor)
        {
            using var started = new ManualResetEventSlim();
            _thread = new Thread(() =>
            {
                // A real WPF message loop lives here; this one is deliberately
                // never pumped, which is exactly what "the UI is frozen" means.
                started.Set();
                Thread.Sleep(blockFor);
                _returned = true;
            })
            {
                IsBackground = true,
                Name = "task-m2-4h-blocked-ui",
            };
            _thread.SetApartmentState(ApartmentState.STA);
            _thread.Start();
            started.Wait(TimeSpan.FromSeconds(5));
        }

        public bool HasReturned => _returned;

        public void Dispose()
        {
            _thread.Join(TimeSpan.FromSeconds(5));
        }
    }

    private static string RepoSourcePath(params string[] parts)
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var candidate = Path.Combine(new[] { dir.FullName }.Concat(parts).ToArray());
            if (Directory.Exists(candidate))
            {
                return candidate;
            }
        }

        throw new DirectoryNotFoundException(string.Join('/', parts));
    }
}