using System;
using System.IO;
using ClipSprite.TestSupport;
using Xunit;

namespace ClipSprite.Sprites.Tests;

/// <summary>F-1 (M2-4I-R2): the Sprites scratch root is under the run's artifacts\tmp area.</summary>
public sealed class TestWorkspaceRootTests
{
    [Fact]
    public void DefaultTempRoot_IsUnderArtifactsTmp()
    {
        var resolved = TestTempRoot.Resolve();

        Assert.StartsWith(
            Path.Combine(TestWorkspace.RepositoryRoot, "artifacts", "tmp"),
            resolved,
            StringComparison.OrdinalIgnoreCase);
        Assert.False(TestWorkspace.IsAuditPath(resolved));
    }

    [Fact]
    public void ResolveLog_StaysUnderTheSuiteDirectoryAndCreatesNoFile()
    {
        var fileName = "probe-" + Guid.NewGuid().ToString("N") + ".log";
        var resolved = TestWorkspace.ResolveLog("sprites", fileName);

        Assert.Equal(TestWorkspace.For("sprites"), Path.GetDirectoryName(resolved), StringComparer.OrdinalIgnoreCase);
        Assert.Equal(fileName, Path.GetFileName(resolved), StringComparer.OrdinalIgnoreCase);
        Assert.False(TestWorkspace.IsAuditPath(resolved));

        // Resolving a log path must not touch the disk; the fixture creates it on demand.
        Assert.False(File.Exists(resolved));
    }
}