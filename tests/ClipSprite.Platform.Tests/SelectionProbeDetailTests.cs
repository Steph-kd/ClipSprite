using System.Diagnostics;
using ClipSprite.Platform.Windows.Uia;
using Xunit;

namespace ClipSprite.Platform.Tests;

/// <summary>
/// The detail-bearing probe: what it reports when it cannot measure, and the
/// contract that a failed probe never carries a rectangle.
/// </summary>
/// <remarks>
/// <para>
/// The union-of-rectangles rule itself is exercised against a live TextBox by
/// the spike's multi-line case, which this project cannot host. What is checked
/// here are the invariants every caller relies on regardless of which provider
/// answered.
/// </para>
/// <para>
/// Task 0.2B-2R rework: the projection from a detail to a rectangle used to be
/// testable only by running the probe twice and comparing the two failure
/// reasons. That made the test depend on the environment answering the same way
/// twice - the independent audit caught it failing with
/// <c>element-not-available</c> expected and <c>timeout</c> observed. The
/// projection is now a pure function (<see cref="UiaSelectionProbe.ToSelectionProbeResult"/>)
/// and is tested against constructed details; what remains probe-dependent is
/// asserted only as the bounded-return contract, which holds whatever the
/// provider answers.
/// </para>
/// </remarks>
public class SelectionProbeDetailTests
{
    /// <summary>A window handle that resolves to no window on any normal machine.</summary>
    private static IntPtr BogusHwnd => new(0x0000BAD0);

    /// <summary>The probe budget every call below uses.</summary>
    private static TimeSpan Budget => TimeSpan.FromMilliseconds(150);

    /// <summary>
    /// How long a probe may take before the bounded-return contract is broken:
    /// the budget plus a generous allowance for thread-pool scheduling.
    /// </summary>
    private const int ReturnAllowanceMs = 400;

    /// <summary>
    /// The failure tokens a probe of a bogus window is allowed to produce. Which
    /// one it produces is the environment's business; every one of them is a
    /// bounded, geometry-free failure.
    /// </summary>
    private static bool IsAllowedBogusHwndReason(string? reason) =>
        reason is "element-not-available" or "timeout"
        || (reason is not null
            && (reason.StartsWith("com:", StringComparison.Ordinal)
                || reason.StartsWith("probe-exception:", StringComparison.Ordinal)));

    [Fact]
    public void A_null_window_yields_no_detail()
    {
        var detail = UiaSelectionProbe.TryGetSelectionDetail(
            IntPtr.Zero,
            TimeSpan.FromMilliseconds(150),
            CancellationToken.None);

        Assert.False(detail.Found);
        Assert.Equal("null-hwnd", detail.FailureReason);
        Assert.Empty(detail.Rectangles);
        Assert.Equal(0.0, detail.UnionHeight);
    }

    [Fact]
    public void A_cancelled_probe_reports_cancelled_and_no_geometry()
    {
        using var source = new CancellationTokenSource();
        source.Cancel();

        var detail = UiaSelectionProbe.TryGetSelectionDetail(
            BogusHwnd,
            TimeSpan.FromMilliseconds(150),
            source.Token);

        Assert.False(detail.Found);
        Assert.Equal("cancelled", detail.FailureReason);
        Assert.Empty(detail.Rectangles);
    }

    [Fact]
    public void A_failed_detail_never_carries_geometry()
    {
        var detail = UiaSelectionProbe.TryGetSelectionDetail(
            BogusHwnd,
            TimeSpan.FromMilliseconds(150),
            CancellationToken.None);

        Assert.False(detail.Found);
        Assert.NotNull(detail.FailureReason);
        Assert.Equal(0.0, detail.UnionLeft);
        Assert.Equal(0.0, detail.UnionTop);
        Assert.Equal(0.0, detail.UnionWidth);
        Assert.Equal(0.0, detail.UnionHeight);
    }

    [Fact]
    public void Empty_carries_the_reason_and_nothing_else()
    {
        var detail = SelectionProbeDetail.Empty("timeout");

        Assert.False(detail.Found);
        Assert.Equal("timeout", detail.FailureReason);
        Assert.Empty(detail.Rectangles);
        Assert.Null(detail.FontSizePoints);
        Assert.Null(detail.LineCount);
        Assert.Null(detail.ElementHeight);
        Assert.False(detail.Degenerate);
    }

