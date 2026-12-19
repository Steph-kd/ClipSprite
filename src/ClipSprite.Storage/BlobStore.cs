using System.Globalization;
using System.IO;

namespace ClipSprite.Storage;

/// <summary>
/// The content-addressed blob directory under the data root (task book §5.9).
/// </summary>
/// <remarks>
/// Paths handed to and stored by the history are always <b>relative</b> to the
/// data root, with backslash separators. Storing an absolute path would break
/// the "change data directory" feature: the rows would keep pointing at the old
/// location after the move.
///
/// Files are content-addressed, so writing the same bytes twice is a no-op
/// rather than an overwrite. A blob is never rewritten in place; a new copy is
/// written to a temporary name and renamed, so a crash cannot leave a
/// half-written PNG where a row already points.
/// </remarks>
public sealed class BlobStore
{
    /// <summary>Folder, relative to the blob root, that holds PNG payloads.</summary>
    public const string BlobsFolder = "blobs";

    /// <summary>Folder, relative to the blob root, that holds thumbnails.</summary>
    public const string ThumbsFolder = "thumbs";

    private const int FanOutLength = 2;

    private readonly string _root;

    /// <summary>Creates a store over <paramref name="blobsDirectory"/> (the data root's <c>blobs</c> folder).</summary>
    public BlobStore(string blobsDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(blobsDirectory);
        _root = Path.GetFullPath(blobsDirectory);
    }

    /// <summary>Absolute path of the blob root.</summary>
    public string Root => _root;

    /// <summary>
    /// Writes <paramref name="bytes"/> under its hash and returns the relative
    /// path stored in the history row (for example <c>blobs\ab\&lt;hash&gt;.png</c>).
    /// </summary>
    public string Write(ReadOnlySpan<byte> bytes, string contentHash, string extension)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(contentHash);
        ArgumentException.ThrowIfNullOrWhiteSpace(extension);

        var normalisedExtension = extension.StartsWith('.') ? extension[1..] : extension;
        var fileName = contentHash + "." + normalisedExtension;
        var folder = contentHash.Length >= FanOutLength ? contentHash[..FanOutLength] : "00";
        var absolute = Path.Combine(_root, folder, fileName);
        var relative = Path.Combine(BlobsFolder, folder, fileName);

        if (File.Exists(absolute))
        {
            // Content-addressed: identical bytes are already there.
            return relative;
        }

        Directory.CreateDirectory(Path.GetDirectoryName(absolute)!);

        // Write beside the target and move into place, so a reader never sees a
        // partial file and a crash leaves only an obvious .tmp behind.
        var temporary = absolute + "." + Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture) + ".tmp";
        try
        {
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                stream.Write(bytes);
            }

            try
            {
                File.Move(temporary, absolute, overwrite: false);
            }
            catch (IOException)
            {
                // Another writer produced the same hash first; the bytes are
                // identical, so this is success, not a failure.
                File.Delete(temporary);
            }
        }
        catch
        {
            TryDelete(temporary);
            throw;
        }

        return relative;
    }

    /// <summary>
    /// Writes a thumbnail next to the blobs, at
    /// <c>blobs\thumbs\&lt;contentHash&gt;.png</c>, and returns its relative path.
    /// </summary>
    /// <remarks>
    /// Thumbnails are derived data: no row points at one, so they are not part
    /// of the referenced set. They are regenerated on demand and removed by
    /// <see cref="DeleteOrphans"/> once their original is gone.
    /// </remarks>
    public string WriteThumbnail(ReadOnlySpan<byte> bytes, string contentHash)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(contentHash);

        var relative = Path.Combine(BlobsFolder, ThumbsFolder, contentHash + ".png");
        var absolute = Path.Combine(_root, ThumbsFolder, contentHash + ".png");
        Directory.CreateDirectory(Path.Combine(_root, ThumbsFolder));

        if (!File.Exists(absolute))
        {
            File.WriteAllBytes(absolute, bytes.ToArray());
        }

        return relative;
    }

    /// <summary>Absolute path of a stored blob, given the relative path from a row.</summary>
    public string AbsolutePath(string dataRoot, string relativePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(dataRoot);
        ArgumentException.ThrowIfNullOrWhiteSpace(relativePath);
        return Path.GetFullPath(Path.Combine(dataRoot, relativePath));
    }

    /// <summary>True when the blob a row points at is still on disk.</summary>
    public bool Exists(string dataRoot, string relativePath)
    {
        try
        {
            return File.Exists(AbsolutePath(dataRoot, relativePath));
        }
        catch (ArgumentException)
        {
            return false;
        }
        catch (NotSupportedException)
        {
            return false;
        }
    }

    /// <summary>Deletes one blob; a missing file is not an error.</summary>
    public void Delete(string dataRoot, string relativePath)
    {
        if (string.IsNullOrWhiteSpace(relativePath))
        {
            return;
        }

        TryDelete(AbsolutePath(dataRoot, relativePath));
    }

    /// <summary>
    /// Deletes every file under <c>blobs</c> (thumbnails included) that no row
    /// references, and returns how many were removed.
    /// </summary>
    /// <param name="referenced">
    /// The relative paths still referenced, normally from
    /// <c>HistoryStore.GetReferencedBlobPaths</c>. The caller fetches it once;
    /// this method never queries the database per file.
    /// </param>
    public int DeleteOrphans(string dataRoot, IReadOnlySet<string> referenced)
    {
        ArgumentNullException.ThrowIfNull(referenced);

        if (!Directory.Exists(_root))
        {
            return 0;
        }

        var deleted = 0;
        var referencedNames = new HashSet<string>(
            referenced.Select(Path.GetFileNameWithoutExtension).OfType<string>(),
            StringComparer.OrdinalIgnoreCase);
        var thumbsPrefix = BlobsFolder + "\\" + ThumbsFolder + "\\";

        foreach (var file in Directory.EnumerateFiles(_root, "*", SearchOption.AllDirectories))
        {
            var relative = Path.GetRelativePath(dataRoot, file);
            if (relative.StartsWith(thumbsPrefix, StringComparison.OrdinalIgnoreCase))
            {
                // A thumbnail is derived from one image and is referenced by no
                // row, so it lives or dies with that image's hash.
                if (!referencedNames.Contains(Path.GetFileNameWithoutExtension(file)))
                {
                    TryDelete(file);
                    deleted++;
                }

                continue;
            }

            if (referenced.Contains(relative))
            {
                continue;
            }

            TryDelete(file);
            deleted++;
        }

        return deleted;
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (IOException)
        {
            // Best effort: an orphan left behind is harmless, a throw is not.
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}
