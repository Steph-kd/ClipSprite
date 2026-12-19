using System;
using System.IO;

namespace ClipSprite.TestSupport;

/// <summary>
/// F-1 (M2-4I-R2): the single scratch-root resolver every test fixture must use.
/// Nothing here may fall back to <see cref="Path.GetTempPath"/> — a machine-wide
/// temp directory is outside the repository's write boundary — and nothing may
/// resolve into <c>artifacts\audits\</c>, which holds frozen evidence.
/// </summary>
internal static class TestWorkspace
{
    /// <summary>Environment variable the test scripts use to point the run at a scratch root.</summary>
    public const string EnvironmentVariableName = "CLIPSPRITE_TEST_TMP";

    private const string RepoMarker = "ClipSprite.sln";
    private const string MessagePrefix = "test-path-must-not-point-into-audit-evidence:";

    private static readonly Lazy<string> LazyRepositoryRoot = new(FindRepositoryRoot);
    private static readonly Lazy<string> LazyRoot = new(ResolveRoot);

    /// <summary>Repository root, located by walking up to <c>ClipSprite.sln</c>. Throws when absent.</summary>
    public static string RepositoryRoot => LazyRepositoryRoot.Value;

    /// <summary>
    /// Scratch root for this run: <c>CLIPSPRITE_TEST_TMP</c> when set, otherwise
    /// <c>&lt;repo&gt;\artifacts\tmp\tests</c>.
    /// </summary>
    public static string Root => LazyRoot.Value;

    /// <summary>Per-suite directory under <see cref="Root"/>, created on demand.</summary>
    public static string For(string suite)
    {
        var directory = Path.Combine(Root, ValidateSegment(suite, nameof(suite)));
        Directory.CreateDirectory(directory);
        return directory;
    }

    /// <summary>Fresh, uniquely named directory under <see cref="For"/>.</summary>
    public static string NewDirectory(string suite, string prefix)
    {
        var name = ValidateSegment(prefix, nameof(prefix)) + "-" + Guid.NewGuid().ToString("N");
        var directory = Path.Combine(For(suite), name);
        Directory.CreateDirectory(directory);
        return directory;
    }

    /// <summary>Path for a log file under <see cref="For"/>. The file itself is not created.</summary>
    public static string ResolveLog(string suite, string fileName)
    {
        if (string.IsNullOrWhiteSpace(fileName))
        {
            throw new ArgumentException("file name must not be empty", nameof(fileName));
        }

        var path = Path.Combine(For(suite), fileName);
        ThrowIfAuditPath(path);
        return path;
    }

    /// <summary>True when the path points into <c>artifacts\audits</c> (either separator, any case).</summary>
    public static bool IsAuditPath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        var normalized = path.Replace('/', '\\');
        var segments = normalized.Split('\\', StringSplitOptions.RemoveEmptyEntries);
        for (var i = 0; i + 1 < segments.Length; i++)
        {
            if (string.Equals(segments[i], "artifacts", StringComparison.OrdinalIgnoreCase) &&
                string.Equals(segments[i + 1], "audits", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Returns <paramref name="path"/> unchanged, or throws when it targets audit evidence.</summary>
    public static string ThrowIfAuditPath(string path)
    {
        ArgumentNullException.ThrowIfNull(path);

        if (IsAuditPath(path))
        {
            throw new InvalidOperationException(MessagePrefix + " " + path);
        }

        return path;
    }

    private static string ResolveRoot()
    {
        var configured = Environment.GetEnvironmentVariable(EnvironmentVariableName);
        if (!string.IsNullOrWhiteSpace(configured))
        {
            var full = Path.GetFullPath(configured);
            ThrowIfAuditPath(full);
            return full;
        }

        return Path.Combine(RepositoryRoot, "artifacts", "tmp", "tests");
    }

    private static string FindRepositoryRoot()
    {
        foreach (var start in new[] { AppContext.BaseDirectory, Directory.GetCurrentDirectory() })
        {
            var directory = new DirectoryInfo(start);
            while (directory is not null)
            {
                if (File.Exists(Path.Combine(directory.FullName, RepoMarker)))
                {
                    return directory.FullName;
                }

                directory = directory.Parent;
            }
        }

        throw new InvalidOperationException(
            "test-workspace-root-not-found: no " + RepoMarker + " above " + AppContext.BaseDirectory +
            " and no " + EnvironmentVariableName + " override; refusing to fall back to the system temp directory");
    }

    private static string ValidateSegment(string value, string parameterName)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new ArgumentException("directory name must not be empty", parameterName);
        }

        if (value.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ||
            value.Contains(Path.DirectorySeparatorChar) ||
            value.Contains(Path.AltDirectorySeparatorChar) ||
            value is "." or "..")
        {
            throw new ArgumentException("'" + value + "' is not a single directory name", parameterName);
        }

        return value;
    }
}