    [Fact]
    public void The_projection_maps_null_window_and_timeout_reasons_verbatim()
    {
        // The rect entry point is a pure projection of the detail entry point, so
        // the reason must survive unchanged - for a real probe failure and for a
        // hand-built one alike.
        foreach (var reason in new[] { "null-hwnd", "cancelled", "element-not-available", "timeout" })
        {
            var projected = UiaSelectionProbe.ToSelectionProbeResult(SelectionProbeDetail.Empty(reason));

            Assert.False(projected.Found);
            Assert.Equal(reason, projected.FailureReason);
            Assert.Equal(0, projected.Left);
            Assert.Equal(0, projected.Top);
            Assert.Equal(0, projected.Width);
            Assert.Equal(0, projected.Height);
        }
    }

    [Fact]
    public void The_projection_keeps_the_timeout_detail_free_of_geometry()
    {
        var projected = UiaSelectionProbe.ToSelectionProbeResult(SelectionProbeDetail.Empty("timeout"));

        Assert.False(projected.Found);
        Assert.Equal("timeout", projected.FailureReason);
        Assert.Equal(0, projected.Left);
        Assert.Equal(0, projected.Top);
        Assert.Equal(0, projected.Width);
        Assert.Equal(0, projected.Height);
        Assert.Equal("uia", projected.Source);
    }

    [Fact]
    public void The_projection_rounds_each_edge_away_from_zero()
    {
        // UIA hands out fractional edges; the rectangle form is integral. The
        // rule is round-half-away-from-zero on every edge, including negative
        // coordinates on a monitor that sits left of the primary.
        var detail = new SelectionProbeDetail(
            Found: true,
            Source: "uia-textpattern",
            ElapsedMicroseconds: 4242,
            FailureReason: null,
            Rectangles: [new SelectionRect(10.5, -10.5, 2.5, 3.4)],
            UnionLeft: 10.5,
            UnionTop: -10.5,
            UnionWidth: 2.5,
            UnionHeight: 3.4,
            FontSizePoints: null,
            LineCount: null,
            LineCountSource: "test",
            ElementHeight: null,
            Degenerate: false);

        var projected = UiaSelectionProbe.ToSelectionProbeResult(detail);

        Assert.True(projected.Found);
        Assert.Null(projected.FailureReason);
        Assert.Equal(11, projected.Left);    // 10.5 -> 11, away from zero
        Assert.Equal(-11, projected.Top);    // -10.5 -> -11, away from zero
        Assert.Equal(3, projected.Width);    // 2.5 -> 3
        Assert.Equal(3, projected.Height);   // 3.4 -> 3
        Assert.Equal("uia-textpattern", projected.Source);
        Assert.Equal(4242, projected.ElapsedMicroseconds);
    }

