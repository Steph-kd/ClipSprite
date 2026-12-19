using SkiaSharp;

namespace ClipSprite.Sprites.Render;

/// <summary>
/// One frame of an overlay window: the halo, the sprite, or both.
/// </summary>
/// <param name="Width">Window width in physical pixels.</param>
/// <param name="Height">Window height in physical pixels.</param>
/// <param name="ContentRect">
/// The anchor rectangle in window coordinates: the selection itself, or the
/// copied content inside a whole window. The halo is measured from it and the
/// sprite emerges from it.
/// </param>
/// <param name="Halo">Halo appearance. Ignored unless <see cref="HaloOptions.Enabled"/>.</param>
/// <param name="Sprite">
/// The sprite to draw, or null for a halo-only frame. Resolution to a definition
/// happens before this point so a frame never depends on settings I/O.
/// </param>
/// <param name="SpriteOptions">Sprite size and static opacity.</param>
/// <param name="ElapsedMs">Milliseconds since this animation started, used to pick an animated sprite's frame.</param>
/// <param name="Opacity">
/// The motion engine's opacity for this instant. Multiplied into both the halo
/// and the sprite, so one fade drives the whole overlay.
/// </param>
/// <param name="Scale">
/// The motion engine's scale for this instant. The sprite grows from
/// <see cref="SkiaSpriteRenderer.EmergenceScale"/> inside the anchor and slides to
/// <see cref="SpriteBox"/> as it grows, which is what makes it look like it is
/// coming out of the text.
/// </param>
/// <param name="OffsetYPx">The motion engine's vertical offset for this instant, in pixels.</param>
/// <param name="HaloBands">
/// Window-scoped bands in overlay-local pixels. When present they are drawn
/// instead of a whole-window outline; <see cref="ContentRect"/> still describes
/// the sprite's anchor.
/// </param>
/// <param name="SpriteBox">
/// Where the sprite comes to rest, in overlay-local pixels. Null means the
/// sprite is centred on <see cref="ContentRect"/> at its natural size.
/// </param>
/// <param name="MaskRect">
/// A rectangle to erase after the sprite is drawn, in overlay-local pixels. The
/// sprite window uses it to punch the anchor out, so the sprite can never be
/// seen on top of the text even while it is still emerging.
/// </param>
/// <param name="HaloInward">
/// True for a whole-window halo: the light comes in from the frame instead of
/// glowing outward from the content.
/// </param>
public sealed record OverlayFrameRequest(
    int Width,
    int Height,
    SKRectI ContentRect,
    HaloOptions Halo,
    SpriteDefinition? Sprite,
    SpriteRenderOptions SpriteOptions,
    long ElapsedMs,
    double Opacity = 1.0,
    double Scale = 1.0,
    double OffsetYPx = 0.0,
    IReadOnlyList<HaloBandRect>? HaloBands = null,
    SKRectI? SpriteBox = null,
    SKRectI? MaskRect = null,
    bool HaloInward = false);
