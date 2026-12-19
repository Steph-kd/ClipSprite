using System.Globalization;
using System.IO;
using System.Text;

namespace ClipSprite.Core.Supervision;

/// <summary>
/// The heartbeat file both processes agree on (task M2-4H, H-2):
/// <c>&lt;dataRoot&gt;\diagnostics\heartbeat</c>, content
/// <c>"&lt;Environment.TickCount64&gt;|&lt;utc ISO&gt;"</c>.
/// </summary>
/// <remarks>
/// The UI thread writes it every 1000 ms through a temporary file plus
/// <see cref="File.Move(string, string, bool)"/>, so a reader never sees a
/// half-written line. The supervisor compares the embedded
/// <see cref="Environment.TickCount64"/> against its own clock - the same
/// machine-wide monotonic timebase - so a wall-clock jump cannot fake a stall.
/// </remarks>
public static class HeartbeatFile
{
    /// <summary>Separator between the tick and the ISO timestamp.</summary>
    public const char Separator = '|';

    /// <summary>The temporary name used for the atomic replace.</summary>
    public const string TempSuffix = ".tmp";

    /// <summary>Formats one heartbeat line.</summary>
    public static string Format(long tick, DateTimeOffset utc)
        => tick.ToString(CultureInfo.InvariantCulture) + Separator + utc.ToString("o", CultureInfo.InvariantCulture);

    /// <summary>
    /// Writes one heartbeat. Never throws: a heartbeat that kills its writer
    /// would be a new failure source, which is exactly what H-1 forbids.
    /// </summary>
    public static bool TryWrite(string path, long tick, DateTimeOffset utc)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        try
        {
            var directory = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            var temporary = path + TempSuffix;
            File.WriteAllText(temporary, Format(tick, utc), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            File.Move(temporary, path, overwrite: true);
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>Reads the tick from the file; false when missing or malformed.</summary>
    public static bool TryReadTick(string path, out long tick)
    {
        tick = 0;
        try
        {
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
            {
                return false;
            }

            var text = File.ReadAllText(path);
            var separator = text.IndexOf(Separator);
            var number = separator >= 0 ? text[..separator] : text;
            return long.TryParse(number.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out tick);
        }
        catch (Exception)
        {
            return false;
        }
    }
}