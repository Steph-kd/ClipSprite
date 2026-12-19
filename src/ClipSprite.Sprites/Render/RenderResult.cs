using SkiaSharp;

namespace ClipSprite.Sprites.Render;

/// <summary>One composited sprite frame, ready to be handed to the overlay window.</summary>
/// <param name="BgraPremultiplied">
/// Tightly packed BGRA8888 with <b>premultiplied</b> alpha, row order top-down,
/// stride <c>Width * 4</c>. The same layout <c>SpriteFrame</c> uses, and what
/// <c>UpdateLayeredWindow</c> with <c>AC_SRC_ALPHA</c> expects.
/// </param>
/// <param name="Width">Bitmap width in pixels.</param>
/// <param name="Height">Bitmap height in pixels.</param>
/// <param name="DirtyRect">Region that changed and must be repainted, relative to the bitmap.</param>
/// <param name="FrameIndex">Which frame of the source animation this is; 0 for a still.</param>
/// <param name="Source">Whether the pixels came from the system font or from a file.</param>
public sealed record RenderResult(
    byte[] BgraPremultiplied,
    int Width,
    int Height,
    SKRectI DirtyRect,
    int FrameIndex,
    SpriteSourceKind Source)
{
    /// <summary>Bytes per row in <see cref="BgraPremultiplied"/>.</summary>
    public int Stride => Width * 4;

    /// <summary>Total byte count of <see cref="BgraPremultiplied"/>.</summary>
    public int ByteCount => Stride * Height;

    /// <summary>True when the buffer length matches the declared geometry.</summary>
    public bool IsConsistent => BgraPremultiplied.Length == ByteCount;
}
