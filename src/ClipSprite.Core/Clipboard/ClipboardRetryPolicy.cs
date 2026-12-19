namespace ClipSprite.Core.Clipboard;

/// <summary>
/// Back-off ladder used when the clipboard is held by another process
/// (OpenClipboard returns FALSE / ERROR_ACCESS_DENIED).
/// </summary>
/// <remarks>
/// Numbers and budget only - the waiting itself lives in the platform layer so
/// that the policy can be unit tested without sleeping. A caller that waits
/// with these delays spends 1,070 ms in total before giving up; that budget is
/// what S6 measures against a process that holds the clipboard.
/// </remarks>
public static class ClipboardRetryPolicy
{
    private static readonly int[] Delays = [20, 50, 100, 200, 300, 400];

    /// <summary>Delay before attempt 2, 3, ... 7 in milliseconds.</summary>
    public static ReadOnlySpan<int> DelaysMilliseconds => Delays;

    /// <summary>Sum of every delay in <see cref="DelaysMilliseconds"/>: 1,070 ms.</summary>
    public static int TotalBudgetMilliseconds
    {
        get
        {
            var total = 0;
            foreach (var delay in Delays)
            {
                total += delay;
            }

            return total;
        }
    }
}
