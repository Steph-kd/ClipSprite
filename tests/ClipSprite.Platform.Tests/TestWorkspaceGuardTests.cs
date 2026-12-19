using System.IO;
using ClipSprite.TestSupport;
using Xunit;

namespace ClipSprite.Platform.Tests;

/// <summary>F-1 (M2-4I-R2): the shared scratch resolver refuses frozen audit evidence.</summary>
public sealed class TestWorkspaceGuardTests
{
    [Fact]
    public void TestWorkspace_RefusesAuditEvidencePaths()
    {
        var auditPath = Path.Combine(
            TestWorkspace.RepositoryRoot, "artifacts", "audits", "task-m2-4i", "logs", "x.log");

        Assert.True(TestWorkspace.IsAuditPath(auditPath));
        Assert.True(TestWorkspace.IsAuditPath(auditPath.Replace('\\', '/')));

        var error = Assert.Throws<InvalidOperationException>(
            () => TestWorkspace.ThrowIfAuditPath(auditPath));

        Assert.StartsWith("test-path-must-not-point-into-audit-evidence:", error.Message);
        Assert.Contains(auditPath, error.Message);
        Assert.False(TestWorkspace.IsAuditPath(Path.Combine(TestWorkspace.Root, "platform")));
    }

    [Fact]
    public void IsAuditPath_RequiresAdjacentSegmentsAndAcceptsBothSeparators()
    {
        Assert.True(TestWorkspace.IsAuditPath(@"C:\repo\artifacts\audits\task-x\a.log"));
        Assert.True(TestWorkspace.IsAuditPath("C:/repo/artifacts/audits/task-x/a.log"));
        Assert.True(TestWorkspace.IsAuditPath(@"C:\REPO\Artifacts\Audits\a.log"));

        // A prefix/Contains match would freeze these; only the adjacent
        // artifacts -> audits segment pair is frozen evidence.
        Assert.False(TestWorkspace.IsAuditPath(@"C:\repo\artifacts\audits-sibling\a.log"));
        Assert.False(TestWorkspace.IsAuditPath(@"C:\repo\audits\artifacts\a.log"));
        Assert.False(TestWorkspace.IsAuditPath(@"C:\repo\artifacts\tmp\audits\a.log"));
    }
}