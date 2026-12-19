using System.IO;
using System.Text;
using ClipSprite.Shell.Settings;
using Xunit;

namespace ClipSprite.Shell.Tests.Settings;

/// <summary>
/// Task M2-4J F-10/F-11: the sprite gap slides on a 1.3-power curve so 0 % and
/// 10 % are visibly different, and the thickness and spread ceilings came down
/// 35 % while the sliders stay a linear 0-100 %.
/// </summary>
public sealed class FeedbackParameterRangeTests : IDisposable
{
    private readonly TempDirectory _directory = new("feedback-range");

    private string ConfigPath => Path.Combine(_directory.Path, "config.json");

    public void Dispose() => _directory.Dispose();

    [Theory]
    [InlineData(0, 1)]
    [InlineData(10, 10)]
    [InlineData(50, 81)]
    [InlineData(100, 200)]
    public void Gap_percent_maps_to_the_documented_pixels(int percent, int expected)
    {
        // The task book asks for ±1; the curve lands on the documented value
        // exactly at all four anchors, which is the stronger claim.
        Assert.Equal(expected, FeedbackParameterRanges.SpriteGapPx(percent));
    }

    /// <summary>
    /// The point of the curve: the bottom of the slider moves a pixel at a time.
    /// Ten percent used to be 20 px under the old linear map, indistinguishable
    /// from 0 % beside a 24-400 px sprite.
    /// </summary>
    [Fact]
    public void Gap_zero_is_one_pixel()
    {
        Assert.Equal(1, FeedbackParameterRanges.SpriteGapPx(0));
        Assert.Equal(0, SettingsDefaults.MinSpriteGapPx);
        Assert.Equal(200, SettingsDefaults.MaxSpriteGapPx);

        // 0 % is the floor, not a zero: the sprite keeps one pixel of air.
        Assert.Equal(1, FeedbackParameterRanges.SpriteGap.FromPercent(0));
        Assert.Equal(0, FeedbackParameterRanges.SpriteGap.PercentOf(1));

        var pixels = new[]
        {
            FeedbackParameterRanges.SpriteGapPx(0),
            FeedbackParameterRanges.SpriteGapPx(5),
            FeedbackParameterRanges.SpriteGapPx(10),
            FeedbackParameterRanges.SpriteGapPx(50),
            FeedbackParameterRanges.SpriteGapPx(100),
        };

        for (var index = 1; index < pixels.Length; index++)
        {
            Assert.True(
                pixels[index] > pixels[index - 1],
                $"the gap must grow with the slider: {string.Join(" / ", pixels)}");
        }
    }

    [Fact]
    public void Schema_eight_still_loads()
    {
        // A file written before the bump: schema 8, a gap that is legal under
        // the new ceiling, and a thickness and spread from the old ranges.
        Directory.CreateDirectory(_directory.Path);
        File.WriteAllText(
            ConfigPath,
            "{\"schemaVersion\":8,\"feedback\":{\"spriteGapPx\":43,\"haloThicknessPx\":40,\"haloSpreadPx\":60}}",
            Encoding.UTF8);

        var store = new JsonSettingsStore(ConfigPath);
        var loaded = store.Load();

        Assert.Equal(43, loaded.Feedback.SpriteGapPx);
        Assert.Equal(40, loaded.Feedback.HaloThicknessPx);
        Assert.Equal(60, loaded.Feedback.HaloSpreadPx);
        Assert.DoesNotContain(
            store.LastOutcome.Warnings,
            warning => warning.StartsWith("schema-version-unknown", StringComparison.Ordinal));

        // Saving stamps the current version and changes nothing the user wrote.
        store.Save(loaded);
        var reloaded = new JsonSettingsStore(ConfigPath).Load();

        Assert.Equal(SettingsDefaults.CurrentSchemaVersion, reloaded.SchemaVersion);
        Assert.Equal(9, reloaded.SchemaVersion);
        Assert.Equal(loaded with { SchemaVersion = SettingsDefaults.CurrentSchemaVersion }, reloaded);
    }

    [Theory]
    [InlineData(0, 2)]
    [InlineData(50, 22)]
    [InlineData(100, 42)]
    public void Thickness_slider_maps_to_two_through_forty_two(int percent, int expected)
    {
        Assert.Equal(expected, FeedbackParameterRanges.HaloThickness.FromPercent(percent));
        Assert.Equal(SettingsDefaults.MinHaloThicknessPx, FeedbackParameterRanges.HaloThickness.MinPx);
        Assert.Equal(42, FeedbackParameterRanges.HaloThickness.MaxPx);
        Assert.Equal(SettingsDefaults.MaxHaloThicknessPx, FeedbackParameterRanges.HaloThickness.MaxPx);
        Assert.Equal(percent, FeedbackParameterRanges.HaloThickness.PercentOf(expected));
    }

    [Theory]
    [InlineData(0, 2)]
    [InlineData(50, 32)]
    [InlineData(100, 62)]
    public void Spread_slider_maps_to_two_through_sixty_two(int percent, int expected)
    {
        Assert.Equal(expected, FeedbackParameterRanges.HaloSpread.FromPercent(percent));
        Assert.Equal(SettingsDefaults.MinHaloSpreadPx, FeedbackParameterRanges.HaloSpread.MinPx);
        Assert.Equal(62, FeedbackParameterRanges.HaloSpread.MaxPx);
        Assert.Equal(SettingsDefaults.MaxHaloSpreadPx, FeedbackParameterRanges.HaloSpread.MaxPx);
        Assert.Equal(percent, FeedbackParameterRanges.HaloSpread.PercentOf(expected));
    }

    /// <summary>The defaults are still inside both narrowed ranges.</summary>
    [Fact]
    public void TheDefaultsStayInsideTheNarrowedRanges()
    {
        var feedback = SettingsDefaults.Current.Feedback;

        Assert.InRange(feedback.HaloThicknessPx, SettingsDefaults.MinHaloThicknessPx, SettingsDefaults.MaxHaloThicknessPx);
        Assert.InRange(feedback.HaloSpreadPx, SettingsDefaults.MinHaloSpreadPx, SettingsDefaults.MaxHaloSpreadPx);
        Assert.InRange(feedback.SpriteGapPx, SettingsDefaults.MinSpriteGapPx, SettingsDefaults.MaxSpriteGapPx);
        Assert.Equal(24, feedback.HaloThicknessPx);
        Assert.Equal(12, feedback.SpriteGapPx);
    }
}
