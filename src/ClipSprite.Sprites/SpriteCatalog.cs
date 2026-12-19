namespace ClipSprite.Sprites;

/// <summary>
/// Every sprite the user can pick: the built-in Emoji set plus whatever they
/// have imported.
/// </summary>
/// <remarks>
/// The built-ins are described by their Emoji text, not by a bundled image. The
/// platform font draws them, which is why they cost nothing to ship and stay
/// sharp at any size; it also means their colour depends on the font, which the
/// colour evidence for this round reports honestly rather than assuming.
/// </remarks>
public static class SpriteCatalog
{
    /// <summary>The built-in Emoji, in the order the settings page shows them.</summary>
    public static IReadOnlyList<SpriteDefinition> BuiltInEmoji { get; } =
    [
        Emoji("2705", "✅", "完成"),
        Emoji("1f604", "\U0001F604", "开心"),
        Emoji("1f914", "\U0001F914", "思考"),
        Emoji("1f44d", "\U0001F44D", "赞"),
        Emoji("1f44f", "\U0001F44F", "鼓掌"),
        Emoji("1f389", "\U0001F389", "庆祝"),
        Emoji("2764-fe0f", "❤️", "红心"),
        Emoji("2728", "✨", "闪光"),
        Emoji("1f525", "\U0001F525", "火"),
        Emoji("2b50", "⭐", "星"),
        Emoji("1f4a1", "\U0001F4A1", "灯泡"),
        Emoji("1f680", "\U0001F680", "火箭"),
        Emoji("1f3af", "\U0001F3AF", "靶心"),
        Emoji("1f4cc", "\U0001F4CC", "图钉"),
    ];

    /// <summary>Built-in illustrated sprites embedded inside the assembly.</summary>
    public static IReadOnlyList<SpriteDefinition> BuiltInImages { get; } =
    [
        BuiltInImage("red-panda", "小熊猫", "ClipSprite.Sprites.Assets.red-panda.png"),
        BuiltInImage("cheering-puppy", "欢呼小狗", "ClipSprite.Sprites.Assets.cheering-puppy.png"),
    ];

    /// <summary>The sprite used when nothing else can be resolved.</summary>
    public static SpriteDefinition Default => BuiltInEmoji[0];

    /// <summary>The sprite a fire-and-forget caller should draw.</summary>
    public static IEnumerable<SpriteDefinition> ListCustom(string dataRoot) =>
        CustomSpriteStore.ListCustom(dataRoot);

    /// <summary>Built-ins (Emoji + embedded images) followed by the user's own sprites.</summary>
    public static IReadOnlyList<SpriteDefinition> All(string dataRoot)
    {
        var all = new List<SpriteDefinition>(BuiltInEmoji);
        all.AddRange(BuiltInImages);
        all.AddRange(ListCustom(dataRoot));
        return all;
    }

    /// <summary>
    /// Reads the raw PNG bytes for an embedded built-in image sprite.
    /// </summary>
    public static byte[]? ReadBuiltInImageBytes(string resourceName)
    {
        if (string.IsNullOrWhiteSpace(resourceName))
        {
            return null;
        }

        using var stream = typeof(SpriteCatalog).Assembly.GetManifestResourceStream(resourceName);
        if (stream is null)
        {
            return null;
        }

        using var memory = new MemoryStream();
        stream.CopyTo(memory);
        return memory.ToArray();
    }

    /// <summary>
    /// Resolves a stored sprite id. A null, empty or unknown id yields the first
    /// built-in rather than null, so a settings file naming a sprite this build
    /// does not have still draws something.
    /// </summary>
    public static SpriteDefinition? Find(string? id, string dataRoot)
    {
        if (!string.IsNullOrWhiteSpace(id))
        {
            foreach (var sprite in BuiltInEmoji)
            {
                if (string.Equals(sprite.Id, id, StringComparison.OrdinalIgnoreCase))
                {
                    return sprite;
                }
            }

            foreach (var sprite in BuiltInImages)
            {
                if (string.Equals(sprite.Id, id, StringComparison.OrdinalIgnoreCase))
                {
                    return sprite;
                }
            }

            // A blank data root means "no custom sprites here", not an error: a
            // caller resolving a built-in before the data root is known must
            // still get an answer.
            if (!string.IsNullOrWhiteSpace(dataRoot))
            {
                foreach (var sprite in ListCustom(dataRoot))
                {
                    if (string.Equals(sprite.Id, id, StringComparison.OrdinalIgnoreCase))
                    {
                        return sprite;
                    }
                }
            }
        }

        return Default;
    }

    private static SpriteDefinition Emoji(string codePoints, string glyph, string displayName) =>
        new("emoji-" + codePoints, SpriteSourceKind.SystemEmoji, displayName, glyph);

    private static SpriteDefinition BuiltInImage(string slug, string displayName, string resourceName) =>
        new("builtin-" + slug, SpriteSourceKind.BuiltInImage, displayName, resourceName);
}
