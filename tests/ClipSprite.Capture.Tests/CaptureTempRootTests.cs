using System.IO;
using ClipSprite.TestSupport;
using Xunit;

namespace ClipSprite.Capture.Tests;

/// <summary>
/// The F-6 guard: the Capture fixtures' temporary root must be the one the run
/// asked for, must fall back to this task's own scratch tree when it is not set,
/// and must never resolve into frozen audit evidence.
/// </summary>
public sealed class CaptureTempRootTests
{
    [Fact]
    public void Resolve_WithNoOverride_UsesThisTasksScratchTree()
    {
        var resolved = CaptureTempRoot.Resolve(null, @"C:\repo");

        Assert.StartsWith(
            Path.Combine(@"C:\repo", "artifacts", "tmp"), resolved, StringComparison.OrdinalIgnoreCase);
        Assert.False(TestWorkspace.IsAuditPath(resolved));
        Assert.DoesNotContain("task-m1-1", resolved, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("task-m1-0", resolved, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("task-m1-2B", resolved, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Resolve_BlankEnvironmentValue_FallsBackToTheDefault()
    {
        Assert.Equal(
            CaptureTempRoot.Resolve(null, @"C:\repo"),
            CaptureTempRoot.Resolve("   ", @"C:\repo"));
    }

    [Fact]
    public void Resolve_EnvironmentValue_OverridesTheDefault()
    {
        Assert.Equal(@"C:\elsewhere\tmp", CaptureTempRoot.Resolve(@"C:\elsewhere\tmp", @"C:\repo"));
    }

    [Fact]
    public void ResolveRequired_MissingVariable_FallsBackToThisTasksScratchTree()
    {
        var resolved = CaptureTempRoot.ResolveRequired(null, @"C:\repo");

        Assert.Equal(Path.Combine(@"C:\repo", @"artifacts\tmp\capture-tests"), resolved);
        Assert.DoesNotContain(@"artifacts\audits", resolved, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void ResolveRequired_BlankVariable_TakesTheSameFallback()
    {
        Assert.Equal(
            CaptureTempRoot.ResolveRequired(null, @"C:\repo"),
            CaptureTempRoot.ResolveRequired("   ", @"C:\repo"));
    }

    [Fact]
    public void ResolveRequired_EnvironmentValue_Wins()
    {
        Assert.Equal(
            @"C:\elsewhere\tmp",
            CaptureTempRoot.ResolveRequired(@"C:\elsewhere\tmp", @"C:\repo"));
    }

    [Fact]
    public void ResolveRequired_FallbackIsNotUnderTheAuditTree()
    {
        var resolved = CaptureTempRoot.ResolveRequired(null, Path.GetTempPath());

        Assert.DoesNotContain("audits", resolved, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("tmp", resolved, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void ResolveRequired_AuditPath_Throws()
    {
        var inside = Path.Combine(@"C:\repo", "artifacts", "audits", "task-m1-2B", "scratch");

        var error = Assert.Throws<InvalidOperationException>(
            () => CaptureTempRoot.ResolveRequired(inside, @"C:\repo"));

        Assert.StartsWith(CaptureTempRoot.AuditMessagePrefix, error.Message);
        Assert.Contains(Path.GetFullPath(inside), error.Message);
    }

    [Fact]
    public void ResolveRequired_ScratchPath_IsResolved()
    {
        var asked = Path.Combine(@"C:\repo", "artifacts", "tmp", "capture-scratch-probe");
        var resolved = CaptureTempRoot.ResolveRequired(asked, @"C:\repo");

        Assert.Equal(asked, resolved);
        Assert.StartsWith(
            Path.Combine(@"C:\repo", "artifacts", "tmp"), resolved, StringComparison.OrdinalIgnoreCase);
        Assert.False(TestWorkspace.IsAuditPath(resolved));
    }

    [Fact]
    public void HarnessTempRoot_IsTheRunsScratchRoot()
    {
        Assert.DoesNotContain("task-m1-1", CaptureHarness.TempRoot, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("task-m1-0", CaptureHarness.TempRoot, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(@"artifacts\audits", CaptureHarness.TempRoot, StringComparison.OrdinalIgnoreCase);
    }
}
