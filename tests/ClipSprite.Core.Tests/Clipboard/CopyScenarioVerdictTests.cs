using ClipSprite.Core.Clipboard;
using Xunit;

namespace ClipSprite.Core.Tests;

/// <summary>
/// The pass criteria for S2a (synthetic WM_COPY) and S2b (human Ctrl+C) live in
/// <see cref="CopyScenarioVerdict"/> as pure functions, so the spike and any future
/// driver must agree on the same verdict. These tests pin the criteria down.
/// </summary>
/// <remarks>
/// The reason strings are the informative "name=actual!=expected" form the
/// implementation emits, so a failing run's summary explains itself without the
/// reader having to look up a token (this is how the first S2a attempt was
/// diagnosed). Each case is also arranged so its inputs leave exactly one
/// criterion unsatisfied - the checks run in a fixed order, so a case that
/// breaks two of them would only ever exercise the earlier one.
/// </remarks>
public class CopyScenarioVerdictTests
{
    // S2a - synthetic WM_COPY -------------------------------------------------

    [Fact]
    public void Synthetic_AllCriteriaMet_Passes()
    {
        var verdict = CopyScenarioVerdict.EvaluateSynthetic(
            iterations: 20, updates: 20, textMatches: 20, duplicateUpdateGroups: 0,
            ctrlCSources: 0, wmCopySources: 20, errors: 0);

        Assert.True(verdict.Pass);
        Assert.Equal("synthetic-copy-criteria-met", verdict.Reason);
    }

    [Fact]
    public void Synthetic_OneCtrlCSource_Fails()
    {
        // A keystroke mixed into a WM_COPY run means the stimulus label no
        // longer matches what actually produced the clipboard write.
        var verdict = CopyScenarioVerdict.EvaluateSynthetic(
            iterations: 20, updates: 20, textMatches: 20, duplicateUpdateGroups: 0,
            ctrlCSources: 1, wmCopySources: 20, errors: 0);

        Assert.False(verdict.Pass);
        Assert.Equal("ctrlCSources=1!=0", verdict.Reason);
    }

    [Fact]
    public void Synthetic_OneWmCopySourceMissing_Fails()
    {
        // Fewer WM_COPY writes than iterations: some copy never happened.
        var verdict = CopyScenarioVerdict.EvaluateSynthetic(
            iterations: 20, updates: 20, textMatches: 20, duplicateUpdateGroups: 0,
            ctrlCSources: 0, wmCopySources: 19, errors: 0);

        Assert.False(verdict.Pass);
        Assert.Equal("wmCopySources=19!=20", verdict.Reason);
    }

    [Fact]
    public void Synthetic_MissingOneNotification_Fails()
    {
        var verdict = CopyScenarioVerdict.EvaluateSynthetic(
            iterations: 20, updates: 19, textMatches: 20, duplicateUpdateGroups: 0,
            ctrlCSources: 0, wmCopySources: 20, errors: 0);

        Assert.False(verdict.Pass);
        Assert.Equal("updates=19!=20", verdict.Reason);
    }

    [Fact]
    public void Synthetic_DuplicateNotificationGroup_Fails()
    {
        var verdict = CopyScenarioVerdict.EvaluateSynthetic(
            iterations: 20, updates: 20, textMatches: 20, duplicateUpdateGroups: 1,
            ctrlCSources: 0, wmCopySources: 20, errors: 0);

        Assert.False(verdict.Pass);
        Assert.Equal("duplicateUpdateGroups=1!=0", verdict.Reason);
    }

    [Fact]
    public void Synthetic_TextMismatch_Fails()
    {
        var verdict = CopyScenarioVerdict.EvaluateSynthetic(
            iterations: 20, updates: 20, textMatches: 19, duplicateUpdateGroups: 0,
            ctrlCSources: 0, wmCopySources: 20, errors: 0);

        Assert.False(verdict.Pass);
        Assert.Equal("textMatches=19!=20", verdict.Reason);
    }

    [Fact]
    public void Synthetic_AnyError_Fails()
    {
        var verdict = CopyScenarioVerdict.EvaluateSynthetic(
            iterations: 20, updates: 20, textMatches: 20, duplicateUpdateGroups: 0,
            ctrlCSources: 0, wmCopySources: 20, errors: 1);

        Assert.False(verdict.Pass);
        Assert.Equal("errors=1!=0", verdict.Reason);
    }

    [Fact]
    public void Synthetic_ZeroIterations_Fails()
    {
        var verdict = CopyScenarioVerdict.EvaluateSynthetic(
            iterations: 0, updates: 0, textMatches: 0, duplicateUpdateGroups: 0,
            ctrlCSources: 0, wmCopySources: 0, errors: 0);

        Assert.False(verdict.Pass);
        Assert.Equal("no-iterations", verdict.Reason);
    }

    // S2b - human Ctrl+C -------------------------------------------------------

    [Fact]
    public void Human_AllCriteriaMet_Passes()
    {
        var verdict = CopyScenarioVerdict.EvaluateHuman(
            iterations: 20, updates: 20, textMatches: 20, duplicateUpdateGroups: 0,
            ctrlCSources: 20, wmCopySources: 0, errors: 0, uncovered: false);

        Assert.True(verdict.Pass);
        Assert.Equal("human-copy-criteria-met", verdict.Reason);
    }

