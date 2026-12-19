namespace ClipSprite.Platform.Windows.Clipboard;

/// <summary>
/// Clipboard format ids and the friendly names used in traces.
/// </summary>
/// <remarks>
/// Only CF_UNICODETEXT is implemented in this spike (0.2A). The other ids exist
/// so that traces show what else was on the clipboard, which is what tells us
/// whether a copy of an image or a file list would have been misread as text.
/// </remarks>
public static class ClipboardFormats
{
    public const uint CFText = 1;
    public const uint CFBitmap = 2;
    public const uint CFMetaFilePict = 3;
    public const uint CFSYLk = 4;
    public const uint CFDib = 8;
    public const uint CFTiff = 6;
    public const uint CFUnicodeText = 13;
    public const uint CFLocale = 16;
    public const uint CFHdrop = 15;
    public const uint CFDibV5 = 17;
    public const uint CFOemText = 7;
    public const uint CFPalette = 9;

    private static readonly Lazy<uint> PngFormat = new(static () => NativeMethods.RegisterClipboardFormat("PNG"));
    private static readonly Lazy<uint> HtmlFormat = new(static () => NativeMethods.RegisterClipboardFormat("HTML Format"));
    private static readonly Lazy<uint> ExcludeFromMonitor = new(static () => NativeMethods.RegisterClipboardFormat("ExcludeClipboardContentFromMonitorProcessing"));
    private static readonly Lazy<uint> CanIncludeInHistory = new(static () => NativeMethods.RegisterClipboardFormat("CanIncludeInClipboardHistory"));
    private static readonly Lazy<uint> ViewerIgnoreFormat = new(static () => NativeMethods.RegisterClipboardFormat("Clipboard Viewer Ignore"));

    /// <summary>Registered id of the "PNG" format (0 when registration failed).</summary>
    public static uint Png => PngFormat.Value;

    /// <summary>Registered id of the "HTML Format" format (0 when registration failed).</summary>
    public static uint Html => HtmlFormat.Value;

    /// <summary>Registered id of the password-manager opt-out format.</summary>
    public static uint ExcludeClipboardContentFromMonitorProcessing => ExcludeFromMonitor.Value;

    /// <summary>Registered id of the "keep out of clipboard history" format.</summary>
    public static uint CanIncludeInClipboardHistory => CanIncludeInHistory.Value;

    /// <summary>Registered id of the legacy "Clipboard Viewer Ignore" opt-out format.</summary>
    public static uint ViewerIgnore => ViewerIgnoreFormat.Value;

    /// <summary>Friendly name for a format id, as written to the JSONL trace.</summary>
    public static string Describe(uint format)
    {
        if (format == CFUnicodeText)
        {
            return "UnicodeText";
        }

        if (format == Png && format != 0)
        {
            return "PNG";
        }

        if (format == Html && format != 0)
        {
            return "Html";
        }

        // Registered ids are 0 when RegisterClipboardFormat failed. Without the
        // "&& format != 0" guard, Describe(0) would claim to be a privacy
        // marker, which is exactly the bug a trace reader would never notice.
        if (format == ExcludeClipboardContentFromMonitorProcessing && format != 0)
        {
            return "ExcludeFromMonitor";
        }

        if (format == CanIncludeInClipboardHistory && format != 0)
        {
            return "CanIncludeInHistory";
        }

        if (format == ViewerIgnore && format != 0)
        {
            return "ViewerIgnore";
        }

        return format switch
        {
            CFText => "Text",
            CFBitmap => "Bitmap",
            CFMetaFilePict => "MetaFilePict",
            CFSYLk => "SYLK",
            CFTiff => "Tiff",
            CFDib => "DIB",
            CFDibV5 => "DIBV5",
            CFHdrop => "HDrop",
            CFLocale => "Locale",
            CFOemText => "OEMText",
            CFPalette => "Palette",
            _ => "format-" + format.ToString(System.Globalization.CultureInfo.InvariantCulture),
        };
    }

    /// <summary>Format ids currently on the clipboard, in enumeration order.</summary>
    /// <remarks>The caller must already hold the clipboard open.</remarks>
    public static List<uint> EnumerateWhileOpen()
        => EnumerateCore(NativeMethods.EnumClipboardFormats);

    /// <summary>
    /// Enumerates until the platform returns 0 or repeats an id; there is no
    /// fixed cap, because a privacy marker may legally sit past any position
    /// (for example after dozens of delayed-rendering formats).
    /// </summary>
    internal static List<uint> EnumerateCore(Func<uint, uint> next)
    {
        var formats = new List<uint>();
        var seen = new HashSet<uint>();
        var format = 0u;
        while (true)
        {
            var current = next(format);
            if (current == 0)
            {
                return formats;
            }

            if (!seen.Add(current))
            {
                // A clipboard that repeats an id never advances; stop instead
                // of spinning and do not report the id twice.
                return formats;
            }

            formats.Add(current);
            format = current;
        }
    }

    /// <summary>
    /// Enumerates the formats currently on the clipboard.
    /// </summary>
    /// <remarks>The caller must already hold the clipboard open.</remarks>
    public static List<string> EnumerateNamesWhileOpen()
        => EnumerateWhileOpen().Select(Describe).ToList();
}
