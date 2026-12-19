using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ClipSprite.Sprites;

/// <summary>One row of <c>manifest.json</c>: a custom sprite that lives on disk.</summary>
/// <param name="Id">Stable identity, <c>custom-&lt;sha256 prefix&gt;</c>.</param>
/// <param name="FileName">Name of the blob inside the custom directory.</param>
/// <param name="SourceName">The file name the user imported, for display only.</param>
/// <param name="ImportedAtUtc">When the blob was first written.</param>
/// <param name="Sha256">Lower-case hex SHA-256 of the stored bytes.</param>
/// <param name="Width">Width of the first frame, in pixels.</param>
/// <param name="Height">Height of the first frame, in pixels.</param>
/// <param name="FrameCount">Frames in the animation; 1 for a still image.</param>
public sealed record CustomSpriteManifestEntry(
    string Id,
    string FileName,
    string SourceName,
    DateTimeOffset ImportedAtUtc,
    string Sha256,
    int Width,
    int Height,
    int FrameCount);

/// <summary>The whole <c>manifest.json</c> document.</summary>
/// <param name="SchemaVersion">Format version of the document.</param>
/// <param name="Entries">The sprites, oldest first.</param>
public sealed record CustomSpriteManifest(int SchemaVersion, IReadOnlyList<CustomSpriteManifestEntry> Entries);

/// <summary>The outcome of asking to delete one custom sprite.</summary>
/// <param name="Deleted">True once the manifest no longer lists the sprite.</param>
/// <param name="Reason">
/// A stable token when something went wrong or was refused:
/// <c>builtin-not-deletable</c>, <c>not-found</c>, <c>manifest-write-failed:…</c>
/// or <c>blob-delete-failed:…</c>. The last one does not undo the deletion.
/// </param>
/// <param name="WasSelected">True when <c>id</c> was the caller's current sprite.</param>
public readonly record struct SpriteDeleteResult(bool Deleted, string? Reason, bool WasSelected);

/// <summary>
/// Copies a user's image into the data root and records it in a manifest.
/// </summary>
/// <remarks>
/// <para>
/// The stored file is named after the <b>content</b>, not the source: the first
/// 32 hex characters of the SHA-256, plus the source's extension. Importing the
/// same picture twice — under any name, from any folder — therefore resolves to
/// the same blob and writes nothing the second time. That is the de-duplication
/// the task book asks for, and it also means the manifest never points at a file
/// whose bytes have changed underneath it.
/// </para>
/// <para>
/// Nothing is created until the input has passed every check, so a rejected
/// import leaves the data root exactly as it found it — including on a machine
/// where the data root does not exist yet.
/// </para>
/// </remarks>
public sealed class CustomSpriteStore
{
    /// <summary>Format version this build writes.</summary>
    public const int CurrentSchemaVersion = 1;

    /// <summary>How many hex characters of the SHA-256 name a blob.</summary>
    public const int IdHashLength = 32;

    /// <summary>Largest accepted width or height, in pixels.</summary>
    public const int MaxSidePx = SpriteDecoder.DefaultMaxSidePx;

    /// <summary>Largest accepted source file, in bytes.</summary>
    public const long MaxFileBytes = SpriteDecoder.DefaultMaxBytes;

