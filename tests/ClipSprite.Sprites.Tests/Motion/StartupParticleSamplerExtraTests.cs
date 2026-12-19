using ClipSprite.Sprites.Motion;
using Xunit;

namespace ClipSprite.Sprites.Tests.Motion;

/// <summary>Task M2-4F S8: further invariants of the start-up particles.</summary>
public sealed class StartupParticleSamplerExtraTests
{
    private const int Seed = StartupParticleSampler.DefaultSeed;

    [Fact]
    public void SampleReturnsTheDeclaredParticleCount()
    {
        Assert.Equal(StartupParticleSampler.ParticleCount, StartupParticleSampler.Sample(Seed, 0.4).Count);
    }

    [Fact]
    public void DifferentSeedsProduceDifferentParticles()
    {
        var a = StartupParticleSampler.Sample(Seed, 0.4);
        var b = StartupParticleSampler.Sample(Seed + 1, 0.4);
        Assert.NotEqual(a[0], b[0]);
    }

    [Fact]
    public void AlphaStaysWithinZeroAndOneAcrossTime()
    {
        foreach (var t in new[] { 0.1, 0.3, 0.5, 0.7, 0.9 })
        {
            foreach (var p in StartupParticleSampler.Sample(Seed, t))
            {
                Assert.InRange(p.Alpha, 0f, 1f);
            }
        }
    }

    [Fact]
    public void RadiusIsNeverNegative()
    {
        foreach (var p in StartupParticleSampler.Sample(Seed, 0.5))
        {
            Assert.True(p.Radius >= 0f);
        }
    }

    [Fact]
    public void ParticlesMoveTowardTheCentreOverTime()
    {
        double MeanRadius(double t) => StartupParticleSampler.Sample(Seed, t)
            .Average(p => Math.Sqrt(((p.X - 0.5) * (p.X - 0.5)) + ((p.Y - 0.5) * (p.Y - 0.5))));

        Assert.True(MeanRadius(0.1) > MeanRadius(0.45));
    }

    [Fact]
    public void EmptySampleIsCentredAndTransparent()
    {
        foreach (var p in StartupParticleSampler.Sample(Seed, 0.0))
        {
            Assert.Equal(0.5f, p.X);
            Assert.Equal(0.5f, p.Y);
            Assert.Equal(0f, p.Alpha);
        }
    }
}
