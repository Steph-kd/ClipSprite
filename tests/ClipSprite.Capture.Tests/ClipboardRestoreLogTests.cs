using System.IO;
using Xunit;

namespace ClipSprite.Capture.Tests;

/// <summary>
/// The F-1 guard: the Capture suite's restore log must resolve into this task's
/// scratch tree, and must refuse - without creating anything - to resolve into
/// frozen audit evidence.
/// </summary>
public sealed class ClipboardRestoreLogTests
{
    private static string RepoRoot => ClipboardRestoreLog.RepositoryRoot();

    [Fact]
    public void Resolve_WithNoOverride_LandsInThisTasksTmpDirectory()
    {
        var path = ClipboardRestoreLog.Resolve(null, null, RepoRoot);

        // F-1: the default comes from TestWorkspace, so assert the invariant
        // (under artifacts\tmp, not audit evidence) rather than a literal task
        // directory name that would rot the moment the scratch root moves.
        Assert.StartsWith(
            Path.Combine(RepoRoot, "artifacts", "tmp"), path, StringComparison.OrdinalIgnoreCase);
        Assert.EndsWith("clipboard-restore.log", path, StringComparison.OrdinalIgnoreCase);
        Assert.False(ClipboardRestoreLog.IsAuditEvidencePath(path));
    }

    [Fact]
    public void RestoreLog_DefaultPath_IsUnderArtifactsTmp()
    {
        var path = ClipboardRestoreLog.Resolve(null, null, RepoRoot);

        Assert.StartsWith(
            Path.Combine(RepoRoot, "artifacts", "tmp"), path, StringComparison.OrdinalIgnoreCase);
        Assert.False(ClipboardRestoreLog.IsAuditEvidencePath(path));
        Assert.EndsWith("clipboard-restore.log", path, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Resolve_ExplicitAuditPath_ThrowsAndCreatesNeitherFileNorDirectory()
    {
        var target = Path.Combine(
            RepoRoot, "artifacts", "audits", "guard-probe-" + Guid.NewGuid().ToString("N"));
        var logPath = Path.Combine(target, "clipboard-restore.log");

        var error = Assert.Throws<InvalidOperationException>(
            () => ClipboardRestoreLog.Resolve(logPath, null, RepoRoot));

        Assert.StartsWith(ClipboardRestoreLog.GuardMessagePrefix, error.Message);
        Assert.Contains(Path.GetFullPath(logPath), error.Message);
        Assert.False(Directory.Exists(target), "the guard must not create the directory it refuses");
        Assert.False(File.Exists(logPath), "the guard must not create the file it refuses");
    }

    [Fact]
    public void Resolve_EnvironmentValue_OverridesTheDefault()
    {
        var custom = Path.Combine(RepoRoot, @"artifacts\tmp\restore-log-probe", "custom-restore.log");
        var resolved = ClipboardRestoreLog.Resolve(null, custom, RepoRoot);

        Assert.Equal(custom, resolved);
        Assert.StartsWith(
            Path.Combine(RepoRoot, "artifacts", "tmp"), resolved, StringComparison.OrdinalIgnoreCase);
        Assert.False(ClipboardRestoreLog.IsAuditEvidencePath(resolved));
    }

    [Fact]
    public void Resolve_ExplicitPath_BeatsTheEnvironmentValue()
    {
        var explicitPath = Path.Combine(RepoRoot, @"artifacts\tmp\restore-log-probe", "explicit.log");
        var environmentPath = Path.Combine(RepoRoot, @"artifacts\tmp\restore-log-probe", "environment.log");

        Assert.Equal(explicitPath, ClipboardRestoreLog.Resolve(explicitPath, environmentPath, RepoRoot));
    }

    [Fact]
    public void Resolve_AnotherTasksScratchPath_IsAccepted()
    {
        var other = Path.Combine(RepoRoot, @"artifacts\tmp\task-m1-1R", "clipboard-restore.log");

        Assert.Equal(other, ClipboardRestoreLog.Resolve(other, null, RepoRoot));
        Assert.False(ClipboardRestoreLog.IsAuditEvidencePath(other));
    }

    [Fact]
    public void Resolve_EnvironmentValueInsideAudits_Throws()
    {
        var inside = Path.Combine(
            RepoRoot, "artifacts", "audits", "task-m1-1", "logs", "clipboard-restore.log");

        var error = Assert.Throws<InvalidOperationException>(
            () => ClipboardRestoreLog.Resolve(null, inside, RepoRoot));

        Assert.StartsWith(ClipboardRestoreLog.GuardMessagePrefix, error.Message);
    }

    [Fact]
    public void IsAuditEvidencePath_IsCaseInsensitiveAndPrefixBounded()
    {
        Assert.True(ClipboardRestoreLog.IsAuditEvidencePath(
            Path.Combine(RepoRoot, "ARTIFACTS", "Audits", "task-m1-1", "logs", "x.log")));
        Assert.False(ClipboardRestoreLog.IsAuditEvidencePath(
            Path.Combine(RepoRoot, "artifacts", "audits-sibling", "x.log")));
        Assert.False(ClipboardRestoreLog.IsAuditEvidencePath(RepoRoot));
    }

    [Fact]
    public void RepositoryRoot_HoldsTheSolutionFile()
    {
        Assert.True(File.Exists(Path.Combine(ClipboardRestoreLog.RepositoryRoot(), "ClipSprite.sln")));
    }
}
