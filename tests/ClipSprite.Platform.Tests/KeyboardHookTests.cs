using ClipSprite.Platform.Windows.Input;
using Xunit;

namespace ClipSprite.Platform.Tests;

/// <summary>
/// The parts of the hook that are pure bookkeeping. Installing a real hook in a
/// unit test would hook the test runner's own desktop, so the install path is
/// exercised through the forced-failure branch the S8 scenario uses.
/// </summary>
public sealed class KeyboardHookTests
{
    [Fact]
    public void ForceFailure_ReportsAccessDeniedWithoutInstalling()
    {
        using var hook = new KeyboardHook();

        var installed = hook.TryInstall(forceFailure: true);

        Assert.False(installed);
        Assert.False(hook.IsInstalled);
        Assert.Equal(5, hook.InstallError); // ERROR_ACCESS_DENIED, the code a real refusal returns
    }

    [Fact]
    public void FreshHook_ReportsNoSamplesAndZeroPercentiles()
    {
        using var hook = new KeyboardHook();

        Assert.Equal(0, hook.SampleCount);
        Assert.Equal(0, hook.DroppedSamples);
        Assert.Empty(hook.CopyCallbackMicroseconds());
        Assert.Equal(0, hook.PercentileMicroseconds(50));
        Assert.Equal(0, hook.PercentileMicroseconds(99));
    }

    [Fact]
    public void FreshHook_CountsEverythingAtZero()
    {
        using var hook = new KeyboardHook();

        Assert.Equal(0, hook.InjectedKeyDowns);
        Assert.Equal(0, hook.RealKeyDowns);
        Assert.Equal(0, hook.CtrlCCount);
        Assert.Equal(0, hook.CtrlXCount);
        Assert.Equal(0, hook.AllocationViolations);
        Assert.Equal(0, hook.MaxCallbackAllocatedBytes());
    }

    [Fact]
    public void FreshHook_ReportsNoRealChordsAndNoTimestamps()
    {
        // The physical keyboard is the only source for these; a test process
        // cannot press it, so all this can prove is the clean starting state the
        // intent gate reads as "no chord yet".
        using var hook = new KeyboardHook();

        Assert.Equal(0, hook.RealCtrlCCount);
        Assert.Equal(0, hook.RealCtrlXCount);
        Assert.Equal(0, hook.LastRealCtrlCTickMs);
        Assert.Equal(0, hook.LastRealCtrlXTickMs);
    }

    [Fact]
    public void NoteInjection_WithoutHook_DoesNotThrow()
    {
        using var hook = new KeyboardHook();

        hook.NoteInjection(0x43);
        hook.NoteInjection(0x58);

        Assert.Equal(0, hook.DispatchSampleCount);
    }

    [Fact]
    public void Uninstall_WithoutInstall_IsHarmless()
    {
        using var hook = new KeyboardHook();

        hook.Uninstall();
        hook.Uninstall();

        Assert.False(hook.IsInstalled);
    }

    [Fact]
    public void SampleCapacity_RejectsNonPositive()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new KeyboardHook(0));
    }
}