    [Fact]
    public void The_rect_entry_point_agrees_with_the_detail_entry_point()
    {
        // Both read the same probe; the rectangle form must not drift from the
        // detail form, because production code uses one and the spike the other.
        // This asserts the shape of that agreement. It deliberately does not
        // assert that two independent probes report the same failure reason:
        // whether a bogus window answers "element-not-available" or "timeout" is
        // a property of this machine at this moment, not of the code under test.
        var rectStopwatch = Stopwatch.StartNew();
        var rect = UiaSelectionProbe.TryGetSelectionRect(BogusHwnd, Budget, CancellationToken.None);
        rectStopwatch.Stop();

        var detailStopwatch = Stopwatch.StartNew();
        var detail = UiaSelectionProbe.TryGetSelectionDetail(BogusHwnd, Budget, CancellationToken.None);
        detailStopwatch.Stop();

        Assert.True(
            rectStopwatch.ElapsedMilliseconds < ReturnAllowanceMs,
            $"rect probe took {rectStopwatch.ElapsedMilliseconds} ms");
        Assert.True(
            detailStopwatch.ElapsedMilliseconds < ReturnAllowanceMs,
            $"detail probe took {detailStopwatch.ElapsedMilliseconds} ms");

        Assert.False(rect.Found);
        Assert.False(detail.Found);

        Assert.True(
            IsAllowedBogusHwndReason(rect.FailureReason),
            $"unexpected rect failure reason '{rect.FailureReason}'");
        Assert.True(
            IsAllowedBogusHwndReason(detail.FailureReason),
            $"unexpected detail failure reason '{detail.FailureReason}'");

        // Whatever each probe answered, neither may carry geometry, and the
        // rectangle form must be the rounded detail form.
        Assert.Equal(0, rect.Left);
        Assert.Equal(0, rect.Top);
        Assert.Equal(0, rect.Width);
        Assert.Equal(0, rect.Height);
        Assert.Equal((int)Math.Round(detail.UnionLeft, MidpointRounding.AwayFromZero), rect.Left);
        Assert.Equal((int)Math.Round(detail.UnionTop, MidpointRounding.AwayFromZero), rect.Top);
        Assert.Equal((int)Math.Round(detail.UnionWidth, MidpointRounding.AwayFromZero), rect.Width);
        Assert.Equal((int)Math.Round(detail.UnionHeight, MidpointRounding.AwayFromZero), rect.Height);
        Assert.Equal(detail.Source, rect.Source);
    }

    [Fact]
    public void A_probe_on_a_bogus_window_still_returns_within_its_budget()
    {
        var stopwatch = Stopwatch.StartNew();

        _ = UiaSelectionProbe.TryGetSelectionDetail(
            new IntPtr(-1),
            Budget,
            CancellationToken.None);

        stopwatch.Stop();

        // The provider lookup may take the whole budget, but never more plus a
        // generous scheduling allowance.
        Assert.True(stopwatch.ElapsedMilliseconds < ReturnAllowanceMs, $"probe took {stopwatch.ElapsedMilliseconds} ms");
    }

    [Fact]
    public void Fifty_probes_on_a_bogus_window_all_return_bounded_and_throw_nothing()
    {
        // The contract this test defends is "bounded return, no exception", not
        // "a particular failure reason". Repeating the probe 50 times is the
        // point: a reason-dependent test would be a coin flip, while "the call
        // always comes back and never throws" must hold on every iteration.
        const int iterations = 50;

        var failures = new List<string>();
        var slowest = 0L;
        var reasons = new Dictionary<string, int>(StringComparer.Ordinal);

        for (var i = 0; i < iterations; i++)
        {
            var stopwatch = Stopwatch.StartNew();
            SelectionProbeDetail detail;

            try
            {
                detail = UiaSelectionProbe.TryGetSelectionDetail(BogusHwnd, Budget, CancellationToken.None);
            }
            catch (Exception ex)
            {
                failures.Add($"iteration {i}: threw {ex.GetType().Name}");
                continue;
            }
            finally
            {
                stopwatch.Stop();
            }

            if (stopwatch.ElapsedMilliseconds > slowest)
            {
                slowest = stopwatch.ElapsedMilliseconds;
            }

            if (stopwatch.ElapsedMilliseconds >= ReturnAllowanceMs)
            {
                failures.Add($"iteration {i}: took {stopwatch.ElapsedMilliseconds} ms");
            }

            if (detail.Found)
            {
                failures.Add($"iteration {i}: reported a selection on a bogus window");
            }

            if (detail.UnionLeft != 0 || detail.UnionTop != 0 || detail.UnionWidth != 0 || detail.UnionHeight != 0)
            {
                failures.Add($"iteration {i}: carried geometry");
            }

            var key = detail.FailureReason ?? "(none)";
            reasons[key] = reasons.TryGetValue(key, out var seen) ? seen + 1 : 1;
        }

        Assert.True(
            failures.Count == 0,
            $"{failures.Count}/{iterations} iterations broke the bounded-return contract: "
            + string.Join("; ", failures)
            + $"; slowest={slowest} ms; reasons=[{string.Join(", ", reasons.Select(p => $"{p.Key}={p.Value}"))}]");

        Assert.Equal(iterations, reasons.Values.Sum());
    }
}
