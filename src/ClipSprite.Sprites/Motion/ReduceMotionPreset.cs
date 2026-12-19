namespace ClipSprite.Sprites.Motion;

/// <summary>
/// The animation used when the user asks for reduced motion: a plain fade with
/// no scale and no movement.
/// </summary>
/// <remarks>
/// <para>
/// Scale is always exactly <c>1</c> and the offset is always exactly <c>0</c>,
/// so nothing on screen grows, shrinks or slides. Only opacity changes, and only
/// at the two ends.
/// </para>
/// <para>
/// The fade runs for <c>0.10T</c> at each end, but never for less than
/// <see cref="MinEdgeMs"/>. At the shortest allowed duration (600 ms) a plain
/// 10% fade would be 60 ms, which reads as a hard cut rather than a fade, so the
/// floor lengthens it to 80 ms. That is why the type needs the total duration
/// and cannot answer from normalized time alone.
/// </para>
/// </remarks>
public static class ReduceMotionPreset
{
    /// <summary>The id this preset reports.</summary>
    public const string IdValue = "reduce-motion";

    /// <summary>Fraction of the total duration each end fades for.</summary>
    public const double EdgeFraction = 0.10;

    /// <summary>Shortest fade each end is allowed to take, in milliseconds.</summary>
    public const int MinEdgeMs = 80;

    /// <summary>
    /// The fraction of the normalized timeline each end fades for at
    /// <paramref name="totalDurationMs"/>: <c>0.10</c>, or more when 10% would
    /// be shorter than <see cref="MinEdgeMs"/>.
    /// </summary>
    public static double EdgeFractionFor(int totalDurationMs)
    {
        var total = MotionTimeline.ClampDuration(totalDurationMs);
        return Math.Max(EdgeFraction, (double)MinEdgeMs / total);
    }

    /// <summary>Samples the fade. Scale is <c>1</c> and the vertical offset is <c>0</c> at every instant.</summary>
    public static MotionFrame Sample(double normalizedTime, int totalDurationMs)
    {
        var edge = EdgeFractionFor(totalDurationMs);
        var t = MotionTimeline.ClampNormalized(normalizedTime);

        var opacity = t switch
        {
            <= 0.0 => 0.0,
            >= 1.0 => 0.0,
            _ when t < edge => t / edge,
            _ when t > 1.0 - edge => (1.0 - t) / edge,
            _ => 1.0,
        };

        return new MotionFrame(MotionTimeline.ClampNormalized(opacity), Scale: 1.0, OffsetYPx: 0.0);
    }

    /// <summary>
    /// An <see cref="IMotionPreset"/> for a fixed total duration, so the
    /// coordinator can treat reduce-motion like any other preset.
    /// </summary>
    public static IMotionPreset For(int totalDurationMs) => new Bound(totalDurationMs);

    private sealed class Bound(int totalDurationMs) : IMotionPreset
    {
        /// <inheritdoc />
        public string Id => IdValue;

        /// <inheritdoc />
        public MotionFrame Sample(double normalizedTime) => ReduceMotionPreset.Sample(normalizedTime, totalDurationMs);
    }
}
