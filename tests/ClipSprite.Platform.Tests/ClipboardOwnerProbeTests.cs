using ClipSprite.Core.Clipboard;
using ClipSprite.Platform.Windows.Clipboard;
using Xunit;

namespace ClipSprite.Platform.Tests;

/// <summary>
/// The A0 owner probe. Only the parts that can be asserted without disturbing
/// the machine's clipboard are exercised here; the format list of a real copy is
/// read in the step-1 evidence run, not in a unit test.
/// </summary>
public sealed class ClipboardOwnerProbeTests
{
    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(int.MaxValue)]
    public void AnImpossibleProcessIdIsReportedAsUnknownRatherThanThrown(int processId)
    {
        var snapshot = new ClipboardOwnerProbe().Inspect(processId);

        Assert.Equal("unknown", snapshot.ProcessName);
    }

    [Fact]
    public void TheOwnProcessCanBeDescribed()
    {
        var snapshot = new ClipboardOwnerProbe().Inspect(Environment.ProcessId);

        Assert.False(string.IsNullOrEmpty(snapshot.ProcessName));
        Assert.NotEqual("unknown", snapshot.ProcessName);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-42)]
    public void NoProcessIdNeverOwnsTheForegroundWindow(int processId)
        => Assert.False(ClipboardOwnerProbe.ForegroundOwns(processId));

    [Fact]
    public void AnEmptyFormatListIsNamedEmpty()
        => Assert.Equal("empty", ClipboardOwnerProbe.DescribeFormats([]));

    [Fact]
    public void AFewFormatsAreJoinedInOrder()
        => Assert.Equal(
            "UnicodeText,Html,DIBV5",
            ClipboardOwnerProbe.DescribeFormats(["UnicodeText", "Html", "DIBV5"]));

    [Fact]
    public void ABusyClipboardIsSummarisedAfterTheCap()
    {
        var names = Enumerable.Range(0, ClipboardOwnerProbe.MaxFormatsListed + 8)
            .Select(index => "format-" + index.ToString(System.Globalization.CultureInfo.InvariantCulture))
            .ToList();

        var described = ClipboardOwnerProbe.DescribeFormats(names);

        Assert.EndsWith(",+8 more", described, StringComparison.Ordinal);
        Assert.Equal(
            ClipboardOwnerProbe.MaxFormatsListed,
            described.Split(',').Count(part => part.StartsWith("format-", StringComparison.Ordinal)));
    }

    [Fact]
    public void TheCapIsTheDocumentedOne()
        => Assert.Equal(32, ClipboardOwnerProbe.MaxFormatsListed);

    [Fact]
    public void AnUnavailableSnapshotClaimsNeitherNameNorOwnership()
    {
        var snapshot = ClipboardOwnerSnapshot.Unavailable;

        Assert.Equal("unknown", snapshot.ProcessName);
        Assert.Equal(string.Empty, snapshot.WindowClass);
        Assert.Equal("unavailable", snapshot.Formats);
        Assert.False(snapshot.ForegroundOwnsClipboard);
    }
}
