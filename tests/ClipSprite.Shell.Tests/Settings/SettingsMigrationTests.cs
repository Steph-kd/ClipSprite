using System.IO;
using System.Text;
using ClipSprite.Core.Sprites;
using ClipSprite.Shell.Settings;
using Xunit;

namespace ClipSprite.Shell.Tests.Settings;

/// <summary>
/// Pins the settings added in task M2-3 §2.4: sprite direction, the gap to the
/// text, the new halo ranges, and the popup position.
/// </summary>
/// <remarks>
/// Existing config files predate all of these, so the important property is not
/// only that the new keys round-trip but that an old file still loads — with
/// the new defaults, and with any out-of-range value clamped rather than
/// rejected. A settings file the user cannot break is worth more than a strict
/// one.
/// </remarks>
public sealed class SettingsMigrationTests : IDisposable
{
    private readonly TempDirectory _directory = new("settings-m2-3");

    private string ConfigPath => Path.Combine(_directory.Path, "config.json");

    public void Dispose() => _directory.Dispose();

    [Fact]
    public void TheDefaults_match_the_task_book()
    {
        var feedback = SettingsDefaults.Current.Feedback;

        Assert.Equal("down", feedback.SpriteDirection);
        Assert.Equal(12, feedback.SpriteGapPx);
        Assert.Equal(76, feedback.SpriteTargetHeightPx);
        Assert.Equal(24, feedback.HaloThicknessPx);
        Assert.Equal(24, feedback.HaloSpreadPx);
        Assert.Equal(55, feedback.HaloIntensityPercent);
        Assert.Equal(1200, feedback.TotalDurationMs);
        Assert.Equal("selection", feedback.HaloAnchor);
        Assert.Equal("soft", feedback.HaloStyleId);
    }

    [Fact]
    public void TheRanges_match_the_task_book()
    {
        // Task M2-4J F-10/F-11 with M2-4K's sprite map, its ceiling raised three
        // times over by M2-4K-R1: thickness 2-42, spread 2-62, sprite 2-480,
        // gap 0-200.
        Assert.Equal(2, SettingsDefaults.MinHaloThicknessPx);
        Assert.Equal(42, SettingsDefaults.MaxHaloThicknessPx);
        Assert.Equal(2, SettingsDefaults.MinHaloSpreadPx);
        Assert.Equal(62, SettingsDefaults.MaxHaloSpreadPx);
        Assert.Equal(2, SettingsDefaults.MinSpriteTargetHeightPx);
        Assert.Equal(336, SettingsDefaults.MaxSpriteTargetHeightPx);
        Assert.Equal(0, SettingsDefaults.MinSpriteGapPx);
        Assert.Equal(200, SettingsDefaults.MaxSpriteGapPx);
    }

    [Fact]
    public void AFileWithoutTheNewKeys_loads_their_defaults()
    {
        File.WriteAllText(
            ConfigPath,
            """{ "schemaVersion": 2, "feedback": { "haloEnabled": true, "haloThicknessPx": 14 } }""",
            Encoding.UTF8);

        var loaded = new JsonSettingsStore(ConfigPath).Load();

        Assert.Equal("down", loaded.Feedback.SpriteDirection);
        Assert.Equal(12, loaded.Feedback.SpriteGapPx);
        Assert.False(loaded.History.PopupPositionSaved);
    }

    [Fact]
    public void Direction_and_gap_round_trip()
    {
        var store = new JsonSettingsStore(ConfigPath);
        var original = store.Load();
        var settings = original with
        {
            Feedback = original.Feedback with { SpriteDirection = "left", SpriteGapPx = 33 },
        };

        store.Save(settings);
        var reloaded = new JsonSettingsStore(ConfigPath).Load();

        Assert.Equal("left", reloaded.Feedback.SpriteDirection);
        Assert.Equal(33, reloaded.Feedback.SpriteGapPx);
    }

    [Fact]
    public void AnUnknownDirection_falls_back_to_down()
    {
        File.WriteAllText(
            ConfigPath,
            """{ "schemaVersion": 2, "feedback": { "spriteDirection": "sideways" } }""",
            Encoding.UTF8);

        var store = new JsonSettingsStore(ConfigPath);
        var loaded = store.Load();

        Assert.Equal("down", loaded.Feedback.SpriteDirection);
        Assert.Contains(store.LastOutcome.Warnings, warning => warning.StartsWith("normalized:feedback.spriteDirection", StringComparison.Ordinal));
    }

