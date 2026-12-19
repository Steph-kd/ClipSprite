using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using ClipSprite.Storage.Migration;

namespace ClipSprite.Shell.App;

/// <summary>Where the merge command keeps its copies and backups.</summary>
/// <param name="OutputRoot">Usually <c>artifacts\tmp\&lt;task&gt;</c>.</param>
/// <param name="RetentionCount">0 keeps every row (no trim after the merge).</param>
/// <param name="Log">Optional log sink.</param>
/// <param name="Now">Clock, so the stamp in a test is predictable.</param>
public sealed record MergeCommandOptions(
    string OutputRoot,
    int RetentionCount = 0,
    Action<string>? Log = null,
    Func<DateTime>? Now = null);

/// <summary>
/// S9 (task M2-4F, wired up by R2 B-05): merges one data root's history into
/// another from the command line.
/// </summary>
/// <remarks>
/// <para>
/// <c>ClipSprite --merge-data-root &lt;report.json&gt; &lt;source&gt; &lt;target&gt;</c>
/// runs before the single instance, the tray and WPF: it is a batch command
/// that must work while ClipSprite is already running in the tray, and it
/// touches neither the clipboard nor the window.
/// </para>
/// <para>
/// The source database is <b>copied first</b> (db → wal → shm) and every copy
/// is compared byte-for-byte by SHA-256 with what was read: the merge then runs
/// against the copy, so a source that is itself live can never be modified by
/// the merge, and a torn copy is refused rather than half-merged. The target is
/// backed up (db + wal + shm, with hashes) before the merge writes.
/// </para>
/// <para>
/// Exit codes: 0 done, 2 usage, 3 source-missing / target-missing, 4
/// target-in-use, 5 t0-copy-mismatch, 6 exception.
/// </para>
/// </remarks>
public static class MergeDataRootCommand
{
    /// <summary>The switch this command answers to.</summary>
    public const string Switch = "--merge-data-root";

    /// <summary>Usage line printed on a missing argument.</summary>
    public const string Usage =
        "usage: ClipSprite " + Switch + " <report.json> <sourceDataRoot> <targetDataRoot>";

    /// <summary>The database file name inside a data root.</summary>
    public const string DatabaseFileName = "history.db";

    /// <summary>Rollback-journal sidecar, copied after the database.</summary>
    public const string WalFileName = "history.db-wal";

    /// <summary>Shared-memory sidecar, copied last.</summary>
    public const string ShmFileName = "history.db-shm";

