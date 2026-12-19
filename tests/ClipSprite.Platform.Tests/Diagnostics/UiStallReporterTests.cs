using System.IO;
using System.Text;
using ClipSprite.Platform.Windows.Diagnostics;
using Xunit;

namespace ClipSprite.Platform.Tests.Diagnostics;

/// <summary>
/// Task M2-4H H-1: the stall record is plain text written by a path that
/// cannot itself freeze the process.
/// </summary>
public sealed class UiStallReporterTests : IDisposable
{
    private readonly string _root = Path.Combine(
        Path.GetTempPath(),
        "task-m2-4h",
        "stall-reporter-tests",
        Guid.NewGuid().ToString("N"));

    private string DiagnosticsDir => Path.Combine(_root, "diagnostics");

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_root))
            {
                Directory.Delete(_root, recursive: true);
            }
        }
        catch (Exception)
        {
            // A leftover temp directory must not fail a test run.
        }
    }

    [Fact]
    public void ItWritesOnePlainTextFileWithTheFourFixedLines()
    {
        Assert.True(UiStallReporter.TryWrite(DiagnosticsDir, "ui-thread-stalled", 6123, "count=21;ui=42:Wait/UserRequest", out var path));

        Assert.NotNull(path);
        Assert.True(File.Exists(path));
        Assert.StartsWith("stall-", Path.GetFileName(path), StringComparison.Ordinal);
        Assert.EndsWith(".txt", Path.GetFileName(path), StringComparison.Ordinal);

        var lines = File.ReadAllLines(path!);
        Assert.Equal(4, lines.Length);
        Assert.StartsWith("time=", lines[0], StringComparison.Ordinal);
        Assert.Equal("reason=ui-thread-stalled", lines[1]);
        Assert.Equal("stalledMs=6123", lines[2]);
        Assert.Equal("threads=count=21;ui=42:Wait/UserRequest", lines[3]);
    }

    [Fact]
    public void TheFileCarriesNoByteOrderMark()
    {
        Assert.True(UiStallReporter.TryWrite(DiagnosticsDir, "ui-thread-stalled", 1, string.Empty, out var path));

        var head = File.ReadAllBytes(path!)[..3];
        Assert.NotEqual(new byte[] { 0xEF, 0xBB, 0xBF }, head);
    }

    [Fact]
    public void ItCreatesTheDiagnosticsDirectoryWhenMissing()
    {
        Assert.False(Directory.Exists(DiagnosticsDir));

        Assert.True(UiStallReporter.TryWrite(DiagnosticsDir, "ui-thread-stalled", 1, string.Empty));

        Assert.True(Directory.Exists(DiagnosticsDir));
        Assert.Single(Directory.GetFiles(DiagnosticsDir, "stall-*.txt"));
    }

    [Fact]
    public void TwoStallsInsideOneSecondGetTwoFilesInsteadOfOverwriting()
    {
        Assert.True(UiStallReporter.TryWrite(DiagnosticsDir, "ui-thread-stalled", 1, "first", out var first));
        Assert.True(UiStallReporter.TryWrite(DiagnosticsDir, "ui-thread-stalled", 2, "second", out var second));

        Assert.NotEqual(first, second);
        Assert.Equal(2, Directory.GetFiles(DiagnosticsDir, "stall-*.txt").Length);
        Assert.Contains("threads=first", File.ReadAllText(first!), StringComparison.Ordinal);
        Assert.Contains("threads=second", File.ReadAllText(second!), StringComparison.Ordinal);
    }

    [Fact]
    public void AFailingWriteReturnsFalseInsteadOfThrowing()
    {
        // The "directory" is an existing file, so CreateDirectory can never
        // succeed and every retry fails the same way.
        Directory.CreateDirectory(_root);
        var blocked = Path.Combine(_root, "blocked");
        File.WriteAllText(blocked, "x");

        Assert.False(UiStallReporter.TryWrite(blocked, "ui-thread-stalled", 1, string.Empty, out var path));
        Assert.Null(path);
    }

    [Fact]
    public void AnEmptyDirectoryIsRejectedWithoutTouchingTheDisk()
    {
        Assert.False(UiStallReporter.TryWrite(string.Empty, "ui-thread-stalled", 1, string.Empty));
        Assert.False(UiStallReporter.TryWrite("   ", "ui-thread-stalled", 1, string.Empty));
    }

    [Fact]
    public void TheRetryScheduleIsTheDocumentedThreeDelays()
    {
        Assert.Equal(new[] { 50, 150, 400 }, UiStallReporter.RetryDelaysMs);
        Assert.Equal("stall-", UiStallReporter.FileNamePrefix);
        Assert.Equal(".txt", UiStallReporter.FileNameSuffix);
        Assert.Equal(new[] { "time=", "reason=", "stalledMs=", "threads=" }, UiStallReporter.LinePrefixes);
    }

    [Fact]
    public void TheFileNameIsTheLocalTimestampToTheSecond()
    {
        Assert.Equal(
            "stall-20261120-163607.txt",
            UiStallReporter.BuildFileName(new DateTime(2026, 11, 20, 16, 36, 7)));
    }
}