namespace ClipSprite.Sprites;

/// <summary>The result of decoding an image into frames.</summary>
/// <param name="Frames">Decoded frames in presentation order; never empty on success.</param>
/// <param name="RepetitionCount">
/// The repetition count the codec reported, kept verbatim.
/// <c>-1</c> means "loop forever" and is deliberately <b>not</b> normalised to
/// zero: a sprite that loops forever and one that plays once are different
/// behaviours, and collapsing them here would hide that from every caller.
/// </param>
/// <param name="Kind">The encoded format the codec identified.</param>
/// <param name="ContentHash">Lower-case hex SHA-256 of the encoded bytes, used for de-duplication.</param>
public sealed record DecodedSprite(
    IReadOnlyList<SpriteFrame> Frames,
    int RepetitionCount,
    SpriteFormat Kind,
    string ContentHash)
{
    /// <summary>True when the codec said the animation never ends.</summary>
    public bool LoopsForever => RepetitionCount < 0;

    /// <summary>True when there is more than one frame.</summary>
    public bool IsAnimated => Frames.Count > 1;

    /// <summary>Width of the first frame, or 0 when there are none.</summary>
    public int Width => Frames.Count > 0 ? Frames[0].Width : 0;

    /// <summary>Height of the first frame, or 0 when there are none.</summary>
    public int Height => Frames.Count > 0 ? Frames[0].Height : 0;
}
