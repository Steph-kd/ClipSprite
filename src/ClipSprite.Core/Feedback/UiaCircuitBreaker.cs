namespace ClipSprite.Core.Feedback;

/// <summary>State of the UIA circuit breaker after one evaluation.</summary>
public enum UiaCircuitState
{
    /// <summary>Calls are allowed; the caller proceeds with the UIA probe.</summary>
    Closed = 0,

    /// <summary>Calls are refused; the caller goes straight to the fallback and logs.</summary>
    Open = 1,

    /// <summary>One probe is allowed after an open window expired; success resets.</summary>
    HalfOpen = 2,
}

/// <summary>
/// The UIA circuit breaker, as a pure function (task M2-4C, P0-C2).
/// </summary>
/// <remarks>
/// <para>
/// Opens when the selection probe has failed twice in a row, or when a single
/// call exceeded the per-call limit, and stays open for <paramref name="openMs"/>
/// (default 60,000). While open the caller must not touch UIA at all: it goes
/// straight to the cursor/window fallback and logs
/// <c>uia: breaker-open until=+&lt;ms&gt;</c>. When the window expires exactly
/// one probe is allowed (<see cref="UiaCircuitState.HalfOpen"/>); its success
/// resets the failure count, its failure re-opens.
/// </para>
/// <para>
/// The evaluator itself is stateless: the caller owns the two pieces of state
/// (<c>lastFailureMs</c> and <c>consecutiveFailures</c>), which keeps the rule
/// testable without a clock or a live UIA call. A caller with no failure
/// history passes <c>lastFailureMs = 0, consecutiveFailures = 0</c>.
/// </para>
/// <para>
/// Clock rollback: TickCount64 is monotonic in practice, but the contract
/// treats a <paramref name="nowMs"/> earlier than <paramref name="lastFailureMs"/>
/// as "no time has passed yet" - the open window cannot have expired at an
/// earlier instant, so an open breaker stays open (or opens) rather than
/// half-opening spuriously.
/// </para>
/// </remarks>
public static class UiaCircuitBreaker
{
    /// <summary>
    /// Default open window. Was 60 s per the M2-4C task book; shortened to 10 s
    /// on 2026-11-21 (user report): no-selection answers were being counted as
    /// faults, so two clicks of the copy button degraded every following copy
    /// to the cursor square for a full minute. The counted-failure policy
    /// (UiaProbeFailurePolicy) fixed the cause; the shorter window bounds the
    /// damage of any future fault family the policy may miss.
    /// </summary>
    public const int DefaultOpenMs = 10_000;

    /// <summary>Consecutive failures needed to open the breaker.</summary>
    public const int FailureThreshold = 2;

    /// <summary>
    /// Evaluates the breaker for one prospective probe call.
    /// </summary>
    /// <param name="nowMs">The current monotonic time, in ms.</param>
    /// <param name="lastFailureMs">
    /// When the last failure happened, in the same timebase, or 0 for none.
    /// </param>
    /// <param name="consecutiveFailures">
    /// How many probes failed in a row, counting a single over-limit call as a
    /// failure like any other.
    /// </param>
    /// <param name="openMs">The open window length in ms.</param>
    /// <returns>The state the caller must act on, for this call.</returns>
    public static UiaCircuitState Evaluate(long nowMs, long lastFailureMs, int consecutiveFailures, int openMs)
    {
        // No failure history: closed, whatever the clock says.
        if (consecutiveFailures < FailureThreshold || lastFailureMs <= 0)
        {
            return UiaCircuitState.Closed;
        }

        // Time cannot have passed yet: an open window cannot have expired at an
        // instant at or before the failure itself. This also covers clock
        // rollback (now < lastFailure) by the same "not yet" reading.
        var sinceFailure = nowMs - lastFailureMs;
        if (sinceFailure < openMs)
        {
            return UiaCircuitState.Open;
        }

        // The window has expired: exactly one probe may run (half-open). The
        // caller resets on success and re-opens on failure, so the state itself
        // needs no mutation here.
        return UiaCircuitState.HalfOpen;
    }

    /// <summary>
    /// The breaker-open log line the task book pins:
    /// <c>uia: breaker-open until=+&lt;ms&gt;</c>.
    /// </summary>
    public static string DescribeOpen(long openMs) =>
        string.Create(
            System.Globalization.CultureInfo.InvariantCulture,
            $"uia: breaker-open until=+{openMs}");
}
