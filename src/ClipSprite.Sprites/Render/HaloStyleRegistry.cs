namespace ClipSprite.Sprites.Render;

/// <summary>How the halo is shaped around the content rectangle.</summary>
public enum HaloStyleKind
{
    /// <summary>Soft falloff outward from the content edge, plus a 1 px core.</summary>
    Soft = 0,

    /// <summary>The same falloff, but inside the content rectangle.</summary>
    Inner = 1,

    /// <summary>A plain stroke centred on the content edge.</summary>
    Solid = 2,
}

/// <summary>One registered halo style.</summary>
public interface IHaloStyle
{
    /// <summary>Stable id written to the settings file, lower case.</summary>
    string Id { get; }

    /// <summary>The drawing behaviour this id selects.</summary>
    HaloStyleKind Kind { get; }
}

/// <summary>
/// The halo styles the renderer knows, in the order the settings UI lists them.
/// </summary>
/// <remarks>
/// Resolving an unknown id returns the soft style instead of throwing: the id
/// comes from a hand-editable settings file, and a typo there must not take the
/// feedback layer down or leave a black frame on screen.
/// </remarks>
public static class HaloStyleRegistry
{
    /// <summary>The id used when nothing usable was configured.</summary>
    public const string DefaultId = "soft";

    private static readonly IHaloStyle SoftStyle = new Entry("soft", HaloStyleKind.Soft);
    private static readonly IHaloStyle InnerStyle = new Entry("inner", HaloStyleKind.Inner);
    private static readonly IHaloStyle SolidStyle = new Entry("solid", HaloStyleKind.Solid);

    private static readonly IHaloStyle[] Styles = [SoftStyle, InnerStyle, SolidStyle];

    /// <summary>Every registered id, in fixed display order.</summary>
    public static IReadOnlyList<string> Ids { get; } = ["soft", "inner", "solid"];

    /// <summary>Resolves an id, case-insensitively and ignoring surrounding whitespace.</summary>
    /// <param name="id">Configured id; null, blank and unknown all mean soft.</param>
    /// <returns>One of the registered styles; never null.</returns>
    public static IHaloStyle Resolve(string? id)
    {
        var trimmed = id?.Trim();

        if (!string.IsNullOrEmpty(trimmed))
        {
            foreach (var style in Styles)
            {
                if (string.Equals(style.Id, trimmed, StringComparison.OrdinalIgnoreCase))
                {
                    return style;
                }
            }
        }

        return SoftStyle;
    }

    private sealed record Entry(string Id, HaloStyleKind Kind) : IHaloStyle;
}
