namespace ClipSprite.Core.Clipboard;

/// <summary>How a privacy marker format appeared on the clipboard.</summary>
public enum SensitivityMarker
{
    Absent = 0,
    Present,
    Unreadable,
    RegistrationFailed,
}

/// <summary>
/// What the platform layer observed for the three privacy markers in one
/// clipboard snapshot.
/// </summary>
/// <param name="ExcludeFromMonitor">`ExcludeClipboardContentFromMonitorProcessing` flag format.</param>
/// <param name="ViewerIgnore">`Clipboard Viewer Ignore` flag format.</param>
/// <param name="CanIncludeInHistory">`CanIncludeInClipboardHistory` DWORD format.</param>
/// <param name="CanIncludeInHistoryValue">The DWORD; only meaningful when the marker is `Present`, 0 otherwise.</param>
public readonly record struct ClipboardPrivacySnapshot(
    SensitivityMarker ExcludeFromMonitor,
    SensitivityMarker ViewerIgnore,
    SensitivityMarker CanIncludeInHistory,
    int CanIncludeInHistoryValue);

/// <summary>Whether a clipboard snapshot may be read and stored, and why.</summary>
public readonly record struct SensitivityDecision(bool Allow, string ReasonCode);

/// <summary>
/// Decides whether clipboard content may be read at all, from the privacy
/// markers the platform layer observed.
/// </summary>
/// <remarks>
/// ADR-0008 §2.5. This is a pure function: no P/Invoke, no clipboard access,
/// so it can be tested exhaustively and reused by any capture path.
///
/// The order is part of the contract. A content that carries both
/// `CanIncludeInClipboardHistory=0` and `ExcludeClipboardContentFromMonitorProcessing`
/// must report `exclude-from-monitor`, because that is the reason a trace
/// reader needs to see first. An unavailable marker outranks every positive
/// marker: when the answer is unknown the content is refused.
/// </remarks>
public static class SensitiveClipboardPolicy
{
    /// <summary>Content may be read.</summary>
    public const string ReasonAllow = "allow";

    /// <summary>`ExcludeClipboardContentFromMonitorProcessing` is on the clipboard.</summary>
    public const string ReasonExcludeFromMonitor = "exclude-from-monitor";

    /// <summary>`Clipboard Viewer Ignore` is on the clipboard.</summary>
    public const string ReasonViewerIgnore = "viewer-ignore";

    /// <summary>`CanIncludeInClipboardHistory` is present and is 0.</summary>
    public const string ReasonCanIncludeZero = "can-include-zero";

    /// <summary>A marker could not be registered or read; refuse conservatively.</summary>
    public const string ReasonMarkerUnavailable = "privacy-marker-unavailable";

    /// <summary>Evaluates one snapshot. First matching rule wins.</summary>
    public static SensitivityDecision Evaluate(ClipboardPrivacySnapshot snapshot)
    {
        // 1. Registration failed: we cannot tell whether the content is marked.
        if (snapshot.ExcludeFromMonitor == SensitivityMarker.RegistrationFailed ||
            snapshot.ViewerIgnore == SensitivityMarker.RegistrationFailed ||
            snapshot.CanIncludeInHistory == SensitivityMarker.RegistrationFailed)
        {
            return new SensitivityDecision(false, ReasonMarkerUnavailable);
        }

        // 2. Present but unreadable: same conservative answer, different cause.
        if (snapshot.ExcludeFromMonitor == SensitivityMarker.Unreadable ||
            snapshot.ViewerIgnore == SensitivityMarker.Unreadable ||
            snapshot.CanIncludeInHistory == SensitivityMarker.Unreadable)
        {
            return new SensitivityDecision(false, ReasonMarkerUnavailable);
        }

        // 3. Password-manager opt-out flag.
        if (snapshot.ExcludeFromMonitor == SensitivityMarker.Present)
        {
            return new SensitivityDecision(false, ReasonExcludeFromMonitor);
        }

        // 4. Legacy viewer opt-out flag.
        if (snapshot.ViewerIgnore == SensitivityMarker.Present)
        {
            return new SensitivityDecision(false, ReasonViewerIgnore);
        }

        // 5. Windows' own history opt-out: present with value 0 means "do not keep".
        if (snapshot.CanIncludeInHistory == SensitivityMarker.Present &&
            snapshot.CanIncludeInHistoryValue == 0)
        {
            return new SensitivityDecision(false, ReasonCanIncludeZero);
        }

        // 6. No marker says "no".
        return new SensitivityDecision(true, ReasonAllow);
    }
}
