using System.Reflection;
using ClipSprite.Shell.Tray;
using Xunit;

namespace ClipSprite.Shell.Tests;

/// <summary>
/// TASK-M2-4C P0-D2 (item 3/4) and P1-3 acceptance, tray side: the warning
/// state must be observable (flag flip, balloon text, diagnostics surface)
/// and the restart escape must raise <see cref="ITrayIcon.RestartRequested"/>.
/// These tests exercise the public state surface and the event contract; the
/// menu itself runs TrackPopupMenuEx on the tray thread and needs a human
/// click, so the menu-content assertion rides on the same <c>_warning</c>
/// flag the menu branch reads (verified here), and the restart menu command
/// is exercised through <c>DispatchCommand</c> (the same dispatcher the
/// WndProc uses after TrackPopupMenuEx returns).
/// </summary>
public sealed class TrayWarningStateTests
{
    private static readonly MethodInfo Dispatch = typeof(ShellNotifyIconTray)
        .GetMethod("DispatchCommand", BindingFlags.NonPublic | BindingFlags.Instance)!;

    private static void DispatchRestart(ShellNotifyIconTray tray)
        => Dispatch.Invoke(tray, [6 /* MenuRestart */]);

    [Fact]
    public void FreshTray_IsNotInWarningState()
    {
        using var tray = new ShellNotifyIconTray();

        Assert.False(tray.IsWarning);
        Assert.Null(tray.WarningBalloonForDiagnostics);
    }

    [Fact]
    public void EnterWarningState_FlipsTheFlagAndCarriesTheBalloonText()
    {
        using var tray = new ShellNotifyIconTray();

        tray.EnterWarningState("界面线程无响应 5 秒");

        Assert.True(tray.IsWarning);
        Assert.Equal("界面线程无响应 5 秒", tray.WarningBalloonForDiagnostics);
    }

    [Fact]
    public void ExitWarningState_ClearsFlagAndBalloon()
    {
        using var tray = new ShellNotifyIconTray();
        tray.EnterWarningState("界面线程无响应 5 秒");

        tray.ExitWarningState();

        Assert.False(tray.IsWarning);
        Assert.Null(tray.WarningBalloonForDiagnostics);
    }

    [Fact]
    public void ExitWarningState_WithoutWarning_IsHarmless()
    {
        using var tray = new ShellNotifyIconTray();

        tray.ExitWarningState();

        Assert.False(tray.IsWarning);
    }

    [Fact]
    public void RestartCommand_RaisesRestartRequested()
    {
        using var tray = new ShellNotifyIconTray();
        var raised = 0;
        tray.RestartRequested += (_, _) => Interlocked.Increment(ref raised);

        DispatchRestart(tray);

        Assert.Equal(1, raised);
    }

    [Fact]
    public void OtherCommands_DoNotRaiseRestartRequested()
    {
        using var tray = new ShellNotifyIconTray();
        var raised = 0;
        tray.RestartRequested += (_, _) => Interlocked.Increment(ref raised);

        // 5 = MenuExit: a warning-state tray that the user dismisses via 退出
        // must not also trigger the restart helper.
        Dispatch.Invoke(tray, [5]);

        Assert.Equal(0, raised);
    }

    [Fact]
    public void WarningBalloonForDiagnostics_ReflectsLatestText()
    {
        using var tray = new ShellNotifyIconTray();

        tray.EnterWarningState("first");
        Assert.Equal("first", tray.WarningBalloonForDiagnostics);

        tray.EnterWarningState("second");
        Assert.Equal("second", tray.WarningBalloonForDiagnostics);
    }

    [Fact]
    public void EnterWarningState_RejectsNullBalloon()
    {
        using var tray = new ShellNotifyIconTray();

        Assert.Throws<ArgumentNullException>(() => tray.EnterWarningState(null!));
    }
}
