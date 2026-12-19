using System.IO;
using ClipSprite.TestSupport;

namespace ClipSprite.Capture.Tests;

/// <summary>
/// Resolves where the Capture integration tests append their clipboard-restore
/// log, and refuses to resolve anywhere inside frozen audit evidence.
/// </summary>
/// <remarks>
/// <para>
/// The integration tests write a line per restore so a run can be audited
/// afterwards. That log must never land in <c>artifacts\audits\</c>: those trees
/// hold frozen evidence, and appending to another task's evidence file is an
/// evidence-integrity defect (ADR-0003). Before this type existed the path was a
/// hard-coded constant pointing at task M1-1's evidence log, so every later run
/// of this suite silently rewrote an earlier task's evidence.
/// </para>
/// <para>
/// A candidate that lands inside audit evidence is not redirected here (unlike
/// the Platform suite's restore log): it is refused with
/// <see cref="InvalidOperationException"/>, and nothing is created before the
/// throw. A silent redirect would hide the mistake from the person who set it.
/// </para>
/// </remarks>
public static class ClipboardRestoreLog
{
    /// <summary>Environment variable that overrides the default log path for one run.</summary>
    public const string EnvironmentVariableName = "CLIPSPRITE_CAPTURE_RESTORE_LOG";

    /// <summary>Stable prefix of the guard message; the resolved path is appended.</summary>
    public const string GuardMessagePrefix = "restore-log-path-must-not-point-into-audit-evidence:";

    /// <summary>File name of the restore log.</summary>
    private const string DefaultFileName = "clipboard-restore.log";

    private static readonly Lazy<string> Root = new(FindRepositoryRoot);

    /// <summary>
    /// The repository root: the nearest ancestor of the test binaries that holds
    /// <c>ClipSprite.sln</c>. Falls back to the current directory when no such
    /// ancestor exists, so a moved build tree degrades instead of throwing.
    /// </summary>
    public static string RepositoryRoot() => Root.Value;

    /// <summary>
    /// Resolves the restore log path for a run.
    /// </summary>
    /// <param name="explicitPath">Highest priority; null or blank falls through.</param>
    /// <param name="environmentValue">Second priority; null or blank falls through.</param>
    /// <param name="repositoryRoot">
    /// Repository root used only by the audit guard. The default path comes from
    /// <see cref="TestWorkspace.ResolveLog"/> (F-1, M2-4I-R2), so it lands under
    /// the run's scratch root instead of a historical task directory.
    /// </param>
    /// <returns>The absolute path the log will be written to.</returns>
    /// <exception cref="InvalidOperationException">
    /// The resolved path is inside <c>&lt;repositoryRoot&gt;\artifacts\audits\</c>.
    /// No file or directory is created before this is thrown.
    /// </exception>
    public static string Resolve(string? explicitPath, string? environmentValue, string repositoryRoot)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(repositoryRoot);

        var root = Path.GetFullPath(repositoryRoot);
        var candidate = FirstNonBlank(explicitPath, environmentValue)
            ?? TestWorkspace.ResolveLog("capture", DefaultFileName);
        var full = Path.GetFullPath(candidate);

        if (IsAuditEvidencePath(full, root))
        {
            throw new InvalidOperationException(GuardMessagePrefix + full);
        }

        return full;
    }

    /// <summary>
    /// True when <paramref name="path"/> is inside this repository's
    /// <c>artifacts\audits\</c> tree. Compared case-insensitively after
    /// <see cref="Path.GetFullPath(string)"/> normalisation.
    /// </summary>
    public static bool IsAuditEvidencePath(string path) => IsAuditEvidencePath(path, RepositoryRoot());

    /// <summary>
    /// True when <paramref name="path"/> is inside
    /// <c>&lt;repositoryRoot&gt;\artifacts\audits\</c>.
    /// </summary>
    public static bool IsAuditEvidencePath(string path, string repositoryRoot)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentException.ThrowIfNullOrWhiteSpace(repositoryRoot);

        var audits = Path.Combine(Path.GetFullPath(repositoryRoot), "artifacts", "audits")
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            + Path.DirectorySeparatorChar;
        var full = Path.GetFullPath(path);

        return full.StartsWith(audits, StringComparison.OrdinalIgnoreCase);
    }

    private static string? FirstNonBlank(params string?[] candidates)
    {
        foreach (var candidate in candidates)
        {
            if (!string.IsNullOrWhiteSpace(candidate))
            {
                return candidate;
            }
        }

        return null;
    }

    private static string FindRepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "ClipSprite.sln")))
            {
                return directory.FullName;
            }

            directory = directory.Parent;
        }

        return Directory.GetCurrentDirectory();
    }
}
