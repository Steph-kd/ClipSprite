using System.Windows;
using System.Windows.Media;
using ClipSprite.Shell.Settings;

namespace ClipSprite.App.Themes;

/// <summary>
/// Runtime theme engine supporting 4 distinct visual families × Light/Dark mode
/// (8 complete skins), plus dynamic user accent override and smart contrast.
/// </summary>
internal static class ThemeManager
{
    public const string StyleMica = "mica";
    public const string StyleMecha = "mecha";
    public const string StylePop = "pop";
    public const string StyleCyber = "cyber";

    public const string ModeLight = "light";
    public const string ModeDark = "dark";

    internal sealed record ThemePalette(
        string Style,
        bool IsDark,
        string BgStart,
        string BgMid,
        string BgEnd,
        string Sidebar,
        string Footer,
        string Surface,
        string Card,
        string CardBorder,
        string WindowRim,
        string Control,
        string Input,
        string Rail,
        string Fill,
        string FillStrong,
        string Hairline,
        string HairlineSoft,
        string TextPrimary,
        string TextSecondary,
        string TextTertiary,
        string DefaultAccent,
        string SecondaryAccent,
        bool DualToneChrome,
        double WindowRadius,
        double PopupRadius,
        double CardRadius,
        double ControlRadius,
        double SegmentRadius,
        double ChipRadius,
        double MiniRadius,
        double PillRadius,
        double ToggleRadius,
        double ThumbRadius,
        double CardBorderThickness,
        string FontFamily);

    public static string NormalizeStyle(string? style) => style?.Trim().ToLowerInvariant() switch
    {
        StyleMecha => StyleMecha,
        StylePop => StylePop,
        StyleCyber => StyleCyber,
        _ => StyleMica,
    };

    public static string NormalizeMode(string? mode) =>
        string.Equals(mode?.Trim(), ModeDark, StringComparison.OrdinalIgnoreCase) ? ModeDark : ModeLight;

    public static string DefaultAccentFor(string? style, string? mode) =>
        ResolvePalette(style, mode).DefaultAccent;

