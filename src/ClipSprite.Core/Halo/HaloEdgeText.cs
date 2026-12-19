using System.Text;

namespace ClipSprite.Core.Halo;

/// <summary>
/// The stored spelling of <see cref="HaloEdgeMask"/>: <c>all</c>, or a
/// comma-separated combination such as <c>top,right</c>.
/// </summary>
public static class HaloEdgeText
{
    /// <summary>The token that selects every edge.</summary>
    public const string All = "all";

    /// <summary>Parses a settings value; unknown tokens are ignored.</summary>
    /// <remarks>
    /// An empty value, no recognisable token, or <see cref="HaloEdgeMask.None"/>
    /// converges to <see cref="HaloEdgeMask.All"/>, so "no edge selected" cannot
    /// be persisted by accident.
    /// </remarks>
    public static HaloEdgeMask Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return HaloEdgeMask.All;
        }

        var mask = HaloEdgeMask.None;
        foreach (var token in text.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            mask |= token.ToLowerInvariant() switch
            {
                All => HaloEdgeMask.All,
                "top" => HaloEdgeMask.Top,
                "bottom" => HaloEdgeMask.Bottom,
                "left" => HaloEdgeMask.Left,
                "right" => HaloEdgeMask.Right,
                _ => HaloEdgeMask.None,
            };
        }

        return HaloBandGeometry.Normalize(mask);
    }

    /// <summary>Formats a mask canonically, in top, bottom, left, right order.</summary>
    public static string Format(HaloEdgeMask mask)
    {
        mask = HaloBandGeometry.Normalize(mask);
        if (mask == HaloEdgeMask.All)
        {
            return All;
        }

        var builder = new StringBuilder(24);
        Append(builder, mask, HaloEdgeMask.Top, "top");
        Append(builder, mask, HaloEdgeMask.Bottom, "bottom");
        Append(builder, mask, HaloEdgeMask.Left, "left");
        Append(builder, mask, HaloEdgeMask.Right, "right");
        return builder.ToString();
    }

    private static void Append(StringBuilder builder, HaloEdgeMask mask, HaloEdgeMask edge, string token)
    {
        if (!mask.HasFlag(edge))
        {
            return;
        }

        if (builder.Length > 0)
        {
            builder.Append(',');
        }

        builder.Append(token);
    }
}
