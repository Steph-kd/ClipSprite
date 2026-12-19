namespace ClipSprite.Core.History;

/// <summary>One row of clipboard history.</summary>
/// <param name="Id">
/// The database identity. Zero means "not stored yet" and is what callers pass
/// to <c>HistoryStore.Insert</c>; the store returns the real value.
/// </param>
/// <param name="Kind">What was copied.</param>
/// <param name="ContentHash">
/// The fingerprint from <c>ClipboardFingerprint</c>, unique per (kind, hash);
/// that pair is the de-duplication key.
/// </param>
/// <param name="Preview">
/// The display text. For text items this is <c>TextPreview.Truncate</c>'s
/// output, and it is the column the full-text index covers.
/// </param>
/// <param name="ByteSize">Size of the original payload in bytes.</param>
/// <param name="BlobPath">
/// Where the original bytes live on disk, or null when the item has no blob
/// (text is kept inline in <paramref name="Content"/>).
/// </param>
/// <param name="CreatedAt">When the item was captured.</param>
/// <param name="Content">
/// The complete original text for text items; null for kinds whose payload
/// lives in a blob. <paramref name="Preview"/> is only a display truncation of
/// this, so anything that needs the copied text must read this column.
/// </param>
public sealed record ClipItem(
    long Id,
    ClipItemKind Kind,
    string ContentHash,
    string Preview,
    long ByteSize,
    string? BlobPath,
    DateTimeOffset CreatedAt,
    string? Content = null)
{
    /// <summary>A new item that has not been stored yet.</summary>
    public static ClipItem New(
        ClipItemKind kind,
        string contentHash,
        string preview,
        long byteSize,
        string? blobPath,
        DateTimeOffset createdAt,
        string? content = null) =>
        new(0, kind, contentHash, preview, byteSize, blobPath, createdAt, content);
}
