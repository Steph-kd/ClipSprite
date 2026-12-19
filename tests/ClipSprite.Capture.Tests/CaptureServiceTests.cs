using System.Text;
using ClipSprite.Core.Clipboard;
using Xunit;

namespace ClipSprite.Capture.Tests;

public sealed class CaptureServiceTests
{
    [Fact]
    public async Task PausedNotification_DoesNotReadClipboard()
    {
        using var harness = new CaptureHarness();
        harness.Service.Pause();

        harness.Service.OnClipboardUpdate();
        await harness.Service.WaitForIdleAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(0, harness.Reader.Calls);
        var captured = harness.SingleEvent();
        Assert.Equal(CaptureDisposition.SkippedPaused, captured.Disposition);
        Assert.False(captured.FeedbackEligible);
        Assert.Equal(0, harness.Store.GetDiagnostics().ItemCount);
    }

    [Fact]
    public async Task SelfWriteNotification_IsSuppressed()
    {
        using var harness = new CaptureHarness();
        await harness.Service.CopyTextAsync("our own text");
        harness.Writer.OwnerProcessId = (uint)Environment.ProcessId;

        harness.Service.OnClipboardUpdate();
        await harness.Service.WaitForIdleAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(0, harness.Reader.Calls);
        var captured = harness.SingleEvent();
        Assert.Equal(CaptureDisposition.SkippedSelfWrite, captured.Disposition);
        Assert.Equal("self-owner", captured.Reason);
        Assert.False(captured.FeedbackEligible);
        Assert.Equal(0, harness.Store.GetDiagnostics().ItemCount);
    }

    [Fact]
    public async Task PrivacyRefusal_DoesNotStoreOrReadBody()
    {
        using var harness = new CaptureHarness();
        harness.Reader.Fallback = Reads.Refused();

        harness.Service.OnClipboardUpdate();
        await harness.Service.WaitForIdleAsync(TimeSpan.FromSeconds(5));

        var captured = harness.SingleEvent();
        Assert.Equal(CaptureDisposition.SkippedPrivacy, captured.Disposition);
        Assert.Equal("privacy:exclude-from-monitor", captured.Reason);
        Assert.False(captured.FeedbackEligible);
        Assert.Equal(1, harness.Reader.Calls);
        Assert.Equal(0, harness.Store.GetDiagnostics().ItemCount);
    }

    [Fact]
    public async Task NoText_DoesNotStore()
    {
        using var harness = new CaptureHarness();
        harness.Reader.Fallback = Reads.Allow(null);

        harness.Service.OnClipboardUpdate();
        await harness.Service.WaitForIdleAsync(TimeSpan.FromSeconds(5));

        var captured = harness.SingleEvent();
        Assert.Equal(CaptureDisposition.SkippedNoContent, captured.Disposition);
        Assert.False(captured.FeedbackEligible);
        Assert.Equal(0, harness.Store.GetDiagnostics().ItemCount);
    }

    [Fact]
    public async Task PlainText_StoresFullContentAndPreview()
    {
        using var harness = new CaptureHarness();
        const string text = "hello 世界, this is the full body";
        harness.Reader.Fallback = Reads.Allow(text);

        harness.Service.OnClipboardUpdate();
        await harness.Service.WaitForIdleAsync(TimeSpan.FromSeconds(5));

        var captured = harness.SingleEvent();
        Assert.Equal(CaptureDisposition.Captured, captured.Disposition);
        Assert.True(captured.FeedbackEligible);
        Assert.True(captured.ItemId > 0);

        var item = harness.Store.GetRecent(1).Single();
        Assert.Equal(text, item.Content);
        Assert.Equal(text, item.Preview);
        Assert.Equal(Encoding.UTF8.GetByteCount(text), item.ByteSize);
        Assert.Equal(
            ClipboardFingerprint.Compute(ClipboardPayloadKind.Text, Encoding.UTF8.GetBytes(text)),
            item.ContentHash);
        Assert.Equal(captured.ContentHash, item.ContentHash);
    }

