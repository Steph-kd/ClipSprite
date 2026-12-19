using System.IO;
using System.Text;
using ClipSprite.Shell.Settings;
using Xunit;

namespace ClipSprite.Shell.Tests;

/// <summary>§5.12: the two new history limits, and the v1 → v2 schema step.</summary>
public sealed class SettingsM2Tests : IDisposable
{
    private readonly TempDirectory _directory = new("settings-m2");

    private string ConfigPath => Path.Combine(_directory.Path, "config.json");

    [Fact]
    public void DefaultsAreOneGigabyteAndFiftyMebibytes()
    {
        Assert.Equal(1024, SettingsDefaults.Current.History.DiskQuotaMb);
        Assert.Equal(50, SettingsDefaults.Current.History.MaxItemMb);
        Assert.Equal(9, SettingsDefaults.CurrentSchemaVersion);
    }

    [Fact]
    public void AV1FileLoadsWithTheNewDefaults()
    {
        File.WriteAllText(
            ConfigPath,
            """
            {
              "schemaVersion": 1,
              "history": { "retentionCount": 20, "previewLines": 2, "previewCharsPerLine": 100 }
            }
            """,
            Encoding.UTF8);

        var store = new JsonSettingsStore(ConfigPath);
        var loaded = store.Load();

        Assert.Equal(20, loaded.History.RetentionCount);
        Assert.Equal(2, loaded.History.PreviewLines);
        Assert.Equal(100, loaded.History.PreviewCharsPerLine);
        Assert.Equal(1024, loaded.History.DiskQuotaMb);
        Assert.Equal(50, loaded.History.MaxItemMb);
    }

    [Fact]
    public void AV1FileBecomesTheCurrentSchemaWhenSavedAndThenLoadsUnchanged()
    {
        File.WriteAllText(
            ConfigPath,
            """{ "schemaVersion": 1, "history": { "retentionCount": 20, "previewLines": 2 } }""",
            Encoding.UTF8);

        var store = new JsonSettingsStore(ConfigPath);
        var loaded = store.Load();
        store.Save(loaded);

        var reloaded = new JsonSettingsStore(ConfigPath).Load();

        Assert.Equal(9, reloaded.SchemaVersion);

        // Loading a v1 file keeps saying 1; the save is what stamps the current
        // version. Every other field must come back identical.
        Assert.Equal(1, loaded.SchemaVersion);
        Assert.Equal(loaded with { SchemaVersion = 9 }, reloaded);

        var text = File.ReadAllText(ConfigPath);
        Assert.Contains("\"schemaVersion\": 9", text, StringComparison.Ordinal);
        Assert.Contains("\"diskQuotaMb\": 1024", text, StringComparison.Ordinal);
        Assert.Contains("\"maxItemMb\": 50", text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(5, 100)]
    [InlineData(99, 100)]
    [InlineData(2048, 2048)]
    [InlineData(4097, 4096)]
    [InlineData(99999, 4096)]
    public void DiskQuotaIsClampedToItsRange(int written, int expected)
    {
        File.WriteAllText(
            ConfigPath,
            $$"""{ "schemaVersion": 2, "history": { "diskQuotaMb": {{written}} } }""",
            Encoding.UTF8);

        var store = new JsonSettingsStore(ConfigPath);
        var loaded = store.Load();

        Assert.Equal(expected, loaded.History.DiskQuotaMb);
        if (written != expected)
        {
            Assert.Contains(
                store.LastOutcome.Warnings,
                warning => warning.StartsWith("clamped:history.diskQuotaMb:", StringComparison.Ordinal));
        }
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(1, 1)]
    [InlineData(50, 50)]
    [InlineData(101, 100)]
    [InlineData(4096, 100)]
    public void MaxItemIsClampedToItsRange(int written, int expected)
    {
        File.WriteAllText(
            ConfigPath,
            $$"""{ "schemaVersion": 2, "history": { "maxItemMb": {{written}} } }""",
            Encoding.UTF8);

        var store = new JsonSettingsStore(ConfigPath);
        var loaded = store.Load();

        Assert.Equal(expected, loaded.History.MaxItemMb);
    }

    [Fact]
    public void MissingLimitsUseTheDefaults()
    {
        File.WriteAllText(
            ConfigPath,
            """{ "schemaVersion": 2, "history": { "retentionCount": 50 } }""",
            Encoding.UTF8);

        var loaded = new JsonSettingsStore(ConfigPath).Load();

        Assert.Equal(1024, loaded.History.DiskQuotaMb);
        Assert.Equal(50, loaded.History.MaxItemMb);
    }

    [Fact]
    public void SavedLimitsSurviveAReload()
    {
        var store = new JsonSettingsStore(ConfigPath);
        var value = SettingsDefaults.Current with
        {
            History = SettingsDefaults.Current.History with { DiskQuotaMb = 256, MaxItemMb = 8 },
        };

        store.Save(value);
        var loaded = new JsonSettingsStore(ConfigPath).Load();

        Assert.Equal(256, loaded.History.DiskQuotaMb);
        Assert.Equal(8, loaded.History.MaxItemMb);
    }

    public void Dispose() => _directory.Dispose();
}
