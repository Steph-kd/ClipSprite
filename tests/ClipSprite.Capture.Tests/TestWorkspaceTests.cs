using System;
using System.IO;
using ClipSprite.TestSupport;
using Xunit;

namespace ClipSprite.Capture.Tests;

/// <summary>
/// F-1 (M2-4I-R2): the shared resolver's per-suite directory is created under the run's
/// scratch root and never lands in frozen audit evidence.
/// </summary>
public sealed class TestWorkspaceTests
{
    [Fact]
    public void For_CreatesTheSuiteDirectoryUnderTheScratchRoot()
    {
        var suite = "probe-" + Guid.NewGuid().ToString("N");
        var created = TestWorkspace.For(suite);

        try
        {
            Assert.True(Directory.Exists(created));
            Assert.Equal(TestWorkspace.Root, Path.GetDirectoryName(created), StringComparer.OrdinalIgnoreCase);
            Assert.Equal(created, TestWorkspace.For(suite), StringComparer.OrdinalIgnoreCase);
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
}