using System;
using System.IO;
using ClipSprite.TestSupport;
using Xunit;

namespace ClipSprite.Shell.Tests;

/// <summary>F-1 (M2-4I-R2): Shell scratch roots and the shared audit guard.</summary>
public sealed class TestWorkspaceTests
{
    [Fact]
    public void TemporaryRoots_AreUnderArtifactsTmp()
    {
        var scratch = Path.Combine(TestWorkspace.RepositoryRoot, "artifacts", "tmp");
        var created = TestPaths.NewDirectory("probe");

        try
        {
            Assert.StartsWith(scratch, TestPaths.TempRoot, StringComparison.OrdinalIgnoreCase);
            Assert.StartsWith(scratch, created, StringComparison.OrdinalIgnoreCase);
            Assert.False(TestWorkspace.IsAuditPath(TestPaths.TempRoot));
            Assert.False(TestWorkspace.IsAuditPath(created));
        }
        finally
        {
            if (Directory.Exists(created))
            {
                Directory.Delete(created, recursive: true);
            }
        }
    }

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
        Assert.False(TestWorkspace.IsAuditPath(TestPaths.TempRoot));
    }

    [Fact]
    public void Root_HonorsTheConfiguredOverride()
    {
        var configured = Environment.GetEnvironmentVariable(TestWorkspace.EnvironmentVariableName);
        var scratch = Path.Combine(TestWorkspace.RepositoryRoot, "artifacts", "tmp");

        if (string.IsNullOrWhiteSpace(configured))
        {
            // No override: the resolver must land in the repository's own tmp tree,
            // never in the machine-wide system temp directory.
            Assert.StartsWith(scratch, TestWorkspace.Root, StringComparison.OrdinalIgnoreCase);
            Assert.NotEqual(Path.GetFullPath(Path.GetTempPath()), TestWorkspace.Root, StringComparer.OrdinalIgnoreCase);
        }
        else
        {
            Assert.Equal(Path.GetFullPath(configured), TestWorkspace.Root, StringComparer.OrdinalIgnoreCase);
        }

        Assert.False(TestWorkspace.IsAuditPath(TestWorkspace.Root));
    }

    [Fact]
    public void NewDirectory_ReturnsDistinctExistingDirectories()
    {
        var first = TestPaths.NewDirectory("probe");
        var second = TestPaths.NewDirectory("probe");

        try
        {
            Assert.NotEqual(first, second, StringComparer.OrdinalIgnoreCase);
            Assert.True(Directory.Exists(first));
            Assert.True(Directory.Exists(second));
            Assert.Equal(TestPaths.TempRoot, Path.GetDirectoryName(first), StringComparer.OrdinalIgnoreCase);
            Assert.Equal(TestPaths.TempRoot, Path.GetDirectoryName(second), StringComparer.OrdinalIgnoreCase);
        }
        finally
        {
            foreach (var directory in new[] { first, second })
            {
                if (Directory.Exists(directory))
                {
                    Directory.Delete(directory, recursive: true);
                }
            }
        }
    }
}