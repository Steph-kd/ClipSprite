using ClipSprite.Core.Diagnostics;
using Xunit;

namespace ClipSprite.Core.Tests;

/// <summary>
/// TASK-M2-4D: pure retention planning tests. All times are UTC instants;
/// boundaries follow the task book §4.2 (age strictly greater than maxAge
/// deletes; exactly-equal keeps; maxCount &lt;= 0 means 1; Other never deleted).
/// </summary>
public class DiagnosticsRetentionPolicyTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 16, 12, 0, 0, TimeSpan.Zero);

    private static DiagnosticsFileInfo File(
        string name, TimeSpan age, long bytes = 100, DiagnosticsFileKind kind = DiagnosticsFileKind.CrashDump)
    {
        return new DiagnosticsFileInfo(
            $@"C:\fake\diagnostics\{name}", name, bytes, Now - age, kind);
    }

    private static DiagnosticsRetentionOptions Options(
        bool enabled = true, int dumpAge = 7, int dumpCount = 10, int logAge = 14, int logCount = 30)
        => new(enabled, dumpAge, dumpCount, logAge, logCount);

    private static IEnumerable<DiagnosticsFileInfo> Dumps(params DiagnosticsFileInfo[] files)
        => files.Concat(Array.Empty<DiagnosticsFileInfo>());

    [Fact]
    public void ExactlySevenDaysOldDumpIsKept()
    {
        var files = Dumps(File("d1.dmp", TimeSpan.FromDays(7)));
        var plan = DiagnosticsRetentionPolicy.Plan(files, Now, Options());
        Assert.Empty(plan);
    }

    [Fact]
    public void SevenDaysAndOneSecondOldDumpIsDeleted()
    {
        var files = Dumps(File("d1.dmp", TimeSpan.FromDays(7) + TimeSpan.FromSeconds(1)));
        var plan = DiagnosticsRetentionPolicy.Plan(files, Now, Options());
        var decision = Assert.Single(plan);
        Assert.Equal(@"C:\fake\diagnostics\d1.dmp", decision.FullPath);
        Assert.Equal(DiagnosticsFileKind.CrashDump, decision.Kind);
        Assert.Equal(RetentionReason.OlderThanMaxAge, decision.Reason);
    }

    [Fact]
    public void OverCountDeletesOldestFirst()
    {
        // Largest age = oldest file: "oldest.dmp" (300s) goes first.
        var files = Dumps(
            File("oldest.dmp", TimeSpan.FromSeconds(300)),
            File("old.dmp", TimeSpan.FromSeconds(200)),
            File("newest.dmp", TimeSpan.FromSeconds(100)));
        var plan = DiagnosticsRetentionPolicy.Plan(files, Now, Options(dumpCount: 2));
        var decision = Assert.Single(plan);
        Assert.Equal(@"C:\fake\diagnostics\oldest.dmp", decision.FullPath);
        Assert.Equal(RetentionReason.ExceedsMaxCount, decision.Reason);
    }

    [Fact]
    public void LogAndDumpCountsAreIndependent()
    {
        var files = Dumps(
            File("l1.log", TimeSpan.FromSeconds(30), kind: DiagnosticsFileKind.Log),
            File("l2.log", TimeSpan.FromSeconds(20), kind: DiagnosticsFileKind.Log),
            File("l3.log", TimeSpan.FromSeconds(10), kind: DiagnosticsFileKind.Log),
            File("d1.dmp", TimeSpan.FromSeconds(5)));
        var plan = DiagnosticsRetentionPolicy.Plan(files, Now, Options(dumpCount: 10, logCount: 2));
        var decision = Assert.Single(plan);
        Assert.Equal(DiagnosticsFileKind.Log, decision.Kind);
        Assert.Contains("l1.log", decision.FullPath);
        Assert.DoesNotContain(plan, d => d.FullPath.Contains("d1.dmp"));
    }

    [Fact]
    public void OtherKindIsNeverAutoDeleted()
    {
        var files = Dumps(File("weird.bin", TimeSpan.FromDays(400), kind: DiagnosticsFileKind.Other));
        var plan = DiagnosticsRetentionPolicy.Plan(files, Now, Options());
        Assert.Empty(plan);
    }

    [Fact]
    public void DisabledRetentionDeletesNothing()
    {
        var files = Dumps(
            File("d1.dmp", TimeSpan.FromDays(400)),
            File("l1.log", TimeSpan.FromDays(400), kind: DiagnosticsFileKind.Log));
        var plan = DiagnosticsRetentionPolicy.Plan(files, Now, Options(enabled: false));
        Assert.Empty(plan);
    }

    [Fact]
    public void MaxCountZeroStillKeepsTheNewest()
    {
        var files = Dumps(
            File("old.dmp", TimeSpan.FromSeconds(200)),
            File("newest.dmp", TimeSpan.FromSeconds(100)));
        var plan = DiagnosticsRetentionPolicy.Plan(files, Now, Options(dumpCount: 0));
        var decision = Assert.Single(plan);
        Assert.Equal(@"C:\fake\diagnostics\old.dmp", decision.FullPath);
    }

    [Fact]
    public void MaxCountOneWithSingleFileDeletesNothing()
    {
        var files = Dumps(File("only.dmp", TimeSpan.FromSeconds(10)));
        var plan = DiagnosticsRetentionPolicy.Plan(files, Now, Options(dumpCount: 1));
        Assert.Empty(plan);
    }

    [Fact]
    public void PlanIsDeterministicAndUnique()
    {
        var files = Dumps(
            File("a.dmp", TimeSpan.FromDays(8)),
            File("b.dmp", TimeSpan.FromDays(8)),
            File("c.log", TimeSpan.FromDays(20), kind: DiagnosticsFileKind.Log),
            File("c.log", TimeSpan.FromDays(20), kind: DiagnosticsFileKind.Log)); // duplicate input entry
        var p1 = DiagnosticsRetentionPolicy.Plan(files, Now, Options());
        var p2 = DiagnosticsRetentionPolicy.Plan(files, Now, Options());

        Assert.Equal(p1, p2);
        Assert.Equal(p1.Select(d => d.FullPath).Distinct(StringComparer.OrdinalIgnoreCase).Count(), p1.Count);
        // Order: Kind ascending (CrashDump=0 before Log=1), then LastWriteUtc, then FullPath ordinal.
        Assert.Equal(DiagnosticsFileKind.CrashDump, p1[0].Kind);
        Assert.Equal(DiagnosticsFileKind.Log, p1[^1].Kind);
        var dumps = p1.Where(d => d.Kind == DiagnosticsFileKind.CrashDump).Select(d => d.FullPath).ToList();
        Assert.Equal(dumps.OrderBy(p => p, StringComparer.Ordinal), dumps);
    }

    [Fact]
    public void AgeDeletedFileDoesNotAlsoCountTowardMaxCount()
    {
        // 11 old dumps (all beyond maxAge): all deleted by age; count rule must
        // not double-report any of them.
        var files = Dumps(Enumerable.Range(0, 11)
            .Select(i => File($"d{i:D2}.dmp", TimeSpan.FromDays(30) - TimeSpan.FromSeconds(i))).ToArray());
        var plan = DiagnosticsRetentionPolicy.Plan(files, Now, Options(dumpAge: 7, dumpCount: 3));
        Assert.Equal(11, plan.Count);
        Assert.All(plan, d => Assert.Equal(RetentionReason.OlderThanMaxAge, d.Reason));
    }

    [Fact]
    public void CountRuleKeepsNewestEvenWhenOlderThanMaxAgeIsAbsorbed()
    {
        // Mixed: 3 beyond age (deleted by age), 5 fresh with maxCount=4 →
        // exactly the oldest fresh one is deleted by count.
        var files = Dumps(
            File("old0.dmp", TimeSpan.FromDays(30)),
            File("old1.dmp", TimeSpan.FromDays(30) - TimeSpan.FromSeconds(1)),
            File("old2.dmp", TimeSpan.FromDays(30) - TimeSpan.FromSeconds(2)),
            File("new0.dmp", TimeSpan.FromSeconds(50)),
            File("new1.dmp", TimeSpan.FromSeconds(40)),
            File("new2.dmp", TimeSpan.FromSeconds(30)),
            File("new3.dmp", TimeSpan.FromSeconds(20)),
            File("new4.dmp", TimeSpan.FromSeconds(10)));
        var plan = DiagnosticsRetentionPolicy.Plan(files, Now, Options(dumpAge: 7, dumpCount: 4));
        Assert.Equal(4, plan.Count);
        Assert.Equal(3, plan.Count(d => d.Reason == RetentionReason.OlderThanMaxAge));
        var byCount = plan.Single(d => d.Reason == RetentionReason.ExceedsMaxCount);
        Assert.Contains("new0.dmp", byCount.FullPath);
    }

    [Fact]
    public void EmptyInputYieldsEmptyPlan()
    {
        Assert.Empty(DiagnosticsRetentionPolicy.Plan(Array.Empty<DiagnosticsFileInfo>(), Now, Options()));
    }

    [Fact]
    public void ExactlyLogMaxAgeIsKept()
    {
        var files = Dumps(File("l1.log", TimeSpan.FromDays(14), kind: DiagnosticsFileKind.Log));
        var plan = DiagnosticsRetentionPolicy.Plan(files, Now, Options());
        Assert.Empty(plan);
    }
}
