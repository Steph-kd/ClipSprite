namespace ClipSprite.Sprites;

/// <summary>
/// One decoded frame, ready to be handed to a compositor.
/// </summary>
/// <param name="BgraPremultiplied">
/// Tightly packed BGRA8888 with <b>premultiplied</b> alpha, row order top-down,
/// stride <c>Width * 4</c>. Pre-multiplied because that is what both
/// <c>UpdateLayeredWindow</c> with <c>AC_SRC_ALPHA</c> and WPF's
/// <c>Pbgra32</c> expect; converting once here is cheaper and less error-prone
/// than converting per present.
/// </param>
/// <param name="Width">Frame width in pixels.</param>
/// <param name="Height">Frame height in pixels.</param>
/// <param name="Duration">
/// How long this frame is shown. <see cref="TimeSpan.Zero"/> for a still image.
/// </param>
public sealed record SpriteFrame(
    byte[] BgraPremultiplied,
    int Width,
    int Height,
    TimeSpan Duration)
{
    /// <summary>Bytes per row in <see cref="BgraPremultiplied"/>.</summary>
    public int Stride => Width * 4;

    /// <summary>Total byte count of <see cref="BgraPremultiplied"/>.</summary>
    public int ByteCount => Stride * Height;

    /// <summary>True when the buffer length matches the declared geometry.</summary>
    public bool IsConsistent => BgraPremultiplied.Length == ByteCount;
}
