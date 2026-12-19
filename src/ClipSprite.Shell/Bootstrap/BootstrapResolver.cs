using System.Text;
using System.Text.Json;
using ClipSprite.Core.Runtime;

namespace ClipSprite.Shell.Bootstrap;

/// <summary>Where the data root came from.</summary>
public enum BootstrapSource
{
    Environment = 0,
    Pointer = 1,
    NeedsFirstRun = 2,
}

/// <summary>The outcome of one bootstrap resolution.</summary>
/// <param name="Source">Which input decided it.</param>
/// <param name="DataRoot">The normalized root when usable, otherwise null.</param>
/// <param name="Reason">
/// Empty on success; otherwise <c>no-pointer</c>, <c>pointer-corrupt</c> or
/// <c>invalid-data-root:&lt;policy reason&gt;</c>.
/// </param>
public readonly record struct BootstrapResult(
    BootstrapSource Source,
    string? DataRoot,
    string Reason);

/// <summary>
/// Decides the data root for one start.
/// </summary>
/// <remarks>
/// Priority is environment variable, then <c>portable.json</c>, then a request
/// for first-run. There is deliberately no fallback chain: a value that is
/// present but invalid ends the search, because quietly using a different
/// location than the one configured is how data ends up in two places.
/// </remarks>
public static class BootstrapResolver
{
    /// <summary>Environment variable a development shell may set.</summary>
    public const string EnvironmentVariable = "CLIPSPRITE_DATA_DIR";

    /// <summary>File beside the executable that records the data root.</summary>
    public const string PointerFileName = "portable.json";

    /// <summary>Reason code when nothing is configured.</summary>
    public const string ReasonNoPointer = "no-pointer";

    /// <summary>Reason code when the pointer file cannot be parsed.</summary>
    public const string ReasonPointerCorrupt = "pointer-corrupt";

    /// <summary>Prefix of the reason when the chosen value breaks <see cref="DataRootPolicy"/>.</summary>
    public const string ReasonInvalidPrefix = "invalid-data-root:";

    /// <summary>Resolves the data root from the environment value and pointer text.</summary>
    public static BootstrapResult Resolve(string? environmentValue, string? pointerJson)
    {
        if (!string.IsNullOrWhiteSpace(environmentValue))
        {
            return Validate(environmentValue, BootstrapSource.Environment);
        }

        if (pointerJson is null)
        {
            return new BootstrapResult(BootstrapSource.NeedsFirstRun, null, ReasonNoPointer);
        }

        if (!PortablePointer.TryParse(pointerJson, out var pointer))
        {
            return new BootstrapResult(BootstrapSource.NeedsFirstRun, null, ReasonPointerCorrupt);
        }

        return Validate(pointer.DataRoot, BootstrapSource.Pointer);
    }

    private static BootstrapResult Validate(string? candidate, BootstrapSource source)
    {
        var validation = DataRootPolicy.Validate(candidate);
        return validation.IsValid
            ? new BootstrapResult(source, validation.NormalizedPath, string.Empty)
            : new BootstrapResult(
                BootstrapSource.NeedsFirstRun,
                null,
                ReasonInvalidPrefix + validation.Reason);
    }
}

/// <summary>The contents of <c>portable.json</c>.</summary>
public sealed record PortablePointer(int SchemaVersion, string DataRoot)
{
    /// <summary>The only schema this build writes or accepts.</summary>
    public const int CurrentSchemaVersion = 1;

    internal static readonly JsonSerializerOptions SerializerOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
    };

    /// <summary>Parses the document; returns false for anything unusable.</summary>
    public static bool TryParse(string json, out PortablePointer pointer)
    {
        pointer = null!;

        if (string.IsNullOrWhiteSpace(json))
        {
            return false;
        }

        try
        {
            using var document = JsonDocument.Parse(json, new JsonDocumentOptions
            {
                CommentHandling = JsonCommentHandling.Skip,
                AllowTrailingCommas = true,
            });

            if (document.RootElement.ValueKind != JsonValueKind.Object)
            {
                return false;
            }

            if (!document.RootElement.TryGetProperty("dataRoot", out var dataRoot) ||
                dataRoot.ValueKind != JsonValueKind.String)
            {
                return false;
            }

            var schema = CurrentSchemaVersion;
            if (document.RootElement.TryGetProperty("schemaVersion", out var schemaElement))
            {
                // A pointer written by a newer schema may mean something else by
                // "dataRoot"; treating it as current would be a guess.
                if (schemaElement.ValueKind != JsonValueKind.Number || !schemaElement.TryGetInt32(out schema))
                {
                    return false;
                }

                if (schema != CurrentSchemaVersion)
                {
                    return false;
                }
            }

            // An empty string is a value, not corruption: it reaches
            // DataRootPolicy.Validate and is reported as empty there.
            pointer = new PortablePointer(schema, dataRoot.GetString() ?? string.Empty);
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }
}

/// <summary>Reads and writes the pointer file. The path is always the caller's.</summary>
public sealed class PortablePointerFile
{
    private static readonly System.Text.UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    /// <summary>Creates a pointer file accessor for <paramref name="path"/>.</summary>
    public PortablePointerFile(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        Path = System.IO.Path.GetFullPath(path);
    }

    /// <summary>Absolute path of <c>portable.json</c>.</summary>
    public string Path { get; }

    /// <summary>Returns the file text, or null when it does not exist.</summary>
    public string? ReadText() => File.Exists(Path) ? File.ReadAllText(Path, Encoding.UTF8) : null;

    /// <summary>Reads and resolves the pointer. Missing file yields <c>no-pointer</c>.</summary>
    public BootstrapResult ResolveFromPointer()
        => BootstrapResolver.Resolve(environmentValue: null, pointerJson: ReadText());

    /// <summary>
    /// Writes the pointer atomically: temp file in the same directory, then one
    /// move. Nothing else in the file is preserved, by design - the pointer
    /// only ever holds the root.
    /// </summary>
    public void Write(string dataRoot)
    {
        var validation = DataRootPolicy.Validate(dataRoot);
        if (!validation.IsValid)
        {
            throw new ArgumentException(
                "data-root-invalid:" + validation.Reason,
                nameof(dataRoot));
        }

        var directory = System.IO.Path.GetDirectoryName(Path);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var json = JsonSerializer.Serialize(
            new PortablePointer(PortablePointer.CurrentSchemaVersion, validation.NormalizedPath),
            PortablePointer.SerializerOptions);

        var temporaryPath = Path + ".tmp";
        using (var stream = new FileStream(temporaryPath, FileMode.Create, FileAccess.Write, FileShare.None))
        using (var writer = new StreamWriter(stream, Utf8NoBom))
        {
            writer.Write(json);
            writer.Write('\n');
            writer.Flush();
            stream.Flush(flushToDisk: true);
        }

        File.Move(temporaryPath, Path, overwrite: true);
    }
}
