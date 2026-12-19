using ClipSprite.Shell.Settings;
using Xunit;

namespace ClipSprite.Shell.Tests.Settings;

/// <summary>Task M2-4F S7: startup announcement fires once, only when enabled, never in diagnostics.</summary>
public sealed class StartupAnnouncementPolicyTests
{
    [Fact]
    public void AnnouncesOnEveryStart()
    {
        // A fresh process with the setting on announces; once announced, it does not again.
        Assert.True(StartupAnnouncementPolicy.ShouldAnnounce(startupAnnouncement: true, isDiagnostic: false, alreadyAnnounced: false));
        Assert.False(StartupAnnouncementPolicy.ShouldAnnounce(startupAnnouncement: true, isDiagnostic: false, alreadyAnnounced: true));
        Assert.Equal("ClipSprite 已启动", StartupAnnouncementPolicy.Title);
        Assert.Equal(250, StartupAnnouncementPolicy.HighlightMs);
    }

    [Fact]
    public void RespectsDisabledSetting()
    {
        Assert.False(StartupAnnouncementPolicy.ShouldAnnounce(startupAnnouncement: false, isDiagnostic: false, alreadyAnnounced: false));
    }

    [Fact]
    public void DoesNotAnnounceForDiagnostics()
    {
        Assert.False(StartupAnnouncementPolicy.ShouldAnnounce(startupAnnouncement: true, isDiagnostic: true, alreadyAnnounced: false));
    }
}
