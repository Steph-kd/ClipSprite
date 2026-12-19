using ClipSprite.Sprites.Motion;
using Xunit;

namespace ClipSprite.Sprites.Tests.Motion;

public sealed class MotionPresetsTests
{
    public static TheoryData<string> BuiltInIds() =>
    [
        "soft-focus",
        "peek-settle",
        "spring-pop",
        "paper-reveal",
    ];

    [Fact]
    public void DefaultId_IsSoftFocus()
    {
        Assert.Equal("soft-focus", MotionPresets.DefaultId);
        Assert.Equal(MotionPresets.DefaultId, MotionPresets.SoftFocus.Id);
    }

    [Fact]
    public void All_ContainsEveryDocumentedPreset()
    {
        Assert.Equal(
            ["soft-focus", "peek-settle", "spring-pop", "paper-reveal"],
            MotionPresets.All.Select(preset => preset.Id).ToArray());
    }

    [Fact]
    public void All_HaveUniqueIds()
    {
        var ids = MotionPresets.All.Select(preset => preset.Id).ToArray();
        Assert.Equal(ids.Length, ids.Distinct(StringComparer.Ordinal).Count());
    }

    [Theory]
    [MemberData(nameof(BuiltInIds))]
    public void Resolve_KnownId_ReturnsThatPreset(string id)
    {
        var resolved = MotionPresets.Resolve(id);

        Assert.Equal(id, resolved.Id);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("no-such-preset")]
    [InlineData("SOFTFOCUS")]
    public void Resolve_UnknownOrEmptyId_FallsBackToSoftFocus(string? id)
    {
        var resolved = MotionPresets.Resolve(id);

        Assert.Equal(MotionPresets.DefaultId, resolved.Id);
    }

    [Theory]
    [InlineData("PEEK-SETTLE", "peek-settle")]
    [InlineData("Spring-Pop", "spring-pop")]
    [InlineData("PAPER-REVEAL", "paper-reveal")]
    public void Resolve_IsCaseInsensitive(string id, string expected)
    {
        Assert.Equal(expected, MotionPresets.Resolve(id).Id);
    }

    /// <summary>
    /// The documented <c>soft-focus</c> table, checked at the keyframes and at
    /// one point inside each ramp. These numbers are the acceptance evidence, so
    /// they are asserted literally rather than derived from the implementation.
    /// </summary>
    [Theory]
    [InlineData(0.00, 0.0, 0.94, 6.0)]
    [InlineData(0.10, 0.5, 0.97, 3.0)]
    [InlineData(0.20, 1.0, 1.00, 0.0)]
    [InlineData(0.50, 1.0, 1.00, 0.0)]
    [InlineData(0.84, 1.0, 1.00, 0.0)]
    [InlineData(0.92, 0.5, 0.985, 0.0)]
    [InlineData(1.00, 0.0, 0.97, 0.0)]
    public void SoftFocus_MatchesTheDocumentedKeyframes(double t, double opacity, double scale, double offsetY)
    {
        var frame = MotionPresets.SoftFocus.Sample(t);

        Assert.Equal(opacity, frame.Opacity, precision: 9);
        Assert.Equal(scale, frame.Scale, precision: 9);
        Assert.Equal(offsetY, frame.OffsetYPx, precision: 9);
    }

    [Theory]
    [MemberData(nameof(BuiltInIds))]
    public void EveryPreset_StartsAndEndsFullyTransparent(string id)
    {
        var preset = MotionPresets.Resolve(id);

        Assert.Equal(0.0, preset.Sample(0.0).Opacity, precision: 12);
        Assert.Equal(0.0, preset.Sample(1.0).Opacity, precision: 12);
    }

    [Theory]
    [MemberData(nameof(BuiltInIds))]
    public void EveryPreset_StaysWithinItsValueRanges(string id)
    {
        var preset = MotionPresets.Resolve(id);

        for (var step = 0; step <= 100; step++)
        {
            var frame = preset.Sample(step / 100.0);

            Assert.InRange(frame.Opacity, 0.0, 1.0);
            Assert.True(frame.Scale > 0.0, $"scale {frame.Scale} at t={step / 100.0}");
            Assert.True(double.IsFinite(frame.OffsetYPx), $"offset at t={step / 100.0}");
        }
    }

    [Theory]
    [MemberData(nameof(BuiltInIds))]
    public void EveryPreset_ClampsNormalizedTimeAtBothEnds(string id)
    {
        var preset = MotionPresets.Resolve(id);

        Assert.Equal(preset.Sample(0.0), preset.Sample(-1.0));
        Assert.Equal(preset.Sample(1.0), preset.Sample(4.0));
    }

    /// <summary>
    /// Duration invariance stated the way the task book does: three different
    /// totals, the same normalized instant, therefore the same frame.
    /// </summary>
    [Theory]
    [MemberData(nameof(BuiltInIds))]
    public void EveryPreset_GivesTheSameFrameAtTheSameNormalizedTime(string id)
    {
        var preset = MotionPresets.Resolve(id);
        var frames = new[] { 600, 1200, 4000 }
            .Select(total => preset.Sample(MotionTimeline.Normalize(total / 2, total)))
            .ToArray();

        Assert.All(frames, frame => Assert.Equal(frames[0], frame));
    }
}
