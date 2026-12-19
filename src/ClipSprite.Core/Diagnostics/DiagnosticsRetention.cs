using System.Globalization;

namespace ClipSprite.Core.Diagnostics;

/// <summary>What kind of diagnostics file a path is (task M2-4D §4.1).</summary>
public enum DiagnosticsFileKind
{
    CrashDump = 0,
    Log = 1,
    Other = 2,

    /// <summary>
    /// A plain-text UI stall record (<c>stall-*.txt</c>) or a supervisor notice
    /// (<c>supervisor-*.txt</c>), task M2-4H H-1. Kept under the dump budget
    /// (7 days / 10 files by default) because these replace the minidumps 0.1.7
    /// wrote.
    /// </summary>
    Stall = 3,
}

/// <summary>One file seen in the diagnostics inventory.</summary>
/// <param name="FullPath">Absolute path as scanned.</param>
/// <param name="FileName">Name without directory.</param>
/// <param name="Bytes">File length at scan time.</param>
/// <param name="LastWriteUtc">Last write time in UTC.</param>
/// <param name="Kind">CrashDump for .dmp, Log for .log, never read from content.</param>
public readonly record struct DiagnosticsFileInfo(
    string FullPath,
    string FileName,
    long Bytes,
    DateTimeOffset LastWriteUtc,
    DiagnosticsFileKind Kind);

/// <summary>The retention knobs, with the task-book defaults (§4.1).</summary>
public sealed record DiagnosticsRetentionOptions(
    bool Enabled = true,
    int DumpMaxAgeDays = 7,
    int DumpMaxCount = 10,
    int LogMaxAgeDays = 14,
    int LogMaxCount = 30);

/// <summary>Why one file is planned for deletion.</summary>
public enum RetentionReason
{
    OlderThanMaxAge = 0,
    ExceedsMaxCount = 1,
}

/// <summary>One planned deletion.</summary>
public readonly record struct RetentionDecision(
    string FullPath,
    DiagnosticsFileKind Kind,
    RetentionReason Reason);

/// <summary>The outcome of applying a plan (§4.1).</summary>
public readonly record struct RetentionRunResult(
    int Deleted,
    long FreedBytes,
    IReadOnlyList<string> Failures);

/// <summary>
/// Pure retention planning (task M2-4D §4.2). Rules, in the fixed order:
/// disabled → empty; <see cref="DiagnosticsFileKind.Other"/> is never deleted;
/// age strictly greater than maxAge deletes (exactly-equal keeps); after age,
/// a kind still above maxCount deletes the oldest until it fits; maxCount &lt;= 0
/// means 1 (the newest file always survives). Output is ordered and free of
/// duplicate paths; a file already deleted by age never re-enters the count rule.
/// </summary>
public static class DiagnosticsRetentionPolicy
{
    public static IReadOnlyList<RetentionDecision> Plan(
        IEnumerable<DiagnosticsFileInfo> files,
        DateTimeOffset nowUtc,
        DiagnosticsRetentionOptions options)
    {
        ArgumentNullException.ThrowIfNull(files);
        ArgumentNullException.ThrowIfNull(options);

        if (!options.Enabled)
        {
            return Array.Empty<RetentionDecision>();
        }

        var ageDecisions = new List<RetentionDecision>();
        var dumpsFresh = new List<DiagnosticsFileInfo>();
        var logsFresh = new List<DiagnosticsFileInfo>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var file in files)
        {
            if (file.Kind == DiagnosticsFileKind.Other)
            {
                continue;
            }

            // Deduplicate: the same path twice is planned once.
            if (!seen.Add(NormalizeKey(file.FullPath)))
            {
                continue;
            }

            var isDumpBudget = file.Kind is DiagnosticsFileKind.CrashDump or DiagnosticsFileKind.Stall;
            var maxAgeDays = isDumpBudget ? options.DumpMaxAgeDays : options.LogMaxAgeDays;

            if (nowUtc - file.LastWriteUtc > TimeSpan.FromDays(maxAgeDays))
            {
                ageDecisions.Add(new RetentionDecision(file.FullPath, file.Kind, RetentionReason.OlderThanMaxAge));
                continue;
            }

            if (isDumpBudget)
            {
                dumpsFresh.Add(file);
            }
            else
            {
                logsFresh.Add(file);
            }
        }

        var countDecisions = CountDecisions(dumpsFresh, options.DumpMaxCount);
        countDecisions.AddRange(CountDecisions(logsFresh, options.LogMaxCount));

        var all = new List<RetentionDecision>(ageDecisions.Count + countDecisions.Count);
        all.AddRange(ageDecisions);
        all.AddRange(countDecisions);

