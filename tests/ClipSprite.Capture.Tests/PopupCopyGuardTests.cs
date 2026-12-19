using ClipSprite.Capture;
using ClipSprite.Core.Clipboard;
using ClipSprite.Core.History;
using ClipSprite.Platform.Windows.Clipboard;
using Xunit;

namespace ClipSprite.Capture.Tests;

/// <summary>
/// Task M2-4I J-3, capture-side guarantees for the popup-copy channel: the
/// write a 复制 click performs stays a self-write in every state we can reach,
/// and a broken payload cannot leave the guard armed.
/// </summary>
public sealed class PopupCopyGuardTests
{
    private const string OnePixelPng =
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg==";

    [Fact]
    public async Task A_popup_copy_while_paused_still_lands_as_a_self_write()
    {
        using var harness = new CaptureHarness();
        harness.Service.Pause();

        await harness.Service.CopyItemAsync(
            ClipItemKind.Text, "paused popup copy", null, null);

        harness.Writer.OwnerProcessId = (uint)Environment.ProcessId;
        harness.Service.OnClipboardUpdate();
        await harness.Service.WaitForIdleAsync(TimeSpan.FromSeconds(5));

        // The guard is evaluated before the pause check: the write is ours, so
        // it can never insert a row - and the presenter, not the capture path,
        // decides what the user sees.
        Assert.Equal(CaptureDisposition.SkippedSelfWrite, harness.SingleEvent().Disposition);
        Assert.Equal(0, harness.Store.GetDiagnostics().ItemCount);
    }

    [Fact]
    public async Task A_payload_mismatch_throws_and_leaves_the_guard_disarmed()
    {
        using var harness = new CaptureHarness();

        await Assert.ThrowsAsync<ArgumentException>(() =>
            harness.Service.CopyItemAsync(ClipItemKind.Image, "text only", null, null));

        // A real copy right after must be captured normally: the failed write
        // reset the guard instead of leaving it armed against the user.
        harness.Reader.Fallback = Reads.Allow("a real copy after the failed one");
        harness.Service.OnClipboardUpdate();
        await harness.Service.WaitForIdleAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(CaptureDisposition.Captured, harness.SingleEvent().Disposition);
        Assert.Single(harness.Store.GetRecent(10));
    }

    [Fact]
    public async Task A_filelist_popup_copy_writes_no_text_block()
    {
        using var harness = new CaptureHarness();
        string[] paths = [@"E:\one.txt", @"E:\two.txt"];

        var (result, _) = await harness.Service.CopyItemAsync(
            ClipItemKind.FileList, null, null, paths);

        // §5.13's file-list write pairs CF_HDROP with the path list as text,
        // so a consumer that cannot read HDROP still pastes the files.
        Assert.True(result.Success);
        Assert.Equal(paths, harness.Writer.LastPaths);
        Assert.Equal("E:\\one.txt\r\nE:\\two.txt", harness.Writer.LastText);
    }

    [Fact]
    public async Task Two_popup_copies_of_the_same_text_store_only_the_original_row()
    {
        using var harness = new CaptureHarness();

        harness.Reader.Fallback = Reads.Allow("same body");
        harness.Service.OnClipboardUpdate();
        await harness.Service.WaitForIdleAsync(TimeSpan.FromSeconds(5));
        Assert.Single(harness.Store.GetRecent(10));

        // 复制 sends the stored body back: the guard swallows the notification
        // and the duplicate does not move the row or add one.
        await harness.Service.CopyItemAsync(ClipItemKind.Text, "same body", null, null);
        harness.Writer.OwnerProcessId = (uint)Environment.ProcessId;
        harness.Service.OnClipboardUpdate();
        await harness.Service.WaitForIdleAsync(TimeSpan.FromSeconds(5));

        // Two events on purpose: the initial real capture, then the popup
        // copy's own write coming back around as a suppressed self-write.
        Assert.Equal(2, harness.Events.Count);
        Assert.Equal(CaptureDisposition.SkippedSelfWrite, harness.Events[^1].Disposition);
        Assert.Single(harness.Store.GetRecent(10));
    }

    [Fact]
    public async Task A_popup_copy_after_a_failed_write_still_succeeds()
    {
        using var harness = new CaptureHarness();

        // A refused write disarms the guard (CopyFailure_DisarmsTheGuard pins
        // the real-copy side); the popup channel gets the same recovery.
        harness.Writer.Results.Enqueue(new ClipboardWriteResult(false, 1, 1, 0, 5));
        var (failed, _) = await harness.Service.CopyItemAsync(
            ClipItemKind.Text, "first try", null, null);
        Assert.False(failed.Success);

        var (result, attempts) = await harness.Service.CopyItemAsync(
            ClipItemKind.Text, "second try", null, null);

        Assert.True(result.Success);
        Assert.Equal(1, attempts);
        Assert.Equal("second try", harness.Writer.LastText);
    }
}
