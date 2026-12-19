using ClipSprite.Shell.App;
using ClipSprite.Shell.Settings;
using ClipSprite.Shell.Startup;
using Xunit;

namespace ClipSprite.Shell.Tests;

public sealed class CloseBehaviorPolicyTests
{
    [Theory]
    [InlineData(CloseBehavior.MinimizeToTray, false, CloseAction.Hide)]
    [InlineData(CloseBehavior.Exit, false, CloseAction.Exit)]
    [InlineData(CloseBehavior.MinimizeToTray, true, CloseAction.Exit)]
    [InlineData(CloseBehavior.Exit, true, CloseAction.Exit)]
    public void TheCloseMatrixMatchesTheTaskBook(
        CloseBehavior setting,
        bool sessionEnding,
        CloseAction expected)
    {
        Assert.Equal(expected, CloseBehaviorPolicy.Decide(setting, sessionEnding));
    }

    [Fact]
    public void UndefinedSettingFallsBackToHiding()
    {
        Assert.Equal(CloseAction.Hide, CloseBehaviorPolicy.Decide((CloseBehavior)99, false));
    }
}

public sealed class StartupCommandTests
{
    [Fact]
    public void CommandQuotesTheExecutableAndAppendsAutostart()
    {
        Assert.Equal(
            "\"E:\\Apps\\ClipSprite.exe\" --autostart",
            StartupCommand.Build(@"E:\Apps\ClipSprite.exe"));
    }

    [Fact]
    public void CommandSurvivesSpacesInThePath()
    {
        Assert.Equal(
            "\"E:\\Program Files\\ClipSprite\\ClipSprite App.exe\" --autostart",
            StartupCommand.Build(@"E:\Program Files\ClipSprite\ClipSprite App.exe"));
    }

    [Fact]
    public void CommandSurvivesChineseCharactersInThePath()
    {
        Assert.Equal(
            "\"E:\\工具\\剪贴精灵\\ClipSprite.exe\" --autostart",
            StartupCommand.Build(@"E:\工具\剪贴精灵\ClipSprite.exe"));
    }

    [Theory]
    [InlineData("ClipSprite.exe")]
    [InlineData(@"relative\ClipSprite.exe")]
    public void RelativePathIsRejected(string path)
    {
        Assert.Throws<ArgumentException>(() => StartupCommand.Build(path));
    }

    [Fact]
    public void EmbeddedQuoteIsRejected()
    {
        Assert.Throws<ArgumentException>(() => StartupCommand.Build("E:\\a\"b\\ClipSprite.exe"));
    }

    [Theory]
    [InlineData("\"E:\\Apps\\ClipSprite.exe\" --autostart", @"E:\Apps\ClipSprite.exe")]
    [InlineData(@"E:\Apps\ClipSprite.exe --autostart", @"E:\Apps\ClipSprite.exe")]
    public void TryGetExecutablePathReadsBothForms(string command, string expected)
    {
        Assert.Equal(expected, StartupCommand.TryGetExecutablePath(command));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("\"unterminated")]
    public void TryGetExecutablePathReturnsNullForGarbage(string? command)
    {
        Assert.Null(StartupCommand.TryGetExecutablePath(command));
    }
}
