namespace ClipSprite.Sprites;

/// <summary>One selectable sprite.</summary>
/// <param name="Id">
/// Stable identity used in settings and in <c>manifest.json</c>. Built-ins use
/// <c>emoji-&lt;code points&gt;</c>; custom sprites use <c>custom-&lt;sha256 prefix&gt;</c>.
/// </param>
/// <param name="Kind">Whether this came from the system font or from a user's file.</param>
/// <param name="DisplayName">What the settings page shows.</param>
/// <param name="PayloadPath">
/// What the renderer needs. For <see cref="SpriteSourceKind.SystemEmoji"/> this
/// is the emoji text itself — the glyph lives in a font, so there is no file to
/// name; for <see cref="SpriteSourceKind.CustomImage"/> it is the absolute path
/// of the copied image.
/// </param>
public sealed record SpriteDefinition(
    string Id,
    SpriteSourceKind Kind,
    string DisplayName,
    string PayloadPath)
{
    /// <summary>True when the sprite is built into the application (Emoji or embedded image).</summary>
    public bool IsBuiltIn => Kind is SpriteSourceKind.SystemEmoji or SpriteSourceKind.BuiltInImage;

    /// <summary>True when the sprite is an embedded built-in image.</summary>
    public bool IsBuiltInImage => Kind == SpriteSourceKind.BuiltInImage;

    /// <summary>True when the sprite is a user's own image file.</summary>
    public bool IsCustom => Kind == SpriteSourceKind.CustomImage;
}