    [Fact]
    public void Human_OneWmCopySource_Fails()
    {
        // A WM_COPY write standing in for a missing human chord must fail the
        // run: the stimulus under test did not produce that copy. Every chord
        // did arrive, so only the stray WM_COPY is left to trip the verdict.
        var verdict = CopyScenarioVerdict.EvaluateHuman(
            iterations: 20, updates: 20, textMatches: 20, duplicateUpdateGroups: 0,
            ctrlCSources: 20, wmCopySources: 1, errors: 0, uncovered: false);

        Assert.False(verdict.Pass);
        Assert.Equal("wmCopySources=1!=0", verdict.Reason);
    }

    [Fact]
    public void Human_Uncovered_PassIsNull_AndDoesNotCountAsPass()
    {
        var verdict = CopyScenarioVerdict.EvaluateHuman(
            iterations: 20, updates: 0, textMatches: 0, duplicateUpdateGroups: 0,
            ctrlCSources: 0, wmCopySources: 0, errors: 0, uncovered: true);

        Assert.Null(verdict.Pass);
        Assert.Equal("uncovered:no-real-keypress", verdict.Reason);
        Assert.True(verdict.Pass is not true, "UNCOVERED must never be reported as a pass");
    }

    [Fact]
    public void Human_NotUncovered_ButZeroCtrlCSources_Fails()
    {
        // The caller only sets uncovered when no real chord arrived; a run that
        // expected chords but copied nothing is a failure, not uncovered.
        var verdict = CopyScenarioVerdict.EvaluateHuman(
            iterations: 20, updates: 0, textMatches: 0, duplicateUpdateGroups: 0,
            ctrlCSources: 0, wmCopySources: 0, errors: 20, uncovered: false);

        Assert.False(verdict.Pass);
        Assert.Equal("ctrlCSources=0!=20", verdict.Reason);
    }

    [Fact]
    public void Human_ChordObserved_ButCopyDidNotLand_Fails()
    {
        // Every chord arrived, but one of them did not produce a copy, so the
        // run recorded an error. Counts alone would pass - the error must not.
        var verdict = CopyScenarioVerdict.EvaluateHuman(
            iterations: 20, updates: 20, textMatches: 20, duplicateUpdateGroups: 0,
            ctrlCSources: 20, wmCopySources: 0, errors: 1, uncovered: false);

        Assert.False(verdict.Pass);
        Assert.Equal("errors=1!=0", verdict.Reason);
    }

    // Argument validation -------------------------------------------------------

    [Theory]
    [InlineData(-1, 0, 0, 0, 0, 0, 0)]
    [InlineData(0, -1, 0, 0, 0, 0, 0)]
    [InlineData(0, 0, -1, 0, 0, 0, 0)]
    [InlineData(0, 0, 0, -1, 0, 0, 0)]
    [InlineData(0, 0, 0, 0, -1, 0, 0)]
    [InlineData(0, 0, 0, 0, 0, -1, 0)]
    [InlineData(0, 0, 0, 0, 0, 0, -1)]
    public void Synthetic_NegativeCount_Throws(int iterations, int updates, int textMatches,
        int duplicateUpdateGroups, int ctrlCSources, int wmCopySources, int errors)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => CopyScenarioVerdict.EvaluateSynthetic(
            iterations, updates, textMatches, duplicateUpdateGroups, ctrlCSources, wmCopySources, errors));
    }

    [Theory]
    [InlineData(-1, 0, 0, 0, 0, 0, 0)]
    [InlineData(0, 0, 0, 0, 0, 0, -1)]
    public void Human_NegativeCount_Throws(int iterations, int updates, int textMatches,
        int duplicateUpdateGroups, int ctrlCSources, int wmCopySources, int errors)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => CopyScenarioVerdict.EvaluateHuman(
            iterations, updates, textMatches, duplicateUpdateGroups, ctrlCSources, wmCopySources, errors,
            uncovered: false));
    }

    [Fact]
    public void Synthetic_CountAboveMax_Throws()
    {
        var tooLarge = CopyScenarioVerdict.MaxCount + 1;

        Assert.Throws<ArgumentOutOfRangeException>(() => CopyScenarioVerdict.EvaluateSynthetic(
            tooLarge, 0, 0, 0, 0, 0, 0));
    }

    [Fact]
    public void Synthetic_MaxCountBoundary_IsAccepted()
    {
        // Equal to the bound is still a sane count; only values above it are rejected.
        var verdict = CopyScenarioVerdict.EvaluateSynthetic(
            iterations: CopyScenarioVerdict.MaxCount, updates: CopyScenarioVerdict.MaxCount,
            textMatches: CopyScenarioVerdict.MaxCount, duplicateUpdateGroups: 0,
            ctrlCSources: 0, wmCopySources: CopyScenarioVerdict.MaxCount, errors: 0);

        Assert.True(verdict.Pass);
    }
}
