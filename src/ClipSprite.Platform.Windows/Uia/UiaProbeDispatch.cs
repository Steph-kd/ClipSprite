using System.Collections.Concurrent;
using System.Globalization;

namespace ClipSprite.Platform.Windows.Uia;

/// <summary>
/// Dispatches every UIA selection probe onto one dedicated, long-lived worker
/// thread instead of the thread pool (task M2-4C, P0-C1).
/// </summary>
/// <remarks>
/// <para>
/// Why a dedicated thread and why MTA: a UIA client call is an MTA-friendly COM
/// round trip (UiaSelectionProbe's own header documents that an STA caller pays
/// for marshalling on every call), and the pool is exactly where the previous
/// design left abandoned probes behind - threads that could not be recalled
/// while a provider kept them blocked. One named, long-lived worker makes the
/// cost observable (queue depth, worker alive) instead of scattered over an
/// anonymous pool, and <see cref="UiaCircuitGate"/> (P0-C2) stops new work from
/// queuing behind a wedged provider at all.
/// </para>
/// <para>
/// The worker runs a plain loop over a blocking queue. A probe handed in while
/// the worker is still inside a previous (wedged) call is NOT queued forever:
/// the caller's deadline applies from dispatch, and on expiry the probe is
/// recorded as abandoned exactly as before - but the queue never grows without
/// bound, because the breaker (C2) closes the intake before that.
/// </para>
/// <para>
/// The thread is created lazily on first use, marked background (the process
/// must not be kept alive by it), and named so a dump reader can find it
/// immediately.
/// </para>
/// </remarks>
public static class UiaProbeDispatch
{
    /// <summary>The production probe entry, as used before P0-C; kept public for tests.</summary>
    public static SelectionProbeDetail DefaultProbe(IntPtr hwnd) =>
        UiaSelectionProbe.TryGetSelectionDetail(hwnd, UiaSelectionProbe.DefaultTimeout, CancellationToken.None);

    /// <summary>
    /// The probe the worker loop executes. Production always uses
    /// <see cref="DefaultProbe"/>; tests inject a stand-in to observe which
    /// thread runs it and to simulate a wedged provider. Internal for the
    /// Platform test suite only.
    /// </summary>
    internal static Func<IntPtr, SelectionProbeDetail> WorkerProbe { get; set; } = DefaultProbe;

    private static readonly object Gate = new();
    private static Worker? _worker;

    /// <summary>Observability: whether the dedicated worker exists right now.</summary>
    public static bool WorkerAlive
    {
        get
        {
            lock (Gate)
            {
                return _worker is { Alive: true };
            }
        }
    }

    /// <summary>Observability: how many probes were handed to the worker in total.</summary>
    public static long DispatchedCount
    {
        get
        {
            lock (Gate)
            {
                return _worker?.Dispatched ?? 0;
            }
        }
    }

    /// <summary>Observability: probes abandoned after their caller's deadline.</summary>
    public static long AbandonedCount
    {
        get
        {
            lock (Gate)
            {
                return _worker?.Abandoned ?? 0;
            }
        }
    }

    /// <summary>
    /// Runs one probe on the dedicated worker with the caller's deadline.
    /// Falls back to an inline call (which may use the pool inside
    /// <see cref="UiaSelectionProbe"/>) only when the worker itself is gone.
    /// </summary>
    public static SelectionProbeDetail Run(IntPtr hwnd)
    {
        Worker? worker;
        lock (Gate)
        {
            worker = _worker ??= new Worker();
        }

        return worker.Run(hwnd);
    }

    /// <summary>Test seam: drops the worker so a later call starts a fresh one.</summary>
    internal static void ResetWorkerForTests()
    {
        lock (Gate)
        {
            _worker?.Shutdown();
            _worker = null;
        }
    }

    private sealed class Worker
    {
        private readonly BlockingCollection<(IntPtr Hwnd, TaskCompletionSource<SelectionProbeDetail> Reply)> _queue = new(4);
        private readonly Thread _thread;
        private long _dispatched;
        private long _abandoned;
        private volatile bool _shutdown;

        public Worker()
        {
            _thread = new Thread(Loop)
            {
                IsBackground = true,
                Name = "clipsprite-uia-worker",
            };
            // MTA: UIA client calls are cheapest from an MTA thread, and this
            // thread exists to make COM round trips, not to host windows.
            // Documented per the task book's "STA or MTA choice" requirement.
            _thread.SetApartmentState(ApartmentState.MTA);
            _thread.Start();
        }

        public bool Alive => _thread.IsAlive;

        public long Dispatched => Interlocked.Read(ref _dispatched);

        public long Abandoned => Interlocked.Read(ref _abandoned);

        public SelectionProbeDetail Run(IntPtr hwnd)
        {
            if (_shutdown || _queue.IsAddingCompleted)
            {
                return DefaultProbe(hwnd);
            }

            var reply = new TaskCompletionSource<SelectionProbeDetail>(
                TaskCreationOptions.RunContinuationsAsynchronously);
            Interlocked.Increment(ref _dispatched);

            try
            {
                _queue.Add((hwnd, reply));
            }
            catch (InvalidOperationException)
            {
                // The worker stopped between the checks and the add: run inline
                // rather than fail a probe that the breaker has not stopped.
                return DefaultProbe(hwnd);
            }

            // The caller's deadline. On expiry: count as abandoned and walk
            // away - the reply task is dropped, not awaited (waiting is what
            // the deadline just refused to do).
            if (reply.Task.Wait(2 * UiaSelectionProbe.DefaultTimeout))
            {
                return reply.Task.Result;
            }

            Interlocked.Increment(ref _abandoned);
            _ = reply.Task.ContinueWith(
                static abandoned => _ = abandoned.Exception,
                CancellationToken.None,
                TaskContinuationOptions.ExecuteSynchronously,
                TaskScheduler.Default);
            return SelectionProbeDetail.Empty("uia-worker-abandoned");
        }

        private void Loop()
        {
            foreach (var (hwnd, reply) in _queue.GetConsumingEnumerable())
            {
                SelectionProbeDetail detail;
                try
                {
                    detail = WorkerProbe(hwnd);
                }
                catch (Exception error)
                {
                    // The probe's own contract is never-throw, but the worker
                    // must survive anything anyway: a fault here becomes a
                    // failure detail, never a dead worker.
                    detail = SelectionProbeDetail.Empty("uia-worker-fault:" + error.GetType().Name);
                }

                _ = reply.TrySetResult(detail);
            }
        }

        public void Shutdown()
        {
            _shutdown = true;
            _queue.CompleteAdding();
            // No Join: the worker may be wedged inside a COM call - that is the
            // situation P0-C exists for. Background thread; the process exits
            // regardless.
        }
    }

    /// <summary>Formats a count for logs without allocating under low volume.</summary>
    internal static string DescribeCounts(long dispatched, long abandoned) =>
        string.Create(CultureInfo.InvariantCulture, $"uia: worker dispatched={dispatched} abandoned={abandoned}");
}
