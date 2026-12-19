using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace ClipSprite.Core.Clipboard;

/// <summary>
/// The stored form of a copied file list: a JSON array of absolute paths, and
/// the preview a history row shows for it.
/// </summary>
/// <remarks>
/// <para>
/// The list is bounded at <see cref="MaxEntries"/>. A user who selects 5 000
/// files in Explorer would otherwise write a megabyte of paths into the history
/// database for one Ctrl+C, and the popup could never show more than a couple of
/// them anyway. The first 200 in copy order are kept - Explorer's order is the
/// selection order, which is the order the user saw.
/// </para>
/// <para>
/// Nothing here throws on bad input: a value that cannot be parsed is an empty
/// list, because one corrupt row must not stop the history from opening.
/// </para>
/// </remarks>
public static class FileListPayload
{
    /// <summary>Most paths one item stores.</summary>
    public const int MaxEntries = 200;

    /// <summary>Longest preview <see cref="BuildPreview"/> returns, ellipsis included.</summary>
    public const int MaxPreviewScalars = 120;

    /// <summary>How many file names the preview names before "等".</summary>
    public const int PreviewNameCount = 2;

    /// <summary>The ellipsis appended exactly once when a preview is cut.</summary>
    public const string Ellipsis = "…";

    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        // Paths are not HTML: escaping every CJK file name to \uXXXX would make
        // the stored content unreadable for anyone debugging the database.
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    /// <summary>Serializes the first <see cref="MaxEntries"/> paths as a JSON array.</summary>
    public static string Serialize(IReadOnlyList<string> paths)
    {
        if (paths is null || paths.Count == 0)
        {
            return "[]";
        }

        var take = Math.Min(paths.Count, MaxEntries);
        var bounded = new List<string>(take);
        for (var index = 0; index < take; index++)
        {
            bounded.Add(paths[index] ?? string.Empty);
        }

        return JsonSerializer.Serialize(bounded, SerializerOptions);
    }

    /// <summary>
    /// Parses a stored payload. A null, empty, non-array or broken JSON value
    /// yields an empty list rather than an exception.
    /// </summary>
    public static IReadOnlyList<string> TryParse(string? payload)
    {
        if (string.IsNullOrWhiteSpace(payload))
        {
            return [];
        }

        try
        {
            using var document = JsonDocument.Parse(payload);
            if (document.RootElement.ValueKind != JsonValueKind.Array)
            {
                return [];
            }

            var paths = new List<string>();
            foreach (var element in document.RootElement.EnumerateArray())
            {
                if (element.ValueKind == JsonValueKind.String)
                {
                    var value = element.GetString();
                    if (!string.IsNullOrWhiteSpace(value))
                    {
                        paths.Add(value);
                    }
                }

                if (paths.Count == MaxEntries)
                {
                    break;
                }
            }

            return paths;
        }
        catch (JsonException)
        {
            return [];
        }
    }

    /// <summary>
    /// The preview for a file list: <c>3 个文件 · a.txt,b.txt 等</c>.
    /// </summary>
    public static string BuildPreview(IReadOnlyList<string> paths)
    {
        if (paths is null || paths.Count == 0)
        {
            return string.Empty;
        }

        var builder = new StringBuilder();
        builder.Append(paths.Count.ToString(System.Globalization.CultureInfo.InvariantCulture));
        builder.Append(" 个文件 · ");

        var named = Math.Min(paths.Count, PreviewNameCount);
        for (var index = 0; index < named; index++)
        {
            if (index > 0)
            {
                builder.Append(',');
            }

            builder.Append(LastSegment(paths[index]));
        }

        if (paths.Count > PreviewNameCount)
        {
            builder.Append(" 等");
        }

        return Truncate(builder.ToString());
    }

    /// <summary>
    /// The paths that exist right now. Used before writing a file list back to
    /// the clipboard: a path that has since been deleted must not be pasted.
    /// </summary>
    public static IReadOnlyList<string> ExistingOnly(IReadOnlyList<string> paths)
    {
        if (paths is null || paths.Count == 0)
        {
            return [];
        }

        var existing = new List<string>(paths.Count);
        foreach (var path in paths)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                continue;
            }

            try
            {
                if (File.Exists(path) || Directory.Exists(path))
                {
                    existing.Add(path);
                }
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            {
                // An unreadable path is treated as gone: it cannot be pasted.
            }
        }

        return existing;
    }

    /// <summary>Last path segment, whether or not the path survived on disk.</summary>
    private static string LastSegment(string? path)
    {
        if (string.IsNullOrEmpty(path))
        {
            return string.Empty;
        }

        var trimmed = path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var name = Path.GetFileName(trimmed);
        if (!string.IsNullOrEmpty(name))
        {
            return name;
        }

        var lastSeparator = trimmed.LastIndexOfAny([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar]);
        return lastSeparator >= 0 ? trimmed[(lastSeparator + 1)..] : trimmed;
    }

    private static string Truncate(string value)
    {
        var scalars = LinkDetector.ScalarCount(value);
        if (scalars <= MaxPreviewScalars)
        {
            return value;
        }

        var builder = new StringBuilder(value.Length);
        var kept = 0;
        var limit = MaxPreviewScalars - 1;
        foreach (var rune in value.EnumerateRunes())
        {
            if (kept == limit)
            {
                break;
            }

            builder.Append(rune.ToString());
            kept++;
        }

        builder.Append(Ellipsis);
        return builder.ToString();
    }
}
