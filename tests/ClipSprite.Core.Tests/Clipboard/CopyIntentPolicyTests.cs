using ClipSprite.Core.Clipboard;
using Xunit;

namespace ClipSprite.Core.Tests.Clipboard;

public sealed class CopyIntentPolicyTests
{
    private const long Now = 10_000;

    private static CopyIntentObservation Observation(
        long lastCtrlC = 0,
        long lastCtrlX = 0,
        bool hookAvailable = true,
        bool foregroundOwnsClipboard = false,
        long now = Now) =>
        new(now, lastCtrlC, lastCtrlX, hookAvailable, foregroundOwnsClipboard);

    // --- Strict: the 500 ms boundary ---------------------------------------

    [Fact]
    public void StrictWithCtrlCAtZeroMillisecondsHasIntent()
        => Assert.True(CopyIntentPolicy.HasIntent(CopyIntentMode.Strict, Observation(lastCtrlC: Now)));

    [Fact]
    public void StrictWithCtrlCAt499MillisecondsHasIntent()
        => Assert.True(CopyIntentPolicy.HasIntent(CopyIntentMode.Strict, Observation(lastCtrlC: Now - 499)));

    [Fact]
    public void StrictWithCtrlCAt500MillisecondsHasIntent()
        => Assert.True(CopyIntentPolicy.HasIntent(CopyIntentMode.Strict, Observation(lastCtrlC: Now - 500)));

    [Fact]
    public void StrictWithCtrlCAt501MillisecondsHasNoIntent()
        => Assert.False(CopyIntentPolicy.HasIntent(CopyIntentMode.Strict, Observation(lastCtrlC: Now - 501)));

    [Fact]
    public void StrictWithCtrlXAloneHasIntent()
    {
        var observation = Observation(lastCtrlX: Now - 120);

        Assert.True(CopyIntentPolicy.HasIntent(CopyIntentMode.Strict, observation));
        Assert.Equal("ctrl-x", CopyIntentPolicy.Describe(CopyIntentMode.Strict, observation));
    }

    [Fact]
    public void StrictReportsTheNewestChord()
    {
        var observation = Observation(lastCtrlC: Now - 400, lastCtrlX: Now - 80);

        Assert.Equal("ctrl-x", CopyIntentPolicy.Describe(CopyIntentMode.Strict, observation));
        Assert.Equal(80, CopyIntentPolicy.AgeMs(observation));
    }

    [Fact]
    public void StrictWithNoChordHasNoIntentAndSaysWindowExpired()
    {
        var observation = Observation();

        Assert.False(CopyIntentPolicy.HasIntent(CopyIntentMode.Strict, observation));
        Assert.Equal("no-intent:window-expired", CopyIntentPolicy.Describe(CopyIntentMode.Strict, observation));
    }

    // --- Strict: no hook means no intent -----------------------------------

    [Fact]
    public void StrictWithoutHookHasNoIntentEvenWithAFreshChord()
    {
        // The strongest form of the rule: an unobservable Ctrl+C is no evidence.
        var observation = Observation(lastCtrlC: Now, hookAvailable: false);

        Assert.False(CopyIntentPolicy.HasIntent(CopyIntentMode.Strict, observation));
        Assert.Equal("no-intent:hook-unavailable", CopyIntentPolicy.Describe(CopyIntentMode.Strict, observation));
    }

    [Fact]
    public void StrictWithoutHookIgnoresForegroundOwnership()
    {
        var observation = Observation(hookAvailable: false, foregroundOwnsClipboard: true);

        Assert.False(CopyIntentPolicy.HasIntent(CopyIntentMode.Strict, observation));
    }

    // --- Loose -------------------------------------------------------------

    [Fact]
    public void LooseWithoutHookAcceptsTheForegroundOwner()
    {
        var observation = Observation(hookAvailable: false, foregroundOwnsClipboard: true);

        Assert.True(CopyIntentPolicy.HasIntent(CopyIntentMode.Loose, observation));
        Assert.Equal("loose:foreground-owns", CopyIntentPolicy.Describe(CopyIntentMode.Loose, observation));
    }

