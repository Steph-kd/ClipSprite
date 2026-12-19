using ClipSprite.Shell.Tray;
using Xunit;

namespace ClipSprite.Shell.Tests;

/// <summary>
/// Task M2-4F S2: tray-icon self-healing decisions. The Win32 calls are pure
/// P/Invokes, so the observable behaviour is the decision logic that decides
/// WHEN to re-add — these tests pin that logic without needing a live explorer.
/// </summary>
public sealed class TraySelfHealTests
{
    [Fact]
    public void TrayReAddsAfterTaskbarCreated()
    {
        // TaskbarCreated is a runtime-registered id in the WM_APP..0xFFFF band;
        // a match must trigger AddIcon(), a different message must not.
        const uint taskbarCreated = 0xC123;
        Assert.True(ShellNotifyIconTray.IsTaskbarCreatedMessage(taskbarCreated, taskbarCreated));
        Assert.False(ShellNotifyIconTray.IsTaskbarCreatedMessage(0x8001, taskbarCreated));
        // An unregistered id (0) must never match any message.
        Assert.False(ShellNotifyIconTray.IsTaskbarCreatedMessage(taskbarCreated, 0));
        Assert.Equal("tray: re-added after taskbar-restart", ShellNotifyIconTray.ReAddedAfterTaskbarRestartLog);
    }

    [Fact]
    public void TraySelfHealsWhenIconMissing()
    {
        // Shell_NotifyIconGetRect returns a failed HRESULT (negative) when the
        // icon is gone; that must be treated as a recoverable state.
        Assert.True(ShellNotifyIconTray.ShouldReAddOnCallback(unchecked((int)0x80004005))); // E_FAIL
        Assert.True(ShellNotifyIconTray.ShouldReAddOnCallback(-1));
        // Success must NOT cause a re-add (no busy loop).
        Assert.False(ShellNotifyIconTray.ShouldReAddOnCallback(0)); // S_OK
        Assert.False(ShellNotifyIconTray.ShouldReAddOnCallback(1)); // S_FALSE, still >= 0
    }

    [Fact]
    public void TrayIconRectReportsRegistered()
    {
        Assert.True(ShellNotifyIconTray.HResultSucceeded(0));
        Assert.True(ShellNotifyIconTray.HResultSucceeded(1));
        Assert.False(ShellNotifyIconTray.HResultSucceeded(unchecked((int)0x80004005)));
        Assert.Equal("tray: re-added on activation", ShellNotifyIconTray.ReAddedOnActivationLog);
        Assert.Equal(1u, ShellNotifyIconTray.IconId);
    }
}