        // Fixed output order: Kind ascending, then LastWriteUtc, then FullPath ordinal.
        var lastWriteByPath = new Dictionary<string, DateTimeOffset>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in files)
        {
            var key = NormalizeKey(file.FullPath);
            if (!lastWriteByPath.TryGetValue(key, out var known) || file.LastWriteUtc < known)
            {
                lastWriteByPath[key] = file.LastWriteUtc;
            }
        }

        all.Sort((a, b) =>
        {
            var kind = ((int)a.Kind).CompareTo((int)b.Kind);
            if (kind != 0)
            {
                return kind;
            }

            var timeA = lastWriteByPath[NormalizeKey(a.FullPath)];
            var timeB = lastWriteByPath[NormalizeKey(b.FullPath)];
            var time = timeA.CompareTo(timeB);
            if (time != 0)
            {
                return time;
            }

            return string.CompareOrdinal(NormalizeKey(a.FullPath), NormalizeKey(b.FullPath));
        });

        return all;
    }

    private static List<RetentionDecision> CountDecisions(List<DiagnosticsFileInfo> fresh, int maxCountRaw)
    {
        var decisions = new List<RetentionDecision>();
        // maxCount <= 0 means 1: the newest file always survives.
        var maxCount = Math.Max(maxCountRaw, 1);
        if (fresh.Count <= maxCount)
        {
            return decisions;
        }

        var ordered = fresh
            .OrderBy(f => f.LastWriteUtc)
            .ThenBy(f => f.FullPath, StringComparer.Ordinal)
            .ToList();

        for (var index = 0; index < ordered.Count - maxCount; index++)
        {
            decisions.Add(new RetentionDecision(
                ordered[index].FullPath,
                ordered[index].Kind,
                RetentionReason.ExceedsMaxCount));
        }

        return decisions;
    }

    private static string NormalizeKey(string fullPath)
        => fullPath.Replace('/', '\\').ToUpperInvariant();

    /// <summary>
    /// Applies a retention plan (task M2-4D §4.4). Every path must resolve
    /// inside one of the two roots (OrdinalIgnoreCase); anything else is
    /// recorded as <c>outside-root:&lt;name&gt;</c> and skipped. A failed delete
    /// is recorded as <c>delete-failed:&lt;name&gt;:&lt;reason ≤120 chars&gt;</c>
    /// and never thrown. Only successful deletes count toward
    /// <see cref="RetentionRunResult.Deleted"/> and
    /// <see cref="RetentionRunResult.FreedBytes"/>.
    /// </summary>
    public static RetentionRunResult Apply(
        IEnumerable<RetentionDecision> plan,
        string diagnosticsDir,
        string logsDir,
        Func<string, bool> deleteFile)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(deleteFile);

        var diagnosticsRoot = NormalizeRoot(diagnosticsDir);
        var logsRoot = NormalizeRoot(logsDir);
        var deleted = 0;
        long freedBytes = 0;
        var failures = new List<string>();

        foreach (var decision in plan)
        {
            var fullPath = Path.GetFullPath(decision.FullPath);
            var name = Path.GetFileName(fullPath);

            if (!IsInsideRoot(fullPath, diagnosticsRoot) && !IsInsideRoot(fullPath, logsRoot))
            {
                failures.Add("outside-root:" + name);
                continue;
            }

            long bytes = 0;
            try
            {
                bytes = new FileInfo(fullPath).Length;
            }
            catch (Exception)
            {
                // Size is best-effort; a delete of a sizeless file still counts.
            }

            bool ok;
            try
            {
                ok = deleteFile(fullPath);
            }
            catch (Exception error)
            {
                failures.Add("delete-failed:" + name + ":" + Truncate(error.Message));
                continue;
            }

            if (ok)
            {
                deleted++;
                freedBytes += bytes;
            }
            else
            {
                failures.Add("delete-failed:" + name + ":deleteFile-returned-false");
            }
        }

        return new RetentionRunResult(deleted, freedBytes, failures);
    }

    private static string NormalizeRoot(string directory)
    {
        var full = Path.GetFullPath(string.IsNullOrWhiteSpace(directory) ? "." : directory);
        return full.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            .ToUpperInvariant();
    }

    private static bool IsInsideRoot(string fullPath, string root)
    {
        var candidate = fullPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            .ToUpperInvariant();
        if (string.Equals(candidate, root, StringComparison.Ordinal))
        {
            return false; // the root itself is not a file we delete
        }

        return candidate.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.Ordinal);
    }

    private static string Truncate(string text)
    {
        if (string.IsNullOrEmpty(text) || text.Length <= 120)
        {
            return text ?? string.Empty;
        }

        return text.Substring(0, 120);
    }
}

/// <summary>
/// Reads the diagnostics inventory (task M2-4D §4.3): top-level
/// <c>*.dmp</c> under the diagnostics directory and top-level <c>*.log</c>
/// under the logs directory. Never opens file contents; missing directories
/// yield an empty inventory rather than an exception.
/// </summary>
public static class DiagnosticsInventory
{
    public static IReadOnlyList<DiagnosticsFileInfo> Scan(string diagnosticsDir, string logsDir)
    {
        var files = new List<DiagnosticsFileInfo>();
        ScanOne(diagnosticsDir, "*.dmp", DiagnosticsFileKind.CrashDump, files);
        // Task M2-4H H-1: the plain-text stall record and the supervisor's own
        // notices live in the diagnostics directory and join the same list.
        ScanOne(diagnosticsDir, "stall-*.txt", DiagnosticsFileKind.Stall, files);
        ScanOne(diagnosticsDir, "supervisor-*.txt", DiagnosticsFileKind.Stall, files);
        ScanOne(logsDir, "*.log", DiagnosticsFileKind.Log, files);
        return files;
    }

    private static void ScanOne(
        string directory, string pattern, DiagnosticsFileKind kind, List<DiagnosticsFileInfo> files)
    {
        if (string.IsNullOrWhiteSpace(directory) || !Directory.Exists(directory))
        {
            return;
        }

        try
        {
            var directoryInfo = new DirectoryInfo(directory);
            foreach (var fileInfo in directoryInfo.EnumerateFiles(pattern, SearchOption.TopDirectoryOnly))
            {
                files.Add(new DiagnosticsFileInfo(
                    fileInfo.FullName,
                    fileInfo.Name,
                    fileInfo.Length,
                    new DateTimeOffset(fileInfo.LastWriteTimeUtc, TimeSpan.Zero),
                    kind));
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // An unreadable directory contributes nothing; scanning must not throw.
        }
    }
}