    public static ThemePalette ResolvePalette(string? style, string? mode)
    {
        var s = NormalizeStyle(style);
        var dark = string.Equals(NormalizeMode(mode), ModeDark, StringComparison.OrdinalIgnoreCase);

        return (s, dark) switch
        {
            // 1. 晴空云母 — Refined Apple frosted mica
            (StyleMica, false) => new ThemePalette(
                s, false, "#DCE8F5", "#E8EFF7", "#DEEBE9",
                "#EEF4FB", "#E7EFF8", "#FFFFFF", "#F8FBFF", "#C4D6E8", "#A9C0D9",
                "#F4F8FC", "#FFFFFF", "#CEDDEE", "#ECF2F9", "#DCE6F2", "#C4D6E8", "#DFE9F4",
                "#141D2B", "#4A5A6E", "#667589", "#4FA9EB", "#4FA9EB",
                DualToneChrome: false,
                22, 20, 16, 12, 10, 10, 9, 15, 11, 9, 1,
                "Segoe UI Variable Text, Segoe UI, Microsoft YaHei UI"),

            (StyleMica, true) => new ThemePalette(
                s, true, "#0E131B", "#121823", "#0C1118",
                "#141B26", "#131924", "#243043", "#1A2231", "#2C394E", "#3B4C66",
                "#212B3B", "#141B26", "#0F141D", "#202A3A", "#2B374C", "#324056", "#253042",
                "#F0F4FA", "#B2C0D4", "#8696AD", "#4FA9EB", "#4FA9EB",
                DualToneChrome: false,
                22, 20, 16, 12, 10, 10, 9, 15, 11, 9, 1,
                "Segoe UI Variable Text, Segoe UI, Microsoft YaHei UI"),

            // 2. 机能仪表 — Teenage Engineering industrial hardware
            (StyleMecha, false) => new ThemePalette(
                s, false, "#E5E4DF", "#E1E0DA", "#DCDAD3",
                "#D8D7D0", "#D1D0C8", "#FAF9F4", "#F4F3EE", "#2B2C2F", "#1B1C1E",
                "#EAE9E3", "#FAF9F4", "#CDCCC4", "#E6E5DE", "#D5D4CC", "#2B2C2F", "#C3C1B7",
                "#17181A", "#46474B", "#636469", "#F05A22", "#1B1C1E",
                DualToneChrome: false,
                6, 6, 3, 3, 2, 2, 2, 3, 2, 1, 1.2,
                "Cascadia Mono, Consolas, Microsoft YaHei UI"),

            (StyleMecha, true) => new ThemePalette(
                s, true, "#191A1D", "#17181B", "#141517",
                "#1F2125", "#222429", "#343840", "#26292E", "#525762", "#6A707D",
                "#2F3339", "#16171A", "#121316", "#2A2E34", "#383D45", "#525762", "#353941",
                "#F4F3EE", "#B8BCC4", "#8A8F99", "#F05A22", "#F4F3EE",
                DualToneChrome: false,
                6, 6, 3, 3, 2, 2, 2, 3, 2, 1, 1.2,
                "Cascadia Mono, Consolas, Microsoft YaHei UI"),

            // 3. 灵动波普 — Playful peach-mint / neon candy dual-tone
            (StylePop, false) => new ThemePalette(
                s, false, "#FFE6DA", "#FFF4E8", "#D9F7EE",
                "#FFF1EA", "#ECFAF5", "#FFFFFF", "#FFFFFF", "#ECC0B6", "#E3A399",
                "#FFF7F2", "#FFFFFF", "#F3D9CE", "#FCECE5", "#F5DBD0", "#EBBDB2", "#F3E0D7",
                "#2B2034", "#68536D", "#8B7490", "#19B394", "#FF6B7A",
                DualToneChrome: true,
                24, 22, 18, 15, 13, 13, 10, 16, 11, 9, 1,
                "Segoe UI Variable Text, Segoe UI, Microsoft YaHei UI"),

            (StylePop, true) => new ThemePalette(
                s, true, "#1C1432", "#26183D", "#122931",
                "#201536", "#162632", "#3B2B60", "#2A1F47", "#533F84", "#6B52A6",
                "#362758", "#1B132E", "#150E26", "#312352", "#42306B", "#5A448E", "#3D2D64",
                "#FEF6FF", "#D2C1EB", "#A38FC2", "#19B394", "#FF6EA6",
                DualToneChrome: true,
                24, 22, 18, 15, 13, 13, 10, 16, 11, 9, 1,
                "Segoe UI Variable Text, Segoe UI, Microsoft YaHei UI"),

            // 4. 赛博终端 (N1 霓虹洋红 × 电光青)
            (StyleCyber, false) => new ThemePalette(
                s, false, "#FCEEF6", "#F2EEF9", "#E6F7FC",
                "#F5EAF3", "#E4F2F8", "#FFFFFF", "#FCFCFF", "#D475A8", "#FF2E97",
                "#F7EFF6", "#FFFFFF", "#E6D2E4", "#F4E4F1", "#EBD6E8", "#D475A8", "#DFCFE0",
                "#181226", "#4E3E66", "#736089", "#FF2E97", "#0099CC",
                DualToneChrome: true,
                2, 2, 0, 2, 0, 0, 0, 2, 0, 0, 1.2,
                "Cascadia Mono, Consolas, Microsoft YaHei UI"),

            (StyleCyber, true) => new ThemePalette(
                s, true, "#070914", "#0E091E", "#160920",
                "#0A0D1C", "#110B1F", "#1D2847", "#11162B", "#3A2F63", "#FF2E97",
                "#18223D", "#080B16", "#070913", "#1A2442", "#26335A", "#3A4E7A", "#243054",
                "#EEFAFF", "#A2C4E2", "#7594B8", "#FF2E97", "#00F0FF",
                DualToneChrome: true,
                2, 2, 0, 2, 0, 0, 0, 2, 0, 0, 1.2,
                "Cascadia Mono, Consolas, Microsoft YaHei UI"),

            _ => ResolvePalette(StyleMica, ModeLight),
        };
    }