    [Fact]
    public void LooseStillNeedsSomeEvidence()
    {
        var observation = Observation(hookAvailable: true, foregroundOwnsClipboard: false);

        Assert.False(CopyIntentPolicy.HasIntent(CopyIntentMode.Loose, observation));
        Assert.Equal("no-intent:window-expired", CopyIntentPolicy.Describe(CopyIntentMode.Loose, observation));
    }

    [Fact]
    public void LooseWithoutHookAndWithoutForegroundOwnershipIsIntentless()
    {
        var observation = Observation(hookAvailable: false, foregroundOwnsClipboard: false);

        Assert.False(CopyIntentPolicy.HasIntent(CopyIntentMode.Loose, observation));
        Assert.Equal("no-intent:hook-unavailable", CopyIntentPolicy.Describe(CopyIntentMode.Loose, observation));
    }

    [Fact]
    public void LooseKeepsTheStrictRuleToo()
    {
        var observation = Observation(lastCtrlC: Now - 30, foregroundOwnsClipboard: false);

        Assert.True(CopyIntentPolicy.HasIntent(CopyIntentMode.Loose, observation));
        Assert.Equal("ctrl-c", CopyIntentPolicy.Describe(CopyIntentMode.Loose, observation));
    }

    // --- Bad samples -------------------------------------------------------

    [Fact]
    public void AnUndefinedModeBehavesAsStrict()
    {
        var observation = Observation(lastCtrlC: Now, foregroundOwnsClipboard: false);

        // Strict says yes here, so this alone does not prove the fallback; the
        // case that does is the foreground-owned observation with no chord.
        Assert.True(CopyIntentPolicy.HasIntent((CopyIntentMode)99, observation));
        Assert.False(CopyIntentPolicy.HasIntent(
            (CopyIntentMode)99,
            Observation(foregroundOwnsClipboard: true)));
    }

    [Fact]
    public void AChordFromTheFutureIsIgnored()
    {
        var observation = Observation(lastCtrlC: Now + 5);

        Assert.False(CopyIntentPolicy.HasIntent(CopyIntentMode.Strict, observation));
        Assert.Equal(-1, CopyIntentPolicy.AgeMs(observation));
    }

    [Fact]
    public void AZeroTickMeansNeverSeen()
    {
        Assert.False(CopyIntentPolicy.HasIntent(CopyIntentMode.Strict, Observation()));
        Assert.Equal(-1, CopyIntentPolicy.AgeMs(Observation()));
    }

    // --- Config token ------------------------------------------------------

    [Theory]
    [InlineData("strict", CopyIntentMode.Strict)]
    [InlineData("STRICT", CopyIntentMode.Strict)]
    [InlineData("loose", CopyIntentMode.Loose)]
    [InlineData("Loose", CopyIntentMode.Loose)]
    [InlineData("loos", CopyIntentMode.Strict)]
    [InlineData("", CopyIntentMode.Strict)]
    [InlineData(null, CopyIntentMode.Strict)]
    public void ParseModeFallsBackToStrict(string? text, CopyIntentMode expected)
        => Assert.Equal(expected, CopyIntentPolicy.ParseMode(text));

    [Theory]
    [InlineData(CopyIntentMode.Strict, "strict")]
    [InlineData(CopyIntentMode.Loose, "loose")]
    [InlineData((CopyIntentMode)42, "strict")]
    public void FormatModeRoundTrips(CopyIntentMode mode, string expected)
    {
        Assert.Equal(expected, CopyIntentPolicy.FormatMode(mode));
        Assert.Equal(
            mode == CopyIntentMode.Loose ? CopyIntentMode.Loose : CopyIntentMode.Strict,
            CopyIntentPolicy.ParseMode(CopyIntentPolicy.FormatMode(mode)));
    }

    [Fact]
    public void TheWindowConstantIsTheDocumentedOne()
        => Assert.Equal(500, CopyIntentPolicy.IntentWindowMs);
}
