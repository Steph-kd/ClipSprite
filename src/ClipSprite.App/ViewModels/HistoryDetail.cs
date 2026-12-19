using System.Buffers.Binary;
using System.Globalization;
using System.IO;
using ClipSprite.Core.Clipboard;
using ClipSprite.Core.History;

namespace ClipSprite.App.ViewModels;

/// <summary>Which detail template the 160 px pane should show.</summary>
public enum HistoryDetailKind
{
    /// <summary>Nothing selected.</summary>
    Empty = 0,

    /// <summary>Full text, scrollable and capped.</summary>
    Text = 1,

    /// <summary>A URL with an "open" action.</summary>
    Link = 2,

    /// <summary>An image preview plus its dimensions, format and size.</summary>
    Image = 3,

    /// <summary>A list of copied file paths.</summary>
    Files = 4,

    /// <summary>A kind this build can store but not render.</summary>
    Unknown = 5,
}

/// <summary>
/// The content of the history popup's fixed-height detail pane.
/// </summary>
/// <param name="Kind">Which template to show.</param>
/// <param name="Text">Text body, URL, or the "missing/unpreviewable" message.</param>
/// <param name="Url">The URL for <see cref="HistoryDetailKind.Link"/>.</param>
/// <param name="ImagePath">Absolute path of the original blob, when it exists.</param>
/// <param name="ImageMeta">One line such as <c>1203×810 · PNG · 98 KB</c>.</param>
/// <param name="Files">At most <see cref="HistoryDetailBuilder.MaxFileLines"/> paths.</param>
/// <param name="HiddenFileCount">How many paths did not fit.</param>
/// <param name="IsTruncated">True when the text was cut at the 20,000-character cap.</param>
/// <param name="IsImageMissing">True when the row names a blob that is no longer on disk.</param>
public sealed record HistoryDetail(
    HistoryDetailKind Kind,
    string Text,
    string? Url = null,
    string? ImagePath = null,
    string? ImageMeta = null,
    IReadOnlyList<string>? Files = null,
    int HiddenFileCount = 0,
    bool IsTruncated = false,
    bool IsImageMissing = false)
{
    /// <summary>The empty pane shown before a row is selected.</summary>
    public static HistoryDetail Empty { get; } =
        new(HistoryDetailKind.Empty, "选中一条查看完整内容");
}

/// <summary>
/// Builds the detail pane from a stored item. Pure: no window, no clipboard,
/// no external process - the "open" button lives in the view.
/// </summary>
public static class HistoryDetailBuilder
{
    /// <summary>Longest text body rendered in the detail pane.</summary>
    public const int TextLimit = 20_000;

    /// <summary>File paths shown before "还有 N 个文件".</summary>
    public const int MaxFileLines = 8;

    /// <summary>Builds the detail for <paramref name="item"/>.</summary>
    public static HistoryDetail Build(ClipItem? item, string? dataRoot)
    {
        if (item is null)
        {
            return HistoryDetail.Empty;
        }

        return item.Kind switch
        {
            ClipItemKind.Text => Text(item.Content ?? item.Preview),
            ClipItemKind.Link => Link(item.Content ?? item.Preview),
            ClipItemKind.Image => Image(item, dataRoot),
            ClipItemKind.FileList => Files(item.Content),
            _ => new HistoryDetail(HistoryDetailKind.Unknown, "无法预览此类型"),
        };
    }

    private static HistoryDetail Text(string? content)
    {
        var text = content ?? string.Empty;
        var truncated = text.Length > TextLimit;
        return new HistoryDetail(
            HistoryDetailKind.Text,
            truncated ? text[..TextLimit] : text,
            IsTruncated: truncated);
    }

    private static HistoryDetail Link(string? content)
    {
        var url = (content ?? string.Empty).Trim();
        return new HistoryDetail(HistoryDetailKind.Link, url, Url: url);
    }

    private static HistoryDetail Image(ClipItem item, string? dataRoot)
    {
        var path = ResolveBlobPath(item.BlobPath, dataRoot);
        if (path is null || !File.Exists(path))
        {
            return new HistoryDetail(
                HistoryDetailKind.Image,
                "文件已丢失",
                ImageMeta: "文件已丢失",
                IsImageMissing: true);
        }

        var meta = DescribeImage(path, item.ByteSize);
        return new HistoryDetail(
            HistoryDetailKind.Image,
            string.Empty,
            ImagePath: path,
            ImageMeta: meta);
    }

