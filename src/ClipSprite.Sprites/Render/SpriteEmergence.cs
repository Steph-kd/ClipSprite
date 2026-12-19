namespace ClipSprite.Sprites.Render;

/// <summary>
/// The emergence half of the sprite animation (task M2-3 §2.3): the sprite
/// starts inside the anchor scaled to 18%, then grows to its planned size while
/// moving out to its own window.
/// </summary>
/// <remarks>
/// This is deliberately separate from <c>MotionPresets</c>: the preset owns
/// opacity, the settled scale and the vertical offset (the "soft focus" the
/// user picked), while the travel out of the anchor is fixed by the task book
/// so every preset starts in the same place. Mixing them would make the
/// starting size depend on which preset was chosen, which is not the spec.
/// </remarks>
public static class SpriteEmergence
{
    /// <summary>Scale the sprite starts at, with its centre on the anchor centre.</summary>
    public const double StartScale = 0.18;

    /// <summary>Fraction of the timeline spent emerging; the rest is the hold and fade.</summary>
    public const double EnterFraction = 0.20;

    /// <summary>
    /// Scale for a point of the timeline: <see cref="StartScale"/> at
    /// <paramref name="normalizedTime"/> 0, <paramref name="targetScale"/> from
    /// <see cref="EnterFraction"/> onwards.
    /// </summary>
    public static double Scale(double normalizedTime, double targetScale)
    {
        if (double.IsNaN(normalizedTime) || normalizedTime <= 0)
        {
            return StartScale;
        }

        var enter = Math.Clamp(normalizedTime / EnterFraction, 0, 1);
        return StartScale + ((targetScale - StartScale) * enter);
    }

    /// <summary>
    /// How far the sprite is from the anchor: 0 at <see cref="StartScale"/>,
    /// 1 at full size. Used to place the sprite between the anchor centre and
    /// its own box, so the travel always ends exactly in the box the solver
    /// computed.
    /// </summary>
    public static double Progress(double scale)
    {
        if (double.IsNaN(scale))
        {
            return 0;
        }

        return Math.Clamp((scale - StartScale) / (1 - StartScale), 0, 1);
    }
}
