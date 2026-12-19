namespace ClipSprite.Core.Colors;

/// <summary>
/// The recently used halo colours, stored as one <c>|</c>-separated string.
/// </summary>
/// <remarks>
/// A string rather than a <c>uint[]</c> because the value lives inside an
/// immutable settings record: arrays compare by reference, so two settings
/// objects that look identical would no longer be equal. A string is also what
/// a hand-edited settings file naturally contains, and it cannot make an older
/// build's deserializer throw.
///
/// Parsing is deliberately forgiving: unknown or malformed tokens are skipped,
/// so one bad entry never costs the user the rest of the palette.
/// </remarks>
public static class HaloColorHistory
{
    /// <summary>Separator between two colour tokens.</summary>
    public const char Separator = '|';

    /// <summary>How many recently used colours the settings keep.</summary>
    public const int DefaultCapacity = 6;

    private const int MaxTokens = 64;

    /// <summary>Parses a history string, skipping tokens that are not colours.</summary>
    /// <param name="text">Stored text; null and empty are both "no history".</param>
    /// <returns>Colours in stored order; never null.</returns>
    public static IReadOnlyList<uint> Parse(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return [];
        }

        var tokens = text.Split(Separator, StringSplitOptions.RemoveEmptyEntries);
        var colors = new List<uint>(Math.Min(tokens.Length, MaxTokens));

        foreach (var token in tokens)
        {
            if (colors.Count >= MaxTokens)
            {
                break;
            }

            if (HexColor.TryParse(token, out var argb))
            {
                colors.Add(argb);
            }
        }

        return colors;
    }

    /// <summary>Formats colours as <c>#FF7A59|#118AB2</c>.</summary>
    /// <param name="colors">Colours to write; may be null.</param>
    /// <returns>Empty string for no colours, otherwise the joined hex values.</returns>
    public static string Format(IEnumerable<uint>? colors)
    {
        if (colors is null)
        {
            return string.Empty;
        }

        return string.Join(Separator, colors.Select(HexColor.ToHex));
    }

    /// <summary>
    /// Records a colour as the most recent entry, then trims the result.
    /// </summary>
    /// <param name="text">Existing history text; may be null.</param>
    /// <param name="argb">Colour to record (compared on the full ARGB value).</param>
    /// <param name="max">How many entries to keep.</param>
    /// <returns>The new history text, or empty when <paramref name="max"/> is not positive.</returns>
    public static string Push(string? text, uint argb, int max = DefaultCapacity)
    {
        if (max <= 0)
        {
            return string.Empty;
        }

        var colors = new List<uint>(max + 1) { argb };

        foreach (var existing in Parse(text))
        {
            if (existing == argb || colors.Contains(existing))
            {
                continue;
            }

            if (colors.Count >= max)
            {
                break;
            }

            colors.Add(existing);
        }

        return Format(colors);
    }
}
