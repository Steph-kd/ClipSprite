using System.IO;
using System.Windows;

namespace ClipSprite.App.Services;

/// <summary>
/// Puts the tray icon where <c>LoadImageW</c> can read it.
/// </summary>
/// <remarks>
/// The tray needs a real <c>.ico</c> file, not a resource stream, and a
/// single-file publish ships no loose files beside the executable — so the icon
/// travels inside the assembly and is unpacked once into
/// <c>&lt;data root&gt;\cache</c>. A read-only or full data root is not fatal:
/// the tray falls back to its drawn glyph.
/// </remarks>
internal static class BrandIconInstaller
{
    /// <summary>Resource name of the app icon inside this assembly.</summary>
    internal const string ResourceUri =
        "pack://application:,,,/ClipSprite;component/Assets/clip-sprite.ico";

    /// <summary>File name written into the cache directory.</summary>
    internal const string FileName = "clip-sprite.ico";

    /// <summary>Resource name of the app icon the highlight ring is drawn around.</summary>
    internal const string LogoResourceUri =
        "pack://application:,,,/ClipSprite;component/Assets/icon-256.png";

    /// <summary>Prefix of every highlight icon this app writes into the cache.</summary>
    internal const string HighlightFilePrefix = "tray-highlight-";

    /// <summary>
    /// Unpacks the icon into <paramref name="dataRoot"/>\cache and returns its
    /// path, or null when it could not be written.
    /// </summary>
    public static string? Ensure(string dataRoot, Action<string>? log = null)
    {
        if (string.IsNullOrEmpty(dataRoot))
        {
            return null;
        }

        try
        {
            var directory = Path.Combine(dataRoot, "cache");
            Directory.CreateDirectory(directory);
            var target = Path.Combine(directory, FileName);

            var resource = Application.GetResourceStream(new Uri(ResourceUri));
            if (resource?.Stream is not { } stream)
            {
                log?.Invoke("brand-icon: resource missing");
                return null;
            }

            using (stream)
            {
                if (File.Exists(target) && new FileInfo(target).Length == resource.Stream.Length)
                {
                    return target;
                }

                using var file = File.Create(target);
                stream.CopyTo(file);
            }

            return target;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or UriFormatException)
        {
            log?.Invoke("brand-icon: " + error.GetType().Name + ": " + error.Message);
            return null;
        }
    }

    /// <summary>
    /// Amendment 1 (§3.3): generates the highlight <c>.ico</c> for
    /// <paramref name="accentArgb"/> at run time and caches it as
    /// <c>&lt;data root&gt;\cache\tray-highlight-&lt;RRGGBB&gt;.ico</c>.
    /// Icons for other accents are kept (the name encodes the colour), so both
    /// can be inspected side by side. Returns the path, or null when nothing
    /// could be written.
    /// </summary>
    public static string? EnsureHighlight(string dataRoot, uint accentArgb, Action<string>? log = null)
    {
        if (string.IsNullOrEmpty(dataRoot))
        {
            return null;
        }

        try
        {
            var directory = Path.Combine(dataRoot, "cache");
            Directory.CreateDirectory(directory);

            var logo = Feedback.StartupAnimationPlayer.LoadLogoPng();
            if (logo.Length == 0)
            {
                log?.Invoke("tray: highlight-generate-failed logo-missing");
                return null;
            }

            var bytes = ClipSprite.Sprites.Render.TrayHighlightIcon.Create(
                logo,
                accentArgb,
                [16, 20, 24, 32]);
            if (bytes.Length == 0)
            {
                log?.Invoke("tray: highlight-generate-failed empty-icon");
                return null;
            }

            var target = Path.Combine(directory, HighlightFileNameFor(accentArgb));
            if (!File.Exists(target) || new FileInfo(target).Length != bytes.Length)
            {
                File.WriteAllBytes(target, bytes);
            }

            // Icons for other accents are left in place on purpose: the file
            // name carries the colour, so a stale entry is harmless, and keeping
            // it means switching back to a previous accent needs no regeneration.
            return target;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or UriFormatException)
        {
            log?.Invoke("tray: highlight-generate-failed " + error.GetType().Name + ": " + error.Message);
            return null;
        }
    }

    /// <summary>The cache file name for one accent, e.g. <c>tray-highlight-FF7A59.ico</c>.</summary>
    public static string HighlightFileNameFor(uint accentArgb) =>
        HighlightFilePrefix + (accentArgb & 0xFFFFFF).ToString("X6", System.Globalization.CultureInfo.InvariantCulture) + ".ico";
}
