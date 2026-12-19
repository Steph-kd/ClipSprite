using System.IO;
using ClipSprite.App.Feedback;
using ClipSprite.Capture;
using ClipSprite.Shell.Settings;
using ClipSprite.TestSupport;
using Xunit;

namespace ClipSprite.Shell.Tests.Feedback;

/// <summary>
/// Task M2-4G V1 evidence, kept as a live-trace test in M2-4H. The settings
/// sample is an in-window control; this test drives the real FeedbackHost and
/// writes the resulting placement trace so the source token is inspectable.
/// </summary>
/// <remarks>
/// The trace is written under the run's scratch root (F-1, M2-4I-R2). It used
/// to go into a closed task's evidence folder (<c>artifacts/audits/task-m2-4h/logs</c>),
/// which every later test run silently rewrote.
/// </remarks>
public sealed class PreviewCaptureEvidenceTests
{
    [Fact]
    public void V1_log_proves_a_capture_uses_a_real_placement_source()
    {
        var root = new DirectoryInfo(TestWorkspace.RepositoryRoot);
        var logs = Path.Combine(TestWorkspace.For("shell"), "m24h-v1");
        Directory.CreateDirectory(logs);

        var lines = new List<string>();
        var settings = SettingsDefaults.Current with
        {
            Feedback = new FeedbackSettings(HaloAnchor: "window", HaloEdges: "top,left"),
        };

        using var host = new FeedbackHost(
            () => settings,
            () => false,
            root.FullName,
            line => lines.Add(line));

        host.Handle(new CaptureEvent(
            CaptureDisposition.Captured,
            0,
            "m24g-v1-" + System.Guid.NewGuid().ToString("N"),
            "captured",
            12.5,
            FeedbackEligible: true,
            HasCopyIntent: true));

        File.WriteAllLines(Path.Combine(logs, "V1.log"), lines);

        // The host probes the live desktop, so which window is in front decides
        // whether the placement is skipped as a self-target before the real one
        // is attempted. Both orders are valid evidence; what must hold is that
        // exactly one real placement happened and it did not come from a preview.
        var placements = lines
            .Where(line => line.StartsWith("feedback: placement ", StringComparison.Ordinal))
            .ToList();

        var placement = Assert.Single(placements, line => line.Contains("mode=", StringComparison.Ordinal));
        Assert.DoesNotContain("source=preview", placement, StringComparison.Ordinal);
        Assert.DoesNotContain("source=preview-window", placement, StringComparison.Ordinal);
        Assert.Contains("source=", placement, StringComparison.Ordinal);
        Assert.All(
            placements.Where(line => !line.Contains("mode=", StringComparison.Ordinal)),
            skipped => Assert.Contains("reason=self-target", skipped, StringComparison.Ordinal));
        Assert.DoesNotContain(lines, line => line.StartsWith("feedback: preview ", StringComparison.Ordinal));
    }
}
