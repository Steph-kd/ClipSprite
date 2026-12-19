using ClipSprite.Core.Halo;

namespace ClipSprite.Sprites.Render;

/// <summary>One window-halo band in overlay-local pixels.</summary>
/// <param name="Rect">The band rectangle.</param>
/// <param name="Edge">Which window edge the band belongs to.</param>
public readonly record struct HaloBandRect(PixelRect Rect, HaloEdgeMask Edge);
