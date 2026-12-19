namespace ClipSprite.Sprites.Render;

/// <summary>How the sprite itself is drawn.</summary>
/// <param name="TargetHeightPx">
/// Height the sprite is fitted to, in physical pixels. The width follows from
/// the source aspect ratio unless <paramref name="PreserveAspectRatio"/> is
/// false.
/// </param>
/// <param name="Opacity">Overall opacity multiplier in <c>[0,1]</c>.</param>
/// <param name="PreserveAspectRatio">
/// True to fit by the long edge. A 200x100 picture at a target height of 100
/// stays 200x100 rather than being stretched into a 100x100 box.
/// </param>
public sealed record SpriteRenderOptions(
    int TargetHeightPx,
    double Opacity,
    bool PreserveAspectRatio);
