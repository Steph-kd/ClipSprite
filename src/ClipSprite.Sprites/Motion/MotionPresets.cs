namespace ClipSprite.Sprites.Motion;

/// <summary>
/// The built-in feedback animations, and the lookup that turns a stored id into
/// one of them.
/// </summary>
/// <remarks>
/// Every preset below satisfies the same three invariants, which the tests rely
/// on: the first and last frames are fully transparent, opacity stays in
/// <c>[0,1]</c>, and scale stays positive. A user-visible animation that starts
/// or ends opaque would pop on screen, and one that reaches a non-positive
/// scale cannot be drawn at all.
/// </remarks>
public static class MotionPresets
{
    /// <summary>The id of <see cref="SoftFocus"/>, and the fallback for everything unknown.</summary>
    public const string DefaultId = "soft-focus";

    /// <summary>The id {@link ReduceMotionPreset} reports.</summary>
    public const string ReduceMotionId = ReduceMotionPreset.IdValue;

    /// <summary>
    /// The default: a soft focus ramp that starts slightly small and low, holds,
    /// then fades out while shrinking a touch.
    /// </summary>
    public static IMotionPreset SoftFocus { get; } = new KeyframeMotionPreset(
        DefaultId,
        new KeyframeMotionPreset.Keyframe(0.00, Opacity: 0.0, Scale: 0.94, OffsetYPx: 6.0),
        new KeyframeMotionPreset.Keyframe(0.20, Opacity: 1.0, Scale: 1.00, OffsetYPx: 0.0),
        new KeyframeMotionPreset.Keyframe(0.84, Opacity: 1.0, Scale: 1.00, OffsetYPx: 0.0),
        new KeyframeMotionPreset.Keyframe(1.00, Opacity: 0.0, Scale: 0.97, OffsetYPx: 0.0));

    /// <summary>A peek: the sprite slides down into place, settles, and leaves upwards.</summary>
    public static IMotionPreset PeekSettle { get; } = new KeyframeMotionPreset(
        "peek-settle",
        new KeyframeMotionPreset.Keyframe(0.00, Opacity: 0.0, Scale: 0.98, OffsetYPx: -18.0),
        new KeyframeMotionPreset.Keyframe(0.28, Opacity: 1.0, Scale: 1.00, OffsetYPx: 2.0),
        new KeyframeMotionPreset.Keyframe(0.40, Opacity: 1.0, Scale: 1.00, OffsetYPx: 0.0),
        new KeyframeMotionPreset.Keyframe(0.86, Opacity: 1.0, Scale: 1.00, OffsetYPx: 0.0),
        new KeyframeMotionPreset.Keyframe(1.00, Opacity: 0.0, Scale: 0.99, OffsetYPx: -8.0));

    /// <summary>A pop: scales up past its resting size, springs back, then fades.</summary>
    public static IMotionPreset SpringPop { get; } = new KeyframeMotionPreset(
        "spring-pop",
        new KeyframeMotionPreset.Keyframe(0.00, Opacity: 0.0, Scale: 0.60, OffsetYPx: 0.0),
        new KeyframeMotionPreset.Keyframe(0.18, Opacity: 1.0, Scale: 1.06, OffsetYPx: 0.0),
        new KeyframeMotionPreset.Keyframe(0.28, Opacity: 1.0, Scale: 1.00, OffsetYPx: 0.0),
        new KeyframeMotionPreset.Keyframe(0.88, Opacity: 1.0, Scale: 1.00, OffsetYPx: 0.0),
        new KeyframeMotionPreset.Keyframe(1.00, Opacity: 0.0, Scale: 1.02, OffsetYPx: 0.0));

    /// <summary>A paper reveal: lifts a few pixels into place and fades out flat.</summary>
    public static IMotionPreset PaperReveal { get; } = new KeyframeMotionPreset(
        "paper-reveal",
        new KeyframeMotionPreset.Keyframe(0.00, Opacity: 0.0, Scale: 1.02, OffsetYPx: 10.0),
        new KeyframeMotionPreset.Keyframe(0.30, Opacity: 1.0, Scale: 1.00, OffsetYPx: 0.0),
        new KeyframeMotionPreset.Keyframe(0.86, Opacity: 1.0, Scale: 1.00, OffsetYPx: 0.0),
        new KeyframeMotionPreset.Keyframe(1.00, Opacity: 0.0, Scale: 1.00, OffsetYPx: -4.0));

    /// <summary>Every preset a stored id may name, in menu order.</summary>
    public static IReadOnlyList<IMotionPreset> All { get; } =
        [SoftFocus, PeekSettle, SpringPop, PaperReveal];

    /// <summary>
    /// Resolves a stored preset id. A null, empty, whitespace or unknown id
    /// yields <see cref="SoftFocus"/> rather than an error: a settings file that
    /// names a preset this build does not have must still animate.
    /// </summary>
    public static IMotionPreset Resolve(string? id)
    {
        if (string.IsNullOrWhiteSpace(id))
        {
            return SoftFocus;
        }

        foreach (var preset in All)
        {
            if (string.Equals(preset.Id, id, StringComparison.OrdinalIgnoreCase))
            {
                return preset;
            }
        }

        return SoftFocus;
    }
}