    /// <summary>True when the argument list asks for this command.</summary>
    public static bool IsRequested(IReadOnlyList<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(arguments);
        foreach (var argument in arguments)
        {
            if (string.Equals(argument, Switch, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// The three values after the switch, or null when the switch is absent.
    /// Missing values come back as empty strings so <see cref="Run"/> can report
    /// the usage instead of the caller guessing.
    /// </summary>
    public static string[]? ReadArguments(IReadOnlyList<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(arguments);
        for (var index = 0; index < arguments.Count; index++)
        {
            if (!string.Equals(arguments[index], Switch, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var values = new string[3];
            for (var slot = 0; slot < 3; slot++)
            {
                var position = index + 1 + slot;
                values[slot] = position < arguments.Count &&
                    !arguments[position].StartsWith("--", StringComparison.Ordinal)
                    ? arguments[position]
                    : string.Empty;
            }

            return values;
        }

        return null;
    }

    /// <summary>
    /// Runs the command and returns the process exit code. Never throws: an
    /// unexpected failure is code 6 with the message on <paramref name="error"/>.
    /// </summary>
    public static int Run(
        IReadOnlyList<string> values,
        MergeCommandOptions options,
        out string? reportPath,
        out string? error)
    {
        ArgumentNullException.ThrowIfNull(values);
        ArgumentNullException.ThrowIfNull(options);
        reportPath = null;
        error = null;

        if (values.Count < 3 ||
            string.IsNullOrWhiteSpace(values[0]) ||
            string.IsNullOrWhiteSpace(values[1]) ||
            string.IsNullOrWhiteSpace(values[2]))
        {
            error = "usage";
            return 2;
        }

        var report = Path.GetFullPath(values[0]);
        var sourceRoot = Path.GetFullPath(values[1]);
        var targetRoot = Path.GetFullPath(values[2]);

        try
        {
            if (!Directory.Exists(sourceRoot))
            {
                error = "source-missing";
                options.Log?.Invoke("merge: source-missing " + sourceRoot);
                reportPath = report;
                return WriteFailureReport(options, report, sourceRoot, targetRoot, "source-missing", 3);
            }

            if (!Directory.Exists(targetRoot))
            {
                error = "target-missing";
                options.Log?.Invoke("merge: target-missing " + targetRoot);
                reportPath = report;
                return WriteFailureReport(options, report, sourceRoot, targetRoot, "target-missing", 3);
            }

            var sourceDb = Path.Combine(sourceRoot, DatabaseFileName);
            var targetDb = Path.Combine(targetRoot, DatabaseFileName);
            if (!File.Exists(sourceDb))
            {
                error = "source-missing";
                options.Log?.Invoke("merge: source-missing " + sourceDb);
                reportPath = report;
                return WriteFailureReport(options, report, sourceRoot, targetRoot, "source-missing", 3);
            }

            if (!File.Exists(targetDb))
            {
                error = "target-missing";
                options.Log?.Invoke("merge: target-missing " + targetDb);
                reportPath = report;
                return WriteFailureReport(options, report, sourceRoot, targetRoot, "target-missing", 3);
            }

            // 4 (target-in-use): an exclusive handle is the honest test. The
            // running instance holds the database open with sharing, so this
            // fails while the app is live - and nothing is killed, nothing is
            // written, and the failure is reported instead.
            if (!CanOpenExclusively(targetDb))
            {
                error = "target-in-use";
                options.Log?.Invoke("merge: target-in-use " + targetDb);
                reportPath = report;
                return WriteFailureReport(options, report, sourceRoot, targetRoot, "target-in-use", 4);
            }

            var stamp = (options.Now ?? (() => DateTime.Now))().ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
            var copyDir = Path.Combine(options.OutputRoot, "merge-source", stamp);
            Directory.CreateDirectory(copyDir);

            var t0 = CopyWithHashes(sourceRoot, copyDir);
            if (!t0.AllIdentical)
            {
                error = "t0-copy-mismatch";
                options.Log?.Invoke("merge: t0-copy-mismatch " + copyDir);
                WriteReport(options, report, new
                {
                    sourceDataRoot = sourceRoot,
                    targetDataRoot = targetRoot,
                    archivePerformed = false,
                    status = "t0-copy-mismatch",
                    t0 = T0View(t0),
                });
                reportPath = report;
                return 5;
            }

            var copiedDb = Path.Combine(copyDir, DatabaseFileName);
            var plan = HistoryMergeService.Plan(copiedDb, targetDb, options.RetentionCount);

            var backupDir = Path.Combine(options.OutputRoot, "merge-target-backup", stamp);
            Directory.CreateDirectory(backupDir);
            var backup = CopyWithHashes(targetRoot, backupDir);

            // B-05-R1 (2026-11-20): the blob root is the REAL source root, not the
            // t0 copy. The copy carries only history.db/-wal/-shm, so passing
            // copyDir here made every blob-bearing row fail with "blob-missing"
            // (exit 6) — the command's main use case. Blobs are immutable files
            // named by content hash, so reading them from the source is safe;
            // t0 only has to freeze the database, and copying a 1 GB blob tree
            // per run would double the same 1 GB of temporary space.
            var result = HistoryMergeService.Merge(
                copiedDb,
                targetDb,
                sourceRoot,
                targetRoot,
                options.RetentionCount,
                message => options.Log?.Invoke("merge: " + message));

            var after = HistoryDatabaseSnapshot.Inspect(targetDb);

            WriteReport(options, report, new
            {
                sourceDataRoot = sourceRoot,
                targetDataRoot = targetRoot,
                archivePerformed = false,
                status = "ok",
                retentionCount = options.RetentionCount,
                t0 = T0View(t0),
                plan = PlanView(plan),
                result = ResultView(result),
                targetAfter = new
                {
                    count = after.Count,
                    maxId = after.MaxId,
                    maxCreatedAt = after.MaxCreatedAt,
                },
                integrityCheck = after.IntegrityCheck,
                targetBackupDir = backupDir,
                targetBackup = T0View(backup),
            });

            reportPath = report;
            options.Log?.Invoke(
                "merge: done inserted=" + result.Inserted.ToString(CultureInfo.InvariantCulture) +
                " duplicates=" + result.Duplicates.ToString(CultureInfo.InvariantCulture) +
                " noOp=" + result.NoOp);
            return 0;
        }
        catch (Exception failure)
        {
            error = "exception: " + failure.GetType().Name + ": " + failure.Message;
            options.Log?.Invoke("merge: " + error);

            // A windowed exe has no visible stderr when a script runs it; leave
            // the stack next to the requested report so a code 6 is diagnosable.
            try
            {
                File.WriteAllText(report + ".error.txt", failure.ToString());
            }
            catch (IOException)
            {
            }

            return 6;
        }
    }

    /// <summary>
    /// The read-only plan report behind <c>--diagnose merge-plan</c>: counts on
    /// both sides, the plan, and nothing written anywhere.
    /// </summary>
    public static object BuildPlanReport(string sourceRoot, string targetRoot, int retentionCount = 0)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceRoot);
        ArgumentException.ThrowIfNullOrWhiteSpace(targetRoot);

        var sourceDb = Path.Combine(sourceRoot, DatabaseFileName);
        var targetDb = Path.Combine(targetRoot, DatabaseFileName);
        if (!File.Exists(sourceDb))
        {
            throw new FileNotFoundException("source-missing", sourceDb);
        }

        if (!File.Exists(targetDb))
        {
            throw new FileNotFoundException("target-missing", targetDb);
        }

        var plan = HistoryMergeService.Plan(sourceDb, targetDb, retentionCount);
        var source = HistoryDatabaseSnapshot.Inspect(sourceDb);
        var target = HistoryDatabaseSnapshot.Inspect(targetDb);
        return new
        {
            sourceDataRoot = sourceRoot,
            targetDataRoot = targetRoot,
            archivePerformed = false,
            sourceAfter = new { count = source.Count, maxId = source.MaxId, maxCreatedAt = source.MaxCreatedAt },
            targetAfter = new { count = target.Count, maxId = target.MaxId, maxCreatedAt = target.MaxCreatedAt },
            plan = PlanView(plan),
            integrityCheck = target.IntegrityCheck,
        };
    }

    /// <summary>The T0 copy evidence in the report's camel-case spelling.</summary>
    public static object T0View(CopyEvidence evidence) => new
    {
        dir = evidence.Dir,
        sha256 = evidence.Sha256,
        byteIdentical = evidence.ByteIdentical,
    };

    /// <summary>The plan in the report's camel-case spelling (task book §B-05).</summary>
    public static object PlanView(HistoryMergePlan plan) => new
    {
        sourceCount = plan.SourceCount,
        targetCount = plan.TargetCount,
        newCount = plan.NewCount,
        duplicateCount = plan.DuplicateCount,
        expectedFinalCount = plan.ExpectedFinalCount,
        alreadyMerged = plan.AlreadyMerged,
        blobsToCopy = plan.BlobsToCopy,
    };

    /// <summary>The merge outcome in the report's camel-case spelling.</summary>
    public static object ResultView(HistoryMergeResult result) => new
    {
        inserted = result.Inserted,
        duplicates = result.Duplicates,
        trimmed = result.Trimmed,
        trimmedIds = result.TrimmedIds,
        blobsCopied = result.BlobsCopied,
        noOp = result.NoOp,
    };

    // ------------------------------------------------------------------

    /// <summary>Copies db → wal → shm and returns each file's hash on both sides.</summary>
    internal static CopyEvidence CopyWithHashes(string sourceRoot, string destinationRoot)
    {
        var names = new[] { DatabaseFileName, WalFileName, ShmFileName };
        var hashes = new Dictionary<string, string?>(StringComparer.Ordinal)
        {
            ["db"] = null,
            ["-wal"] = null,
            ["-shm"] = null,
        };
        var identical = true;
        foreach (var (name, key) in names.Select((n, i) => (n, i == 0 ? "db" : i == 1 ? "-wal" : "-shm")))
        {
            var from = Path.Combine(sourceRoot, name);
            if (!File.Exists(from))
            {
                continue;
            }

            var to = Path.Combine(destinationRoot, name);
            CopyShared(from, to);
            var sourceHash = HashFile(from);
            var copyHash = HashFile(to);
            hashes[key] = copyHash;
            if (!string.Equals(sourceHash, copyHash, StringComparison.Ordinal))
            {
                identical = false;
            }
        }

        return new CopyEvidence(destinationRoot, hashes, identical);
    }

    private static bool CanOpenExclusively(string path)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            return true;
        }
        catch (IOException)
        {
            return false;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>
    /// Hashes a file while tolerating other readers and writers: SQLite keeps
    /// the <c>-wal</c>/<c>-shm</c> sidecars open (its connection pool holds
    /// them), and a merge that refused to hash a live sidecar could not verify
    /// its own copy.
    /// </summary>
    private static string HashFile(string path)
    {
        using var stream = new FileStream(
            path,
            FileMode.Open,
            FileAccess.Read,
            FileShare.ReadWrite | FileShare.Delete);
        return Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant();
    }

    /// <summary>Copies a file that another process may hold open for reading.</summary>
    private static void CopyShared(string from, string to)
    {
        using var source = new FileStream(
            from,
            FileMode.Open,
            FileAccess.Read,
            FileShare.ReadWrite | FileShare.Delete);
        using var destination = new FileStream(to, FileMode.Create, FileAccess.Write, FileShare.None);
        source.CopyTo(destination);
    }

    private static int WriteFailureReport(
        MergeCommandOptions options,
        string reportPath,
        string sourceRoot,
        string targetRoot,
        string status,
        int exitCode)
    {
        WriteReport(options, reportPath, new
        {
            sourceDataRoot = sourceRoot,
            targetDataRoot = targetRoot,
            archivePerformed = false,
            status,
        });
        return exitCode;
    }

    private static void WriteReport(MergeCommandOptions options, string reportPath, object report)
    {
        try
        {
            var directory = Path.GetDirectoryName(reportPath);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            File.WriteAllText(
                reportPath,
                JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }) +
                Environment.NewLine);
        }
        catch (Exception failure)
        {
            options.Log?.Invoke("merge: report-write-failed " + failure.GetType().Name);
        }
    }

    /// <summary>What was copied where, and whether each copy matched its source.</summary>
    /// <param name="Dir">The destination directory.</param>
    /// <param name="Sha256">Copy hashes keyed db / -wal / -shm; null when absent.</param>
    /// <param name="ByteIdentical">True when every copied file matched its source.</param>
    public sealed record CopyEvidence(
        string Dir,
        IReadOnlyDictionary<string, string?> Sha256,
        bool ByteIdentical)
    {
        /// <summary>Serializer-friendly alias: every file matched.</summary>
        public bool AllIdentical => ByteIdentical;
    }
}
