namespace ClipSprite.Core.Sprites;

/// <summary>
/// The preview's fixed reduction of the desktop: everything on the 1800×1000
/// world is drawn at one fifth of its physical size on the 360×200 sample
/// (task M2-4I J-4, plan A).
/// </summary>
/// <remarks>
/// <para>
/// The settings sample used to feed the draft's full-size numbers into a
/// 360×200 canvas, which read as a giant sprite crammed against a tiny
/// selection: the fit arithmetic answered a question about a different screen
/// than the picture implied. Plan A fixes that by mapping the whole world with
/// one constant instead of special-casing individual parameters: the sprite
/// size, the gap, the selection, the halo thickness and its spread are all
/// scaled by <see cref="Scale"/> and then handed to the very same
/// <see cref="SpriteAnchorSolver"/> and <see cref="Halo.HaloBandGeometry"/> the
/// real overlay uses.
/// </para>
/// <para>
/// One DIP of the sample stands for five physical pixels, so a 1800×1000
/// window fills the sample exactly. Because every input is multiplied by the
/// same factor, the solver's fit and degradation decisions match the world
/// solve direction for direction - the property
/// <c>Preview_direction_matches_the_world_solver</c> pins with twelve
/// direction × size combinations.
/// </para>
/// </remarks>
[Obsolete(
    "Task M2-4J F-7: the settings sample now draws at 1:1 real pixels, so nothing scales the desktop any more. Kept so the file and its history stay in place; do not use from new code.")]
public static class PreviewScaleMap
{
    /// <summary>World pixels per sample DIP: 1 DIP = 5 physical pixels.</summary>
    public const double Scale = 0.2;

    /// <summary>The desktop width the sample represents, in physical pixels.</summary>
    public const int WorldWidthPx = 1800;

    /// <summary>The desktop height the sample represents, in physical pixels.</summary>
    public const int WorldHeightPx = 1000;

    /// <summary>The sample's width in DIP (== <see cref="WorldWidthPx"/> × <see cref="Scale"/>).</summary>
    public const int PreviewWidthPx = 360;

    /// <summary>The sample's height in DIP (== <see cref="WorldHeightPx"/> × <see cref="Scale"/>).</summary>
    public const int PreviewHeightPx = 200;

    /// <summary>
    /// Maps one world-pixel length to the sample: away-from-zero rounding, so
    /// the mapped value never drifts smaller than the true fifth on average.
    /// </summary>
    public static int ToPreviewPx(int worldPx) =>
        (int)Math.Round(worldPx * Scale, MidpointRounding.AwayFromZero);

    /// <summary>Scales a world rectangle into the sample, corner by corner.</summary>
    public static SpriteAnchorRect ScaleAnchor(SpriteAnchorRect world) => new(
        ToPreviewPx(world.Left),
        ToPreviewPx(world.Top),
        ToPreviewPx(world.Width),
        ToPreviewPx(world.Height));
}
