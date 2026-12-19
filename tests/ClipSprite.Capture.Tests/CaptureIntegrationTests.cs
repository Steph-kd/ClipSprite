using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Text;
using ClipSprite.Core.History;
using ClipSprite.Platform.Windows.Clipboard;
using ClipSprite.Storage;
using Xunit;

namespace ClipSprite.Capture.Tests;

[CollectionDefinition("Clipboard integration", DisableParallelization = true)]
public sealed class ClipboardIntegrationCollection
{
}

/// <summary>
/// The five real-clipboard cases. Each runs a message window and message loop
/// on a dedicated STA thread; the clipboard itself is the real one.
/// </summary>
[Collection("Clipboard integration")]
public sealed class CaptureIntegrationTests
{
    [Fact]
    public async Task RealCopy_CapturesPlainText()
    {
        await using var harness = await CaptureThreadHarness.StartAsync();
        var backup = RealClipboard.Backup();
        try
        {
            var text = "clipsprite-m1-1-real-copy-" + Guid.NewGuid().ToString("N");
            RealClipboard.Write(text);

            var captured = await harness.Events.WaitAsync(
                item => item.Disposition == CaptureDisposition.Captured,
                TimeSpan.FromSeconds(10));

            Assert.True(captured.FeedbackEligible);
            Assert.True(captured.ItemId > 0);
            using var read = harness.OpenReadStore();
            var stored = read.GetRecent(1).Single();
            Assert.Equal(captured.ItemId, stored.Id);
            Assert.Equal(text, stored.Content);
            Assert.Equal(text, stored.Preview);
        }
        finally
        {
            RealClipboard.Restore(backup, nameof(RealCopy_CapturesPlainText));
        }
    }

    /// <summary>
    /// §5.7: copying an image out of the history must not add a row. The write
    /// does raise a clipboard notification; the self-write guard has to swallow
    /// it for images exactly as it does for text.
    /// </summary>
    [Fact]
    public async Task CopyImageFromHistory_LeavesTheRowCountUnchanged()
    {
        await using var harness = await CaptureThreadHarness.StartAsync();
        var backup = RealClipboard.Backup();
        try
        {
            var png = Convert.FromBase64String(
                "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg==");

            long before;
            using (var read = harness.OpenReadStore())
            {
                before = read.GetDiagnostics().ItemCount;
            }

            var (result, _) = await harness.Service
                .CopyItemAsync(ClipItemKind.Image, null, png, null);
            Assert.True(result.Success, "the image write failed; the clipboard is unavailable");

            await Task.Delay(600);

            using var after = harness.OpenReadStore();
            Assert.Equal(before, after.GetDiagnostics().ItemCount);
        }
        finally
        {
            RealClipboard.Restore(backup, nameof(CopyImageFromHistory_LeavesTheRowCountUnchanged));
        }
    }

    [Fact]
    public async Task RealCopyTwice_KeepsOneRowAndMovesItToFront()
    {
        await using var harness = await CaptureThreadHarness.StartAsync();
        var backup = RealClipboard.Backup();
        try
        {
            var first = "clipsprite-m1-1-real-a-" + Guid.NewGuid().ToString("N");
            var second = "clipsprite-m1-1-real-b-" + Guid.NewGuid().ToString("N");

            RealClipboard.Write(first);
            await harness.Events.WaitAsync(
                item => item.Disposition == CaptureDisposition.Captured,
                TimeSpan.FromSeconds(10));

            RealClipboard.Write(second);
            await harness.Events.WaitAsync(
                item => item.Disposition == CaptureDisposition.Captured,
                TimeSpan.FromSeconds(10));

            RealClipboard.Write(first);
            var duplicate = await harness.Events.WaitAsync(
                item => item.Disposition == CaptureDisposition.DuplicateMovedToFront,
                TimeSpan.FromSeconds(10));

            Assert.True(duplicate.FeedbackEligible);
            using var read = harness.OpenReadStore();
            Assert.Equal(2, read.GetDiagnostics().ItemCount);
            var recent = read.GetRecent(2);
            Assert.Equal(first, recent[0].Content);
            Assert.Equal(second, recent[1].Content);
        }
        finally
        {
            RealClipboard.Restore(backup, nameof(RealCopyTwice_KeepsOneRowAndMovesItToFront));
        }
    }

    [Fact]
    public async Task RealSelfWrite_IsNotCaptured()
    {
        await using var harness = await CaptureThreadHarness.StartAsync();
        var backup = RealClipboard.Backup();
        try
        {
            var result = await harness.Service.CopyTextAsync("clipsprite-m1-1-self-write");

            Assert.True(result.Success);
            await harness.Events.WaitAsync(
                item => item.Disposition == CaptureDisposition.SkippedSelfWrite,
                TimeSpan.FromSeconds(10));

            using var read = harness.OpenReadStore();
            Assert.Equal(0, read.GetDiagnostics().ItemCount);
        }
        finally
        {
            RealClipboard.Restore(backup, nameof(RealSelfWrite_IsNotCaptured));
        }
    }

