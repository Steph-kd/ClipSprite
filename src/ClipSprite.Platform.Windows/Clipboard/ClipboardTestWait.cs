using System.Globalization;

namespace ClipSprite.Platform.Windows.Clipboard;

/// <summary>
/// The open budget the clipboard integration tests share.
/// </summary>
/// <remarks>
/// <para>
/// Both test suites used to retry <c>OpenClipboard</c> twenty times with a 25 ms
/// pause, which is half a second in total. That is short enough that a busy
/// desktop - another process holding the clipboard, a Windows shell menu, a
/// remote session just waking up - turns a healthy build into a failing one, and
/// the failure looks like a product defect rather than an environment problem.
/// </para>
/// <para>
/// The budget lives here, in the platform assembly, so the two suites cannot
/// drift apart again and so the arithmetic can be unit-tested without touching
/// the real clipboard. A caller may override it for one run with
/// <see cref="BudgetVariable"/>; a value that is not a number, or is outside
/// <see cref="MinimumBudgetMilliseconds"/>..<see cref="MaximumBudgetMilliseconds"/>,
/// is ignored with a single warning line rather than silently clamped into a
/// budget the person who set it did not intend.
/// </para>
/// </remarks>
public static class ClipboardTestWait
{
    /// <summary>Environment variable that overrides the open budget for one run.</summary>
    public const string BudgetVariable = "CLIPSPRITE_CLIPBOARD_WAIT_MS";

    /// <summary>Default budget: ten seconds, enough for a busy desktop to settle.</summary>
    public const int DefaultBudgetMilliseconds = 10_000;

    /// <summary>Pause between two open attempts.</summary>
    public const int RetryIntervalMilliseconds = 250;

    /// <summary>Smallest override the variable may ask for.</summary>
    public const int MinimumBudgetMilliseconds = 1_000;

    /// <summary>Largest override the variable may ask for.</summary>
    public const int MaximumBudgetMilliseconds = 60_000;

    /// <summary>
    /// Resolves the open budget: <paramref name="environmentValue"/> when it is a
    /// number inside the allowed range, otherwise <see cref="DefaultBudgetMilliseconds"/>.
    /// </summary>
    /// <param name="environmentValue">Raw value of <see cref="BudgetVariable"/>.</param>
    /// <param name="warn">Receives one line per rejected value; null discards it.</param>
    public static int BudgetMilliseconds(string? environmentValue, Action<string>? warn = null)
    {
        if (string.IsNullOrWhiteSpace(environmentValue))
        {
            return DefaultBudgetMilliseconds;
        }

        var parsed = int.TryParse(
            environmentValue.Trim(),
            NumberStyles.Integer,
            CultureInfo.InvariantCulture,
            out var budget);

        if (parsed && budget is >= MinimumBudgetMilliseconds and <= MaximumBudgetMilliseconds)
        {
            return budget;
        }

        warn?.Invoke(FormattableString.Invariant(
            $"clipboard-test-wait: ignoring {BudgetVariable}='{environmentValue}' (allowed {MinimumBudgetMilliseconds}-{MaximumBudgetMilliseconds} ms); using {DefaultBudgetMilliseconds} ms"));
        return DefaultBudgetMilliseconds;
    }

    /// <summary>Number of open attempts a budget of <paramref name="budgetMilliseconds"/> allows.</summary>
    public static int Attempts(int budgetMilliseconds)
    {
        var budget = Math.Max(budgetMilliseconds, 0);
        return Math.Max(1, (budget + RetryIntervalMilliseconds - 1) / RetryIntervalMilliseconds);
    }

    /// <summary>
    /// Calls <paramref name="open"/> until it returns true or the budget is spent.
    /// </summary>
    /// <param name="open">One attempt; true means the clipboard is now held.</param>
    /// <param name="environmentValue">Raw value of <see cref="BudgetVariable"/>.</param>
    /// <param name="warn">Receives the one warning line a rejected value produces.</param>
    /// <param name="sleep">Pause between attempts; tests inject a no-op.</param>
    /// <returns>True when an attempt succeeded, false when the budget ran out.</returns>
    public static bool TryOpen(
        Func<bool> open,
        string? environmentValue,
        Action<string>? warn = null,
        Action<int>? sleep = null)
    {
        ArgumentNullException.ThrowIfNull(open);

        var attempts = Attempts(BudgetMilliseconds(environmentValue, warn));
        for (var attempt = 0; attempt < attempts; attempt++)
        {
            if (open())
            {
                return true;
            }

            if (attempt == attempts - 1)
            {
                break;
            }

            (sleep ?? Thread.Sleep)(RetryIntervalMilliseconds);
        }

        return false;
    }

    /// <summary>Reads the override from the process environment.</summary>
    public static int BudgetFromEnvironment(Action<string>? warn = null)
        => BudgetMilliseconds(Environment.GetEnvironmentVariable(BudgetVariable), warn);
}
