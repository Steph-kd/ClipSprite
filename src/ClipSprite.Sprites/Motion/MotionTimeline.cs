namespace ClipSprite.Sprites.Motion;

/// <summary>
/// Turns a wall-clock instant into the normalized time a preset is sampled at.
/// </summary>
/// <remarks>
/// This is the only place in the feedback layer that knows a total duration,
/// and it divides by it exactly once. Everything downstream therefore sees the
/// same numbers for the same fraction of the animation, which is the property
/// the task book calls duration invariance.
/// </remarks>
public static class MotionTimeline
{
    /// <summary>Shortest animation the product allows, in milliseconds.</summary>
    public const int MinTotalDurationMs = 600;

    /// <summary>Longest animation the product allows, in milliseconds.</summary>
    public const int MaxTotalDurationMs = 4000;

    /// <summary>The total duration used when a stored value cannot be trusted.</summary>
    public const int DefaultTotalDurationMs = 1200;

    /// <summary>Brings <paramref name="totalDurationMs"/> into <c>[600,4000]</c>.</summary>
    public static int ClampDuration(int totalDurationMs) =>
        Math.Clamp(totalDurationMs, MinTotalDurationMs, MaxTotalDurationMs);

    /// <summary>Clamps an already-normalized time into <c>[0,1]</c>.</summary>
    public static double ClampNormalized(double normalizedTime) =>
        double.IsNaN(normalizedTime) ? 0.0 : Math.Clamp(normalizedTime, 0.0, 1.0);

    /// <summary>
    /// Normalized progress of <paramref name="elapsedMs"/> through an animation
    /// of <paramref name="totalDurationMs"/>, clamped to <c>[0,1]</c>.
    /// </summary>
    /// <remarks>
    /// <paramref name="totalDurationMs"/> is clamped to <c>[600,4000]</c> first,
    /// so a stored 5000 behaves as 4000 and a stored 300 behaves as 600; the
    /// result never depends on the un-clamped input.
    /// </remarks>
    public static double Normalize(long elapsedMs, int totalDurationMs)
    {
        var total = ClampDuration(totalDurationMs);

        if (elapsedMs <= 0)
        {
            return 0.0;
        }

        if (elapsedMs >= total)
        {
            return 1.0;
        }

        return (double)elapsedMs / total;
    }
}
