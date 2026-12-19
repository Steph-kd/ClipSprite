using System.IO;
using ClipSprite.Core.Supervision;
using Xunit;

namespace ClipSprite.Core.Tests.Supervision;

/// <summary>
/// Task M2-4H H-2: the heartbeat both processes agree on.
/// </summary>
public sealed class HeartbeatFileTests : IDisposable
{
    private readonly string _root = Path.Combine(
        Path.GetTempPath(),
        "task-m2-4h",
        "heartbeat-tests",
        Guid.NewGuid().ToString("N"));

    private string Path_ => Path.Combine(_root, "diagnostics", "heartbeat");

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
    public void TheLineIsTheTickThenTheIsoTimestamp()
    {
        var utc = new DateTimeOffset(2026, 11, 20, 16, 36, 7, TimeSpan.Zero);
        var line = HeartbeatFile.Format(1234567, utc);

        Assert.Equal("1234567|2026-11-20T16:36:07.0000000+00:00", line);
        Assert.Equal('|', HeartbeatFile.Separator);
    }

    [Fact]
    public void AWriteCanBeReadBack()
    {
        Assert.True(HeartbeatFile.TryWrite(Path_, 42, DateTimeOffset.UtcNow));
        Assert.True(HeartbeatFile.TryReadTick(Path_, out var tick));
        Assert.Equal(42, tick);
    }

    [Fact]
    public void ItCreatesTheDiagnosticsDirectory()
    {
        Assert.False(Directory.Exists(Path.GetDirectoryName(Path_)));

        Assert.True(HeartbeatFile.TryWrite(Path_, 1, DateTimeOffset.UtcNow));

        Assert.True(File.Exists(Path_));
    }

    [Fact]
    public void ASecondWriteReplacesTheFirstWithoutLeavingTheTemporaryFile()
    {
        Assert.True(HeartbeatFile.TryWrite(Path_, 1, DateTimeOffset.UtcNow));
        Assert.True(HeartbeatFile.TryWrite(Path_, 2, DateTimeOffset.UtcNow));

        Assert.True(HeartbeatFile.TryReadTick(Path_, out var tick));
        Assert.Equal(2, tick);
        Assert.False(File.Exists(Path_ + HeartbeatFile.TempSuffix));
    }

    [Fact]
    public void AMissingFileReadsFalse()
        => Assert.False(HeartbeatFile.TryReadTick(Path.Combine(_root, "nope"), out _));

    [Fact]
    public void AMalformedFileReadsFalse()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path_)!);
        File.WriteAllText(Path_, "not-a-tick|2026-11-20T00:00:00Z");

        Assert.False(HeartbeatFile.TryReadTick(Path_, out _));
    }

    [Fact]
    public void ABareTickWithoutASeparatorStillReads()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path_)!);
        File.WriteAllText(Path_, "77");

        Assert.True(HeartbeatFile.TryReadTick(Path_, out var tick));
        Assert.Equal(77, tick);
    }

    [Fact]
    public void AnEmptyPathIsRejectedWithoutThrowing()
    {
        Assert.False(HeartbeatFile.TryWrite(string.Empty, 1, DateTimeOffset.UtcNow));
        Assert.False(HeartbeatFile.TryReadTick(string.Empty, out _));
    }
}