    /// <summary>Applies the theme family + light/dark mode + accent across all open windows.</summary>
    public static void Apply(string? style, string? mode, string? accentHex)
    {
        var palette = ResolvePalette(style, mode);
        var accentArgb = AccentPalette.ParseOrDefault(string.IsNullOrWhiteSpace(accentHex) ? palette.DefaultAccent : accentHex);
        var accent = ToColor(accentArgb);
        var softBase = ParseColor(palette.Card);
        var soft = MixColor(accent, softBase, palette.IsDark ? 0.22 : 0.14);
        var onAccent = ComputeOnAccent(accent);
        var accent2 = ParseColor(palette.SecondaryAccent);
        var accent2Soft = MixColor(accent2, softBase, palette.IsDark ? 0.22 : 0.12);
        var accent2Border = Color.FromArgb(palette.DualToneChrome ? (byte)(palette.IsDark ? 0xB8 : 0x8F) : (byte)0x66, accent2.R, accent2.G, accent2.B);
        var accentBorder = Color.FromArgb(palette.IsDark ? (byte)0x88 : (byte)0x66, accent.R, accent.G, accent.B);

        var backdrop = new LinearGradientBrush(new GradientStopCollection
        {
            new(ParseColor(palette.BgStart), 0.0),
            new(ParseColor(palette.BgMid), 0.52),
            new(ParseColor(palette.BgEnd), 1.0),
        }, new Point(0, 0), new Point(1, 1));
        backdrop.Freeze();

        var popupBackdrop = new LinearGradientBrush(new GradientStopCollection
        {
            new(ParseColor(palette.BgStart), 0.0),
            new(ParseColor(palette.BgEnd), 1.0),
        }, new Point(0, 0), new Point(1, 1));
        popupBackdrop.Freeze();

        Brush windowRimBrush;
        Brush accentDualBrush;
        Brush accentLineBrush;
        if (palette.DualToneChrome)
        {
            var dual = new LinearGradientBrush(new GradientStopCollection
            {
                new(accent, 0.0),
                new(accent2, 1.0),
            }, new Point(0, 0), new Point(1, 1));
            dual.Freeze();
            windowRimBrush = dual;

            var track = new LinearGradientBrush(new GradientStopCollection
            {
                new(accent, 0.0),
                new(accent2, 1.0),
            }, new Point(0, 0), new Point(1, 0));
            track.Freeze();
            accentDualBrush = track;

            var line = new LinearGradientBrush(new GradientStopCollection
            {
                new(Color.FromArgb(palette.IsDark ? (byte)0xD0 : (byte)0x90, accent.R, accent.G, accent.B), 0.0),
                new(Color.FromArgb(palette.IsDark ? (byte)0xD0 : (byte)0x90, accent2.R, accent2.G, accent2.B), 1.0),
            }, new Point(0, 0), new Point(1, 0));
            line.Freeze();
            accentLineBrush = line;
        }
        else
        {
            windowRimBrush = FreezeBrush(ParseColor(palette.WindowRim));
            accentDualBrush = FreezeBrush(accent);
            accentLineBrush = FreezeBrush(ParseColor(palette.HairlineSoft));
        }

        var font = new FontFamily(palette.FontFamily);
        var appResources = Application.Current?.Resources;
        if (appResources is not null)
        {
            ApplyToDictionary(
                appResources,
                palette,
                backdrop,
                popupBackdrop,
                accent,
                soft,
                accentBorder,
                onAccent,
                accent2,
                accent2Soft,
                accent2Border,
                windowRimBrush,
                accentDualBrush,
                accentLineBrush,
                font);
        }

        if (Application.Current is not null)
        {
            foreach (Window window in Application.Current.Windows)
            {
                ApplyToDictionary(
                    window.Resources,
                    palette,
                    backdrop,
                    popupBackdrop,
                    accent,
                    soft,
                    accentBorder,
                    onAccent,
                    accent2,
                    accent2Soft,
                    accent2Border,
                    windowRimBrush,
                    accentDualBrush,
                    accentLineBrush,
                    font);
            }
        }
    }

