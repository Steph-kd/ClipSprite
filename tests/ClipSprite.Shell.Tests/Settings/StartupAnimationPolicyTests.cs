using ClipSprite.Shell.Settings;
using Xunit;

namespace ClipSprite.Shell.Tests.Settings;

/// <summary>
/// Task M2-4H H-3: the opening animation is decided by the table, and the same
/// scenario always produces the same answer.
/// </summary>
public sealed class StartupAnimationPolicyTests
{
    /// <summary>The five scenarios the task book names, with their expected outcome.</summary>
    public static TheoryData<string, bool, bool, bool, bool, bool, string> Scenarios => new()
    {
        // name, restartedBySupervisor, autostart, userDisabled, isDiagnostic, play, reason
        { "manual", false, false, false, false, true, StartupAnimationPolicy.ReasonManual },
        { "supervisor-restart", true, false, false, false, false, StartupAnimationPolicy.ReasonSupervisorRestart },
        { "autostart", false, true, false, false, false, StartupAnimationPolicy.ReasonAutostart },
        { "disabled", false, false, true, false, false, StartupAnimationPolicy.ReasonDisabled },
        { "diagnostics", false, false, false, true, false, StartupAnimationPolicy.ReasonDiagnostics },
    };

    [Theory]
    [MemberData(nameof(Scenarios))]
    public void EachScenarioAlwaysProducesTheSameAnswer(
        string name,
        bool restartedBySupervisor,
        bool autostart,
        bool userDisabled,
        bool isDiagnostic,
        bool expectedPlay,
        string expectedReason)
    {
        Assert.False(string.IsNullOrWhiteSpace(name));

        // Ten runs per scenario, exactly as the task book asks: 10/10 identical.
        for (var run = 1; run <= 10; run++)
        {
            var decision = StartupAnimationPolicy.Decide(restartedBySupervisor, autostart, userDisabled, isDiagnostic);

            Assert.Equal(expectedPlay, decision.Play);
            Assert.Equal(expectedReason, decision.Reason);
        }
    }

    [Fact]
    public void OnlyAManualStartPlays()
    {
        Assert.True(StartupAnimationPolicy.Decide(false, false, false).Play);

        Assert.False(StartupAnimationPolicy.Decide(true, false, false).Play);
        Assert.False(StartupAnimationPolicy.Decide(false, true, false).Play);
        Assert.False(StartupAnimationPolicy.Decide(false, false, true).Play);
    }

    [Fact]
    public void ADiagnosticRunIsADiagnosticRun_evenWhenItWasAlsoASupervisorRestart()
    {
        var decision = StartupAnimationPolicy.Decide(true, true, true, isDiagnostic: true);

        Assert.False(decision.Play);
        Assert.Equal(StartupAnimationPolicy.ReasonDiagnostics, decision.Reason);
    }

    [Fact]
    public void ASupervisorRestartOutranksAutostart()
    {
        // Both are true when the app was started at boot and the supervisor
        // relaunched it: the restart is the reason worth logging, because it is
        // the one that explains the missing animation on a second launch.
        var decision = StartupAnimationPolicy.Decide(true, true, false);

        Assert.Equal(StartupAnimationPolicy.ReasonSupervisorRestart, decision.Reason);
    }

    [Fact]
    public void TheThreeArgumentOverloadNeverReportsDiagnostics()
    {
        Assert.Equal(
            StartupAnimationPolicy.ReasonManual,
            StartupAnimationPolicy.Decide(false, false, false).Reason);
    }

    [Fact]
    public void TheLogLineSaysPlayOrSkipAndTheReason()
    {
        Assert.Equal(
            "startup-animation: play reason=manual",
            StartupAnimationPolicy.Describe(StartupAnimationPolicy.Decide(false, false, false)));

        Assert.Equal(
            "startup-animation: skip reason=supervisor-restart",
            StartupAnimationPolicy.Describe(StartupAnimationPolicy.Decide(true, false, false)));
    }
}