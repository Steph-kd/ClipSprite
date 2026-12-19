namespace ClipSprite.Core.Runtime;

/// <summary>Every path ClipSprite reads or writes at run time.</summary>
/// <remarks>
/// Built only by <see cref="RuntimePaths"/>; the layout mirrors ADR-0008 §2.2.3.
/// <see cref="ConfigPath"/> and <see cref="DatabasePath"/> are named but not
/// created: their bytes belong to M1-1, not to M1-0.
/// </remarks>
public sealed record RuntimeLayout(
    string DataRoot,
    string ConfigPath,
    string DatabasePath,
    string BlobsDirectory,
    string CustomSpritesDirectory,
    string LogsDirectory,
    string TempDirectory);

/// <summary>
/// The only place that turns a configured data root into concrete paths.
/// </summary>
/// <remarks>
/// ADR-0008 §2.2.5: other modules must not build <c>%APPDATA%</c>, <c>Temp</c>
/// or current-directory paths themselves. Every entry point validates first, so
/// an invalid root throws before anything is created.
/// </remarks>
public static class RuntimePaths
{
    /// <summary>Environment variable a development shell may set instead of a config file.</summary>
    public const string DataDirectoryEnvironmentVariable = "CLIPSPRITE_DATA_DIR";

    private const string ConfigFileName = "config.json";
    private const string DatabaseFileName = "history.db";
    private const string DataDirectoryName = "data";

    /// <summary>Builds the layout for an already valid data root. Touches no disk.</summary>
    /// <exception cref="ArgumentException">The root is not a valid data root.</exception>
    public static RuntimeLayout Create(string dataRoot)
    {
        var validation = DataRootPolicy.Validate(dataRoot);
        if (!validation.IsValid)
        {
            throw new ArgumentException(
                $"data-root-invalid:{validation.Reason}",
                nameof(dataRoot));
        }

        var root = validation.NormalizedPath;
        return new RuntimeLayout(
            root,
            Path.Combine(root, ConfigFileName),
            Path.Combine(root, DatabaseFileName),
            Path.Combine(root, "blobs"),
            Path.Combine(root, "sprites", "custom"),
            Path.Combine(root, "logs"),
            Path.Combine(root, "tmp"));
    }

    /// <summary>
    /// Builds the layout and creates its directories. Idempotent.
    /// </summary>
    /// <remarks>
    /// Creates <c>config.json</c> and <c>history.db</c> only when the things that
    /// write them exist; M1-0 deliberately does not.
    /// </remarks>
    public static RuntimeLayout EnsureCreated(string dataRoot)
    {
        var layout = Create(dataRoot);

        Directory.CreateDirectory(layout.DataRoot);
        Directory.CreateDirectory(layout.BlobsDirectory);
        Directory.CreateDirectory(layout.CustomSpritesDirectory);
        Directory.CreateDirectory(layout.LogsDirectory);
        Directory.CreateDirectory(layout.TempDirectory);

        return layout;
    }

    /// <summary>
    /// Resolves the data root for a development run: never outside
    /// <paramref name="developmentRoot"/>.
    /// </summary>
    /// <param name="configuredValue">An explicit root; empty means the default.</param>
    /// <param name="developmentRoot">The repository root the data must stay under.</param>
    /// <exception cref="InvalidOperationException">The root or the configured value is unusable.</exception>
    public static string ResolveForDevelopment(string? configuredValue, string developmentRoot)
    {
        var development = DataRootPolicy.Validate(developmentRoot);
        if (!development.IsValid)
        {
            throw new InvalidOperationException(
                $"development-root-invalid:{development.Reason}");
        }

        var root = development.NormalizedPath;

        if (string.IsNullOrWhiteSpace(configuredValue))
        {
            return Path.Combine(root, DataDirectoryName);
        }

        var configured = DataRootPolicy.Validate(configuredValue);
        if (!configured.IsValid)
        {
            throw new InvalidOperationException(
                $"data-root-invalid:{configured.Reason}");
        }

        // Path.GetRelativePath compares segments, so "D:\ClipSpritedata" is not
        // mistaken for a child of "D:\ClipSprite" the way StartsWith would.
        var relative = Path.GetRelativePath(root, configured.NormalizedPath);
        if (IsEscape(relative))
        {
            throw new InvalidOperationException(
                $"development-root-escape:{configured.NormalizedPath}");
        }

        return configured.NormalizedPath;
    }

    /// <summary>
    /// Resolves the data root for an installed build.
    /// </summary>
    /// <remarks>
    /// There is deliberately no default. The first start has to ask the user
    /// where the data goes; guessing <c>%APPDATA%</c>, the application
    /// directory or the current directory is exactly what ADR-0008 forbids.
    /// <paramref name="applicationDirectory"/> appears only in the message.
    /// </remarks>
    /// <exception cref="InvalidOperationException">No choice was made, or it is unusable.</exception>
    public static string ResolveForProduct(string? configuredValue, string applicationDirectory)
    {
        if (string.IsNullOrWhiteSpace(configuredValue))
        {
            throw new InvalidOperationException(
                $"data-root-must-be-chosen: the first start must ask the user where ClipSprite stores data " +
                $"(application directory '{applicationDirectory}' is not used as a default)");
        }

        var configured = DataRootPolicy.Validate(configuredValue);
        if (!configured.IsValid)
        {
            throw new InvalidOperationException(
                $"data-root-invalid:{configured.Reason}");
        }

        return configured.NormalizedPath;
    }

    /// <summary>
    /// True when <paramref name="relative"/> does not stay strictly below the
    /// development root: rooted values, the empty string, "." and any ".."
    /// escape. Used for the development-only override; the product root is
    /// always an explicit user choice and never falls back.
    /// </summary>
    internal static bool IsEscape(string relative)
    {
        if (string.IsNullOrEmpty(relative) || Path.IsPathRooted(relative))
        {
            return true;
        }

        if (relative == ".")
        {
            return true;
        }

        return relative == ".." ||
               relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal) ||
               relative.StartsWith(".." + Path.AltDirectorySeparatorChar, StringComparison.Ordinal);
    }
}
