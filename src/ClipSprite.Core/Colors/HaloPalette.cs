using System.Text;

namespace ClipSprite.Core.Colors;

/// <summary>
/// The five fixed halo colour slots, stored as one <c>|</c>-separated string.
/// </summary>
/// <remarks>
/// <para>
/// The slots are positional by design: slot 2 is always the third dot on screen,
/// no matter which colour was used most recently. An empty segment is an
/// unassigned slot, so the string always has exactly <see cref="SlotCount"/>
/// segments once <see cref="Format"/> has run.
/// </para>
/// <para>
/// A string rather than a <c>uint[]</c> for the same reason as
/// <see cref="HaloColorHistory"/>: the value lives inside an immutable record,
/// and an array field would compare by reference. Parsing never throws and
/// never invents a colour: an empty, short or malformed segment is null, which
/// the settings page renders as a dashed, unassigned slot. Only a palette that
/// is missing from an older settings file starts on
/// <see cref="DefaultColors"/>; an explicitly empty one stays empty.
/// </para>
/// </remarks>
public static class HaloPalette
{
    /// <summary>How many fixed colour slots the settings row shows.</summary>
    public const int SlotCount = 5;

    /// <summary>Separator between two slot tokens.</summary>
    public const char Separator = '|';

    /// <summary>
    /// The colours a settings file with no <c>haloPalette</c> field starts on.
    /// </summary>
    public static readonly IReadOnlyList<string> DefaultColors =
        ["#8470FF", "#FFD166", "#06D6A0", "#118AB2", "#EF476F"];

    /// <summary>
    /// The canonical default palette, exactly what <see cref="Format"/> writes
    /// for <see cref="DefaultColors"/>.
    /// </summary>
    public const string DefaultPalette = "#8470FF|#FFD166|#06D6A0|#118AB2|#EF476F";

    /// <summary>Parses the stored text into exactly <see cref="SlotCount"/> slots.</summary>
    /// <param name="text">
    /// Stored text. Null, an empty string, and <c>"||||"</c> all mean five
    /// unassigned slots.
    /// </param>
    /// <returns>
    /// Five values in slot order. Each is an uppercase <c>#RRGGBB</c> string or
    /// null when the segment was empty or unreadable. Never null, never shorter
    /// or longer than five, and never throws.
    /// </returns>
    public static IReadOnlyList<string?> Parse(string? text)
    {
        var parts = string.IsNullOrEmpty(text) ? [] : text.Split(Separator);
        var colors = new string?[SlotCount];

        for (var index = 0; index < SlotCount; index++)
        {
            colors[index] = index < parts.Length && TryNormalize(parts[index], out var color)
                ? color
                : null;
        }

        return colors;
    }

    /// <summary>Formats five slot colours as <c>#FF7A59|...|#EF476F</c>.</summary>
    /// <param name="slots">Slot colours; null or invalid entries become empty segments.</param>
    /// <returns>Exactly five segments joined by <see cref="Separator"/>.</returns>
    public static string Format(IReadOnlyList<string?> slots)
    {
        ArgumentNullException.ThrowIfNull(slots);

        var builder = new StringBuilder(SlotCount * 8);
        for (var index = 0; index < SlotCount; index++)
        {
            if (index > 0)
            {
                builder.Append(Separator);
            }

            if (index < slots.Count && TryNormalize(slots[index], out var color))
            {
                builder.Append(color);
            }
        }

        return builder.ToString();
    }

    /// <summary>Replaces one slot and re-formats the whole palette.</summary>
    /// <param name="text">Existing palette text; may be null.</param>
    /// <param name="index">Slot to replace, 0 to <see cref="SlotCount"/> - 1.</param>
    /// <param name="color">New colour, with or without a leading <c>#</c>.</param>
    /// <returns>
    /// The new text, or <paramref name="text"/> unchanged when the index is out
    /// of range or the colour cannot be parsed.
    /// </returns>
    public static string Set(string? text, int index, string color)
    {
        if (index < 0 || index >= SlotCount || !TryNormalize(color, out var normalized))
        {
            return text ?? string.Empty;
        }

        var slots = Parse(text).ToArray();
        slots[index] = normalized;
        return Format(slots);
    }

    /// <summary>
    /// Compares a slot colour with the current halo colour, ignoring alpha.
    /// </summary>
    /// <remarks>
    /// The palette stores <c>#RRGGBB</c> (no alpha) while the live halo colour
    /// carries one, so a full-ARGB comparison would never select a slot whose
    /// current colour has alpha other than <c>FF</c>.
    /// </remarks>
    /// <param name="slotArgb">Colour stored in the slot.</param>
    /// <param name="currentArgb">Current halo colour.</param>
    /// <returns>True when the two colours are the same once alpha is forced opaque.</returns>
    public static bool Matches(uint slotArgb, uint currentArgb)
        => slotArgb != 0 && (slotArgb | 0xFF000000u) == (currentArgb | 0xFF000000u);

    private static bool TryNormalize(string? text, out string color)
    {
        color = string.Empty;
        if (!HexColor.TryParse(text, out var argb))
        {
            return false;
        }

        color = HexColor.ToHex(argb);
        return true;
    }
}