    [Fact]
    public void AnOutOfRangeGap_is_clamped()
    {
        File.WriteAllText(
            ConfigPath,
            """{ "schemaVersion": 2, "feedback": { "spriteGapPx": 900 } }""",
            Encoding.UTF8);

        var store = new JsonSettingsStore(ConfigPath);
        var loaded = store.Load();

        Assert.Equal(SettingsDefaults.MaxSpriteGapPx, loaded.Feedback.SpriteGapPx);
        Assert.Contains(store.LastOutcome.Warnings, warning => warning.StartsWith("clamped:feedback.spriteGapPx", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(0, 2)]
    [InlineData(1, 2)]
    [InlineData(41, 41)]
    [InlineData(65, 42)]
    public void TheHaloThickness_is_clamped_to_the_new_range(int stored, int expected)
    {
        File.WriteAllText(
            ConfigPath,
            FormattableString.Invariant($$"""{ "schemaVersion": 2, "feedback": { "haloThicknessPx": {{stored}} } }"""),
            Encoding.UTF8);

        var loaded = new JsonSettingsStore(ConfigPath).Load();

        Assert.Equal(expected, loaded.Feedback.HaloThicknessPx);
    }

    [Theory]
    [InlineData(0, 2)]
    [InlineData(1, 2)]
    [InlineData(33, 33)]
    [InlineData(97, 62)]
    public void TheHaloSpread_is_clamped_to_the_new_range(int stored, int expected)
    {
        File.WriteAllText(
            ConfigPath,
            FormattableString.Invariant($$"""{ "schemaVersion": 2, "feedback": { "haloSpreadPx": {{stored}} } }"""),
            Encoding.UTF8);

        var loaded = new JsonSettingsStore(ConfigPath).Load();

        Assert.Equal(expected, loaded.Feedback.HaloSpreadPx);
    }

    [Fact]
    public void TheWindowDepth_is_derived_from_the_thickness()
    {
        File.WriteAllText(
            ConfigPath,
            """{ "schemaVersion": 2, "feedback": { "haloThicknessPx": 22, "haloWindowDepthPx": 4 } }""",
            Encoding.UTF8);

        var store = new JsonSettingsStore(ConfigPath);
        var loaded = store.Load();

        Assert.Equal(22, loaded.Feedback.HaloWindowDepthPx);
        Assert.Contains(store.LastOutcome.Warnings, warning => warning.StartsWith("derived:feedback.haloWindowDepthPx", StringComparison.Ordinal));
    }

    [Fact]
    public void ThePopupPosition_round_trips()
    {
        var store = new JsonSettingsStore(ConfigPath);
        var original = store.Load();
        var settings = original with
        {
            History = original.History with
            {
                PopupPositionSaved = true,
                PopupLeftPx = 812,
                PopupTopPx = 344,
            },
        };

        store.Save(settings);
        var reloaded = new JsonSettingsStore(ConfigPath).Load();

        Assert.True(reloaded.History.PopupPositionSaved);
        Assert.Equal(812, reloaded.History.PopupLeftPx);
        Assert.Equal(344, reloaded.History.PopupTopPx);
    }

    [Fact]
    public void ASavedPopupPosition_is_kept_even_when_it_looks_offScreen()
    {
        // The store must not "fix" the coordinates: the popup clamps at open
        // time against the monitor layout of that moment, which the store cannot
        // know and must not guess.
        File.WriteAllText(
            ConfigPath,
            """{ "schemaVersion": 2, "history": { "popupPositionSaved": true, "popupLeftPx": -1500, "popupTopPx": -40 } }""",
            Encoding.UTF8);

        var loaded = new JsonSettingsStore(ConfigPath).Load();

        Assert.Equal(-1500, loaded.History.PopupLeftPx);
        Assert.Equal(-40, loaded.History.PopupTopPx);
    }

    [Fact]
    public void EveryDirectionToken_is_accepted()
    {
        foreach (var direction in SpriteDirectionText.Tokens)
        {
            File.WriteAllText(
                ConfigPath,
                FormattableString.Invariant($$"""{ "schemaVersion": 2, "feedback": { "spriteDirection": "{{direction}}" } }"""),
                Encoding.UTF8);

            var loaded = new JsonSettingsStore(ConfigPath).Load();

            Assert.Equal(direction, loaded.Feedback.SpriteDirection);
        }
    }

    // --- M2-3-R2 M3: schema 3 -------------------------------------------------
    // The three fixtures below are the "read before / read after" pair for the
    // version bump: each one is written with the older shape, loaded once, saved
    // back, and loaded again. Nothing the user wrote may change across the two
    // reads; only the version marker and the not-yet-present keys may move.

    [Fact]
    public void ASchemaThreeFile_is_the_current_version()
    {
        Assert.Equal(9, SettingsDefaults.CurrentSchemaVersion);
        Assert.Equal(9, SettingsDefaults.Current.SchemaVersion);

        var store = new JsonSettingsStore(ConfigPath);
        store.Save(SettingsDefaults.Current);

        var text = File.ReadAllText(ConfigPath);
        Assert.Contains("\"schemaVersion\": 9", text, StringComparison.Ordinal);

        var reloaded = new JsonSettingsStore(ConfigPath);
        var loaded = reloaded.Load();

        Assert.Equal(9, loaded.SchemaVersion);
        Assert.DoesNotContain(
            reloaded.LastOutcome.Warnings,
            warning => warning.StartsWith("schema-version-unknown", StringComparison.Ordinal));
    }

    [Fact]
    public void AV1File_stillLoads_andEveryValueItHoldsSurvivesTheResave()
    {
        File.WriteAllText(
            ConfigPath,
            """
            {
              "schemaVersion": 1,
              "feedback": { "haloEnabled": false, "haloThicknessPx": 30, "spriteId": "emoji-1f60a" },
              "history": { "retentionCount": 50, "previewLines": 3, "previewCharsPerLine": 120 }
            }
            """,
            Encoding.UTF8);

        var store = new JsonSettingsStore(ConfigPath);
        var before = store.Load();

        // v1 predates the feedback ranges, the sprite direction and the gap.
        Assert.Equal("down", before.Feedback.SpriteDirection);
        Assert.Equal(12, before.Feedback.SpriteGapPx);
        Assert.Equal(55, before.Feedback.HaloIntensityPercent);
        Assert.Equal(24, before.Feedback.HaloSpreadPx);
        Assert.False(before.History.PopupPositionSaved);

        // ...and every value it does hold is read, not replaced by a default.
        Assert.False(before.Feedback.HaloEnabled);
        Assert.Equal(30, before.Feedback.HaloThicknessPx);
        Assert.Equal("emoji-1f60a", before.Feedback.SpriteId);
        Assert.Equal(50, before.History.RetentionCount);
        Assert.Equal(3, before.History.PreviewLines);
        Assert.Equal(120, before.History.PreviewCharsPerLine);

        store.Save(before);
        var after = new JsonSettingsStore(ConfigPath).Load();

        Assert.Equal(9, after.SchemaVersion);
        Assert.Equal(before with { SchemaVersion = 9 }, after);
    }

    [Fact]
    public void AV2File_keepsItsExplicitValues_andGainsTheNewDefaults()
    {
        File.WriteAllText(
            ConfigPath,
            """
            {
              "schemaVersion": 2,
              "feedback": { "haloThicknessPx": 22, "haloSpreadPx": 33, "haloAnchor": "window" },
              "history": { "retentionCount": 20, "diskQuotaMb": 256, "maxItemMb": 8 }
            }
            """,
            Encoding.UTF8);

        var store = new JsonSettingsStore(ConfigPath);
        var before = store.Load();

        Assert.Equal(22, before.Feedback.HaloThicknessPx);
        Assert.Equal(33, before.Feedback.HaloSpreadPx);
        Assert.Equal("window", before.Feedback.HaloAnchor);
        Assert.Equal(20, before.History.RetentionCount);
        Assert.Equal(256, before.History.DiskQuotaMb);
        Assert.Equal(8, before.History.MaxItemMb);

        store.Save(before);
        var after = new JsonSettingsStore(ConfigPath).Load();

        Assert.Equal(9, after.SchemaVersion);
        Assert.Equal(22, after.Feedback.HaloThicknessPx);
        Assert.Equal(33, after.Feedback.HaloSpreadPx);
        Assert.Equal("window", after.Feedback.HaloAnchor);
        Assert.Equal(256, after.History.DiskQuotaMb);
        Assert.Equal(before with { SchemaVersion = 9 }, after);
    }

    [Fact]
    public void AV3File_isRead_withItsValues_andSavedAtTheCurrentVersion()
    {
        File.WriteAllText(
            ConfigPath,
            """
            {
              "schemaVersion": 3,
              "feedback": { "haloThicknessPx": 18, "haloSpreadPx": 21, "haloStyleId": "inner" },
              "history": { "retentionCount": 20 },
              "app": { "closeBehavior": "exit" }
            }
            """,
            Encoding.UTF8);

        var store = new JsonSettingsStore(ConfigPath);
        var before = store.Load();

        Assert.Equal(3, before.SchemaVersion);
        Assert.Equal(18, before.Feedback.HaloThicknessPx);
        Assert.Equal(21, before.Feedback.HaloSpreadPx);
        Assert.Equal("inner", before.Feedback.HaloStyleId);
        Assert.Equal(20, before.History.RetentionCount);
        Assert.Equal(CloseBehavior.Exit, before.App.CloseBehavior);
        Assert.Equal(SettingsDefaults.DefaultAccentColor, before.App.AccentColor);

        store.Save(before);
        var after = new JsonSettingsStore(ConfigPath).Load();

        Assert.Equal(9, after.SchemaVersion);
        Assert.Equal(before with { SchemaVersion = 9 }, after);
    }

    [Fact]
    public void AFileWithNoVersionMarker_readsAsTheCurrentVersion()
    {
        File.WriteAllText(
            ConfigPath,
            """{ "feedback": { "haloEnabled": true, "spriteTargetHeightPx": 140 } }""",
            Encoding.UTF8);

        var store = new JsonSettingsStore(ConfigPath);
        var loaded = store.Load();

        Assert.Equal(9, loaded.SchemaVersion);
        Assert.Equal(140, loaded.Feedback.SpriteTargetHeightPx);
        Assert.Equal("down", loaded.Feedback.SpriteDirection);
        Assert.Equal(12, loaded.Feedback.SpriteGapPx);

        // An absent marker is not a version mismatch: the file simply predates
        // versioning, and reporting it as "unknown: 3" would be noise.
        Assert.DoesNotContain(
            store.LastOutcome.Warnings,
            warning => warning.StartsWith("schema-version-unknown", StringComparison.Ordinal));
    }
}
