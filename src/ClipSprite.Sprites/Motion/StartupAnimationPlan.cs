namespace ClipSprite.Sprites.Motion;

/// <summary>
/// The start-up animation's fixed parameters (task M2-4F S8). Immutable so the
/// same plan always renders the same frames.
/// </summary>
/// <param name="DurationMs">Total duration (1200 ms).</param>
/// <param name="FrameCount">Frames the diagnostic captures (5).</param>
/// <param name="ParticleCount">Particles in the system (120).</param>
/// <param name="Seed">Random seed (20261119).</param>
/// <param name="ActivatesForeground">Always false: the animation never takes focus.</param>
/// <param name="ReduceMotion">True for the opacity-only "startup-fade" variant.</param>
/// <param name="AccentArgb">
/// The accent colour every frame is drawn in (amendment 1). It comes from
/// <c>settings.App.AccentColor</c>; this default only keeps the record usable
/// without a settings file.
/// </param>
public sealed record StartupAnimationPlan(
    int DurationMs,
    int FrameCount,
    int ParticleCount,
    int Seed,
    bool ActivatesForeground,
    bool ReduceMotion,
    uint AccentArgb = Render.StartupParticleRenderer.DefaultAccentArgb)
{
    /// <summary>The default spawning particle animation.</summary>
    public static StartupAnimationPlan Particles => new(
        StartupParticleSampler.DurationMs,
        5,
        StartupParticleSampler.ParticleCount,
        StartupParticleSampler.DefaultSeed,
        ActivatesForeground: false,
        ReduceMotion: false);

    /// <summary>The reduced-motion variant: opacity only, no travel.</summary>
    public static StartupAnimationPlan Fade => Particles with { ReduceMotion = true };

    /// <summary>Sample times the diagnostic renders (0, .25, .50, .85, 1.20 s).</summary>
    public IReadOnlyList<double> FrameTimesSeconds =>
        [0.0, 0.25, 0.50, 0.85, 1.20];
}