    public static void ApplyAccentOnly(string? style, string? mode, string? accentHex)
        => Apply(style, mode, accentHex);

    private static void ApplyToDictionary(
        ResourceDictionary dict,
        ThemePalette p,
        LinearGradientBrush backdrop,
        LinearGradientBrush popupBackdrop,
        Color accent,
        Color soft,
        Color accentBorder,
        Color onAccent,
        Color accent2,
        Color accent2Soft,
        Color accent2Border,
        Brush windowRimBrush,
        Brush accentDualBrush,
        Brush accentLineBrush,
        FontFamily font)
    {
        SetColorAndBrush(dict, "CsBgAppColor", "CsBgApp", ParseColor(p.BgStart));
        SetColorAndBrush(dict, "CsSurfaceColor", "CsSurface", ParseColor(p.Surface));
        SetColorAndBrush(dict, "CsSurfaceSunkenColor", "CsSurfaceSunken", ParseColor(p.Sidebar));
        SetColorAndBrush(dict, "CsFillColor", "CsFill", ParseColor(p.Fill));
        SetColorAndBrush(dict, "CsFillStrongColor", "CsFillStrong", ParseColor(p.FillStrong));
        SetColorAndBrush(dict, "CsHairlineColor", "CsHairline", ParseColor(p.Hairline));
        SetColorAndBrush(dict, "CsHairlineSoftColor", "CsHairlineSoft", ParseColor(p.HairlineSoft));

        SetColorAndBrush(dict, "CsGlassWindowRimColor", "CsGlassWindowRim", ParseColor(p.WindowRim));
        SetColorAndBrush(dict, "CsGlassSidebarColor", "CsGlassSidebar", ParseColor(p.Sidebar));
        SetColorAndBrush(dict, "CsGlassCardColor", "CsGlassCard", ParseColor(p.Card));
        SetColorAndBrush(dict, "CsGlassCardBorderColor", "CsGlassCardBorder", ParseColor(p.CardBorder));
        SetColorAndBrush(dict, "CsGlassFooterColor", "CsGlassFooter", ParseColor(p.Footer));
        SetColorAndBrush(dict, "CsGlassControlColor", "CsGlassControl", ParseColor(p.Control));
        SetColorAndBrush(dict, "CsGlassInputColor", "CsGlassInput", ParseColor(p.Input));
        SetColorAndBrush(dict, "CsGlassRailColor", "CsGlassRail", ParseColor(p.Rail));

        SetColorAndBrush(dict, "CsTextPrimaryColor", "CsTextPrimary", ParseColor(p.TextPrimary));
        SetColorAndBrush(dict, "CsTextSecondaryColor", "CsTextSecondary", ParseColor(p.TextSecondary));
        SetColorAndBrush(dict, "CsTextTertiaryColor", "CsTextTertiary", ParseColor(p.TextTertiary));
        SetColorAndBrush(dict, "CsCloseIconColor", "CsCloseIcon", ParseColor(p.TextSecondary));

        SetColorAndBrush(dict, "CsAccentColor", "CsAccent", accent);
        SetColorAndBrush(dict, "CsAccentSoftColor", "CsAccentSoft", soft);
        SetIfExists(dict, "CsAccentBorderColor", accentBorder);
        SetIfExists(dict, "CsAccentBorder", FreezeBrush(accentBorder));
        SetIfExists(dict, "CsOnAccent", FreezeBrush(onAccent));
        SetColorAndBrush(dict, "CsAccent2Color", "CsAccent2", accent2);
        SetIfExists(dict, "CsAccent2Soft", FreezeBrush(accent2Soft));
        SetIfExists(dict, "CsAccent2Border", FreezeBrush(accent2Border));
        SetIfExists(dict, "CsWindowRimBrush", windowRimBrush);
        SetIfExists(dict, "CsAccentDualBrush", accentDualBrush);
        SetIfExists(dict, "CsAccentLineBrush", accentLineBrush);

        SetIfExists(dict, "CsGlassBackdrop", backdrop);
        SetIfExists(dict, "CsGlassPopupBackdrop", popupBackdrop);

        SetIfExists(dict, "CsRadiusWindow", new CornerRadius(p.WindowRadius));
        SetIfExists(dict, "CsRadiusWindowBottom", new CornerRadius(0, 0, p.WindowRadius, p.WindowRadius));
        SetIfExists(dict, "CsRadiusPopup", new CornerRadius(p.PopupRadius));
        SetIfExists(dict, "CsRadiusCard", new CornerRadius(p.CardRadius));
        SetIfExists(dict, "CsRadiusControl", new CornerRadius(p.ControlRadius));
        SetIfExists(dict, "CsRadiusSegment", new CornerRadius(p.SegmentRadius));
        SetIfExists(dict, "CsRadiusChip", new CornerRadius(p.ChipRadius));
        SetIfExists(dict, "CsRadiusMini", new CornerRadius(p.MiniRadius));
        SetIfExists(dict, "CsRadiusPill", new CornerRadius(p.PillRadius));
        SetIfExists(dict, "CsRadiusToggle", new CornerRadius(p.ToggleRadius));
        SetIfExists(dict, "CsRadiusThumb", new CornerRadius(p.ThumbRadius));
        SetIfExists(dict, "CsCardBorderThickness", new Thickness(p.CardBorderThickness));
        SetIfExists(dict, "CsFontUi", font);

        // Legacy aliases
        SetIfExists(dict, "SurfaceBrush", FreezeBrush(ParseColor(p.Surface)));
        SetIfExists(dict, "SurfaceBorderBrush", FreezeBrush(ParseColor(p.Hairline)));
        SetIfExists(dict, "RowHoverBrush", FreezeBrush(ParseColor(p.Fill)));
        SetIfExists(dict, "RowSelectedBrush", FreezeBrush(soft));
        SetIfExists(dict, "TextPrimaryBrush", FreezeBrush(ParseColor(p.TextPrimary)));
        SetIfExists(dict, "TextSecondaryBrush", FreezeBrush(ParseColor(p.TextSecondary)));
        SetIfExists(dict, "AccentBrush", FreezeBrush(accent));

        foreach (var merged in dict.MergedDictionaries)
        {
            ApplyToDictionary(
                merged,
                p,
                backdrop,
                popupBackdrop,
                accent,
                soft,
                accentBorder,
                onAccent,
                accent2,
                accent2Soft,
                accent2Border,
                windowRimBrush,
                accentDualBrush,
                accentLineBrush,
                font);
        }
    }

