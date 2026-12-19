using ClipSprite.Core.Clipboard;

namespace ClipSprite.Platform.Windows.Clipboard;

/// <summary>Result of walking the retry ladder.</summary>
/// <param name="Success">The attempt function returned true within the budget.</param>
/// <param name="Attempts">How many times the attempt function was called.</param>
/// <param name="WaitedMilliseconds">Sum of the delays actually waited.</param>
public readonly record struct RetryOutcome(bool Success, int Attempts, int WaitedMilliseconds);

/// <summary>
/// Turns <see cref="ClipboardRetryPolicy"/> into actual waiting.
/// </summary>
/// <remarks>
/// The waiting is injected (<c>Func&lt;int, Task&gt;</c>) so unit tests can assert
/// the exact ladder without sleeping, while production passes
/// <c>Task.Delay</c>. This is the only place that knows how a delay becomes
/// time: the policy itself is pure numbers.
/// </remarks>
public static class ClipboardRetryWaiter
{
    /// <summary>Production waiter: real sleeping.</summary>
    public static Func<int, Task> CreateDefault() => static milliseconds => Task.Delay(milliseconds);

    /// <summary>
    /// Calls <paramref name="attempt"/> immediately, then after each policy delay,
    /// and stops at the first success or when the ladder is exhausted.
    /// </summary>
    public static async Task<RetryOutcome> RunAsync(Func<bool> attempt, Func<int, Task> wait)
    {
        ArgumentNullException.ThrowIfNull(attempt);
        ArgumentNullException.ThrowIfNull(wait);

        var attempts = 1;
        if (attempt())
        {
            return new RetryOutcome(true, attempts, 0);
        }

        // A span cannot live across an await, so the ladder is copied once. Six
        // ints per clipboard read is not a cost worth a second code path.
        var delays = ClipboardRetryPolicy.DelaysMilliseconds.ToArray();

        var waited = 0;
        foreach (var delay in delays)
        {
            await wait(delay).ConfigureAwait(false);
            waited += delay;
            attempts++;

            if (attempt())
            {
                return new RetryOutcome(true, attempts, waited);
            }
        }

        return new RetryOutcome(false, attempts, waited);
    }
}
