using ClipSprite.Sprites.Motion;
using Xunit;

namespace ClipSprite.Sprites.Tests.Motion;

/// <summary>Task M2-4F S8: deterministic start-up particle system.</summary>
public sealed class StartupParticleSamplerTests
{
    private const int Seed = StartupParticleSampler.DefaultSeed;

    [Fact]
    public void StartupParticlesAreDeterministic()
    {
        var a = StartupParticleSampler.Sample(Seed, 0.5);
        var b = StartupParticleSampler.Sample(Seed, 0.5);
        Assert.Equal(a.Count, b.Count);
        for (var i = 0; i < a.Count; i++)
        {
            Assert.Equal(a[i], b[i]);
        }
    }

    [Fact]
    public void FirstFrameIsEmpty()
    {
        Assert.False(StartupParticleSampler.HasInk(StartupParticleSampler.Sample(Seed, 0.0)));
    }

    [Fact]
    public void MidFrameHasInk()
    {
        Assert.True(StartupParticleSampler.HasInk(StartupParticleSampler.Sample(Seed, 0.5)));
    }

    [Fact]
    public void FinalFrameIsEmpty()
    {
        Assert.False(StartupParticleSampler.HasInk(StartupParticleSampler.Sample(Seed, 1.0)));
        Assert.False(StartupParticleSampler.HasInk(StartupParticleSampler.Sample(Seed, 1.2)));
    }

    [Fact]
    public void ReduceMotionKeepsOpacityOnly()
    {
        var early = StartupParticleSampler.Sample(Seed, 0.3, reduceMotion: true);
        var late = StartupParticleSampler.Sample(Seed, 0.7, reduceMotion: true);

        // Positions do not change (all at the centre), only opacity differs.
        for (var i = 0; i < early.Count; i++)
        {
            Assert.Equal(early[i].X, late[i].X);
            Assert.Equal(early[i].Y, late[i].Y);
        }

        Assert.NotEqual(
            early.Select(p => p.Alpha).Average(),
            late.Select(p => p.Alpha).Average());
    }

    [Fact]
    public void AnimationNeverActivatesForeground()
    {
        var plan = StartupAnimationPlan.Particles;
        Assert.False(plan.ActivatesForeground);
        Assert.Equal(1200, plan.DurationMs);
        Assert.Equal(120, plan.ParticleCount);
        Assert.Equal(20261119, plan.Seed);
        Assert.Equal(5, plan.FrameTimesSeconds.Count);
        Assert.True(StartupAnimationPlan.Fade.ReduceMotion);
    }
}
