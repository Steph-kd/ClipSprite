using System.IO;
using System.Text;
using ClipSprite.Shell.Settings;
using Xunit;

namespace ClipSprite.Shell.Tests;

public sealed class SettingsStoreTests : IDisposable
{
    private readonly TempDirectory _directory = new("settings");

    private string ConfigPath => Path.Combine(_directory.Path, "config.json");

    private JsonSettingsStore NewStore() => new(ConfigPath);

    [Fact]
    public void DefaultsMatchTheTaskBook()
    {
        var settings = SettingsDefaults.Current;

        Assert.Equal(SettingsDefaults.CurrentSchemaVersion, settings.SchemaVersion);
        Assert.True(settings.Feedback.HaloEnabled);
        Assert.True(settings.Feedback.SpriteEnabled);
        Assert.Equal(10, settings.History.RetentionCount);
        Assert.Equal(1, settings.History.PreviewLines);
        Assert.Equal(80, settings.History.PreviewCharsPerLine);
        Assert.Equal(1024, settings.History.DiskQuotaMb);
        Assert.Equal(50, settings.History.MaxItemMb);
        Assert.False(settings.Capture.Paused);
        Assert.False(settings.Capture.StrictMode);
        Assert.Equal(CloseBehavior.MinimizeToTray, settings.App.CloseBehavior);
        Assert.False(settings.App.RunAtStartup);
    }

    [Fact]
    public void MissingFileReturnsDefaultsWithoutWriting()
    {
        var store = NewStore();

        var loaded = store.Load();

        Assert.Equal(SettingsDefaults.Current, loaded);
        Assert.Equal("defaults-missing", store.LastOutcome.Status);
        Assert.False(File.Exists(ConfigPath));
    }

    [Fact]
    public void SaveThenLoadRoundTripsEveryField()
    {
        var store = NewStore();
        // A save always stamps the build's own version, so the expectation has
        // to be built from it rather than from a literal that ages out.
        var value = new ClipSpriteSettings(
            SettingsDefaults.CurrentSchemaVersion,
            new FeedbackSettings(false, false),
            new HistorySettings(50, 3, 200),
            new CaptureSettings(true, true),
            new AppSettings(CloseBehavior.Exit, true),
            new DiagnosticsSettings(
                RetentionEnabled: false,
                DumpMaxAgeDays: 2,
                DumpMaxCount: 3,
                LogMaxAgeDays: 4,
                LogMaxCount: 5),
            new SupervisorSettings(AutoRestart: false));

        store.Save(value);
        var loaded = new JsonSettingsStore(ConfigPath).Load();

        Assert.Equal(value, loaded);
    }

    [Fact]
    public void SaveReplacesAtomicallyAndLeavesNoTempFile()
    {
        var store = NewStore();
        store.Save(SettingsDefaults.Current);
        store.Save(SettingsDefaults.Current with
        {
            History = new HistorySettings(20, 2, 100),
        });

        Assert.True(File.Exists(ConfigPath));
        Assert.False(File.Exists(ConfigPath + JsonSettingsStore.TempSuffix));
        Assert.Equal(20, new JsonSettingsStore(ConfigPath).Load().History.RetentionCount);
    }

    [Fact]
    public void SaveWritesUtf8WithoutBomAndCamelCaseNames()
    {
        NewStore().Save(SettingsDefaults.Current);

        var bytes = File.ReadAllBytes(ConfigPath);
        Assert.False(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF);

        var text = Encoding.UTF8.GetString(bytes);
        Assert.Contains("\"schemaVersion\"", text, StringComparison.Ordinal);
        Assert.Contains("\"retentionCount\"", text, StringComparison.Ordinal);
        Assert.Contains("\"closeBehavior\"", text, StringComparison.Ordinal);
    }

    [Fact]
    public void CorruptJsonIsBackedUpAndDefaultsAreReturned()
    {
        var original = "{ this is not json";
        File.WriteAllText(ConfigPath, original, Encoding.UTF8);

        var store = NewStore();
        var loaded = store.Load();

        Assert.Equal(SettingsDefaults.Current, loaded);
        Assert.Equal("corrupt-json", store.LastOutcome.Status);
        Assert.False(File.Exists(ConfigPath));

        var backup = Assert.IsType<string>(store.LastOutcome.BackupPath);
        Assert.True(File.Exists(backup));
        Assert.Equal(original, File.ReadAllText(backup, Encoding.UTF8));
        Assert.Matches(@"config\.corrupt-\d{8}-\d{6}\.json$", backup);
    }

    [Fact]
    public void WrongJsonPropertyTypeIsBackedUp()
    {
        File.WriteAllText(
            ConfigPath,
            """{ "schemaVersion": 1, "feedback": { "haloEnabled": 5 } }""",
            Encoding.UTF8);

        var store = NewStore();
        var loaded = store.Load();

        Assert.Equal(SettingsDefaults.Current, loaded);
        Assert.Equal("corrupt-type", store.LastOutcome.Status);
        Assert.True(File.Exists(store.LastOutcome.BackupPath));
    }

