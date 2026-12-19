using System.Globalization;
using System.IO;
using System.Text;

namespace ClipSprite.Platform.Windows.Diagnostics;

/// <summary>
/// Writes the plain-text record of a stalled UI thread (task M2-4H, H-1).
/// </summary>
/// <remarks>
/// <para>
/// 0.1.7 froze inside <c>MiniDumpWriteDump</c>: it suspends every thread to
/// snapshot them, and a thread stuck in an uninterruptible kernel wait never
/// comes back. This writer deliberately touches nothing but a fresh
/// <see cref="FileStream"/>: it does not go through <see cref="ClipSprite.Core.Logging.FileLogger"/>,
/// because the logger's queue and lock are exactly what a frozen UI thread may
/// still hold, and it never calls into the process's own threads.
/// </para>
/// <para>
/// A failed write is retried three times (50 / 150 / 400 ms). Every failure is
/// swallowed: a stall reporter that throws would take the watchdog with it.
/// </para>
/// </remarks>
public static class UiStallReporter
{
    /// <summary>Delays between the first attempt and its three retries, in ms.</summary>
    public static readonly int[] RetryDelaysMs = [50, 150, 400];

    /// <summary>File-name prefix; the diagnostics inventory scans <c>stall-*.txt</c>.</summary>
    public const string FileNamePrefix = "stall-";

    /// <summary>File-name suffix; the file is plain UTF-8 text.</summary>
    public const string FileNameSuffix = ".txt";

    /// <summary>The four line prefixes, in write order (task book §3 H-1).</summary>
    public static readonly string[] LinePrefixes = ["time=", "reason=", "stalledMs=", "threads="];

    /// <summary>The file name for <paramref name="now"/>: <c>stall-yyyyMMdd-HHmmss.txt</c>.</summary>
    public static string BuildFileName(DateTime now)
        => FileNamePrefix + now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + FileNameSuffix;

    /// <summary>
    /// Writes one stall record into <paramref name="directory"/>. See the
    /// overload for the path; this one keeps the task book's signature.
    /// </summary>
    public static bool TryWrite(string directory, string reason, long stalledMs, string threadSummary)
        => TryWrite(directory, reason, stalledMs, threadSummary, out _);

    /// <summary>
    /// Writes one stall record and reports the file it created.
    /// </summary>
    /// <param name="directory">Normally <c>&lt;dataRoot&gt;\diagnostics</c>; created when missing.</param>
    /// <param name="reason">Short token such as <c>ui-thread-stalled</c>.</param>
    /// <param name="stalledMs">How long the heartbeat had been silent.</param>
    /// <param name="threadSummary">One-line thread snapshot; empty is allowed.</param>
    /// <param name="path">The file written, or <c>null</c> when every attempt failed.</param>
    /// <returns>True when the file was written.</returns>
    public static bool TryWrite(
        string directory,
        string reason,
        long stalledMs,
        string threadSummary,
        out string? path)
    {
        path = null;

        if (string.IsNullOrWhiteSpace(directory))
        {
            return false;
        }

        for (var attempt = 0; attempt <= RetryDelaysMs.Length; attempt++)
        {
            if (attempt > 0)
            {
                try
                {
                    Thread.Sleep(RetryDelaysMs[attempt - 1]);
                }
                catch (Exception)
                {
                    // Thread.Sleep only throws for a bad argument, which is fixed.
                }
            }

            try
            {
                Directory.CreateDirectory(directory);
                var file = ReservePath(directory, DateTime.Now);
                using (var stream = new FileStream(
                           file,
                           FileMode.Create,
                           FileAccess.Write,
                           FileShare.ReadWrite,
                           bufferSize: 256,
                           FileOptions.None))
                using (var writer = new StreamWriter(stream, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false)))
                {
                    writer.Write(LinePrefixes[0]);
                    writer.WriteLine(DateTimeOffset.Now.ToString("o", CultureInfo.InvariantCulture));
                    writer.Write(LinePrefixes[1]);
                    writer.WriteLine(reason ?? string.Empty);
                    writer.Write(LinePrefixes[2]);
                    writer.WriteLine(stalledMs.ToString(CultureInfo.InvariantCulture));
                    writer.Write(LinePrefixes[3]);
                    writer.WriteLine(threadSummary ?? string.Empty);
                    writer.Flush();
                    stream.Flush(flushToDisk: true);
                }

                path = file;
                return true;
            }
            catch (Exception)
            {
                // Retry: a transient lock or a missing volume may clear up; a
                // permanent one ends in `false` rather than an exception.
            }
        }

        return false;
    }

    private static string ReservePath(string directory, DateTime now)
    {
        var baseName = Path.Combine(directory, BuildFileName(now));
        if (!File.Exists(baseName))
        {
            return baseName;
        }

        // Two stalls inside one second: keep the timestamp readable and add a
        // counter rather than overwriting the first record.
        for (var index = 2; index < 100; index++)
        {
            var candidate = Path.Combine(
                directory,
                FileNamePrefix + now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) +
                "-" + index.ToString(CultureInfo.InvariantCulture) + FileNameSuffix);
            if (!File.Exists(candidate))
            {
                return candidate;
            }
        }

        return baseName;
    }
}
