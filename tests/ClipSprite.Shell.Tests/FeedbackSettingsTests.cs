using System.IO;
using System.Text.Json;
using ClipSprite.Shell.Settings;
using Xunit;

namespace ClipSprite.Shell.Tests;

/// <summary>
/// The feedback block has to survive a save/load cycle field for field, and a
/// hand-edited out-of-range number has to be clamped rather than rejected: the
/// rest of the file is not worth losing over one bad slider value.
/// </summary>
public sealed class FeedbackSettingsTests : IDisposable
{
    private readonly TempDirectory _directory = new("feedback-settings");

    private string ConfigPath => Path.Combine(_directory.Path, "config.json");

    private JsonSettingsStore NewStore() => new(ConfigPath);

    /// <summary>Every field set to something that is not its default.</summary>
    private static FeedbackSettings Custom => new(
        HaloEnabled: false,
        SpriteEnabled: true,
        HaloColorArgb: 0xFF00FF7F,
        HaloThicknessPx: 18,
        SpriteId: "custom-0123456789abcdef0123456789abcdef",
        SpriteTargetHeightPx: 120,
        SpriteOpacity: 0.55,
        TotalDurationMs: 2600,
        MotionPresetId: "spring-pop",
        ReduceMotion: true,
        HaloLinkedToSprite: false,
        // The depth is derived from the thickness on load (§2.4), so a custom
        // fixture has to keep the two in step to round-trip unchanged.
        HaloWindowDepthPx: 18);

    [Fact]
    public void TheFeedbackDefaultsMatchTheTaskBook()
    {
        var feedback = SettingsDefaults.Current.Feedback;

        Assert.True(feedback.HaloEnabled);
        Assert.True(feedback.SpriteEnabled);
        Assert.Equal(0xFF8470FFu, feedback.HaloColorArgb);
        Assert.Equal(24, feedback.HaloThicknessPx);
        Assert.Equal("emoji-2705", feedback.SpriteId);
        Assert.Equal(76, feedback.SpriteTargetHeightPx);
        Assert.Equal(1.0, feedback.SpriteOpacity);
        Assert.Equal(1200, feedback.TotalDurationMs);
        Assert.Equal("soft-focus", feedback.MotionPresetId);
        Assert.False(feedback.ReduceMotion);
        Assert.True(feedback.HaloLinkedToSprite);
    }

    [Fact]
    public void TheWholeFeedbackBlockRoundTripsFieldForField()
    {
        var store = NewStore();
        store.Save(SettingsDefaults.Current with { Feedback = Custom });

        var loaded = new JsonSettingsStore(ConfigPath).Load();

        Assert.Equal(Custom, loaded.Feedback);
    }

    [Fact]
    public void TheWrittenJsonUsesCamelCaseNames()
    {
        var store = NewStore();
        store.Save(SettingsDefaults.Current with { Feedback = Custom });

        using var document = JsonDocument.Parse(File.ReadAllText(ConfigPath));
        var feedback = document.RootElement.GetProperty("feedback");

        Assert.Equal(0xFF00FF7F, feedback.GetProperty("haloColorArgb").GetUInt32());
        Assert.Equal(18, feedback.GetProperty("haloThicknessPx").GetInt32());
        Assert.Equal("spring-pop", feedback.GetProperty("motionPresetId").GetString());
        Assert.True(feedback.GetProperty("reduceMotion").GetBoolean());
        Assert.False(feedback.GetProperty("haloLinkedToSprite").GetBoolean());
    }

    [Fact]
    public void AnOlderFileWithoutTheFeedbackFieldsStillLoads()
    {
        File.WriteAllText(
            ConfigPath,
            """
            {
              "schemaVersion": 1,
              "feedback": { "haloEnabled": false, "spriteEnabled": false },
              "history": { "retentionCount": 50, "previewLines": 2, "previewCharsPerLine": 120 },
              "capture": { "paused": true, "strictMode": false },
              "app": { "closeBehavior": "exit", "runAtStartup": true }
            }
            """);

        var loaded = NewStore().Load();

        Assert.False(loaded.Feedback.HaloEnabled);
        Assert.False(loaded.Feedback.SpriteEnabled);
        Assert.Equal(SettingsDefaults.DefaultHaloColorArgb, loaded.Feedback.HaloColorArgb);
        Assert.Equal(SettingsDefaults.DefaultTotalDurationMs, loaded.Feedback.TotalDurationMs);
        Assert.Equal("soft-focus", loaded.Feedback.MotionPresetId);
        Assert.Equal(50, loaded.History.RetentionCount);
    }

