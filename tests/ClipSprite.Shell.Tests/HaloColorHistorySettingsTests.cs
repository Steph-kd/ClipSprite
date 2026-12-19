using System.IO;
using ClipSprite.Shell.Settings;
using Xunit;

namespace ClipSprite.Shell.Tests;

/// <summary>
/// The halo colour history is the one settings field that a user may edit by
/// hand into shapes the writer never produces. These tests pin the promise
/// that a bad token costs only that token, never the file.
/// </summary>
public sealed class HaloColorHistorySettingsTests : IDisposable
{
    private readonly TempDirectory _directory = new("halo-history");

    private string ConfigPath => Path.Combine(_directory.Path, "config.json");

    public void Dispose() => _directory.Dispose();

    private JsonSettingsStore NewStore() => new(ConfigPath);

    private void WriteConfig(string json) => File.WriteAllText(ConfigPath, json);

    private ClipSpriteSettings LoadWithHistory(string? value)
    {
        var encoded = value is null
            ? "null"
            : System.Text.Json.JsonSerializer.Serialize(value);
        WriteConfig("{\"schemaVersion\":2,\"feedback\":{\"haloColorHistory\":" + encoded + "}}");
        return NewStore().Load();
    }

    [Fact]
    public void Defaults_HaveEmptyHistory()
    {
        Assert.Equal(string.Empty, SettingsDefaults.Current.Feedback.HaloColorHistory);
    }

    [Fact]
    public void RecordFieldIsAString()
    {
        var property = typeof(FeedbackSettings).GetProperty(nameof(FeedbackSettings.HaloColorHistory));

        Assert.NotNull(property);
        Assert.Equal(typeof(string), property.PropertyType);
    }

    [Fact]
    public void MissingField_LoadsAsEmpty()
    {
        WriteConfig("""{"schemaVersion":2,"feedback":{"haloEnabled":false}}""");

        Assert.Equal(string.Empty, NewStore().Load().Feedback.HaloColorHistory);
    }

    [Fact]
    public void MissingFeedbackObject_LoadsAsEmpty()
    {
        WriteConfig("""{"schemaVersion":2}""");

        var loaded = NewStore().Load();

        Assert.Equal(string.Empty, loaded.Feedback.HaloColorHistory);
        Assert.Equal(SettingsDefaults.Current.Feedback.HaloEnabled, loaded.Feedback.HaloEnabled);
    }

    [Fact]
    public void MissingField_KeepsEveryOtherField()
    {
        WriteConfig(
            """
            {"schemaVersion":2,
             "feedback":{"haloEnabled":false,"haloThicknessPx":40},
             "history":{"retentionCount":50},
             "capture":{"paused":true},
             "app":{"closeBehavior":"Exit"}}
            """);

        var loaded = NewStore().Load();

        Assert.False(loaded.Feedback.HaloEnabled);
        Assert.Equal(40, loaded.Feedback.HaloThicknessPx);
        Assert.Equal(50, loaded.History.RetentionCount);
        Assert.True(loaded.Capture.Paused);
        Assert.Equal(CloseBehavior.Exit, loaded.App.CloseBehavior);
        Assert.Equal(string.Empty, loaded.Feedback.HaloColorHistory);
    }

    [Fact]
    public void NullField_LoadsAsEmpty()
    {
        Assert.Equal(string.Empty, LoadWithHistory(null).Feedback.HaloColorHistory);
    }

    [Fact]
    public void WrongTypeField_LoadsAsEmpty()
    {
        WriteConfig("""{"schemaVersion":2,"feedback":{"haloColorHistory":17}}""");

        Assert.Equal(string.Empty, NewStore().Load().Feedback.HaloColorHistory);
    }

    [Fact]
    public void WrongTypeField_DoesNotCorruptTheDocument()
    {
        WriteConfig("""{"schemaVersion":2,"feedback":{"haloColorHistory":{"a":1}}}""");

        var (settings, outcome) = NewStore().LoadWithOutcome();

        Assert.Equal("loaded", outcome.Status);
        Assert.Null(outcome.BackupPath);
        Assert.Equal(SettingsDefaults.Current.Feedback.HaloColorHistory, settings.Feedback.HaloColorHistory);
    }

