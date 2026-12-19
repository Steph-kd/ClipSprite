namespace ClipSprite.Shell.Settings;

/// <summary>
/// One feedback parameter's pixel range, and the percentage scale the settings
/// window shows it on (task M2-4H H-5, task M2-4J F-10/F-11).
/// </summary>
/// <remarks>
/// <para>
/// The task book fixes the ranges - thickness 2-42 px, spread 2-62 px, sprite
/// size 24-400 px, gap 1-200 px - and asks for every slider to read
/// <c>0-100 %</c>. The conversion lives here rather than in the window so the
/// label and the stored value can never disagree, and so a test can check the
/// mapping without building a window.
/// </para>
/// <para>
/// Three of the four scales are linear. The sprite gap is not: task M2-4J F-10
/// asks for <c>200 * (p / 100)^1.3</c>, so the low end of the slider moves the
/// sprite a pixel at a time and the high end jumps by several - the Owner's
/// complaint was that 0 % and 10 % looked identical under a linear map.
/// </para>
/// </remarks>
public readonly record struct FeedbackParameterRange(int MinPx, int MaxPx, double Exponent = 1.0, int FloorPx = 0)
{
    /// <summary>The pixel value as a percentage of the range, clamped to 0-100.</summary>
    public double ToPercent(double px)
    {
        if (MaxPx <= MinPx)
        {
            return 0;
        }

        // The floor is the pixel value 0 % lands on, so it reads back as 0 %
        // rather than as the fraction of a pixel the curve would give it.
        if (px <= Math.Max(MinPx, FloorPx))
        {
            return 0;
        }

        var fraction = Math.Clamp((px - MinPx) / (MaxPx - MinPx), 0, 1);
        return PercentOfFraction(fraction);
    }

    /// <summary>The percentage as a pixel value, rounded to the nearest pixel.</summary>
    public int FromPercent(double percent)
    {
        var clamped = Math.Clamp(percent, 0, 100);
        var fraction = clamped / 100.0;
        var px = MinPx + ((MaxPx - MinPx) * (Exponent == 1.0 ? fraction : Math.Pow(fraction, Exponent)));
        return Math.Max(Math.Max(MinPx, FloorPx), (int)Math.Round(px, MidpointRounding.AwayFromZero));
    }

    /// <summary>The percentage a label shows for a stored pixel value.</summary>
    public int PercentOf(int px) => (int)Math.Round(ToPercent(px), MidpointRounding.AwayFromZero);

    /// <summary>The fraction of the range a percentage names, before the pixel rounding.</summary>
    public double ToFraction(double percent) =>
        Exponent == 1.0 ? Math.Clamp(percent, 0, 100) / 100.0 : Math.Pow(Math.Clamp(percent, 0, 100) / 100.0, Exponent);

    private double PercentOfFraction(double fraction) =>
        (Exponent == 1.0 ? fraction : Math.Pow(fraction, 1.0 / Exponent)) * 100.0;
}

/// <summary>The four pixel ranges the settings window shows as percentages.</summary>
public static class FeedbackParameterRanges
{
    /// <summary>光晕粗细: 2-42 px (task M2-4J F-11).</summary>
    public static FeedbackParameterRange HaloThickness { get; } =
        new(SettingsDefaults.MinHaloThicknessPx, SettingsDefaults.MaxHaloThicknessPx);

    /// <summary>扩散: 2-62 px (task M2-4J F-11).</summary>
    public static FeedbackParameterRange HaloSpread { get; } =
        new(SettingsDefaults.MinHaloSpreadPx, SettingsDefaults.MaxHaloSpreadPx);

    /// <summary>精灵大小: 2-336 px.</summary>
    public static FeedbackParameterRange SpriteSize { get; } =
        new(SettingsDefaults.MinSpriteTargetHeightPx, SettingsDefaults.MaxSpriteTargetHeightPx);

    /// <summary>
    /// 与文字间距: the 1.3-power curve over 0-200 px (task M2-4J F-10), with
    /// 0 % landing on 1 px rather than on 0 so the sprite keeps a one-pixel
    /// breath of air even at the very bottom of the slider.
    /// </summary>
    public static FeedbackParameterRange SpriteGap { get; } =
        new(SettingsDefaults.MinSpriteGapPx, SettingsDefaults.MaxSpriteGapPx, Exponent: 1.3, FloorPx: 1);

    /// <summary>The gap a percentage names, in pixels: <c>200 * (p / 100)^1.3</c>, at least 1.</summary>
    public static int SpriteGapPx(double percent) => SpriteGap.FromPercent(percent);
}