    [Fact]
    public async Task RealPrivacyMarker_IsNotCaptured()
    {
        await using var harness = await CaptureThreadHarness.StartAsync();
        var backup = RealClipboard.Backup();
        try
        {
            var marker = RealClipboard.RegisterFormat("ExcludeClipboardContentFromMonitorProcessing");
            RealClipboard.Write("clipsprite-m1-1-private", marker, flagOnly: true);

            var captured = await harness.Events.WaitAsync(
                item => item.Disposition == CaptureDisposition.SkippedPrivacy,
                TimeSpan.FromSeconds(10));

            Assert.Equal("privacy:exclude-from-monitor", captured.Reason);
            using var read = harness.OpenReadStore();
            Assert.Equal(0, read.GetDiagnostics().ItemCount);
        }
        finally
        {
            RealClipboard.Restore(backup, nameof(RealPrivacyMarker_IsNotCaptured));
        }
    }

    [Fact]
    public async Task RealPause_SuppressesCapture()
    {
        await using var harness = await CaptureThreadHarness.StartAsync();
        var backup = RealClipboard.Backup();
        try
        {
            harness.Service.Pause();
            RealClipboard.Write("clipsprite-m1-1-paused");

            await harness.Events.WaitAsync(
                item => item.Disposition == CaptureDisposition.SkippedPaused,
                TimeSpan.FromSeconds(10));

            using var read = harness.OpenReadStore();
            Assert.Equal(0, read.GetDiagnostics().ItemCount);
        }
        finally
        {
            RealClipboard.Restore(backup, nameof(RealPause_SuppressesCapture));
        }
    }
}

/// <summary>STA thread, message window, message loop, real adapters, real database.</summary>
internal sealed class CaptureThreadHarness : IAsyncDisposable
{
    private readonly Thread _thread;
    private readonly TaskCompletionSource _ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource _stopped = new(TaskCreationOptions.RunContinuationsAsynchronously);

    private ClipboardMessageWindow? _window;
    private ClipboardCaptureService? _service;
    private HistoryStore? _store;

    private CaptureThreadHarness()
    {
        Directory = Path.Combine(CaptureHarness.TempRoot, "capture-real-" + Guid.NewGuid().ToString("N"));
        System.IO.Directory.CreateDirectory(Directory);
        DatabasePath = Path.Combine(Directory, "history.db");

        _thread = new Thread(Run)
        {
            IsBackground = true,
            Name = "ClipSprite M1-1 clipboard integration",
        };
        _thread.SetApartmentState(ApartmentState.STA);
    }

    public string Directory { get; }

    public string DatabasePath { get; }

    public EventRecorder Events { get; } = new();

    public ClipboardCaptureService Service => _service
        ?? throw new InvalidOperationException("The capture thread did not start.");

    public static async Task<CaptureThreadHarness> StartAsync()
    {
        var harness = new CaptureThreadHarness();
        harness._thread.Start();
        await harness._ready.Task.WaitAsync(TimeSpan.FromSeconds(15)).ConfigureAwait(false);
        return harness;
    }

    public HistoryStore OpenReadStore() => new(DatabasePath, new StorageOptions());

    public async ValueTask DisposeAsync()
    {
        _window?.RequestStop();
        await _stopped.Task.WaitAsync(TimeSpan.FromSeconds(15)).ConfigureAwait(false);
        try
        {
            System.IO.Directory.Delete(Directory, recursive: true);
        }
        catch (IOException)
        {
            // A leftover test database is not worth failing the run over.
        }
    }

    private void Run()
    {
        try
        {
            _store = new HistoryStore(DatabasePath, new StorageOptions());
            _window = new ClipboardMessageWindow("ClipSprite M1-1 capture integration");
            _service = new ClipboardCaptureService(
                _window,
                new ClipboardReaderAdapter(),
                new ClipboardWriterAdapter(),
                _store,
                new CaptureOptions(TimeSpan.FromMilliseconds(60)),
                onEvent: Events.Add);

            _service.Start();
            _ready.TrySetResult();
            _window.RunMessageLoop();
        }
        catch (Exception error)
        {
            _ready.TrySetException(error);
        }
        finally
        {
            try
            {
                _service?.Dispose();
            }
            catch (Exception)
            {
                // Cleanup failures must not mask a test failure.
            }

            try
            {
                _window?.Dispose();
            }
            catch (Exception)
            {
            }

            try
            {
                _store?.Dispose();
            }
            catch (Exception)
            {
            }

            _stopped.TrySetResult();
        }
    }
}

/// <summary>Minimal real-clipboard writer for the integration tests.</summary>
internal static class RealClipboard
{
    private const uint CFUnicodeText = 13;
    private const uint GMEM_MOVEABLE = 0x0002;

#pragma warning disable SYSLIB1054 // Test-only writer; the task book keeps the DllImport form.
    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool OpenClipboard(IntPtr hWndNewOwner);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool CloseClipboard();

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool EmptyClipboard();

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetClipboardData(uint uFormat, IntPtr hMem);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr GetClipboardData(uint uFormat);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint EnumClipboardFormats(uint format);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern uint RegisterClipboardFormat(string lpszFormat);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr GlobalAlloc(uint uFlags, UIntPtr dwBytes);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr GlobalFree(IntPtr hMem);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr GlobalLock(IntPtr hMem);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GlobalUnlock(IntPtr hMem);
#pragma warning restore SYSLIB1054

