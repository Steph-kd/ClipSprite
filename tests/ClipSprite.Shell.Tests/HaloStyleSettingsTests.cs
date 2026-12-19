using System.IO;
using System.Text;
using ClipSprite.Core.Colors;
using ClipSprite.Shell.Settings;
using Xunit;

namespace ClipSprite.Shell.Tests;

/// <summary>
/// The halo gained a style, a spread, an intensity, a gradient and five fixed
/// slots. These tests pin the two promises that keep an upgraded install
/// working: a file written before these fields existed loads with the
/// documented defaults, and a value the writer would never produce falls back
/// instead of failing.
/// </summary>
public sealed class HaloStyleSettingsTests : IDisposable
{
    private readonly TempDirectory _directory = new("halo-style");

    private string ConfigPath => Path.Combine(_directory.Path, "config.json");

    public void Dispose() => _directory.Dispose();

    private ClipSpriteSettings Load(string feedbackJson)
    {
        Directory.CreateDirectory(_directory.Path);
        File.WriteAllText(
            ConfigPath,
            "{\"schemaVersion\":2,\"feedback\":{" + feedbackJson + "}}",
            Encoding.UTF8);
        return new JsonSettingsStore(ConfigPath).Load();
    }

    [Fact]
    public void TheDefaultsAreSoftTwelveFiftyFiveAuto()
    {
        var feedback = SettingsDefaults.Current.Feedback;

        Assert.Equal("soft", feedback.HaloStyleId);
        Assert.Equal(24, feedback.HaloSpreadPx);
        Assert.Equal(55, feedback.HaloIntensityPercent);
        Assert.Equal("auto", feedback.HaloGradientMode);
        Assert.Equal(0u, feedback.HaloGradientColor2Argb);
        Assert.True(feedback.HaloGradientOuterLight);
        Assert.Equal(SettingsDefaults.DefaultHaloPalette, feedback.HaloPalette);
    }

    [Fact]
    public void TheAcceptedStyleIdsMatchTheSpriteContract()
    {
        Assert.Equal(["soft", "inner", "solid"], SettingsDefaults.HaloStyleIds);
        Assert.Equal(["auto", "manual"], SettingsDefaults.HaloGradientModes);
    }

    [Fact]
    public void AnOlderFileLoadsWithTheStyleDefaults()
    {
        var loaded = Load("\"haloEnabled\":true");

        Assert.Equal("soft", loaded.Feedback.HaloStyleId);
        Assert.Equal(24, loaded.Feedback.HaloSpreadPx);
        Assert.Equal(55, loaded.Feedback.HaloIntensityPercent);
        Assert.Equal("auto", loaded.Feedback.HaloGradientMode);
        Assert.True(loaded.Feedback.HaloGradientOuterLight);
    }

    [Fact]
    public void AStoredChoiceRoundTripsThroughSaveAndLoad()
    {
        Directory.CreateDirectory(_directory.Path);
        var store = new JsonSettingsStore(ConfigPath);
        var settings = SettingsDefaults.Current with
        {
            Feedback = SettingsDefaults.Current.Feedback with
            {
                HaloStyleId = "inner",
                HaloSpreadPx = 20,
                HaloIntensityPercent = 80,
                HaloGradientMode = "manual",
                HaloGradientColor2Argb = 0xFF118AB2,
                HaloGradientOuterLight = false,
            },
        };

        store.Save(settings);
        var loaded = new JsonSettingsStore(ConfigPath).Load();

        Assert.Equal("inner", loaded.Feedback.HaloStyleId);
        Assert.Equal(20, loaded.Feedback.HaloSpreadPx);
        Assert.Equal(80, loaded.Feedback.HaloIntensityPercent);
        Assert.Equal("manual", loaded.Feedback.HaloGradientMode);
        Assert.Equal(0xFF118AB2u, loaded.Feedback.HaloGradientColor2Argb);
        Assert.False(loaded.Feedback.HaloGradientOuterLight);
    }

    [Fact]
    public void AnUnknownStyleFallsBackToSoft()
    {
        var loaded = Load("\"haloStyleId\":\"neon\"");

        Assert.Equal("soft", loaded.Feedback.HaloStyleId);
    }

    [Fact]
    public void TheStyleIdIsReadCaseInsensitively()
    {
        Assert.Equal("inner", Load("\"haloStyleId\":\"INNER\"").Feedback.HaloStyleId);
    }

    [Fact]
    public void AnUnknownGradientModeFallsBackToAuto()
    {
        Assert.Equal("auto", Load("\"haloGradientMode\":\"rainbow\"").Feedback.HaloGradientMode);
    }

    [Fact]
    public void TheSpreadIsClampedToTwoThroughSixtyTwo()
    {
        // Task M2-4J F-11 narrowed the spread to 2-62 px, default 24.
        Assert.Equal(62, Load("\"haloSpreadPx\":900").Feedback.HaloSpreadPx);
        Assert.Equal(2, Load("\"haloSpreadPx\":-9").Feedback.HaloSpreadPx);
    }

    [Fact]
    public void TheIntensityIsClampedToZeroThroughOneHundred()
    {
        // Task M2-4H H-5: the slider starts at 0 %, so 0 is a real setting.
        Assert.Equal(100, Load("\"haloIntensityPercent\":4000").Feedback.HaloIntensityPercent);
        Assert.Equal(0, Load("\"haloIntensityPercent\":-5").Feedback.HaloIntensityPercent);
        Assert.Equal(1, Load("\"haloIntensityPercent\":1").Feedback.HaloIntensityPercent);
    }

    [Fact]
    public void AnEmptyStoredPaletteLoadsAsFiveUnassignedSlots()
    {
        var loaded = Load("\"haloPalette\":\"\"");

        Assert.All(HaloPalette.Parse(loaded.Feedback.HaloPalette), Assert.Null);
    }

    [Fact]
    public void AFileWithoutAPaletteFieldLoadsTheFiveDefaultColours()
    {
        var loaded = Load("\"haloEnabled\":true");

        Assert.Equal(
            HaloPalette.DefaultColors.ToArray(),
            HaloPalette.Parse(loaded.Feedback.HaloPalette).ToArray());
    }

    [Fact]
    public void ABadPaletteTokenCostsOnlyThatSlot()
    {
        var loaded = Load("\"haloPalette\":\"#123456|oops|#ABCDE|\"");
        var slots = HaloPalette.Parse(loaded.Feedback.HaloPalette);

        Assert.Equal(5, slots.Count);
        Assert.Equal("#123456", slots[0]);
        Assert.Null(slots[1]);
        Assert.Null(slots[2]);
        Assert.Null(slots[3]);
        Assert.Null(slots[4]);
    }

    [Fact]
    public void APaletteEditRoundTripsThroughSave()
    {
        Directory.CreateDirectory(_directory.Path);
        var palette = HaloPalette.Set(string.Empty, 2, "#00FF00");
        var store = new JsonSettingsStore(ConfigPath);

        store.Save(SettingsDefaults.Current with
        {
            Feedback = SettingsDefaults.Current.Feedback with { HaloPalette = palette },
        });

        var loaded = new JsonSettingsStore(ConfigPath).Load();

        Assert.Equal("#00FF00", HaloPalette.Parse(loaded.Feedback.HaloPalette)[2]);
        Assert.Equal(palette, loaded.Feedback.HaloPalette);
    }

    [Fact]
    public void AWrongTypeForTheStyleIsIgnoredRatherThanFatal()
    {
        var loaded = Load("\"haloStyleId\":42");

        Assert.Equal("soft", loaded.Feedback.HaloStyleId);
    }
}
