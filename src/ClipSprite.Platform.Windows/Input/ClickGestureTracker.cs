namespace ClipSprite.Platform.Windows.Input;

/// <summary>
/// Tells a plain click (which may be pressing a Copy button or a menu item)
/// from a text-selection gesture (a drag, a double click, a triple click).
/// </summary>
/// <remarks>
/// <para>
/// Pure state machine over (button, position, tick), so it is tested without a
/// mouse. The mouse hook only feeds it.
/// </para>
/// <para>
/// Why selections are excluded: selecting text is the one mouse gesture that is
/// constantly followed by a program touching the clipboard that the user did not
/// ask for. A click that was really a selection must never become copy
/// evidence. A drag that ends where it began is still a click, so the test is
/// movement between press and release, not the mere presence of a press.
/// </para>
/// </remarks>
public sealed class ClickGestureTracker
{
    /// <summary>Pixels the pointer may travel between press and release and still be a click.</summary>
    public const int ClickSlopPx = 4;

    /// <summary>Two presses closer than this, at the same spot, are one multi-click gesture.</summary>
    public const int MultiClickMs = 500;

    private int _downX;
    private int _downY;
    private bool _downActive;
    private int _lastDownX;
    private int _lastDownY;
    private long _lastDownTickMs;
    private int _clickCount;

    /// <summary>
    /// Tick of the last release that was a clean single click, or 0 when none
    /// has been seen.
    /// </summary>
    public long LastCleanClickTickMs { get; private set; }

    /// <summary>Records a left-button press.</summary>
    public void OnDown(int x, int y, long tickMs)
    {
        var sameSpot = Math.Abs(x - _lastDownX) <= ClickSlopPx && Math.Abs(y - _lastDownY) <= ClickSlopPx;
        var quick = _lastDownTickMs > 0 && tickMs - _lastDownTickMs <= MultiClickMs;

        _clickCount = quick && sameSpot ? _clickCount + 1 : 1;

        _downX = x;
        _downY = y;
        _lastDownX = x;
        _lastDownY = y;
        _lastDownTickMs = tickMs;
        _downActive = true;
    }

    /// <summary>
    /// Records a left-button release. Returns true when it completed a clean
    /// single click, which is also remembered in
    /// <see cref="LastCleanClickTickMs"/>.
    /// </summary>
    public bool OnUp(int x, int y, long tickMs)
    {
        if (!_downActive)
        {
            // A release whose press this hook never saw (it started before the
            // hook, or on another desktop) says nothing about a gesture.
            return false;
        }

        _downActive = false;

        var moved = Math.Abs(x - _downX) > ClickSlopPx || Math.Abs(y - _downY) > ClickSlopPx;
        if (moved || _clickCount != 1)
        {
            return false;
        }

        LastCleanClickTickMs = tickMs;
        return true;
    }
}
