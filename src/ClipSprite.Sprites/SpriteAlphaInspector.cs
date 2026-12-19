namespace ClipSprite.Sprites;

/// <summary>
/// Answers one question about a picture: does it have a single transparent
/// pixel? (task M2-4I J-5)
/// </summary>
/// <remarks>
/// <para>
/// A sprite imported from a screenshot or a JPEG-exported PNG usually has no
/// alpha at all. On the sample's checkerboard such a sprite reads fine until
/// the user notices the checkerboard is part of the picture. The import
/// therefore succeeds exactly as before, but a warning goes with the result so
/// the UI can mention it once.
/// </para>
/// <para>
/// The threshold is deliberately strict: a pixel counts as transparent only
/// below <see cref="AlphaThreshold"/> (250/255), so a nearly-opaque halo edge
/// does not silence the warning, and any genuinely see-through pixel does.
/// </para>
/// </remarks>
public static class SpriteAlphaInspector
{
    /// <summary>An alpha below this counts as transparent.</summary>
    public const int AlphaThreshold = 250;

    /// <summary>
    /// True when at least one pixel of <paramref name="png"/> has an alpha
    /// below <see cref="AlphaThreshold"/>. Undecodable bytes are not a
    /// transparency question - the caller reports decode failures separately,
    /// so this throws nothing and simply answers for decodable pictures.
    /// </summary>
    public static bool HasAnyTransparency(ReadOnlySpan<byte> png)
    {
        DecodedSprite decoded;
        try
        {
            decoded = SpriteDecoder.Decode(png.ToArray());
        }
        catch (SpriteDecodeException)
        {
            return false;
        }

        foreach (var frame in decoded.Frames)
        {
            var bytes = frame.BgraPremultiplied;
            // BGRA, premultiplied: the alpha channel survives premultiplication.
            for (var offset = 3; offset < bytes.Length; offset += 4)
            {
                if (bytes[offset] < AlphaThreshold)
                {
                    return true;
                }
            }
        }

        return false;
    }
}
