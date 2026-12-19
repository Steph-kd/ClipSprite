using ClipSprite.Platform.Windows.Uia;
using Xunit;

namespace ClipSprite.Platform.Tests;

/// <summary>
/// TASK-M2-4C P0-C1 acceptance: every UIA selection probe runs on ONE
/// dedicated, named, long-lived background thread - never on the thread pool,
/// never on the UI thread. The worker is observable (alive, dispatched,
/// abandoned) and a wedged probe does not wedge the caller: the caller's
/// deadline applies and the probe is recorded as abandoned.
/// </summary>
/// <remarks>
/// <see cref="UiaProbeDispatch.WorkerProbe"/> is the injection seam: each test
/// replaces the worker's probe with a stand-in that records the thread it ran
/// on (and optionally blocks), so the tests observe the dispatch machinery
/// itself without any real UIA/COM involvement.
/// </remarks>
public sealed class UiaProbeDispatchTests
{
    [Fact]
    public void Run_ExecutesOnOneDedicatedWorkerThread_NotOnTheCallerThread()
    {
        UiaProbeDispatch.ResetWorkerForTests();
        try
        {
            int callerThreadId = Environment.CurrentManagedThreadId;
            int? workerThreadId = null;
            string? workerThreadName = null;
            var apartment = default(ApartmentState);

            UiaProbeDispatch.WorkerProbe = _ =>
            {
                workerThreadId = Environment.CurrentManagedThreadId;
                workerThreadName = Thread.CurrentThread.Name;
                apartment = Thread.CurrentThread.GetApartmentState();
                return SelectionProbeDetail.Empty("probe-ran");
            };

            var detail = UiaProbeDispatch.Run(IntPtr.Zero);

            Assert.Equal("probe-ran", detail.FailureReason);
            Assert.True(UiaProbeDispatch.WorkerAlive, "no dedicated worker thread was created");
            Assert.NotEqual(callerThreadId, workerThreadId);
            Assert.Equal("clipsprite-uia-worker", workerThreadName);
            Assert.Equal(ApartmentState.MTA, apartment);
            Assert.Equal(1, UiaProbeDispatch.DispatchedCount);
            Assert.Equal(0, UiaProbeDispatch.AbandonedCount);
        }
        finally
        {
            UiaProbeDispatch.ResetWorkerForTests();
        }
    }

    [Fact]
    public async Task Run_SecondAndThirdProbesReuseTheSameWorkerThread()
    {
        UiaProbeDispatch.ResetWorkerForTests();
        try
        {
            var threadIds = new List<int>();

            UiaProbeDispatch.WorkerProbe = _ =>
            {
                lock (threadIds)
                {
                    threadIds.Add(Environment.CurrentManagedThreadId);
                }

                return SelectionProbeDetail.Empty("probe-ran");
            };

            _ = UiaProbeDispatch.Run(IntPtr.Zero);
            _ = UiaProbeDispatch.Run(IntPtr.Zero);
            _ = UiaProbeDispatch.Run(IntPtr.Zero);

            Assert.Equal(3, UiaProbeDispatch.DispatchedCount);
            Assert.Equal(3, threadIds.Count);
            Assert.All(threadIds, id => Assert.Equal(threadIds[0], id));
            Assert.True(UiaProbeDispatch.WorkerAlive);

            await Task.Yield();
        }
        finally
        {
            UiaProbeDispatch.ResetWorkerForTests();
        }
    }

    [Fact]
    public void Run_AfterResetForTests_StartsAFreshWorker()
    {
        UiaProbeDispatch.ResetWorkerForTests();
        try
        {
            _ = UiaProbeDispatch.Run(IntPtr.Zero); // create worker #1
            UiaProbeDispatch.ResetWorkerForTests(); // drop it

            // The next call creates a fresh worker (the test seam's contract).
            // Production code never calls ResetWorkerForTests, so a shutdown
            // worker is replaced only on the next dispatch - which still
            // returns a detail rather than throwing.
            UiaProbeDispatch.WorkerProbe = _ => SelectionProbeDetail.Empty("fresh-worker");
            var detail = UiaProbeDispatch.Run(IntPtr.Zero);

            Assert.Equal("fresh-worker", detail.FailureReason);
            Assert.True(UiaProbeDispatch.WorkerAlive);
        }
        finally
        {
            UiaProbeDispatch.ResetWorkerForTests();
        }
    }

    [Fact]
    public void Run_WorkerProbeThrows_WorkerSurvivesAndReportsFault()
    {
        UiaProbeDispatch.ResetWorkerForTests();
        try
        {
            UiaProbeDispatch.WorkerProbe = _ => throw new InvalidOperationException("wedged provider");

            var first = UiaProbeDispatch.Run(IntPtr.Zero);
            Assert.False(first.Found);
            Assert.StartsWith("uia-worker-fault:", first.FailureReason);

            // The worker survived: the next probe runs normally.
            UiaProbeDispatch.WorkerProbe = _ => SelectionProbeDetail.Empty("probe-ran");
            var second = UiaProbeDispatch.Run(IntPtr.Zero);
            Assert.Equal("probe-ran", second.FailureReason);
            Assert.True(UiaProbeDispatch.WorkerAlive, "worker died from a probe fault");
        }
        finally
        {
            UiaProbeDispatch.ResetWorkerForTests();
        }
    }

    [Fact]
    public void Run_AWedgedProbe_ExpiresTheCallersDeadline_CountsAsAbandoned()
    {
        UiaProbeDispatch.ResetWorkerForTests();
        try
        {
            // The worker's stand-in wedges for longer than the caller's window.
            // 2 * DefaultTimeout is the dispatch deadline; DefaultTimeout is
            // 150 ms, so 900 ms wedged is comfortably past it while keeping the
            // whole test under a couple of seconds.
            UiaProbeDispatch.WorkerProbe = _ =>
            {
                Thread.Sleep(900);
                return SelectionProbeDetail.Empty("late");
            };

            var stopwatch = System.Diagnostics.Stopwatch.StartNew();
            var detail = UiaProbeDispatch.Run(IntPtr.Zero);
            stopwatch.Stop();

            // The caller walked away at the deadline, not at the probe's own
            // (longer) duration, and got the abandonment detail.
            Assert.Equal("uia-worker-abandoned", detail.FailureReason);
            Assert.True(
                stopwatch.ElapsedMilliseconds < 900,
                $"caller waited {stopwatch.ElapsedMilliseconds}ms - deadline not enforced");
            Assert.Equal(1, UiaProbeDispatch.AbandonedCount);
            Assert.Equal(1, UiaProbeDispatch.DispatchedCount);
        }
        finally
        {
            UiaProbeDispatch.ResetWorkerForTests();
        }
    }

    [Fact]
    public void DescribeCounts_FormatsTheLogLine()
    {
        Assert.Equal(
            "uia: worker dispatched=7 abandoned=2",
            UiaProbeDispatch.DescribeCounts(7, 2));
    }
}
