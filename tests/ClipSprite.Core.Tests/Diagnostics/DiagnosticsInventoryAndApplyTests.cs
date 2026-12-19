using System.IO;
using ClipSprite.Core.Diagnostics;
using Xunit;

namespace ClipSprite.Core.Tests;

/// <summary>
/// TASK-M2-4D: filesystem inventory + delete execution tests, all under an
/// isolated fixture root (never data\user). LockedFileIsReportedNotThrown
/// opens a real handle with FileShare.None to simulate a locked file.
/// </summary>
public class DiagnosticsInventoryAndApplyTests : IDisposable
{
    private readonly string _root;
    private readonly string _diagnosticsDir;
    private readonly string _logsDir;

    public DiagnosticsInventoryAndApplyTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "clipsprite-m2-4d-tests", Guid.NewGuid().ToString("N"));
        _diagnosticsDir = Path.Combine(_root, "diagnostics");
        _logsDir = Path.Combine(_root, "logs");
        Directory.CreateDirectory(_diagnosticsDir);
        Directory.CreateDirectory(_logsDir);
    }

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch { /* best effort */ }
    }

    private static DiagnosticsFileInfo WriteFile(string dir, string name, int bytes = 10)
    {
        var path = Path.Combine(dir, name);
        File.WriteAllBytes(path, new byte[bytes]);
        var info = new FileInfo(path);
        return new DiagnosticsFileInfo(
            info.FullName, info.Name, info.Length,
            new DateTimeOffset(info.LastWriteTimeUtc, TimeSpan.Zero),
            name.EndsWith(".dmp", StringComparison.OrdinalIgnoreCase) ? DiagnosticsFileKind.CrashDump
                : name.EndsWith(".log", StringComparison.OrdinalIgnoreCase) ? DiagnosticsFileKind.Log
                : DiagnosticsFileKind.Other);
    }

    // ---- Scan ----------------------------------------------------------

    [Fact]
    public void ScanIgnoresSubdirectoriesAndOtherExtensions()
    {
        WriteFile(_diagnosticsDir, "a.dmp");
        WriteFile(_diagnosticsDir, "notes.txt");
        Directory.CreateDirectory(Path.Combine(_diagnosticsDir, "sub"));
        WriteFile(Path.Combine(_diagnosticsDir, "sub"), "nested.dmp");
        WriteFile(_logsDir, "shell.log");
        WriteFile(_logsDir, "shell.log.1"); // other extension ignored

        var inventory = DiagnosticsInventory.Scan(_diagnosticsDir, _logsDir);

        Assert.Equal(2, inventory.Count);
        Assert.Contains(inventory, f => f.FileName == "a.dmp" && f.Kind == DiagnosticsFileKind.CrashDump);
        Assert.Contains(inventory, f => f.FileName == "shell.log" && f.Kind == DiagnosticsFileKind.Log);
        Assert.DoesNotContain(inventory, f => f.FileName.Contains("nested"));
        Assert.DoesNotContain(inventory, f => f.FileName.EndsWith(".txt", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(inventory, f => f.FileName.EndsWith(".log.1", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void MissingDirectoriesYieldEmptyInventory()
    {
        var missing1 = Path.Combine(_root, "nope1");
        var missing2 = Path.Combine(_root, "nope2");
        var inventory = DiagnosticsInventory.Scan(missing1, missing2);
        Assert.Empty(inventory);
    }

    [Fact]
    public void ScanReportsSizesFromTheTwoRoots()
    {
        WriteFile(_diagnosticsDir, "a.dmp", bytes: 1234);
        WriteFile(_logsDir, "b.log", bytes: 5678);

        var inventory = DiagnosticsInventory.Scan(_diagnosticsDir, _logsDir);

        Assert.Equal(1234, inventory.Single(f => f.FileName == "a.dmp").Bytes);
        Assert.Equal(5678, inventory.Single(f => f.FileName == "b.log").Bytes);
    }

    // ---- Apply ---------------------------------------------------------

    [Fact]
    public void ApplyRejectsPathsOutsideTheTwoRoots()
    {
        var outside = Path.Combine(_root, "outside", "victim.dmp");
        Directory.CreateDirectory(Path.GetDirectoryName(outside)!);
        File.WriteAllBytes(outside, new byte[7]);

        var decisions = new[]
        {
            new RetentionDecision(outside, DiagnosticsFileKind.CrashDump, RetentionReason.ExceedsMaxCount),
            // same-prefix-but-different-directory attack (diagnostics-evil ≠ diagnostics)
            new RetentionDecision(
                Path.Combine(_root, "diagnostics-evil", "x.dmp"),
                DiagnosticsFileKind.CrashDump, RetentionReason.ExceedsMaxCount),
        };

        var result = DiagnosticsRetentionPolicy.Apply(decisions, _diagnosticsDir, _logsDir, p => { File.Delete(p); return true; });

        Assert.Equal(0, result.Deleted);
        Assert.Equal(0, result.FreedBytes);
        Assert.Equal(2, result.Failures.Count);
        Assert.All(result.Failures, f => f.StartsWith("outside-root:", StringComparison.Ordinal));
        Assert.True(File.Exists(outside));
        Assert.False(Directory.Exists(Path.Combine(_root, "diagnostics-evil")));
    }

    [Fact]
    public void ApplyDeletesInsideRootsAndCountsFreedBytes()
    {
        var a = WriteFile(_diagnosticsDir, "a.dmp", bytes: 100);
        var b = WriteFile(_logsDir, "b.log", bytes: 50);
        var decisions = new[]
        {
            new RetentionDecision(a.FullPath, DiagnosticsFileKind.CrashDump, RetentionReason.OlderThanMaxAge),
            new RetentionDecision(b.FullPath, DiagnosticsFileKind.Log, RetentionReason.ExceedsMaxCount),
        };

        var result = DiagnosticsRetentionPolicy.Apply(decisions, _diagnosticsDir, _logsDir, p => { File.Delete(p); return true; });

        Assert.Equal(2, result.Deleted);
        Assert.Equal(150, result.FreedBytes);
        Assert.Empty(result.Failures);
        Assert.False(File.Exists(a.FullPath));
        Assert.False(File.Exists(b.FullPath));
    }

    [Fact]
    public void LockedFileIsReportedNotThrown()
    {
        var path = Path.Combine(_diagnosticsDir, "locked.dmp");
        File.WriteAllBytes(path, new byte[42]);

        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None);
        var decisions = new[]
        {
            new RetentionDecision(path, DiagnosticsFileKind.CrashDump, RetentionReason.OlderThanMaxAge),
        };

        var result = DiagnosticsRetentionPolicy.Apply(decisions, _diagnosticsDir, _logsDir, p => { File.Delete(p); return true; });

        Assert.Equal(0, result.Deleted);
        Assert.Equal(0, result.FreedBytes);
        var failure = Assert.Single(result.Failures);
        Assert.StartsWith("delete-failed:locked.dmp:", failure);
        Assert.True(File.Exists(path));
    }

    [Fact]
    public void ApplyNeverTouchesDataUserLikeFiles()
    {
        // A fake "owner data" tree next to the two roots must be untouched,
        // because only *.dmp in diagnostics and *.log in logs are ever planned.
        var blobs = Path.Combine(_root, "blobs");
        Directory.CreateDirectory(blobs);
        var blob = Path.Combine(blobs, "hash.png");
        File.WriteAllBytes(blob, new byte[] { 1, 2, 3 });

        var plan = DiagnosticsRetentionPolicy.Plan(
            new[] { WriteFile(_diagnosticsDir, "old.dmp") },
            DateTimeOffset.UtcNow,
            new DiagnosticsRetentionOptions());

        Assert.DoesNotContain(plan, d => d.FullPath.Contains("blobs"));
        Assert.True(File.Exists(blob));
    }
}