    [Fact]
    public void NonObjectRootIsTreatedAsCorrupt()
    {
        File.WriteAllText(ConfigPath, "[]", Encoding.UTF8);

        var store = NewStore();

        Assert.Equal(SettingsDefaults.Current, store.Load());
        Assert.Equal("corrupt-type", store.LastOutcome.Status);
    }

    [Fact]
    public void OutOfRangeNumbersAreClampedWithWarnings()
    {
        File.WriteAllText(
            ConfigPath,
            """
            {
              "schemaVersion": 1,
              "history": { "retentionCount": 37, "previewLines": 9, "previewCharsPerLine": 5 }
            }
            """,
            Encoding.UTF8);

        var store = NewStore();
        var loaded = store.Load();

        Assert.Equal(50, loaded.History.RetentionCount);
        Assert.Equal(3, loaded.History.PreviewLines);
        Assert.Equal(40, loaded.History.PreviewCharsPerLine);
        Assert.Equal("loaded", store.LastOutcome.Status);
        Assert.Contains(store.LastOutcome.Warnings, w => w.StartsWith("clamped:history.retentionCount", StringComparison.Ordinal));
        Assert.Contains(store.LastOutcome.Warnings, w => w.StartsWith("clamped:history.previewLines", StringComparison.Ordinal));
        Assert.Contains(store.LastOutcome.Warnings, w => w.StartsWith("clamped:history.previewCharsPerLine", StringComparison.Ordinal));
    }

    [Fact]
    public void UnknownPropertiesAreIgnored()
    {
        File.WriteAllText(
            ConfigPath,
            """
            { "schemaVersion": 1, "futureThing": { "deep": [1,2,3] }, "history": { "retentionCount": 20 } }
            """,
            Encoding.UTF8);

        var loaded = NewStore().Load();

        Assert.Equal(20, loaded.History.RetentionCount);
    }

    [Fact]
    public void SaveClampsOutOfRangeValuesBeforeWriting()
    {
        var store = NewStore();
        store.Save(SettingsDefaults.Current with
        {
            History = new HistorySettings(9999, 0, 1000),
        });

        var loaded = new JsonSettingsStore(ConfigPath).Load();

        Assert.Equal(100, loaded.History.RetentionCount);
        Assert.Equal(1, loaded.History.PreviewLines);
        Assert.Equal(300, loaded.History.PreviewCharsPerLine);
    }

    [Theory]
    [InlineData(9, 10)]
    [InlineData(15, 10)]
    [InlineData(16, 20)]
    [InlineData(37, 50)]
    [InlineData(76, 100)]
    [InlineData(1000, 100)]
    [InlineData(-5, 10)]
    public void NearestRetentionPicksTheClosestAllowedCount(int input, int expected)
        => Assert.Equal(expected, JsonSettingsStore.NearestRetention(input));

    [Fact]
    public void UnknownSchemaVersionWarnsButStillLoads()
    {
        File.WriteAllText(
            ConfigPath,
            """{ "schemaVersion": 99, "history": { "retentionCount": 20 } }""",
            Encoding.UTF8);

        var store = NewStore();
        var loaded = store.Load();

        Assert.Equal(20, loaded.History.RetentionCount);
        Assert.Contains(store.LastOutcome.Warnings, w => w.StartsWith("schema-version-unknown", StringComparison.Ordinal));
    }

    [Fact]
    public void UnknownCloseBehaviorFallsBackWithoutBackup()
    {
        File.WriteAllText(
            ConfigPath,
            """{ "schemaVersion": 1, "app": { "closeBehavior": "explode" } }""",
            Encoding.UTF8);

        var store = NewStore();
        var loaded = store.Load();

        Assert.Equal(CloseBehavior.MinimizeToTray, loaded.App.CloseBehavior);
        Assert.Null(store.LastOutcome.BackupPath);
    }

    [Fact]
    public void ASavedAccentColour_survivesARestart()
    {
        // §13.7 asks that the chosen theme colour still be there after a
        // restart. A fresh store over the same path is exactly what the next
        // launch does, so this is the closest a unit test gets to that.
        var store = NewStore();
        store.Save(SettingsDefaults.Current with
        {
            App = SettingsDefaults.Current.App with { AccentColor = "#118AB2" },
        });

        var relaunched = new JsonSettingsStore(ConfigPath).Load();

        Assert.Equal("#118AB2", relaunched.App.AccentColor);
    }

    [Fact]
    public void AnAccentWrittenInLowerCase_isCanonicalisedOnSave()
    {
        // AccentPalette.ToHex is the single writer, so a hand-edited
        // "#118ab2" must not leak back out as-is and then fail a string compare.
        var store = NewStore();
        store.Save(SettingsDefaults.Current with
        {
            App = SettingsDefaults.Current.App with { AccentColor = "#118ab2" },
        });

        Assert.Equal("#118AB2", new JsonSettingsStore(ConfigPath).Load().App.AccentColor);
    }

    public void Dispose() => _directory.Dispose();
}