    [Fact]
    public async Task DuplicateCopy_MovesToFrontAndEmitsTwoFeedbackEvents()
    {
        using var harness = new CaptureHarness();
        const string text = "copied twice";
        harness.Reader.Fallback = Reads.Allow(text);

        harness.Service.OnClipboardUpdate();
        await harness.Service.WaitForIdleAsync(TimeSpan.FromSeconds(5));
        var firstAt = harness.TimeProvider.Now;
        harness.TimeProvider.Now = firstAt.AddMinutes(1);

        harness.Service.OnClipboardUpdate();
        await harness.Service.WaitForIdleAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(2, harness.Events.Count);
        Assert.Equal(CaptureDisposition.Captured, harness.Events[0].Disposition);
        Assert.Equal(CaptureDisposition.DuplicateMovedToFront, harness.Events[1].Disposition);
        Assert.True(harness.Events[0].FeedbackEligible);
        Assert.True(harness.Events[1].FeedbackEligible);
        Assert.Equal(1, harness.Store.GetDiagnostics().ItemCount);

        var item = harness.Store.GetRecent(1).Single();
        Assert.Equal(harness.Events[0].ItemId, item.Id);
        Assert.Equal(harness.TimeProvider.Now, item.CreatedAt);
    }

    [Fact]
    public async Task ThreeRapidNotifications_AreDebouncedToOneRead()
    {
        using var harness = new CaptureHarness(new CaptureOptions(TimeSpan.FromMilliseconds(80)));
        harness.Reader.Fallback = Reads.Allow("debounced");

        harness.Service.OnClipboardUpdate();
        harness.Service.OnClipboardUpdate();
        harness.Service.OnClipboardUpdate();
        await harness.Service.WaitForIdleAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(1, harness.Reader.Calls);
        var captured = harness.SingleEvent();
        Assert.Equal(CaptureDisposition.Captured, captured.Disposition);
    }

    [Fact]
    public async Task ReadFailure_EmitsFailedUnavailableAndDoesNotStore()
    {
        using var harness = new CaptureHarness();
        harness.Reader.Fallback = Reads.Unavailable(error: 5);

        harness.Service.OnClipboardUpdate();
        await harness.Service.WaitForIdleAsync(TimeSpan.FromSeconds(5));

        var captured = harness.SingleEvent();
        Assert.Equal(CaptureDisposition.FailedUnavailable, captured.Disposition);
        Assert.Equal("unavailable:5", captured.Reason);
        Assert.False(captured.FeedbackEligible);
        Assert.Equal(0, harness.Store.GetDiagnostics().ItemCount);
    }

    [Fact]
    public async Task StoreFailure_EmitsFailedStore()
    {
        using var harness = new CaptureHarness();
        harness.Reader.Fallback = Reads.Allow("cannot be stored");
        harness.Store.Dispose();

        harness.Service.OnClipboardUpdate();
        await harness.Service.WaitForIdleAsync(TimeSpan.FromSeconds(5));

        var captured = harness.SingleEvent();
        Assert.Equal(CaptureDisposition.FailedStore, captured.Disposition);
        Assert.StartsWith("store-failed:", captured.Reason, StringComparison.Ordinal);
        Assert.False(captured.FeedbackEligible);
    }

    [Fact]
    public async Task CopyTextAsync_ArmsGuardAndWritesOnce()
    {
        using var harness = new CaptureHarness();

        var result = await harness.Service.CopyTextAsync("written by us");

        Assert.True(result.Success);
        Assert.Equal(1, harness.Writer.Writes);
        Assert.Equal("written by us", harness.Writer.LastText);

        // The guard was armed by the write: the follow-up notification is ours.
        harness.Writer.OwnerProcessId = (uint)Environment.ProcessId;
        harness.Service.OnClipboardUpdate();
        await harness.Service.WaitForIdleAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(CaptureDisposition.SkippedSelfWrite, harness.SingleEvent().Disposition);
        Assert.Equal(0, harness.Store.GetDiagnostics().ItemCount);
    }
}
