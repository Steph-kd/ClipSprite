namespace ClipSprite.Core.Diagnostics;

/// <summary>Outcome of one explicit (user-initiated) diagnostics delete.</summary>
/// <param name="Deleted">True when the file is gone.</param>
/// <param name="Reason">
/// <c>deleted</c>, <c>outside-root</c>, <c>not-found</c>,
/// <c>delete-failed</c>, or <c>delete-failed:&lt;exception type name&gt;</c>.
/// </param>
public readonly record struct DiagnosticsDeleteResult(bool Deleted, string Reason);

/// <summary>
/// Explicit single-file deletion for the data page's per-row 删除 button
/// (task M2-4D-R2 §2). Manual deletion is a user command, not a retention
/// decision: it must never go through <see cref="DiagnosticsRetentionPolicy.Plan"/>,
/// because a recently written file always plans empty and the button would
/// silently do nothing. The only guard is root containment — the same rule
/// <see cref="DiagnosticsRetentionPolicy.Apply"/> uses.
/// </summary>
public static class DiagnosticsDelete
{
    /// <summary>
    /// Deletes one file under <paramref name="diagnosticsDir"/> or
    /// <paramref name="logsDir"/>. Never reads file contents and never
    /// computes a retention plan.
    /// </summary>
    /// <param name="path">The file to delete (row Tag from the UI).</param>
    /// <param name="diagnosticsDir">The data root's diagnostics directory.</param>
    /// <param name="logsDir">The data root's logs directory.</param>
    /// <param name="deleteFile">The delete delegate (seam for tests).</param>
    public static DiagnosticsDeleteResult DeleteExplicit(
        string path,
        string diagnosticsDir,
        string logsDir,
        Func<string, bool> deleteFile)
    {
        ArgumentNullException.ThrowIfNull(deleteFile);
        if (string.IsNullOrWhiteSpace(path)
            || string.IsNullOrWhiteSpace(diagnosticsDir)
            || string.IsNullOrWhiteSpace(logsDir))
        {
            return new DiagnosticsDeleteResult(false, "outside-root");
        }

        string fullPath;
        try
        {
            fullPath = Path.GetFullPath(path);
        }
        catch (Exception error) when (error is ArgumentException or NotSupportedException
            or System.Security.SecurityException or IOException)
        {
            return new DiagnosticsDeleteResult(false, "outside-root");
        }

        if (!IsInsideRoot(fullPath, diagnosticsDir) && !IsInsideRoot(fullPath, logsDir))
        {
            return new DiagnosticsDeleteResult(false, "outside-root");
        }

        if (!File.Exists(fullPath))
        {
            return new DiagnosticsDeleteResult(false, "not-found");
        }

        bool deleted;
        try
        {
            deleted = deleteFile(fullPath);
        }
        catch (Exception error)
        {
            return new DiagnosticsDeleteResult(false, "delete-failed:" + error.GetType().Name);
        }

        return deleted
            ? new DiagnosticsDeleteResult(true, "deleted")
            : new DiagnosticsDeleteResult(false, "delete-failed");
    }

    /// <summary>
    /// True when <paramref name="fullPath"/> is strictly inside
    /// <paramref name="root"/> (the root itself is not inside).
    /// </summary>
    private static bool IsInsideRoot(string fullPath, string root)
    {
        var fullRoot = Path.GetFullPath(root);
        var trimmedRoot = fullRoot.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var trimmedPath = fullPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        if (string.Equals(trimmedPath, trimmedRoot, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return trimmedPath.StartsWith(
            trimmedRoot + Path.DirectorySeparatorChar,
            StringComparison.OrdinalIgnoreCase);
    }
}
