namespace ClipSprite.Sprites;

/// <summary>What the encoded bytes were, as the decoder saw them.</summary>
/// <remarks>
/// <para>
/// Recorded rather than guessed from the file extension: a sprite is copied in
/// by content, so the extension on the user's file is not authoritative.
/// </para>
/// <para>
/// Renamed from <c>SpriteSourceKind</c> in M1-2B. That name now belongs to
/// <see cref="SpriteSourceKind"/>, which answers a different question — where a
/// sprite came from (a system emoji or a user's image file) rather than what its
/// bytes are. The two axes are independent: a custom sprite is always
/// <see cref="SpriteSourceKind.CustomImage"/> but may be any member here.
/// </para>
/// </remarks>
public enum SpriteFormat
{
    /// <summary>The format could not be identified.</summary>
    Unknown = 0,

    /// <summary>PNG, including APNG.</summary>
    Png = 1,

    /// <summary>JPEG.</summary>
    Jpeg = 2,

    /// <summary>GIF87a or GIF89a, possibly animated.</summary>
    Gif = 3,

    /// <summary>WebP, still or animated.</summary>
    Webp = 4,

    /// <summary>BMP.</summary>
    Bmp = 5,
}
