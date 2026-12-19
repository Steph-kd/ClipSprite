using System.Globalization;

namespace ClipSprite.Core.Colors;

/// <summary>
/// Parses and formats the hex colour strings the settings file and the colour
/// picker exchange.
/// </summary>
/// <remarks>
/// Accepted input is <c>RRGGBB</c>, <c>#RRGGBB</c>, <c>AARRGGBB</c> or
/// <c>#AARRGGBB</c> in either case, surrounded by optional whitespace. Output
/// is always <c>#RRGGBB</c> in upper case: the halo has no use for a separate
/// alpha, so dropping it on the way out keeps one canonical spelling.
/// </remarks>
public static class HexColor
{
    /// <summary>Parses six or eight hex digits into an ARGB value.</summary>
    /// <param name="text">Candidate text; may be null.</param>
    /// <param name="argb">The parsed value, or zero when parsing fails.</param>
    /// <returns>True when <paramref name="text"/> was a usable colour.</returns>
    public static bool TryParse(string? text, out uint argb)
    {
        argb = 0;

        if (text is null)
        {
            return false;
        }

        var span = text.AsSpan().Trim();
        if (span.Length > 0 && span[0] == '#')
        {
            span = span[1..];
        }

        if (span.Length is not (6 or 8))
        {
            return false;
        }

        if (!uint.TryParse(span, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var value))
        {
            return false;
        }

        // Six digits carry no alpha; the halo is drawn opaque and its
        // transparency lives elsewhere, so the default is fully opaque.
        argb = span.Length == 6 ? 0xFF000000u | value : value;
        return true;
    }

    /// <summary>Formats an ARGB value as <c>#RRGGBB</c> in upper case.</summary>
    /// <param name="argb">The colour to format; alpha is ignored.</param>
    /// <returns>Seven characters, always with a leading <c>#</c>.</returns>
    public static string ToHex(uint argb)
    {
        return string.Create(
            7,
            argb,
            static (chars, value) =>
            {
                chars[0] = '#';
                WriteByte(chars[1..3], (byte)(value >> 16));
                WriteByte(chars[3..5], (byte)(value >> 8));
                WriteByte(chars[5..7], (byte)value);
            });
    }

    private static void WriteByte(Span<char> destination, byte value)
    {
        const string Digits = "0123456789ABCDEF";
        destination[0] = Digits[value >> 4];
        destination[1] = Digits[value & 0x0F];
    }
}