    [Theory]
    [InlineData("#FF7A59", "#FF7A59")]
    [InlineData("#ff7a59", "#FF7A59")]
    [InlineData("FF7A59", "#FF7A59")]
    [InlineData("#FF7A59|#118AB2", "#FF7A59|#118AB2")]
    [InlineData("#GGGGGG|#118AB2", "#118AB2")]
    [InlineData("oops", "")]
    [InlineData("", "")]
    [InlineData("#FF7A59||#118AB2", "#FF7A59|#118AB2")]
    [InlineData("#80FF7A59", "#FF7A59")]
    [InlineData(" #FF7A59 ", "#FF7A59")]
    [InlineData("#FF7A59|#FF7A59", "#FF7A59|#FF7A59")]
    [InlineData("#118ab2|#ff7a59", "#118AB2|#FF7A59")]
    public void Load_NormalizesEveryToken(string stored, string expected)
    {
        Assert.Equal(expected, LoadWithHistory(stored).Feedback.HaloColorHistory);
    }

    [Fact]
    public void Load_KeepsTheStoredOrder()
    {
        var loaded = LoadWithHistory("#118AB2|#FF7A59|#06D6A0");

        Assert.Equal("#118AB2|#FF7A59|#06D6A0", loaded.Feedback.HaloColorHistory);
    }

    [Fact]
    public void Load_CapsAtSixtyFourTokens()
    {
        var many = string.Join('|', Enumerable.Repeat("#118AB2", 100));

        var loaded = LoadWithHistory(many);

        Assert.Equal(64, loaded.Feedback.HaloColorHistory.Split('|').Length);
    }

    [Fact]
    public void Load_ReportsTheNormalization()
    {
        WriteConfig("""{"schemaVersion":2,"feedback":{"haloColorHistory":"#GGGGGG"}}""");

        var (_, outcome) = NewStore().LoadWithOutcome();

        Assert.Contains("normalized:feedback.haloColorHistory", outcome.Warnings);
    }

    [Fact]
    public void Load_InvalidOnlyHistory_KeepsOtherFeedbackFields()
    {
        WriteConfig("""{"schemaVersion":2,"feedback":{"haloColorHistory":"nope","haloThicknessPx":40}}""");

        var loaded = NewStore().Load();

        Assert.Equal(string.Empty, loaded.Feedback.HaloColorHistory);
        Assert.Equal(40, loaded.Feedback.HaloThicknessPx);
    }

    [Fact]
    public void Save_WritesTheFieldInCamelCase()
    {
        NewStore().Save(SettingsDefaults.Current with
        {
            Feedback = SettingsDefaults.Current.Feedback with { HaloColorHistory = "#118AB2" },
        });

        var text = File.ReadAllText(ConfigPath);

        Assert.Contains("\"haloColorHistory\": \"#118AB2\"", text, StringComparison.Ordinal);
    }

    [Fact]
    public void SaveThenLoad_RoundTripsTheHistory()
    {
        var value = SettingsDefaults.Current with
        {
            Feedback = SettingsDefaults.Current.Feedback with
            {
                HaloColorHistory = "#FF7A59|#118AB2|#06D6A0",
            },
        };

        NewStore().Save(value);

        Assert.Equal(value, new JsonSettingsStore(ConfigPath).Load());
    }

    [Fact]
    public void Save_NormalizesBeforeWriting()
    {
        var value = SettingsDefaults.Current with
        {
            Feedback = SettingsDefaults.Current.Feedback with
            {
                HaloColorHistory = "#gggggg|#118ab2",
            },
        };

        NewStore().Save(value);

        Assert.Contains("\"haloColorHistory\": \"#118AB2\"", File.ReadAllText(ConfigPath), StringComparison.Ordinal);
    }

    [Fact]
    public void Equality_IncludesTheHistory()
    {
        var baseline = SettingsDefaults.Current.Feedback;
        var withHistory = baseline with { HaloColorHistory = "#118AB2" };

        Assert.Equal(withHistory, baseline with { HaloColorHistory = "#118AB2" });
        Assert.NotEqual(withHistory, baseline);
    }

    [Theory]
    [InlineData("haloEnabled", "false")]
    [InlineData("haloThicknessPx", "40")]
    [InlineData("totalDurationMs", "900")]
    [InlineData("spriteEnabled", "false")]
    public void MissingHistoryField_DoesNotDisturbSiblingFields(string name, string json)
    {
        WriteConfig("{\"schemaVersion\":2,\"feedback\":{\"" + name + "\":" + json + "}}");

        var store = NewStore();
        var loaded = store.Load();

        Assert.Equal(string.Empty, loaded.Feedback.HaloColorHistory);
        Assert.Equal("loaded", store.LastOutcome.Status);
    }
}