    private const string SpritesDirectoryName = "sprites";
    private const string CustomDirectoryName = "custom";
    private const string ManifestFileName = "manifest.json";
    private const string IdPrefix = "custom-";

    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
    };

    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    private readonly TimeProvider _timeProvider;

    /// <summary>Creates a store whose clock is <paramref name="timeProvider"/>.</summary>
    public CustomSpriteStore(TimeProvider? timeProvider = null) =>
        _timeProvider = timeProvider ?? TimeProvider.System;

    /// <summary>Receives one line per warning; null discards them.</summary>
    public Action<string>? Log { get; set; }

    /// <summary>The directory custom blobs live in, below <paramref name="dataRoot"/>.</summary>
    public static string CustomDirectory(string dataRoot)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(dataRoot);
        return Path.Combine(Path.GetFullPath(dataRoot), SpritesDirectoryName, CustomDirectoryName);
    }

    /// <summary>Absolute path of the manifest for <paramref name="dataRoot"/>.</summary>
    public static string ManifestPath(string dataRoot) =>
        Path.Combine(CustomDirectory(dataRoot), ManifestFileName);

    /// <summary>
    /// Reads the manifest. A missing file is an empty manifest; an unreadable one
    /// is moved aside as <c>manifest.corrupt-&lt;stamp&gt;.json</c> so the user's
    /// record survives and importing can continue.
    /// </summary>
    public static CustomSpriteManifest ReadManifest(string dataRoot)
    {
        var path = ManifestPath(dataRoot);

        if (!File.Exists(path))
        {
            return new CustomSpriteManifest(CurrentSchemaVersion, []);
        }

        try
        {
            var manifest = JsonSerializer.Deserialize<CustomSpriteManifest>(
                File.ReadAllText(path, Encoding.UTF8),
                SerializerOptions);

            if (manifest?.Entries is null)
            {
                throw new JsonException("manifest has no entries array");
            }

            return manifest;
        }
        catch (Exception error) when (error is JsonException or IOException or UnauthorizedAccessException)
        {
            // The file is preserved rather than overwritten: whatever it held is
            // still the user's, and a fresh manifest is a smaller loss than a
            // destructive repair.
            TryMoveAside(path);
            return new CustomSpriteManifest(CurrentSchemaVersion, []);
        }
    }

    /// <summary>
    /// Validates and copies <paramref name="sourceFilePath"/> into
    /// <paramref name="dataRoot"/>.
    /// </summary>
    public ImportResult Import(string sourceFilePath, string dataRoot)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(dataRoot);

        if (string.IsNullOrWhiteSpace(sourceFilePath))
        {
            return ImportResult.Rejected("source-missing");
        }

        var source = Path.GetFullPath(sourceFilePath);
        if (!File.Exists(source))
        {
            return ImportResult.Rejected("source-missing");
        }

        long length;
        try
        {
            length = new FileInfo(source).Length;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return ImportResult.Rejected("source-unreadable:" + error.GetType().Name);
        }

        if (length == 0)
        {
            return ImportResult.Rejected("source-empty");
        }

        if (length > MaxFileBytes)
        {
            return ImportResult.Rejected(
                FormattableString.Invariant($"file-too-large:{length}"));
        }

        byte[] bytes;
        try
        {
            bytes = File.ReadAllBytes(source);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return ImportResult.Rejected("source-unreadable:" + error.GetType().Name);
        }

        DecodedSprite decoded;
        try
        {
            decoded = SpriteDecoder.Decode(bytes, MaxSidePx, MaxFileBytes);
        }
        catch (SpriteDecodeException error)
        {
            return ImportResult.Rejected("decode-failed:" + error.Message);
        }

        if (decoded.Width <= 0 || decoded.Height <= 0)
        {
            return ImportResult.Rejected("decode-empty");
        }

        if (decoded.Width > MaxSidePx || decoded.Height > MaxSidePx)
        {
            return ImportResult.Rejected(
                FormattableString.Invariant($"side-too-large:{decoded.Width}x{decoded.Height}"));
        }

        var sha256 = Convert.ToHexStringLower(SHA256.HashData(bytes));
        var id = IdPrefix + sha256[..IdHashLength];
        var fileName = id[IdPrefix.Length..] + NormalizeExtension(Path.GetExtension(source));
        var directory = CustomDirectory(dataRoot);
        var target = Path.Combine(directory, fileName);

        var existing = ReadManifest(dataRoot);
        var known = existing.Entries.FirstOrDefault(
            entry => string.Equals(entry.Id, id, StringComparison.Ordinal));

        var reused = File.Exists(target);

        if (!reused)
        {
            // Created only now: every rejection above returned before this point.
            Directory.CreateDirectory(directory);
            File.WriteAllBytes(target, bytes);
        }

        if (known is null)
        {
            var entry = new CustomSpriteManifestEntry(
                id,
                fileName,
                Path.GetFileName(source),
                _timeProvider.GetUtcNow(),
                sha256,
                decoded.Width,
                decoded.Height,
                decoded.Frames.Count);

            WriteManifest(dataRoot, existing with { Entries = [.. existing.Entries, entry] });
        }

        var sprite = new SpriteDefinition(
            id,
            SpriteSourceKind.CustomImage,
            Path.GetFileName(source),
            target);

        // J-5: an import with no transparent pixel at all still succeeds - the
        // picture is usable - but the user gets told once that the checkerboard
        // would show through as a printed pattern.
        var warning = SpriteAlphaInspector.HasAnyTransparency(bytes) ? null : "no-alpha";

        return ImportResult.Accepted(sprite, reused, warning);
    }

    /// <summary>Lists the stored custom sprites, oldest first.</summary>
    public static IReadOnlyList<SpriteDefinition> ListCustom(string dataRoot)
    {
        if (string.IsNullOrWhiteSpace(dataRoot))
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(dataRoot);
        }

        var directory = CustomDirectory(dataRoot);
        var manifest = ReadManifest(dataRoot);
        var sprites = new List<SpriteDefinition>();

        foreach (var entry in manifest.Entries)
        {
            // The manifest row survives on its own if the blob does not; a
            // missing blob would render as nothing, so it is not offered.
            if (!File.Exists(Path.Combine(directory, entry.FileName)))
            {
                continue;
            }

            sprites.Add(new SpriteDefinition(
                entry.Id,
                SpriteSourceKind.CustomImage,
                entry.SourceName,
                Path.Combine(directory, entry.FileName)));
        }

        return sprites;
    }

    /// <summary>
    /// Deletes one custom sprite: its manifest row first, then its blob.
    /// </summary>
    /// <param name="dataRoot">The data root the sprite was imported into.</param>
    /// <param name="id">The sprite id; built-ins are refused by prefix.</param>
    /// <param name="selectedId">
    /// The id the caller currently has selected, so the result can say whether
    /// this deletion took the active sprite away. Null means "no selection".
    /// </param>
    /// <remarks>
    /// The manifest is rewritten atomically before the blob is touched. A blob
    /// that cannot be deleted leaves an orphan file, not a half-deleted sprite:
    /// the list no longer offers it and a later orphan sweep can remove the
    /// bytes. That is why <see cref="SpriteDeleteResult.Deleted"/> stays true
    /// and the failure is reported in <see cref="SpriteDeleteResult.Reason"/>.
    /// </remarks>
    public static SpriteDeleteResult Delete(string dataRoot, string id, string? selectedId = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(dataRoot);

        var wasSelected = !string.IsNullOrWhiteSpace(selectedId)
            && string.Equals(id, selectedId, StringComparison.OrdinalIgnoreCase);

        if (string.IsNullOrWhiteSpace(id))
        {
            return new SpriteDeleteResult(false, "not-found", wasSelected);
        }

        if (!id.StartsWith(IdPrefix, StringComparison.OrdinalIgnoreCase))
        {
            return new SpriteDeleteResult(false, "builtin-not-deletable", wasSelected);
        }

        var manifest = ReadManifest(dataRoot);
        var entry = manifest.Entries.FirstOrDefault(
            candidate => string.Equals(candidate.Id, id, StringComparison.OrdinalIgnoreCase));

        if (entry is null)
        {
            return new SpriteDeleteResult(false, "not-found", wasSelected);
        }

        var remaining = manifest.Entries
            .Where(candidate => !string.Equals(candidate.Id, id, StringComparison.OrdinalIgnoreCase))
            .ToArray();

        try
        {
            WriteManifest(dataRoot, manifest with { Entries = remaining });
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return new SpriteDeleteResult(
                false,
                "manifest-write-failed:" + error.GetType().Name,
                wasSelected);
        }

        string? blobReason = null;
        try
        {
            var blob = Path.Combine(CustomDirectory(dataRoot), entry.FileName);
            if (File.Exists(blob))
            {
                File.Delete(blob);
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            blobReason = "blob-delete-failed:" + error.GetType().Name;
        }

        return new SpriteDeleteResult(true, blobReason, wasSelected);
    }

    private static string NormalizeExtension(string extension)
    {
        if (string.IsNullOrEmpty(extension))
        {
            return ".bin";
        }

        var trimmed = extension.TrimStart('.').ToLowerInvariant();
        if (trimmed.Length is 0 or > 8)
        {
            return ".bin";
        }

        foreach (var character in trimmed)
        {
            if (!char.IsAsciiLetterOrDigit(character))
            {
                return ".bin";
            }
        }

        return "." + trimmed;
    }

    private static void WriteManifest(string dataRoot, CustomSpriteManifest manifest)
    {
        var path = ManifestPath(dataRoot);
        Directory.CreateDirectory(CustomDirectory(dataRoot));

        var temporaryPath = path + ".tmp";
        var json = JsonSerializer.Serialize(manifest, SerializerOptions);

        using (var stream = new FileStream(temporaryPath, FileMode.Create, FileAccess.Write, FileShare.None))
        using (var writer = new StreamWriter(stream, Utf8NoBom))
        {
            writer.Write(json);
            writer.Write('\n');
            writer.Flush();
            stream.Flush(flushToDisk: true);
        }

        File.Move(temporaryPath, path, overwrite: true);
    }

    private static void TryMoveAside(string path)
    {
        var directory = Path.GetDirectoryName(path);
        if (string.IsNullOrEmpty(directory))
        {
            return;
        }

        var stamp = DateTimeOffset.UtcNow.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);

        for (var attempt = 0; attempt < 100; attempt++)
        {
            var suffix = attempt == 0 ? string.Empty : "-" + attempt.ToString(CultureInfo.InvariantCulture);
            var candidate = Path.Combine(directory, $"manifest.corrupt-{stamp}{suffix}.json");

            try
            {
                File.Move(path, candidate, overwrite: false);
                return;
            }
            catch (IOException)
            {
                if (!File.Exists(path))
                {
                    return;
                }
            }
            catch (UnauthorizedAccessException)
            {
                return;
            }
        }
    }
}
