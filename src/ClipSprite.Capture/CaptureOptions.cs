using ClipSprite.Core.Clipboard;

namespace ClipSprite.Capture;

/// <summary>Knobs for one capture service instance.</summary>
/// <param name="DebounceDelay">
/// How long to wait after the last notification before reading. 0 reads
/// immediately; the product default is 60 ms.
/// </param>
/// <param name="RetentionCount">Rows kept in history after each capture.</param>
/// <param name="SelfWriteLifetime">
/// How long a self-write marker stays valid. Zero or negative means
/// <see cref="SelfWriteGuard.DefaultPendingLifetime"/>.
/// </param>
public sealed record CaptureOptions(
    TimeSpan DebounceDelay,
    int RetentionCount = 10,
    TimeSpan SelfWriteLifetime = default,
    long DiskQuotaBytes = 1_073_741_824,
    long MaxItemBytes = 52_428_800)
{
    /// <summary>Product defaults: 60 ms debounce, 10 retained rows, 1 GiB quota, 50 MiB per item.</summary>
    public static CaptureOptions Default { get; } = new(TimeSpan.FromMilliseconds(60));

    /// <summary>Returns a validated copy with the default self-write lifetime applied.</summary>
    public CaptureOptions Validate()
    {
        if (DebounceDelay < TimeSpan.Zero || DebounceDelay > TimeSpan.FromMilliseconds(2000))
        {
            throw new ArgumentOutOfRangeException(
                nameof(DebounceDelay),
                DebounceDelay,
                "must be between 0 and 2000 ms");
        }

        if (RetentionCount is < 1 or > 100)
        {
            throw new ArgumentOutOfRangeException(
                nameof(RetentionCount),
                RetentionCount,
                "must be between 1 and 100");
        }

        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(DiskQuotaBytes);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(MaxItemBytes);

        return SelfWriteLifetime <= TimeSpan.Zero
            ? this with { SelfWriteLifetime = SelfWriteGuard.DefaultPendingLifetime }
            : this;
    }
}
