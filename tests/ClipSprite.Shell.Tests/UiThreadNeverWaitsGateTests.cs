using System.Collections.Immutable;
using System.IO;
using System.Text.RegularExpressions;
using Xunit;

namespace ClipSprite.Shell.Tests;

/// <summary>
/// The C3 static gate (task M2-4C §5 P0-C3): the UI thread never waits on UIA.
/// </summary>
/// <remarks>
/// <para>
/// Scans every <c>.cs</c> file under <c>src\ClipSprite.App</c> and
/// <c>src\ClipSprite.Shell</c> for the sync-over-async patterns the production
/// stall grew out of: <c>.GetAwaiter().GetResult()</c>, a task's
/// <c>.Result</c>, a task's <c>.Wait(</c>, and <c>Thread.Sleep</c>.
/// </para>
/// <para>
/// Exceptions live in <see cref="AllowedExceptions"/> and nowhere else. Each
/// entry names its file, the member, and the reason, per the task book's
/// "逐条写明理由并由 Leader 批准" rule: an entry whose reason is not yet
/// Leader-approved must be treated as accepted debt (HANDOFF.md), and adding a
/// new one without a task-book mandate is not allowed. The two entries present
/// below both come from the task book itself - D3 requires the ui-stall
/// diagnostic to block the UI thread deliberately, and the overlay-dpi probe
/// needs the measured window to stay on screen for the driver's screenshot;
/// neither is a UI thread waiting on UIA or on any async work.
/// </para>
/// <para>
/// The gate distinguishes a task's <c>.Wait(</c> from other <c>Wait(</c>
/// calls by line context only in one specific way: a receiver named like a
/// wait handle does not exempt anything (there are no exemptions for
/// <c>.Wait(</c> at all). Any new <c>.Wait(</c> anywhere in App/Shell fails
/// the gate and must either be removed or go through the Leader exception
/// process.
/// </para>
/// </remarks>
public sealed class UiThreadNeverWaitsGateTests
{
    /// <summary>
    /// Repo root, found by walking up from the test run directory until a
    /// directory containing <c>src\ClipSprite.App</c> appears.
    /// </summary>
    private static readonly Lazy<string> RepoRoot = new(FindRepoRoot);

    /// <summary>The directories the gate covers, per the task book.</summary>
    private static readonly string[] GuardedDirectories =
    {
        Path.Combine("src", "ClipSprite.App"),
        Path.Combine("src", "ClipSprite.Shell"),
    };

    /// <summary>
    /// The sync-over-async patterns. A pattern that also matches non-task
    /// waits (e.g. <c>WaitHandle.WaitOne</c>) is deliberately not softened:
    /// the rule for App/Shell is "no blocking waits", full stop.
    /// </summary>
    private static readonly (string Label, Regex Pattern)[] ForbiddenPatterns =
    {
        ("GetAwaiter().GetResult()", new Regex(@"\.GetAwaiter\(\)\.GetResult\(\)", RegexOptions.Compiled)),
        ("task .Result", new Regex(@"\.Result\b", RegexOptions.Compiled)),
        ("task .Wait(", new Regex(@"\.Wait\(", RegexOptions.Compiled)),
        ("Thread.Sleep", new Regex(@"\bThread\.Sleep\s*\(", RegexOptions.Compiled)),
    };

    /// <summary>
    /// The exception list, per the task book: every entry carries its own
    /// reason, and the list is the only place a surviving match may live.
    /// </summary>
    /// <remarks>
    /// Entries are (fileSuffix, marker, reason). <paramref name="fileSuffix"/>
    /// matches the tail of the source path (case-insensitive, both separators),
    /// and <paramref name="marker"/> must appear on the offending line itself -
    /// the one surviving block site is deliberately named
    /// <c>BlockUiThreadForDiagnostics</c> so the exception is precise to that
    /// method and its two call sites, not to a whole file.
    /// </remarks>
    private static readonly ImmutableArray<(string FileSuffix, string Marker, string Reason)>
        AllowedExceptions =
        [
            new(
                "DiagnosticCommands.cs",
                "BlockUiThreadForDiagnostics",
                "task-book D2/D3: ui-stall parks the UI thread for <ms> so the watchdog can observe the stall end to end, and overlay-dpi (pre-existing) holds the measured window on screen for the driver script's screenshot; the recovery wait after the stall is the same fault injector. None of these waits on UIA or on any async work - they wait on nothing, on purpose. Listed per §5 P0-C3 exception rule for Leader review."),
        ];

