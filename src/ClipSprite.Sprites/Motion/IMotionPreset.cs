namespace ClipSprite.Sprites.Motion;

/// <summary>
/// A named feedback animation, sampled by normalized time.
/// </summary>
/// <remarks>
/// Normalized time runs <c>0..1</c> across the whole preset, so a preset is
/// independent of the user's chosen total duration: the same <c>t</c> must
/// produce the same frame whether the animation lasts 600 ms or 4000 ms. That
/// invariant is what lets <see cref="MotionTimeline"/> own the only place where
/// wall-clock milliseconds turn into <c>t</c>.
/// </remarks>
public interface IMotionPreset
{
    /// <summary>Stable identifier used in settings, e.g. <c>soft-focus</c>.</summary>
    string Id { get; }

    /// <summary>
    /// Samples the animation at <paramref name="normalizedTime"/>, clamped to
    /// <c>[0,1]</c>.
    /// </summary>
    MotionFrame Sample(double normalizedTime);
}