    private static void SetColorAndBrush(ResourceDictionary dict, string colorKey, string brushKey, Color color)
    {
        SetIfExists(dict, colorKey, color);
        SetIfExists(dict, brushKey, FreezeBrush(color));
    }

    private static void SetIfExists(ResourceDictionary dict, string key, object value)
    {
        if (dict.Contains(key))
        {
            dict[key] = value;
        }
    }

    private static SolidColorBrush FreezeBrush(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    private static Color ParseColor(string hex) => (Color)ColorConverter.ConvertFromString(hex);

    private static Color ToColor(uint argb) => Color.FromArgb(
        (byte)(argb >> 24),
        (byte)(argb >> 16),
        (byte)(argb >> 8),
        (byte)argb);

    private static Color MixColor(Color fg, Color bg, double weight)
    {
        var inv = 1.0 - weight;
        return Color.FromArgb(
            0xFF,
            (byte)Math.Round((fg.R * weight) + (bg.R * inv)),
            (byte)Math.Round((fg.G * weight) + (bg.G * inv)),
            (byte)Math.Round((fg.B * weight) + (bg.B * inv)));
    }

    /// <summary>Picks dark ink on bright accents (e.g. neon cyan) and white on deeper ones.</summary>
    private static Color ComputeOnAccent(Color accent)
    {
        var luminance = ((0.299 * accent.R) + (0.587 * accent.G) + (0.114 * accent.B)) / 255.0;
        return luminance > 0.62 ? Color.FromRgb(0x07, 0x10, 0x1B) : Colors.White;
    }
}
