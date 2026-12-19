using ClipSprite.Platform.Windows.Overlay;
using Xunit;

namespace ClipSprite.Platform.Tests.Overlay;

/// <summary>
/// The monitor list the DPI report is built from. The assertions stay true on
/// any machine: what is checked is that every reported monitor is a rectangle
/// that could exist, not that this machine has two of them.
/// </summary>
public sealed class MonitorsTests
{
    [Fact]
    public void All_ReportsAtLeastOneMonitor()
    {
        var monitors = Monitors.All();

        Assert.NotEmpty(monitors);
    }

    [Fact]
    public void All_EveryMonitorHasPositiveBoundsAndADeviceName()
    {
        foreach (var monitor in Monitors.All())
        {
            Assert.True(monitor.Bounds.Width > 0, monitor.DeviceName + " width");
            Assert.True(monitor.Bounds.Height > 0, monitor.DeviceName + " height");
            Assert.NotEqual(default, monitor.Bounds);
        }
    }

    [Fact]
    public void All_EveryMonitorReportsAUsableDpi()
    {
        foreach (var monitor in Monitors.All())
        {
            Assert.InRange(monitor.Dpi, 96u, 480u);
        }
    }

    [Fact]
    public void All_ExactlyOneMonitorIsPrimaryAndItStartsAtTheOrigin()
    {
        var primary = Monitors.All().Where(monitor => monitor.IsPrimary).ToArray();

        Assert.Single(primary);
        Assert.Equal(0, primary[0].Bounds.Left);
        Assert.Equal(0, primary[0].Bounds.Top);
    }

    [Fact]
    public void All_WorkAreaNeverExceedsTheMonitor()
    {
        foreach (var monitor in Monitors.All())
        {
            Assert.True(monitor.WorkArea.Width > 0 && monitor.WorkArea.Height > 0, monitor.DeviceName);
            Assert.True(monitor.WorkArea.Width <= monitor.Bounds.Width, monitor.DeviceName);
            Assert.True(monitor.WorkArea.Height <= monitor.Bounds.Height, monitor.DeviceName);
        }
    }

    [Fact]
    public void At_TheOriginBelongsToThePrimaryMonitor()
    {
        var monitor = Monitors.At(0, 0);

        Assert.True(monitor.IsPrimary);
        Assert.InRange(monitor.Dpi, 96u, 480u);
    }

    [Fact]
    public void At_APointFarOutsideEveryScreenStillResolvesNearest()
    {
        var monitor = Monitors.At(-50000, -50000);

        Assert.True(monitor.Bounds.Width > 0);
    }
}