    private static HistoryDetail Files(string? content)
    {
        var paths = FileListPayload.TryParse(content);
        if (paths.Count == 0)
        {
            return new HistoryDetail(HistoryDetailKind.Unknown, "无法预览此类型");
        }

        var visible = paths.Take(MaxFileLines).ToArray();
        return new HistoryDetail(
            HistoryDetailKind.Files,
            string.Join(Environment.NewLine, visible),
            Files: visible,
            HiddenFileCount: Math.Max(0, paths.Count - visible.Length));
    }

    private static string? ResolveBlobPath(string? blobPath, string? dataRoot)
    {
        if (string.IsNullOrWhiteSpace(blobPath))
        {
            return null;
        }

        if (Path.IsPathRooted(blobPath))
        {
            return blobPath;
        }

        return string.IsNullOrWhiteSpace(dataRoot) ? null : Path.Combine(dataRoot, blobPath);
    }

    private static string DescribeImage(string path, long byteSize)
    {
        var format = FormatFor(path);
        var dimensions = ImageHeader.TryRead(path, out var width, out var height)
            ? width.ToString(CultureInfo.InvariantCulture) + "×" + height.ToString(CultureInfo.InvariantCulture)
            : "尺寸未知";
        return dimensions + " · " + format + " · " + SizeText(byteSize);
    }

    private static string FormatFor(string path) => Path.GetExtension(path).ToLowerInvariant() switch
    {
        ".png" => "PNG",
        ".jpg" or ".jpeg" => "JPEG",
        ".gif" => "GIF",
        ".webp" => "WebP",
        ".bmp" => "BMP",
        _ => "图片",
    };

    private static string SizeText(long bytes)
    {
        if (bytes < 1024)
        {
            return bytes.ToString(CultureInfo.InvariantCulture) + " B";
        }

        if (bytes < 1024 * 1024)
        {
            return (bytes / 1024.0).ToString("0.#", CultureInfo.InvariantCulture) + " KB";
        }

        return (bytes / (1024.0 * 1024.0)).ToString("0.#", CultureInfo.InvariantCulture) + " MB";
    }

    /// <summary>Reads image dimensions from the file header, without decoding pixels.</summary>
    private static class ImageHeader
    {
        public static bool TryRead(string path, out int width, out int height)
        {
            width = 0;
            height = 0;

            try
            {
                using var stream = File.OpenRead(path);
                Span<byte> header = stackalloc byte[30];
                var read = stream.Read(header);
                if (read < 10)
                {
                    return false;
                }

                if (read >= 24
                    && header[0] == 0x89 && header[1] == 0x50 && header[2] == 0x4E && header[3] == 0x47)
                {
                    width = BinaryPrimitives.ReadInt32BigEndian(header[16..20]);
                    height = BinaryPrimitives.ReadInt32BigEndian(header[20..24]);
                    return width > 0 && height > 0;
                }

                if (header[0] == 'G' && header[1] == 'I' && header[2] == 'F')
                {
                    width = BinaryPrimitives.ReadUInt16LittleEndian(header[6..8]);
                    height = BinaryPrimitives.ReadUInt16LittleEndian(header[8..10]);
                    return width > 0 && height > 0;
                }

                if (header[0] == 0xFF && header[1] == 0xD8)
                {
                    return TryReadJpeg(stream, out width, out height);
                }
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                return false;
            }

            return false;
        }

        private static bool TryReadJpeg(Stream stream, out int width, out int height)
        {
            width = 0;
            height = 0;
            var buffer = new byte[2];

            while (stream.Read(buffer) == 2)
            {
                if (buffer[0] != 0xFF)
                {
                    continue;
                }

                var marker = buffer[1];
                if (marker is 0xD8 or 0xD9)
                {
                    continue;
                }

                if (stream.Read(buffer) != 2)
                {
                    return false;
                }

                var length = (buffer[0] << 8) | buffer[1];
                if (length < 2)
                {
                    return false;
                }

                // SOF0..SOF15, excluding DHT (C4), JPG (C8) and DAC (CC).
                if (marker is >= 0xC0 and <= 0xCF and not 0xC4 and not 0xC8 and not 0xCC)
                {
                    var segment = new byte[5];
                    if (stream.Read(segment) != 5)
                    {
                        return false;
                    }

                    height = (segment[1] << 8) | segment[2];
                    width = (segment[3] << 8) | segment[4];
                    return width > 0 && height > 0;
                }

                stream.Seek(length - 2, SeekOrigin.Current);
            }

            return false;
        }
    }
}