    public static uint RegisterFormat(string name)
    {
        var id = RegisterClipboardFormat(name);
        Assert.NotEqual(0u, id);
        return id;
    }

    public static void Write(string text, uint extraFormat = 0, bool flagOnly = false)
    {
        OpenOrSkip();
        try
        {
            Assert.True(EmptyClipboard(), "EmptyClipboard failed");
            SetAllocated(CFUnicodeText, Encoding.Unicode.GetBytes(text + "\0"));

            if (extraFormat != 0)
            {
                Assert.True(flagOnly, "the integration cases only use flag formats");
                Marshal.SetLastPInvokeError(0);
                _ = SetClipboardData(extraFormat, IntPtr.Zero);
                Assert.Equal(0, Marshal.GetLastPInvokeError());
            }
        }
        finally
        {
            Assert.True(CloseClipboard(), "CloseClipboard failed");
        }
    }

    public static ClipboardBackup Backup()
    {
        OpenOrSkip();
        try
        {
            var text = ReadTextWhileOpen();
            var formats = new List<uint>();
            var format = 0u;
            while ((format = EnumClipboardFormats(format)) != 0)
            {
                formats.Add(format);
            }

            return new ClipboardBackup(text, formats);
        }
        finally
        {
            _ = CloseClipboard();
        }
    }

    public static void Restore(ClipboardBackup backup, string testName)
    {
        var nonTextFormats = backup.Formats.Exists(id => id != CFUnicodeText);
        try
        {
            OpenOrSkip();
            try
            {
                if (!EmptyClipboard())
                {
                    WriteLog(testName, "restore-failed: EmptyClipboard returned FALSE");
                    return;
                }

                if (backup.Text is not null)
                {
                    SetAllocated(CFUnicodeText, Encoding.Unicode.GetBytes(backup.Text + "\0"));
                }

                WriteLog(testName, nonTextFormats ? "restored-text-only" : "restored-text");
            }
            finally
            {
                _ = CloseClipboard();
            }
        }
        catch (Exception error)
        {
            WriteLog(testName, "restore-failed: " + error.GetType().Name + ": " + error.Message);
        }
    }

    private static string? ReadTextWhileOpen()
    {
        var handle = GetClipboardData(CFUnicodeText);
        if (handle == IntPtr.Zero)
        {
            return null;
        }

        var pointer = GlobalLock(handle);
        if (pointer == IntPtr.Zero)
        {
            return null;
        }

        try
        {
            return Marshal.PtrToStringUni(pointer);
        }
        finally
        {
            _ = GlobalUnlock(handle);
        }
    }

    private static void SetAllocated(uint format, byte[] bytes)
    {
        var handle = GlobalAlloc(GMEM_MOVEABLE, (UIntPtr)(uint)bytes.Length);
        Assert.NotEqual(IntPtr.Zero, handle);

        var pointer = GlobalLock(handle);
        Assert.NotEqual(IntPtr.Zero, pointer);

        try
        {
            Marshal.Copy(bytes, 0, pointer, bytes.Length);
        }
        finally
        {
            _ = GlobalUnlock(handle);
        }

        if (SetClipboardData(format, handle) == IntPtr.Zero)
        {
            _ = GlobalFree(handle);
            Assert.Fail("SetClipboardData failed for format " + format.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }
    }

    private static void OpenOrSkip()
    {
        // Shared with the Platform suite through ClipboardTestWait: one budget,
        // one retry interval, one override variable.
        var environmentValue = Environment.GetEnvironmentVariable(ClipboardTestWait.BudgetVariable);
        if (ClipboardTestWait.TryOpen(
                () => OpenClipboard(IntPtr.Zero),
                environmentValue,
                message => Console.Error.WriteLine(message)))
        {
            return;
        }

        Assert.Fail(
            "UNCOVERED: clipboard could not be opened within "
            + ClipboardTestWait.BudgetMilliseconds(environmentValue, null)
                .ToString(System.Globalization.CultureInfo.InvariantCulture)
            + " ms (desktop locked or held by another process)");
    }

    private static void WriteLog(string testName, string outcome)
    {
        // Resolved on every call and never cached: a guard trip has to surface as
        // a failing test rather than as a log line that quietly went elsewhere.
        var path = ClipboardRestoreLog.Resolve(
            explicitPath: null,
            environmentValue: Environment.GetEnvironmentVariable(ClipboardRestoreLog.EnvironmentVariableName),
            repositoryRoot: ClipboardRestoreLog.RepositoryRoot());

        try
        {
            System.IO.Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.AppendAllText(
                path,
                DateTimeOffset.Now.ToString("O", System.Globalization.CultureInfo.InvariantCulture)
                + " " + testName + " " + outcome + "\n",
                new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        }
        catch (IOException)
        {
            // The log is evidence, not a reason to fail a finished test.
        }
    }
}

internal sealed record ClipboardBackup(string? Text, List<uint> Formats);
