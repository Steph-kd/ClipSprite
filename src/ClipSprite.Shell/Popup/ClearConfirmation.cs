namespace ClipSprite.Shell.Popup;

/// <summary>
/// The two-click confirmation in front of "clear history" (task book §5.13).
/// </summary>
/// <remarks>
/// A single mis-click on a 44 px button must not wipe the history, so the first
/// click only arms the button and relabels it. The second click inside
/// <see cref="Window"/> executes; anything slower - or any other interaction,
/// which the caller reports with <see cref="Disarm"/> - puts it back.
///
/// The clock is passed in rather than read here so the whole state machine is
/// testable without waiting three seconds.
/// </remarks>
public sealed class ClearConfirmation
{
    /// <summary>How long an armed button waits for its second click.</summary>
    public static readonly TimeSpan Window = TimeSpan.FromSeconds(3);

    private DateTimeOffset? _armedAt;

    /// <summary>True between the first click and the timeout or the second click.</summary>
    public bool IsArmed => _armedAt is not null;

    /// <summary>What the button should say.</summary>
    public string Label => IsArmed ? ArmedLabel : IdleLabel;

    /// <summary>Label before the first click.</summary>
    public const string IdleLabel = "清空";

    /// <summary>Label after the first click, while the second click executes.</summary>
    public const string ArmedLabel = "确认清空";

    /// <summary>Records one click and reports whether it is the confirming one.</summary>
    /// <param name="now">Current time, from the caller's clock.</param>
    /// <returns>True when the caller should clear the history now.</returns>
    public bool Request(DateTimeOffset now)
    {
        if (_armedAt is null)
        {
            _armedAt = now;
            return false;
        }

        if (now - _armedAt.Value <= Window)
        {
            _armedAt = null;
            return true;
        }

        // The window had already passed (the caller's timer may not have run
        // yet): this click is a fresh first click, not a confirmation.
        _armedAt = now;
        return false;
    }

    /// <summary>Puts an armed button back, e.g. on Escape or on a click elsewhere.</summary>
    public void Disarm() => _armedAt = null;

    /// <summary>True when an armed button has outlived its window.</summary>
    public bool HasExpired(DateTimeOffset now) => _armedAt is not null && now - _armedAt.Value > Window;
}
