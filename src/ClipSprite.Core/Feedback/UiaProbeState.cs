namespace ClipSprite.Core.Feedback;

/// <summary>
/// The caller-owned breaker state, kept per target process (task M2-4I-R1
/// B-7): one slow or faulting application must not open the breaker against
/// every other application the user copies from.
/// </summary>
/// <remarks>
/// Probes are serialized (production callers are the UI thread only), so a
/// plain dictionary under one lock is enough. At most
/// <see cref="MaxTargets"/> target processes are remembered; further targets
/// evict the least recently used one, so the state can never grow without
/// bound no matter how many applications the user visits.
/// </remarks>
public sealed class UiaProbeState
{
    /// <summary>How many target processes keep breaker state.</summary>
    public const int MaxTargets = 8;

    private readonly object _gate = new();
    private readonly Dictionary<int, (long LastFailureMs, int ConsecutiveFailures)> _targets = new();
    private readonly LinkedList<int> _order = new();   // front = most recently used

    /// <summary>Records a successful probe against <paramref name="targetProcessId"/> — clears its failure history.</summary>
    public void RecordSuccess(int targetProcessId)
    {
        lock (_gate)
        {
            _targets[targetProcessId] = (0, 0);
            Touch(targetProcessId);
        }
    }

    /// <summary>Records one counted failure at <paramref name="nowMs"/> against one target.</summary>
    public void RecordCountedFailure(int targetProcessId, long nowMs)
    {
        lock (_gate)
        {
            var previous = _targets.TryGetValue(targetProcessId, out var entry) ? entry : (0L, 0);
            _targets[targetProcessId] = (nowMs, previous.Item2 + 1);
            Touch(targetProcessId);

            while (_targets.Count > MaxTargets)
            {
                var leastRecent = _order.Last!.Value;
                _order.RemoveLast();
                _targets.Remove(leastRecent);
            }
        }
    }

    /// <summary>The breaker state for one target process, or the no-history default.</summary>
    public (long LastFailureMs, int ConsecutiveFailures) Snapshot(int targetProcessId)
    {
        lock (_gate)
        {
            return _targets.TryGetValue(targetProcessId, out var entry) ? entry : (0L, 0);
        }
    }

    /// <summary>Test seam: clears the history for every target.</summary>
    public void Reset()
    {
        lock (_gate)
        {
            _targets.Clear();
            _order.Clear();
        }
    }

    private void Touch(int targetProcessId)
    {
        _order.Remove(targetProcessId);
        _order.AddFirst(targetProcessId);
    }
}
