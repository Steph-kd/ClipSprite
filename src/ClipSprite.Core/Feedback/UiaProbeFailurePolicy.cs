namespace ClipSprite.Core.Feedback;

/// <summary>
/// Decides whether a UIA probe's failure answer counts as a breaker fault
/// (task M2-4I-R1 B-7). Only a provider that failed to <em>answer</em> is a
/// fault; a provider that answers "there is no selection here" is a healthy
/// answer, and counting it opened the breaker for a minute after two clicks of
/// the copy button, degrading every following copy to the cursor square.
/// </summary>
public static class UiaProbeFailurePolicy
{
    /// <summary>
    /// Counted: <c>timeout</c>, <c>probe-faulted</c>, anything starting with
    /// <c>com:</c> or <c>probe-exception:</c>. Not counted (a healthy
    /// "no selection" answer or a policy rejection): <c>no-selection</c>,
    /// <c>degenerate-range</c>, <c>null-hwnd</c>, <c>cancelled</c>,
    /// <c>element-not-available</c>, <c>uia-elevation-mismatch</c>,
    /// <c>self-target</c>, <c>breaker-open</c>, null/empty.
    /// </summary>
    public static bool IsCountedFailure(string? failureReason)
    {
        if (string.IsNullOrWhiteSpace(failureReason))
        {
            return false;
        }

        if (failureReason == "timeout" || failureReason == "probe-faulted")
        {
            return true;
        }

        return failureReason.StartsWith("com:", StringComparison.Ordinal)
            || failureReason.StartsWith("probe-exception:", StringComparison.Ordinal);
    }
}
