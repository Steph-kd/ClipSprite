using ClipSprite.App.Feedback;
using ClipSprite.Sprites.Motion;
using Xunit;

namespace ClipSprite.Shell.Tests.Feedback;

/// <summary>
/// B-01 (task M2-4F-R2): the start-up animation's fixed parameters, its skip
/// rules, and the two pure pieces the runtime path depends on - the frame
/// times and the reduced-motion variant.
/// </summary>
public sealed class StartupAnimationTests
{
    [Fact]
    public void StartupAnimationPlan_has_the_documented_constants()
    {
        var plan = StartupAnimationPlan.Particles;

        Assert.Equal(1200, plan.DurationMs);
        Assert.Equal(5, plan.FrameCount);
        Assert.Equal(120, plan.ParticleCount);
        Assert.Equal(20261119, plan.Seed);
        Assert.False(plan.ActivatesForeground);
        Assert.False(plan.ReduceMotion);

        // The player's own frame/geometry contract, as the task book fixes it.
        Assert.Equal(16, StartupAnimationPlayer.FrameIntervalMs);
        Assert.Equal(240, StartupAnimationPlayer.MinimumSidePx);
        Assert.Equal(420, StartupAnimationPlayer.MaximumSidePx);
        Assert.Equal(0.22, StartupAnimationPlayer.SideFraction, 3);
        Assert.Equal("CLIPSPRITE_NO_STARTUP_ANIMATION", StartupAnimationPlayer.DisableEnvironmentVariable);
    }

    [Fact]
    public void StartupAnimation_is_skipped_when_disabled()
    {
        // StartupAnnouncement=false is the user turning the start-up ceremony
        // off; the environment variable is the escape hatch for a scripted run.
        Assert.Equal(
            "startup-announcement-off",
            StartupAnimationPlayer.SkipReason(startupAnnouncement: false, isDiagnostic: false, disableEnvironment: null));

        Assert.Equal(
            "env:CLIPSPRITE_NO_STARTUP_ANIMATION",
            StartupAnimationPlayer.SkipReason(startupAnnouncement: true, isDiagnostic: false, disableEnvironment: "1"));

        // Anything else (including "0" or an empty value) plays.
        Assert.Null(StartupAnimationPlayer.SkipReason(true, false, null));
        Assert.Null(StartupAnimationPlayer.SkipReason(true, false, "0"));
        Assert.Null(StartupAnimationPlayer.SkipReason(true, false, string.Empty));
    }

    [Fact]
    public void StartupAnimation_is_skipped_for_diagnostics()
    {
        // A --diagnose run must measure, not decorate: no window, no focus.
        Assert.Equal(
            "diagnostic",
            StartupAnimationPlayer.SkipReason(false, isDiagnostic: true, disableEnvironment: null));
        Assert.Equal(
            "diagnostic",
            StartupAnimationPlayer.SkipReason(true, isDiagnostic: true, disableEnvironment: null));
    }

    [Fact]
    public void StartupAnimation_frame_times_match_the_plan()
    {
        var plan = StartupAnimationPlan.Particles;
        var times = StartupAnimationPlayer.PlannedFrameTimes(plan);

        Assert.Equal(new[] { 0.0, 0.25, 0.50, 0.85, 1.20 }, times);
        Assert.Equal(plan.FrameCount, times.Count);

        // Every captured frame lies inside the animation's own duration.
        var seconds = plan.DurationMs / 1000.0;
        Assert.All(times, t => Assert.InRange(t, 0.0, seconds));

        // The last frame is the animation's end, not a rounded step past it.
        Assert.Equal(seconds, times[^1], 6);
    }

    [Fact]
    public void StartupAnimation_never_activates_foreground()
    {
        // Both the plan and the player say so, and the rasterised frames carry
        // ink in the middle of the animation - so the animation is visible
        // without the overlay ever taking activation.
        Assert.False(StartupAnimationPlan.Particles.ActivatesForeground);
        Assert.False(StartupAnimationPlan.Fade.ActivatesForeground);
        Assert.False(StartupAnimationPlayer.ActivatesForeground);

        var middle = StartupParticleSampler.Sample(
            StartupAnimationPlan.Particles.Seed,
            0.5,
            reduceMotion: false);
        var pixels = StartupAnimationPlayer.Rasterize(middle, 64, 64);
        Assert.Contains(pixels.Where((_, index) => index % 4 == 3), alpha => alpha > 0);
    }

    [Fact]
    public void Reduce_motion_variant_keeps_particles_centred()
    {
        var fade = StartupAnimationPlan.Fade;
        Assert.True(fade.ReduceMotion);
        Assert.Equal(StartupAnimationPlan.Particles.Seed, fade.Seed);

        var centred = StartupParticleSampler.Sample(fade.Seed, 0.5, reduceMotion: true);
        Assert.All(centred, particle =>
        {
            Assert.Equal(0.5f, particle.X, 4);
            Assert.Equal(0.5f, particle.Y, 4);
            Assert.True(particle.Alpha > 0f);
        });

        // The moving variant does spread: the same instant shows particles away
        // from the centre, which is the difference the variant removes.
        var moving = StartupParticleSampler.Sample(fade.Seed, 0.5, reduceMotion: false);
        Assert.Contains(moving, particle => Math.Abs(particle.X - 0.5f) > 0.01f);
    }
}
