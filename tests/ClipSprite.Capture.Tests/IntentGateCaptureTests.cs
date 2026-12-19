using ClipSprite.Core.Clipboard;
using Xunit;

namespace ClipSprite.Capture.Tests;

/// <summary>
/// The intent gate as the capture service applies it: every event carries the
/// verdict, and a change nobody asked for is still stored.
/// </summary>
public sealed class IntentGateCaptureTests
{
    private static CopyIntentObservation FreshCtrlC() =>
        new(Environment.TickCount64, Environment.TickCount64 - 20, 0, HookAvailable: true, ForegroundOwnsClipboard: false);

    private static CopyIntentObservation NoChord() =>
        new(Environment.TickCount64, 0, 0, HookAvailable: true, ForegroundOwnsClipboard: false);

    [Fact]
    public async Task WithoutAnObserverEveryChangeIsIntentlessButStillStored()
    {
        using var harness = new CaptureHarness();

        harness.Service.OnClipboardUpdate();
        await harness.Service.WaitForIdleAsync(TimeSpan.FromSeconds(5));

        var captured = harness.SingleEvent();
        Assert.Equal(CaptureDisposition.Captured, captured.Disposition);
        Assert.False(captured.HasCopyIntent);
        Assert.Equal("no-intent:no-observer", captured.IntentReason);
        Assert.Equal(1, harness.Store.GetDiagnostics().ItemCount);
    }

    [Fact]
    public async Task AFreshCtrlCStampReachesTheEvent()
    {
        using var harness = new CaptureHarness(intentObserver: _ => FreshCtrlC());

        harness.Service.OnClipboardUpdate();
        await harness.Service.WaitForIdleAsync(TimeSpan.FromSeconds(5));

        var captured = harness.SingleEvent();
        Assert.True(captured.HasCopyIntent);
        Assert.Equal("ctrl-c", captured.IntentReason);
    }

    [Fact]
    public async Task AClipboardChangeWithNoChordIsIntentless()
    {
        using var harness = new CaptureHarness(intentObserver: _ => NoChord());

        harness.Service.OnClipboardUpdate();
        await harness.Service.WaitForIdleAsync(TimeSpan.FromSeconds(5));

        var captured = harness.SingleEvent();
        Assert.False(captured.HasCopyIntent);
        Assert.Equal("no-intent:window-expired", captured.IntentReason);
        Assert.Equal(1, harness.Store.GetDiagnostics().ItemCount);
    }

    [Fact]
    public async Task AnUninstalledHookMakesTheGateAnswerNoToAForegroundOwner()
    {
        // Strict: foreground ownership is not evidence, and the observer says
        // the hook cannot supply any either.
        using var harness = new CaptureHarness(
            intentObserver: _ => new CopyIntentObservation(
                Environment.TickCount64, 0, 0, HookAvailable: false, ForegroundOwnsClipboard: true));

        harness.Service.OnClipboardUpdate();
        await harness.Service.WaitForIdleAsync(TimeSpan.FromSeconds(5));

        var captured = harness.SingleEvent();
        Assert.False(captured.HasCopyIntent);
        Assert.Equal("no-intent:hook-unavailable", captured.IntentReason);
    }

    [Fact]
    public async Task LooseModeAcceptsAForegroundOwnerWithoutAHook()
    {
        using var harness = new CaptureHarness(
            intentObserver: _ => new CopyIntentObservation(
                Environment.TickCount64, 0, 0, HookAvailable: false, ForegroundOwnsClipboard: true),
            intentMode: CopyIntentMode.Loose);

        harness.Service.OnClipboardUpdate();
        await harness.Service.WaitForIdleAsync(TimeSpan.FromSeconds(5));

        var captured = harness.SingleEvent();
        Assert.True(captured.HasCopyIntent);
        Assert.Equal("loose:foreground-owns", captured.IntentReason);
    }

    [Fact]
    public async Task AThrowingObserverFailsClosed()
    {
        using var harness = new CaptureHarness(
            intentObserver: _ => throw new InvalidOperationException("hook exploded"));

        harness.Service.OnClipboardUpdate();
        await harness.Service.WaitForIdleAsync(TimeSpan.FromSeconds(5));

        var captured = harness.SingleEvent();
        Assert.Equal(CaptureDisposition.Captured, captured.Disposition);
        Assert.False(captured.HasCopyIntent);
        Assert.Equal("no-intent:observer-failed", captured.IntentReason);
    }

    [Fact]
    public async Task TheObserverReceivesTheOwnerProcessId()
    {
        int? seen = null;

        using var watched = new CaptureHarness(
            intentObserver: pid =>
            {
                seen = pid;
                return NoChord();
            });
        watched.Writer.OwnerProcessId = 4242;

        watched.Service.OnClipboardUpdate();
        await watched.Service.WaitForIdleAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(4242, seen);
    }

