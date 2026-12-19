namespace ClipSprite.Sprites.Render;

/// <summary>How the halo around the target rectangle is drawn.</summary>
/// <param name="Enabled">False means no halo at all; the other fields are then ignored.</param>
/// <param name="Argb">Stroke colour, <c>0xAARRGGBB</c>.</param>
/// <param name="ThicknessPx">Stroke width in physical pixels; negative values read as zero.</param>
/// <param name="CornerRadiusPx">Corner radius in physical pixels; negative values read as zero.</param>
/// <param name="Opacity">Overall opacity multiplier in <c>[0,1]</c>.</param>
/// <param name="Style">
/// Soft, inner or solid. The default is <see cref="HaloStyleKind.Solid"/> so a
/// caller that predates the styles keeps the exact stroke it used to get.
/// </param>
/// <param name="SpreadPx">How far the soft falloff reaches, in pixels (0-32).</param>
/// <param name="IntensityPercent">Peak strength of the soft falloff (10-100).</param>
/// <param name="Gradient">Colour stops across the band; null means one solid colour.</param>
public sealed record HaloOptions(
    bool Enabled,
    uint Argb,
    int ThicknessPx,
    int CornerRadiusPx,
    double Opacity,
    HaloStyleKind Style = HaloStyleKind.Solid,
    int SpreadPx = 12,
    int IntensityPercent = 55,
    IReadOnlyList<HaloGradientStop>? Gradient = null);
