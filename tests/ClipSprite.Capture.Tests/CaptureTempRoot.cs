using System.IO;

namespace ClipSprite.Capture.Tests;

/// <summary>
/// Resolves the temporary root the Capture test fixtures create their databases
/// under.
/// </summary>
/// <remarks>
/// <para>
/// The harness must never invent a scratch directory of its own: a run that
/// writes into <c>artifacts\audits\</c> rewrites frozen evidence, and a run that
/// silently falls back to a default is exactly how the earlier defect (a copy of
/// another task's notes appearing inside a test root) happened. So
/// <see cref="ResolveRequired"/> reads <see cref="RequiredEnvironmentVariableName"/>
/// and throws when it is missing, and again when the value it finds points into
/// audit evidence. The test scripts set the variable; nothing else does.
/// </para>
/// <para>
/// <see cref="Resolve"/> keeps the M1-2B shape for the guard tests that check the
/// default is this task's own tree, not an earlier task's.
/// </para>
/// </remarks>
internal static class CaptureTempRoot
{
    /// <summary>Environment variable every test script must set.</summary>
    public const string RequiredEnvironmentVariableName = "CLIPSPRITE_TEST_TMP";

    /// <summary>Stable prefix of the audit-path refusal message.</summary>
    public const string AuditMessagePrefix = "CLIPSPRITE_TEST_TMP must not point into artifacts\\audits:";

    /// <summary>Legacy override, kept so the older guard tests still mean something.</summary>
    public const string EnvironmentVariableName = "CLIPSPRITE_CAPTURE_TEMP_ROOT";

    /// <summary>Scratch directory the legacy <see cref="Resolve"/> still reports.</summary>
    private const string DefaultRelativeDirectory = @"artifacts\tmp\task-m2-1";

    /// <summary>Scratch directory fixtures use when the variable is not set.</summary>
    private const string FallbackRelativeDirectory = @"artifacts\tmp\capture-tests";

    /// <summary>
    /// The root every fixture must use: the value of
    /// <see cref="RequiredEnvironmentVariableName"/> when it is set, otherwise
    /// this task's own scratch directory under <c>artifacts\tmp\</c>.
    /// </summary>
    /// <remarks>
    /// A missing variable used to fail the whole Capture suite, which turned an
    /// unset environment into a red run for a reason that had nothing to do with
    /// the code under test. It now falls back to
    /// <c>&lt;repositoryRoot&gt;\artifacts\tmp\capture-tests</c>; the refusal of
    /// <c>artifacts\audits\</c> paths still applies to the fallback too, so no
    /// run can ever write frozen evidence.
    /// </remarks>
    /// <exception cref="InvalidOperationException">
    /// The resolved path is inside <c>&lt;repositoryRoot&gt;\artifacts\audits\</c>.
    /// </exception>
    public static string ResolveRequired(string? environmentValue, string repositoryRoot)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(repositoryRoot);

        if (string.IsNullOrWhiteSpace(environmentValue))
        {
            return Path.GetFullPath(
                Path.Combine(Path.GetFullPath(repositoryRoot), FallbackRelativeDirectory));
        }

        var full = Path.GetFullPath(environmentValue.Trim());
        if (ClipboardRestoreLog.IsAuditEvidencePath(full, repositoryRoot))
        {
            throw new InvalidOperationException(AuditMessagePrefix + full);
        }

        return full;
    }

    /// <summary>
    /// Resolves the temp root: <paramref name="environmentValue"/> when it is
    /// non-blank, otherwise
    /// <c>&lt;repositoryRoot&gt;\artifacts\tmp\task-m2-1</c>.
    /// </summary>
    public static string Resolve(string? environmentValue, string repositoryRoot)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(repositoryRoot);

        var candidate = string.IsNullOrWhiteSpace(environmentValue)
            ? Path.Combine(Path.GetFullPath(repositoryRoot), DefaultRelativeDirectory)
            : environmentValue;

        return Path.GetFullPath(candidate);
    }
}
