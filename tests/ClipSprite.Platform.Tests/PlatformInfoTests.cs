using ClipSprite.Platform.Windows;
using Xunit;

namespace ClipSprite.Platform.Tests;

public class PlatformInfoTests
{
    [Fact]
    public void CurrentSystem_Is_Windows()
    {
        Assert.True(PlatformInfo.IsWindows);
    }
}
