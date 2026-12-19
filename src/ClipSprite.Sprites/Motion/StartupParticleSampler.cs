namespace ClipSprite.Sprites.Motion;

/// <summary>One start-up particle at a given instant (task M2-4F S8).</summary>
/// <param name="X">Normalised x in [0,1] of the overlay box.</param>
/// <param name="Y">Normalised y in [0,1].</param>
/// <param name="Radius">Radius in normalised units.</param>
/// <param name="Alpha">Opacity in [0,1]; 0 means invisible.</param>
public readonly record struct StartupParticle(float X, float Y, float Radius, float Alpha);

/// <summary>
/// Deterministic start-up particle system. Pure: same seed and t always give
/// the same particles, so two runs render byte-identical frames.
/// </summary>
public static class StartupParticleSampler
{
    /// <summary>Particle count for the full animation.</summary>
    public const int ParticleCount = 120;

    /// <summary>Fixed seed (task book S8): deterministic across runs.</summary>
    public const int DefaultSeed = 20261119;

    /// <summary>Total duration in milliseconds.</summary>
    public const int DurationMs = 1200;

    /// <summary>
    /// Samples the particles at normalised time <paramref name="t"/> in [0,1].
    /// At t&lt;=0 and t&gt;=1 the result has zero alpha everywhere (empty
    /// first/final frame). With <paramref name="reduceMotion"/> positions are
    /// fixed and only opacity changes.
    /// </summary>
    public static IReadOnlyList<StartupParticle> Sample(int seed, double t, bool reduceMotion = false)
    {
        var result = new StartupParticle[ParticleCount];
        if (t <= 0.0 || t >= 1.0)
        {
            for (var i = 0; i < result.Length; i++)
            {
                result[i] = new StartupParticle(0.5f, 0.5f, 0f, 0f);
            }

            return result;
        }

        var rng = new Xorshift((uint)(seed == 0 ? DefaultSeed : seed));
        var clamped = (float)Math.Clamp(t, 0.0, 1.0);

        for (var i = 0; i < result.Length; i++)
        {
            // Fixed per-particle identity, drawn once from the seeded stream.
            var angle = rng.NextFloat() * MathF.PI * 2f;
            var startRadius = 0.35f + (rng.NextFloat() * 0.45f); // 0.35..0.80
            var size = 0.006f + (rng.NextFloat() * 0.010f);
            var speed = 0.6f + (rng.NextFloat() * 0.8f);

            // Emergence: particles spiral gracefully inward toward the centre
            // over the first 50 %, then hold. Opacity ramps up then down (a bell).
            var move = reduceMotion ? 1f : MathF.Min(1f, clamped / 0.5f * speed);
            var swirlAngle = reduceMotion ? 0f : (1f - move) * (0.42f + ((i % 3) * 0.14f)) * ((i % 2 == 0) ? 1f : -1f);
            var radius = startRadius * (1f - move);
            var theta = angle + swirlAngle;
            var x = 0.5f + (MathF.Cos(theta) * radius);
            var y = 0.5f + (MathF.Sin(theta) * radius);

            // Smooth bell opacity peaking at t = 0.5.
            var alpha = reduceMotion
                ? MathF.Sin(clamped * MathF.PI) * 0.85f
                : MathF.Pow(MathF.Sin(clamped * MathF.PI), 0.92f);

            result[i] = new StartupParticle(x, y, size, Math.Clamp(alpha, 0f, 1f));
        }

        return result;
    }

    /// <summary>True when any particle has visible alpha.</summary>
    public static bool HasInk(IReadOnlyList<StartupParticle> particles)
    {
        foreach (var p in particles)
        {
            if (p.Alpha > 0f)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Small deterministic PRNG (xorshift32) — no System.Random, no clock.</summary>
    private struct Xorshift
    {
        private uint _state;

        public Xorshift(uint seed) => _state = seed == 0 ? 0x9E3779B9u : seed;

        public float NextFloat()
        {
            _state ^= _state << 13;
            _state ^= _state >> 17;
            _state ^= _state << 5;
            return (_state & 0x00FFFFFF) / (float)0x01000000;
        }
    }
}