    [Theory]
    [InlineData(599, 600)]
    [InlineData(5000, 4000)]
    [InlineData(0, 600)]
    [InlineData(-1, 600)]
    [InlineData(1200, 1200)]
    public void AnOutOfRangeDurationIsClampedRatherThanRejected(int written, int expected)
    {
        var store = NewStore();
        store.Save(SettingsDefaults.Current with
        {
            Feedback = SettingsDefaults.Current.Feedback with { TotalDurationMs = written },
        });

        var reloading = new JsonSettingsStore(ConfigPath);
        var loaded = reloading.Load();

        Assert.Equal(expected, loaded.Feedback.TotalDurationMs);
        Assert.Equal("loaded", reloading.LastOutcome.Status);
    }

    [Fact]
    public void AClampIsReportedAsAWarningRatherThanHappeningSilently()
    {
        File.WriteAllText(
            ConfigPath,
            """
            { "schemaVersion": 1, "feedback": { "totalDurationMs": 90000, "spriteOpacity": 4.5 } }
            """);

        var store = NewStore();
        var (settings, outcome) = store.LoadWithOutcome();

        Assert.Equal(4000, settings.Feedback.TotalDurationMs);
        Assert.Equal(1.0, settings.Feedback.SpriteOpacity);
        Assert.Contains(outcome.Warnings, w => w.Contains("feedback.totalDurationMs", StringComparison.Ordinal));
        Assert.Contains(outcome.Warnings, w => w.Contains("feedback.spriteOpacity", StringComparison.Ordinal));
    }

    [Theory]
    // Task M2-4K: the sprite-size slider spans 2-160 px, the prototype's own map.
    [InlineData(0, 2)]
    [InlineData(4096, 336)]
    [InlineData(64, 64)]
    public void TheSpriteHeightIsClampedToTheAdrRange(int written, int expected)
    {
        var store = NewStore();
        store.Save(SettingsDefaults.Current with
        {
            Feedback = SettingsDefaults.Current.Feedback with { SpriteTargetHeightPx = written },
        });

        Assert.Equal(expected, new JsonSettingsStore(ConfigPath).Load().Feedback.SpriteTargetHeightPx);
    }

    [Theory]
    [InlineData(-4, 2)]
    [InlineData(500, 42)]
    [InlineData(24, 24)]
    public void TheHaloThicknessIsClamped(int written, int expected)
    {
        var store = NewStore();
        store.Save(SettingsDefaults.Current with
        {
            Feedback = SettingsDefaults.Current.Feedback with { HaloThicknessPx = written },
        });

        Assert.Equal(expected, new JsonSettingsStore(ConfigPath).Load().Feedback.HaloThicknessPx);
    }

    [Fact]
    public void AnEmptySpriteIdFallsBackToTheDefault()
    {
        File.WriteAllText(
            ConfigPath,
            """
            { "schemaVersion": 1, "feedback": { "spriteId": "   ", "motionPresetId": "" } }
            """);

        var loaded = NewStore().Load();

        Assert.Equal(SettingsDefaults.DefaultSpriteId, loaded.Feedback.SpriteId);
        Assert.Equal(SettingsDefaults.DefaultMotionPresetId, loaded.Feedback.MotionPresetId);
    }

    [Fact]
    public void UnknownPropertiesAreStillIgnoredAlongsideTheNewFields()
    {
        File.WriteAllText(
            ConfigPath,
            """
            {
              "schemaVersion": 1,
              "feedback": { "haloEnabled": false, "somethingFromTheFuture": 42 },
              "unknownSection": { "a": 1 }
            }
            """);

        var loaded = NewStore().Load();

        Assert.False(loaded.Feedback.HaloEnabled);
        Assert.Equal(SettingsDefaults.DefaultSpriteId, loaded.Feedback.SpriteId);
    }

    [Fact]
    public void AWrongTypeForANewFieldIsStillTreatedAsCorrupt()
    {
        File.WriteAllText(
            ConfigPath,
            """
            { "schemaVersion": 1, "feedback": { "totalDurationMs": "long" } }
            """);

        var store = NewStore();
        var loaded = store.Load();

        Assert.Equal(SettingsDefaults.Current, loaded);
        Assert.Equal("corrupt-type", store.LastOutcome.Status);
        Assert.NotNull(store.LastOutcome.BackupPath);
    }

    [Fact]
    public void AHexColorWrittenAsANegativeNumberIsReadBackAsTheSameBits()
    {
        // -1 is what someone types when they mean opaque white.
        File.WriteAllText(ConfigPath, """{ "schemaVersion": 1, "feedback": { "haloColorArgb": -1 } }""");

        var loaded = NewStore().Load();

        Assert.Equal(0xFFFFFFFFu, loaded.Feedback.HaloColorArgb);
    }

    public void Dispose() => _directory.Dispose();
}
