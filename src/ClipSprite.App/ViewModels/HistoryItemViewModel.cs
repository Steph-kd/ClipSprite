using System.Globalization;
using ClipSprite.Core.History;
using ClipSprite.Shell.Popup;

namespace ClipSprite.App.ViewModels;

/// <summary>What a history row shows, in the shape the row template binds to.</summary>
/// <remarks>
/// The preview is computed by <see cref="PreviewFormatter"/>, not by the
/// template: the row's height must not depend on its text, and a XAML
/// <c>TextTrimming</c> cannot bound the number of lines with an ellipsis on a
/// known line the way the task book requires.
/// </remarks>
public sealed class HistoryItemViewModel
{
    /// <summary>Marks the transient "已复制" state on the copy button.</summary>
    private bool _justCopied;
    private bool _isPinnedPreview;

    /// <summary>Creates the row for one stored item.</summary>
    /// <param name="dataRoot">
    /// Used to find the 96 px thumbnail next to the blob. Null means image rows
    /// fall back to the type glyph, which is also what happens when the
    /// thumbnail is missing or unreadable.
    /// </param>
    public HistoryItemViewModel(ClipItem item, int previewLines, int charsPerLine, string? dataRoot = null)
    {
        ArgumentNullException.ThrowIfNull(item);

        Source = item;
        Id = item.Id;
        Kind = item.Kind;
        Time = PreviewFormatter.FormatTime(item.CreatedAt);
        Preview = PreviewFormatter.Format(item.Content ?? item.Preview, previewLines, charsPerLine);
        LineCount = Math.Min(PreviewFormatter.CountLines(Preview), Math.Max(previewLines, 1));
        Glyph = GlyphFor(item.Kind);
        FullText = item.Content ?? item.Preview;
        PreviewLines = previewLines > 0 ? previewLines : 1;
        ThumbnailPath = ResolveThumbnailPath(item, dataRoot);
        Thumbnail = LoadThumbnail(ThumbnailPath);
    }

    /// <summary>The stored item this row was built from.</summary>
    public ClipItem Source { get; }

    /// <summary>Database identity.</summary>
    public long Id { get; }

    /// <summary>Kind of clip.</summary>
    public ClipItemKind Kind { get; }

    /// <summary>Preview text, already bounded.</summary>
    public string Preview { get; }

    /// <summary>Lines actually present in <see cref="Preview"/>.</summary>
    public int LineCount { get; }

    /// <summary>Preview line budget, used to size the row.</summary>
    public int PreviewLines { get; }

    /// <summary>Capture time as HH:mm.</summary>
    public string Time { get; }

    /// <summary>Single-glyph type marker (a real icon set is M1-2B's).</summary>
    public string Glyph { get; }

    /// <summary>The full text to write back to the clipboard.</summary>
    public string FullText { get; }

    /// <summary>Absolute path of the row's thumbnail, or null for non-image rows.</summary>
    public string? ThumbnailPath { get; }

    /// <summary>
    /// The 40×40 picture for an image row, decoded from the 96 px thumbnail.
    /// </summary>
    /// <remarks>
    /// Only the thumbnail is ever decoded here: decoding the original would
    /// stall the UI thread on a 20-megapixel capture for every refresh.
    /// </remarks>
    public System.Windows.Media.ImageSource? Thumbnail { get; }

    /// <summary>True when the row has a picture to show instead of its glyph.</summary>
    public bool HasThumbnail => Thumbnail is not null;

    /// <summary>True while the copy button shows "已复制".</summary>
    public bool JustCopied
    {
        get => _justCopied;
        set
        {
            if (_justCopied == value)
            {
                return;
            }

            _justCopied = value;
            OnJustCopiedChanged?.Invoke(this);
        }
    }

    /// <summary>Raised when <see cref="JustCopied"/> changes.</summary>
    public event Action<HistoryItemViewModel>? OnJustCopiedChanged;

    /// <summary>True while this row is pinned to the bottom preview pane.</summary>
    public bool IsPinnedPreview
    {
        get => _isPinnedPreview;
        set
        {
            if (_isPinnedPreview == value)
            {
                return;
            }

            _isPinnedPreview = value;
            OnPinnedPreviewChanged?.Invoke(this);
        }
    }

    /// <summary>Raised when <see cref="IsPinnedPreview"/> changes.</summary>
    public event Action<HistoryItemViewModel>? OnPinnedPreviewChanged;

    /// <summary>What the copy button shows right now.</summary>
    public string CopyGlyph => _justCopied ? "✓" : "⧉";

    /// <summary>Whether just-copied is true; the row's copy button icon uses it.</summary>
    public string CopyLabel => _justCopied ? "已复制" : string.Empty;

    private static string GlyphFor(ClipItemKind kind) => ItemGlyphs.For(kind);

    private static string? ResolveThumbnailPath(ClipItem item, string? dataRoot)
    {
        if (dataRoot is null || item.Kind != ClipItemKind.Image || string.IsNullOrEmpty(item.BlobPath))
        {
            return null;
        }

        var hash = System.IO.Path.GetFileNameWithoutExtension(item.BlobPath);
        if (string.IsNullOrEmpty(hash))
        {
            return null;
        }

        return System.IO.Path.Combine(dataRoot, "blobs", "thumbs", hash + ".png");
    }

    private static System.Windows.Media.ImageSource? LoadThumbnail(string? path)
    {
        if (path is null)
        {
            return null;
        }

        try
        {
            if (!System.IO.File.Exists(path))
            {
                return null;
            }

            var image = new System.Windows.Media.Imaging.BitmapImage();
            image.BeginInit();
            // OnLoad decodes now, while the small file is being read, so the
            // UI thread never decodes during a render pass.
            image.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;
            image.CreateOptions = System.Windows.Media.Imaging.BitmapCreateOptions.IgnoreImageCache;
            image.DecodePixelWidth = 96;
            image.UriSource = new Uri(path, UriKind.Absolute);
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch (Exception)
        {
            // Unreadable or unsupported thumbnail: the row shows its glyph.
            return null;
        }
    }

    /// <summary>Row height in device-independent pixels, from the shared metrics.</summary>
    public double RowHeight => HistoryPopupMetrics.RowHeightFor(PreviewLines);

    /// <summary>
    /// Ceiling for the preview block, so wrapping can never push a row past its
    /// fixed height (which would clip the next row and make the popup's height
    /// lie about its content).
    /// </summary>
    public double PreviewMaxHeight => PreviewLines * LineHeightPixels;

    /// <summary>
    /// Whether the preview wraps. One line never wraps: it is trimmed with an
    /// ellipsis at the column edge, which is the only way WPF can put the
    /// ellipsis on a line that is also vertically bounded.
    /// </summary>
    public System.Windows.TextWrapping PreviewWrap
        => PreviewLines > 1 ? System.Windows.TextWrapping.Wrap : System.Windows.TextWrapping.NoWrap;

    /// <summary>Line height used by the row template; kept in one place.</summary>
    public const double LineHeightPixels = 18;
}
