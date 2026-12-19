namespace ClipSprite.Core.Clipboard;

/// <summary>
/// The verdict of one copy-scenario run: <see cref="Pass"/> is tri-state -
/// true, false, or null when the scenario was not covered at all (no real
/// keypress arrived, so there is nothing to pass or fail).
/// </summary>
/// <param name="Pass">True/False per the scenario criteria, null when uncovered.</param>
/// <param name="Reason">Short machine-readable explanation of the verdict.</param>
public readonly record struct CopyVerdict(bool? Pass, string Reason);

/// <summary>
/// Pass criteria for the S2 copy scenarios, as pure functions so the spike,
/// the drivers and the unit tests all agree on one definition (ADR-0003: the
/// judgement must match the stimulus that actually ran - a synthetic WM_COPY
/// run may never be judged by, or reported as, a human Ctrl+C run).
/// </summary>
/// <remarks>
/// The counters are the ones the spike reports for the whole run:
/// <paramref name="iterations"/> is the number of copy attempts,
/// <paramref name="updates"/> the notifications observed,
/// <paramref name="textMatches"/> the reads whose content equalled this
/// iteration's payload, <paramref name="duplicateUpdateGroups"/> the
/// iterations that saw more than one notification, <paramref name="ctrlCSources"/>
/// and <paramref name="wmCopySources"/> how the clipboard write was triggered,
/// and <paramref name="errors"/> the error events the run recorded.
/// Counts outside 0..<see cref="MaxCount"/> indicate a broken rig, not a
/// failed scenario, so they throw.
/// </remarks>
public static class CopyScenarioVerdict
{
    /// <summary>Largest value any counter may legitimately hold.</summary>
    public const int MaxCount = 100_000;

    /// <summary>
    /// S2a - synthetic copy (WM_COPY): every notification must come from the
    /// WM_COPY path, never from a keystroke, and every copy must produce
    /// exactly one matching notification.
    /// </summary>
    public static CopyVerdict EvaluateSynthetic(
        int iterations,
        int updates,
        int textMatches,
        int duplicateUpdateGroups,
        int ctrlCSources,
        int wmCopySources,
        int errors)
    {
        CheckRange(nameof(iterations), iterations);
        CheckRange(nameof(updates), updates);
        CheckRange(nameof(textMatches), textMatches);
        CheckRange(nameof(duplicateUpdateGroups), duplicateUpdateGroups);
        CheckRange(nameof(ctrlCSources), ctrlCSources);
        CheckRange(nameof(wmCopySources), wmCopySources);
        CheckRange(nameof(errors), errors);

        if (iterations < 1)
        {
            return new CopyVerdict(false, "no-iterations");
        }

        if (wmCopySources != iterations)
        {
            return new CopyVerdict(false, $"wmCopySources={wmCopySources}!={iterations}");
        }

        if (ctrlCSources != 0)
        {
            return new CopyVerdict(false, $"ctrlCSources={ctrlCSources}!=0");
        }

        if (updates != iterations)
        {
            return new CopyVerdict(false, $"updates={updates}!={iterations}");
        }

        if (textMatches != iterations)
        {
            return new CopyVerdict(false, $"textMatches={textMatches}!={iterations}");
        }

        if (duplicateUpdateGroups != 0)
        {
            return new CopyVerdict(false, $"duplicateUpdateGroups={duplicateUpdateGroups}!=0");
        }

        if (errors != 0)
        {
            return new CopyVerdict(false, $"errors={errors}!=0");
        }

        return new CopyVerdict(true, "synthetic-copy-criteria-met");
    }

    /// <summary>
    /// S2b - human Ctrl+C: every notification must be attributed to a real
    /// (non-injected) Ctrl+C chord observed by the hook, and none may come
    /// from the WM_COPY path. When nobody pressed a key the run is uncovered:
    /// the verdict is null, never false and never true - a missing human is
    /// a coverage gap, not a failure of the product (ADR-0003 #1).
    /// </summary>
    public static CopyVerdict EvaluateHuman(
        int iterations,
        int updates,
        int textMatches,
        int duplicateUpdateGroups,
        int ctrlCSources,
        int wmCopySources,
        int errors,
        bool uncovered)
    {
        CheckRange(nameof(iterations), iterations);
        CheckRange(nameof(updates), updates);
        CheckRange(nameof(textMatches), textMatches);
        CheckRange(nameof(duplicateUpdateGroups), duplicateUpdateGroups);
        CheckRange(nameof(ctrlCSources), ctrlCSources);
        CheckRange(nameof(wmCopySources), wmCopySources);
        CheckRange(nameof(errors), errors);

        if (uncovered)
        {
            return new CopyVerdict(null, "uncovered:no-real-keypress");
        }

        if (iterations < 1)
        {
            return new CopyVerdict(false, "no-iterations");
        }

        if (ctrlCSources != iterations)
        {
            return new CopyVerdict(false, $"ctrlCSources={ctrlCSources}!={iterations}");
        }

        if (wmCopySources != 0)
        {
            return new CopyVerdict(false, $"wmCopySources={wmCopySources}!=0");
        }

        if (updates != iterations)
        {
            return new CopyVerdict(false, $"updates={updates}!={iterations}");
        }

        if (textMatches != iterations)
        {
            return new CopyVerdict(false, $"textMatches={textMatches}!={iterations}");
        }

        if (duplicateUpdateGroups != 0)
        {
            return new CopyVerdict(false, $"duplicateUpdateGroups={duplicateUpdateGroups}!=0");
        }

        if (errors != 0)
        {
            return new CopyVerdict(false, $"errors={errors}!=0");
        }

        return new CopyVerdict(true, "human-copy-criteria-met");
    }

    private static void CheckRange(string name, int value)
    {
        if (value < 0 || value > MaxCount)
        {
            throw new ArgumentOutOfRangeException(name, value, "counter outside 0..MaxCount");
        }
    }
}