    [Fact]
    public void NoSyncOverAsyncPatternsSurviveInAppOrShell()
    {
        var root = RepoRoot.Value;
        Assert.True(Directory.Exists(root), "repo root not found: " + root);

        var violations = new List<string>();
        foreach (var relativeDirectory in GuardedDirectories)
        {
            var directory = Path.Combine(root, relativeDirectory);
            Assert.True(Directory.Exists(directory), "guarded directory missing: " + directory);

            foreach (var file in Directory.EnumerateFiles(directory, "*.cs", SearchOption.AllDirectories))
            {
                var lines = File.ReadAllLines(file);
                for (var index = 0; index < lines.Length; index++)
                {
                    var line = lines[index];
                    if (IsInsideLineComment(line))
                    {
                        continue;
                    }

                    foreach (var (label, pattern) in ForbiddenPatterns)
                    {
                        if (!pattern.IsMatch(line))
                        {
                            continue;
                        }

                        if (IsAllowed(file, line))
                        {
                            continue;
                        }

                        violations.Add(
                            $"{relativeDirectory}{Path.DirectorySeparatorChar}{Path.GetRelativePath(directory, file)}({index + 1}): {label}: {line.Trim()}");
                    }
                }
            }
        }

        Assert.True(
            violations.Count == 0,
            "C3 gate violations (UI thread must never wait):\n" + string.Join("\n", violations));
    }

    [Fact]
    public void AllowedExceptions_EachCarriesAReason()
    {
        Assert.All(
            AllowedExceptions,
            entry =>
            {
                Assert.False(string.IsNullOrWhiteSpace(entry.Reason), "exception without a reason: " + entry.FileSuffix);
                Assert.True(entry.Reason.Length > 40, "exception reason too thin: " + entry.FileSuffix);
                Assert.False(string.IsNullOrWhiteSpace(entry.Marker), "exception without a marker: " + entry.FileSuffix);
            });
    }

    [Fact]
    public void AllowedExceptions_StillMatchAtLeastOneForbiddenLine()
    {
        // An exception whose line no longer exists must be dropped, or the
        // list decays into dead entries that quietly cover new code.
        var root = RepoRoot.Value;
        foreach (var entry in AllowedExceptions)
        {
            var file = FindFileEndingWith(root, entry.FileSuffix);
            Assert.True(file is not null, "exception file not found: " + entry.FileSuffix);

            var stillThere = File.ReadAllLines(file!)
                .Any(line =>
                    line.Contains(entry.Marker, StringComparison.Ordinal)
                    && ForbiddenPatterns.Any(p => p.Pattern.IsMatch(line)));

            Assert.True(
                stillThere,
                $"exception entry is stale (pattern gone from {entry.FileSuffix}, marker {entry.Marker}): drop it from AllowedExceptions");
        }
    }

    /// <summary>
    /// The one shape a comment may use to mention a pattern without tripping
    /// the gate: a full line starting with <c>//</c>. Patterns inside trailing
    /// comments on code lines still fail, which is the point of a gate.
    /// </summary>
    private static bool IsInsideLineComment(string line)
    {
        var trimmed = line.TrimStart();
        return trimmed.StartsWith("//", StringComparison.Ordinal);
    }

    private static bool IsAllowed(string filePath, string line)
    {
        foreach (var entry in AllowedExceptions)
        {
            var suffix = entry.FileSuffix.Replace('\\', Path.DirectorySeparatorChar);
            if (!filePath.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (line.Contains(entry.Marker, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    private static string? FindFileEndingWith(string root, string suffix)
    {
        var normalized = suffix.Replace('\\', Path.DirectorySeparatorChar);
        return Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories)
            .FirstOrDefault(f => f.EndsWith(normalized, StringComparison.OrdinalIgnoreCase));
    }

    private static string FindRepoRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            if (Directory.Exists(Path.Combine(directory.FullName, "src", "ClipSprite.App")))
            {
                return directory.FullName;
            }

            directory = directory.Parent;
        }

        throw new InvalidOperationException("repo root with src/ClipSprite.App not found above " + AppContext.BaseDirectory);
    }
}
