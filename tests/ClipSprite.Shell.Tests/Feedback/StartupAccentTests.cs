using ClipSprite.Shell.Settings;
using ClipSprite.Sprites.Motion;
using ClipSprite.Sprites.Render;
using Xunit;

namespace ClipSprite.Shell.Tests.Feedback;

/// <summary>
/// Amendment 1: the plan carries the accent, and the accent's only source is
/// the settings value parsed by <see cref="AccentPalette"/>.
/// </summary>
public sealed class StartupAccentTests
{
    [Fact]
    public void Startup_animation_plan_carries_the_accent_colour()
    {
        // Unset: the shared fallback, so a plan built without settings is usable.
        Assert.Equal(StartupParticleRenderer.DefaultAccentArgb, StartupAnimationPlan.Particles.AccentArgb);

        // The settings value reaches the plan unchanged, and `with` keeps it.
        var accent = AccentPalette.ParseOrDefault("#06D6A0");
        Assert.Equal(0xFF06D6A0u, accent);

        var plan = StartupAnimationPlan.Particles with { AccentArgb = accent };
        Assert.Equal(0xFF06D6A0u, plan.AccentArgb);
        Assert.Equal(1200, plan.DurationMs); // nothing else moved

        var fade = StartupAnimationPlan.Fade with { AccentArgb = accent };
        Assert.Equal(0xFF06D6A0u, fade.AccentArgb);
        Assert.True(fade.ReduceMotion);
    }
}