    [Fact]
    public async Task AnOwnerProbeWritesTheOwnerLineWithoutClipboardContent()
    {
        var lines = new List<string>();
        var probe = new RecordingOwnerProbe();

        using var harness = new CaptureHarness(
            ownerProbe: probe,
            log: line =>
            {
                lock (lines)
                {
                    lines.Add(line);
                }
            });

        harness.Writer.OwnerProcessId = 777;
        harness.Writer.Sequence = 31337;

        harness.Service.OnClipboardUpdate();
        await harness.Service.WaitForIdleAsync(TimeSpan.FromSeconds(5));

        string? line;
        lock (lines)
        {
            line = lines.FirstOrDefault(text => text.StartsWith("owner ", StringComparison.Ordinal));
        }

        Assert.NotNull(line);

        Assert.StartsWith("owner pid=777 ", line, StringComparison.Ordinal);
        Assert.Contains(" name=probe-host ", line, StringComparison.Ordinal);
        Assert.Contains(" class=Chrome_WidgetWin_1 ", line, StringComparison.Ordinal);
        Assert.Contains(" formats=UnicodeText,Html ", line, StringComparison.Ordinal);
        Assert.Contains(" seq=31337 ", line, StringComparison.Ordinal);
        Assert.Contains(" self=false ", line, StringComparison.Ordinal);
        Assert.Contains(" intent=no-intent:no-observer", line, StringComparison.Ordinal);

        // The line must not be able to carry the clipboard body.
        Assert.DoesNotContain("hello", line, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task AProbeThatThrowsStillLetsTheCaptureFinish()
    {
        using var harness = new CaptureHarness(ownerProbe: new ThrowingOwnerProbe());

        harness.Service.OnClipboardUpdate();
        await harness.Service.WaitForIdleAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(CaptureDisposition.Captured, harness.SingleEvent().Disposition);
    }

    [Fact]
    public async Task ASelfWriteIsStillMarkedAsSuchAndCarriesTheIntentSample()
    {
        using var harness = new CaptureHarness(intentObserver: _ => FreshCtrlC());
        await harness.Service.CopyTextAsync("our own text");
        harness.Writer.OwnerProcessId = (uint)Environment.ProcessId;

        harness.Service.OnClipboardUpdate();
        await harness.Service.WaitForIdleAsync(TimeSpan.FromSeconds(5));

        var captured = harness.SingleEvent();
        Assert.Equal(CaptureDisposition.SkippedSelfWrite, captured.Disposition);

        // The intent sample is recorded, but self-write is the rule that wins:
        // the feedback decision checks it before anything else.
        Assert.Equal("ctrl-c", captured.IntentReason);
        Assert.False(captured.FeedbackEligible);
    }

    [Fact]
    public async Task ADuplicateStillCarriesItsIntent()
    {
        using var harness = new CaptureHarness(intentObserver: _ => FreshCtrlC());
        harness.Reader.Fallback = Reads.Allow("same text twice");

        harness.Service.OnClipboardUpdate();
        await harness.Service.WaitForIdleAsync(TimeSpan.FromSeconds(5));
        harness.Service.OnClipboardUpdate();
        await harness.Service.WaitForIdleAsync(TimeSpan.FromSeconds(5));

        var last = harness.Events[^1];
        Assert.Equal(CaptureDisposition.DuplicateMovedToFront, last.Disposition);
        Assert.True(last.HasCopyIntent);
        Assert.Equal("ctrl-c", last.IntentReason);
    }

    [Fact]
    public async Task APausedSkipAlsoCarriesTheIntentSample()
    {
        // The row is not stored and no feedback may fire, but the event still
        // records what the gate saw, so a trace can explain the silence.
        using var harness = new CaptureHarness(intentObserver: _ => FreshCtrlC());
        harness.Service.Pause();

        harness.Service.OnClipboardUpdate();
        await harness.Service.WaitForIdleAsync(TimeSpan.FromSeconds(5));

        var captured = harness.SingleEvent();
        Assert.Equal(CaptureDisposition.SkippedPaused, captured.Disposition);
        Assert.Equal("ctrl-c", captured.IntentReason);
    }

    [Fact]
    public async Task SwitchingToLooseWhileRunning_takesEffectOnTheNextNotification()
    {
        // M2-4B §9.3: the radio is saved, and "切换立即生效" — the service must
        // not need a restart for the gate to change.
        using var harness = new CaptureHarness(
            intentObserver: _ => new CopyIntentObservation(
                Environment.TickCount64, 0, 0, HookAvailable: false, ForegroundOwnsClipboard: true));

        Assert.Equal(CopyIntentMode.Strict, harness.Service.IntentMode);

        harness.Service.OnClipboardUpdate();
        await harness.Service.WaitForIdleAsync(TimeSpan.FromSeconds(5));
        Assert.False(harness.SingleEvent().HasCopyIntent);

        harness.Service.SetIntentMode(CopyIntentMode.Loose);
        Assert.Equal(CopyIntentMode.Loose, harness.Service.IntentMode);

        harness.Service.OnClipboardUpdate();
        await harness.Service.WaitForIdleAsync(TimeSpan.FromSeconds(5));

        var events = harness.Events;
        Assert.Equal(2, events.Count);
        Assert.True(events[1].HasCopyIntent);
        Assert.Equal("loose:foreground-owns", events[1].IntentReason);
    }

    [Fact]
    public void SwitchingBackToStrict_restoresTheGate()
    {
        using var harness = new CaptureHarness(start: false);

        harness.Service.SetIntentMode(CopyIntentMode.Loose);
        harness.Service.SetIntentMode(CopyIntentMode.Strict);

        Assert.Equal(CopyIntentMode.Strict, harness.Service.IntentMode);
    }

    [Fact]
    public async Task TheObserverIsSampledOncePerNotification()
    {
        var samples = 0;

        using var harness = new CaptureHarness(intentObserver: _ =>
        {
            Interlocked.Increment(ref samples);
            return NoChord();
        });

        harness.Service.OnClipboardUpdate();
        await harness.Service.WaitForIdleAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(1, samples);
    }

    private sealed class RecordingOwnerProbe : IClipboardOwnerProbe
    {
        public ClipboardOwnerSnapshot Inspect(int ownerProcessId) =>
            new("probe-host", "Chrome_WidgetWin_1", "UnicodeText,Html", ForegroundOwnsClipboard: false);
    }

    private sealed class ThrowingOwnerProbe : IClipboardOwnerProbe
    {
        public ClipboardOwnerSnapshot Inspect(int ownerProcessId) =>
            throw new InvalidOperationException("no access");
    }
}
