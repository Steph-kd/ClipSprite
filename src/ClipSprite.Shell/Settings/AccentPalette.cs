using ClipSprite.Core.Colors;

namespace ClipSprite.Shell.Settings;

/// <summary>
/// The six accent colours the settings page offers, and the small colour
/// arithmetic needed to derive the soft accent surface from one of them.
/// </summary>
/// <remarks>
/// The order is part of the product decision (task M2-4B §8.1, amended by task
/// M2-4I K-2): grass green is the default, and the remaining five follow it in
/// a fixed order so the picker never reshuffles itself between releases.
/// Values are opaque ARGB; the settings file stores them as <c>#RRGGBB</c> via
/// <see cref="ToHex"/>.
/// </remarks>
public static class AccentPalette
{
    /// <summary>The accent every fresh profile starts on: sky glacier blue #4FA9EB.</summary>
    public const uint Default = 0xFF4FA9EB;

    /// <summary>The six presets, in display order (first four match the four theme styles).</summary>
    public static IReadOnlyList<uint> Presets { get; } =
    [
        0xFF4FA9EB, // 冰蓝 (晴空云母)
        0xFFF05A22, // 机能橙 (机能仪表)
        0xFF19B394, // 薄荷绿 (灵动波普)
        0xFFFF2E97, // 霓虹洋红 (赛博终端)
        0xFF00C2DB, // 电光青
        0xFF8470FF, // 幻影紫
    ];

    /// <summary>The Chinese names that sit beside <see cref="Presets"/>.</summary>
    public static IReadOnlyList<string> PresetNames { get; } =
        ["冰蓝", "机能橙", "薄荷绿", "霓虹洋红", "电光青", "幻影紫"];

    /// <summary>
    /// Mixes <paramref name="accent"/> into white. The result is the pale
    /// surface behind selected rows, the switch track and other accent washes.
    /// </summary>
    /// <param name="accent">The accent colour; its alpha is ignored.</param>
    /// <param name="accentWeight">
    /// How much accent the result carries, 0..1. Values outside that range are
    /// clamped: 0 is white and 1 is the accent itself, never an overflow.
    /// </param>
    public static uint SoftMix(uint accent, double accentWeight = 0.12)
    {
        var weight = double.IsNaN(accentWeight) ? 0.12 : Math.Clamp(accentWeight, 0.0, 1.0);
        var rest = 1.0 - weight;

        var r = MixChannel((byte)(accent >> 16), weight, rest);
        var g = MixChannel((byte)(accent >> 8), weight, rest);
        var b = MixChannel((byte)accent, weight, rest);

        return 0xFF000000u | ((uint)r << 16) | ((uint)g << 8) | b;
    }

    /// <summary>
    /// Parses a stored accent colour, falling back to <see cref="Default"/> for
    /// null, empty or malformed text.
    /// </summary>
    public static uint ParseOrDefault(string? hex) =>
        HexColor.TryParse(hex, out var argb) ? argb | 0xFF000000u : Default;

    /// <summary>Formats an accent colour as canonical <c>#RRGGBB</c>.</summary>
    public static string ToHex(uint argb) => HexColor.ToHex(argb | 0xFF000000u);

    private static byte MixChannel(byte channel, double weight, double rest) =>
        (byte)Math.Round((channel * weight) + (255.0 * rest), MidpointRounding.AwayFromZero);
}
