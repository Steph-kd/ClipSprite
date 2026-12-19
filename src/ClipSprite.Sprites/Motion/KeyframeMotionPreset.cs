namespace ClipSprite.Sprites.Motion;

/// <summary>
/// A preset described by a short list of keyframes with linear interpolation
/// between them.
/// </summary>
/// <remarks>
/// Interpolation is linear on purpose. An easing curve per segment would look
/// marginally smoother, but it would also make the sampled numbers hard to
/// predict from the keyframe table, and those numbers are the acceptance
/// evidence for this task. The keyframes themselves carry the character: an
/// overshoot is expressed as a keyframe that goes past the resting value.
/// </remarks>
internal sealed class KeyframeMotionPreset : IMotionPreset
{
    private readonly Keyframe[] _keyframes;

    internal KeyframeMotionPreset(string id, params Keyframe[] keyframes)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        ArgumentNullException.ThrowIfNull(keyframes);

        if (keyframes.Length < 2)
        {
            throw new ArgumentException("a preset needs at least two keyframes", nameof(keyframes));
        }

        Id = id;
        _keyframes = keyframes;

        // Sorted here, once, so Sample stays a straight scan and a table typed
        // out of order is still usable.
        Array.Sort(_keyframes, static (a, b) => a.Time.CompareTo(b.Time));
    }

    /// <inheritdoc />
    public string Id { get; }

    /// <inheritdoc />
    public MotionFrame Sample(double normalizedTime)
    {
        var t = MotionTimeline.ClampNormalized(normalizedTime);

        var first = _keyframes[0];
        if (t <= first.Time)
        {
            return first.ToFrame();
        }

        var last = _keyframes[^1];
        if (t >= last.Time)
        {
            return last.ToFrame();
        }

        for (var i = 1; i < _keyframes.Length; i++)
        {
            var right = _keyframes[i];
            if (t > right.Time)
            {
                continue;
            }

            var left = _keyframes[i - 1];
            var span = right.Time - left.Time;
            var weight = span <= 0 ? 1.0 : (t - left.Time) / span;

            return new MotionFrame(
                Lerp(left.Opacity, right.Opacity, weight),
                Lerp(left.Scale, right.Scale, weight),
                Lerp(left.OffsetYPx, right.OffsetYPx, weight));
        }

        // Unreachable: the scan above always returns for t < last.Time.
        return last.ToFrame();
    }

    private static double Lerp(double from, double to, double weight) => from + ((to - from) * weight);

    /// <summary>One row of the table: a fully specified pose at a normalized time.</summary>
    internal readonly record struct Keyframe(double Time, double Opacity, double Scale, double OffsetYPx)
    {
        internal MotionFrame ToFrame() => new(Opacity, Scale, OffsetYPx);
    }
}
