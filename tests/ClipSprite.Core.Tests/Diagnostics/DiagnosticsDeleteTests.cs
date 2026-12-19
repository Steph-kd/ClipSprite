using ClipSprite.Core.Diagnostics;
using Xunit;

namespace ClipSprite.Core.Tests.Diagnostics;

/// <summary>
/// Task M2-4D-R2 §5: manual single delete must not reuse the retention
/// policy — an explicit user command deletes directly, guarded only by the
/// root containment check. Fixtures live under
/// artifacts\tmp\task-m2-4d\r2\fixtures (never the real data root).
/// </summary>
public sealed class DiagnosticsDeleteTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 11, 16, 12, 0, 0, TimeSpan.Zero);

    private readonly string _root;
    private readonly string _diagnosticsDir;
    private readonly string _logsDir;

    public DiagnosticsDeleteTests()
    {
        // Unique per test run: fixtures must never collide across suites.
        _root = Path.Combine(
            Path.GetTempPath(),
            "clipsprite-m2-4d-r2",
            "delete-" + Guid.NewGuid().ToString("N"));
        _diagnosticsDir = Path.Combine(_root, "diagnostics");
        _logsDir = Path.Combine(_root, "logs");
        _ = Directory.CreateDirectory(_diagnosticsDir);
        _ = Directory.CreateDirectory(_logsDir);
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch (DirectoryNotFoundException)
        {
        }
    }

    private string SeedDump(string name)
    {
        var path = Path.Combine(_diagnosticsDir, name);
        File.WriteAllText(path, "fake dump");
        return path;
    }

    [Fact]
    public void SingleDeleteRemovesRecentFile()
    {
        // A freshly created dump (mtime = now) is exactly the case the
        // retention-plan path silently failed on: too young, never over
        // count. Explicit delete must remove it regardless of age.
        var path = SeedDump("recent.dmp");
        File.SetLastWriteTimeUtc(path, Now.UtcDateTime);
        var deleted = new List<string>();

        var result = DiagnosticsDelete.DeleteExplicit(
            path,
            _diagnosticsDir,
            _logsDir,
            p =>
            {
                deleted.Add(p);
                File.Delete(p);
                return true;
            });

        Assert.True(result.Deleted);
        Assert.Equal("deleted", result.Reason);
        Assert.False(File.Exists(path));
        _ = Assert.Single(deleted);
        Assert.Equal(path, deleted[0]);
    }

    [Fact]
    public void SingleDeleteRejectsPathOutsideRoots()
    {
        // A hostile or stray Tag must never delete outside the two roots,
        // and the file must survive untouched with deleteFile never called.
        SeedDump("keep.dmp");
        var outside = Path.Combine(_root, "outside.dmp");
        File.WriteAllText(outside, "not a diagnostics file");
        var deleted = new List<string>();

        var result = DiagnosticsDelete.DeleteExplicit(
            outside, _diagnosticsDir, _logsDir, p => { deleted.Add(p); return true; });

        Assert.False(result.Deleted);
        Assert.Equal("outside-root", result.Reason);
        Assert.True(File.Exists(outside));
        Assert.Empty(deleted);
    }

    [Fact]
    public void SingleDeleteRejectsSamePrefixSiblingDirectory()
    {
        // The audit's prefix-attack shape, now for the explicit delete: a
        // sibling directory that shares the root's name prefix must not pass
        // the containment check (diagnostics-evil is not diagnostics).
        var evil = _root + "-evil";
        _ = Directory.CreateDirectory(evil);
        try
        {
            var victim = Path.Combine(evil, "victim.dmp");
            File.WriteAllText(victim, "outside the real root");
            var deleted = new List<string>();

            var result = DiagnosticsDelete.DeleteExplicit(
                victim, _diagnosticsDir, _logsDir, p => { deleted.Add(p); return true; });

            Assert.False(result.Deleted);
            Assert.Equal("outside-root", result.Reason);
            Assert.True(File.Exists(victim));
            Assert.Empty(deleted);
        }
        finally
        {
            Directory.Delete(evil, recursive: true);
        }
    }

    [Fact]
    public void SingleDeleteOnMissingFileReportsNotFound()
    {
        var missing = Path.Combine(_diagnosticsDir, "ghost.dmp");
        var deleted = new List<string>();

        var result = DiagnosticsDelete.DeleteExplicit(
            missing, _diagnosticsDir, _logsDir, p => { deleted.Add(p); return true; });

        Assert.False(result.Deleted);
        Assert.Equal("not-found", result.Reason);
        Assert.Empty(deleted);
    }
}
