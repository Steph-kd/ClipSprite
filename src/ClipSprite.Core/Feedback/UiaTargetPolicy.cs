namespace ClipSprite.Core.Feedback;

/// <summary>
/// Decides whether a UIA probe target is this process itself.
/// </summary>
/// <remarks>
/// <para>
/// Probing our own window through UI Automation makes this process both the
/// client and the provider of the same cross-process COM conversation. The
/// production stall (task M2-4C) was a provider-side block, so the cheapest
/// structural defence is to never start that conversation against ourselves:
/// a self-target goes straight to the existing cursor/window-corner fallback.
/// </para>
/// <para>
/// Pure function, no Win32, no clock: the caller resolves the two process ids
/// and passes them in, so the rule is testable without a live window.
/// </para>
/// <para>
/// <paramref name="targetProcessId"/> == 0 means "unknown" (the Win32 call to
/// resolve it failed), and unknown is deliberately NOT treated as self: a
/// self-target skips a probe we could have answered quickly, while a wrong
/// self-verdict on a real external window sends the halo to the cursor
/// fallback for no reason. Only a positive match counts.
/// </para>
/// </remarks>
public static class UiaTargetPolicy
{
    /// <summary>
    /// True only when the target process is provably this process.
    /// </summary>
    /// <remarks>
    /// <c>targetProcessId == 0</c> is "unknown", not self; every other value
    /// is compared exactly (including negatives, which cannot come out of
    /// <c>GetWindowThreadProcessId</c> but are part of the pure contract).
    /// </remarks>
    public static bool IsSelfTarget(int targetProcessId, int selfProcessId) =>
        targetProcessId != 0 && targetProcessId == selfProcessId;

    /// <summary>
    /// A stable one-line description of the decision, for logs.
    /// </summary>
    public static string DescribeTarget(int targetProcessId, int selfProcessId)
    {
        if (targetProcessId == 0)
        {
            return "target-pid=0 (unknown) selfPid=" + selfProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }

        return (targetProcessId == selfProcessId ? "self" : "external")
            + " targetPid=" + targetProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture)
            + " selfPid=" + selfProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture);
    }
}
