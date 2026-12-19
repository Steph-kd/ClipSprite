using System.IO;
using System.Text;
using ClipSprite.Shell.Settings;
using Xunit;

namespace ClipSprite.Shell.Tests.Settings;

/// <summary>
/// TASK-M2-4D: the diagnostics retention settings block, its clamps and the
/// schema 5 bump. A v4 file must still load, gaining the diagnostics defaults
/// without disturbing the values it already holds.
/// </summary>
public sealed class DiagnosticsSettingsTests : IDisposable
{
    private readonly TempDirectory _directory = new("settings-m2-4d");

    private string ConfigPath => Path.Combine(_directory.Path, "config.json");

    public void Dispose() => _directory.Dispose();

    [Fact]
    public void Schema5ReadsV4FileWithDefaultDiagnostics()
    {
        // A file written by the previous build: schema 4, no diagnostics block.
        File.WriteAllText(
            ConfigPath,
            """
            {
              "schemaVersion": 4,
              "feedback": { "haloThicknessPx": 18, "haloStyleId": "inner" },
              "history": { "retentionCount": 20 },
              "app": { "closeBehavior": "exit" }
            }
            """,
            Encoding.UTF8);

        var store = new JsonSettingsStore(ConfigPath);
        var before = store.Load();

        Assert.Equal(4, before.SchemaVersion);
        Assert.Equal(18, before.Feedback.HaloThicknessPx);
        Assert.Equal("inner", before.Feedback.HaloStyleId);
        Assert.Equal(20, before.History.RetentionCount);
        Assert.Equal(CloseBehavior.Exit, before.App.CloseBehavior);
        Assert.Equal(CloseBehavior.Exit, before.App.CloseBehavior);

        store.Save(before);
        var after = new JsonSettingsStore(ConfigPath).Load();

        Assert.Equal(9, after.SchemaVersion);
        Assert.Equal(18, after.Feedback.HaloThicknessPx);
        Assert.Equal("inner", after.Feedback.HaloStyleId);
        Assert.Equal(20, after.History.RetentionCount);
        Assert.Equal(CloseBehavior.Exit, after.App.CloseBehavior);

        // The new block arrives with the task-book defaults (§4.5).
        Assert.True(after.Diagnostics.RetentionEnabled);
        Assert.Equal(7, after.Diagnostics.DumpMaxAgeDays);
        Assert.Equal(10, after.Diagnostics.DumpMaxCount);
        Assert.Equal(14, after.Diagnostics.LogMaxAgeDays);
        Assert.Equal(30, after.Diagnostics.LogMaxCount);
    }

    [Fact]
    public void TheDiagnosticsDefaults_match_the_task_book()
    {
        var diagnostics = SettingsDefaults.Current.Diagnostics;

        Assert.True(diagnostics.RetentionEnabled);
        Assert.Equal(7, diagnostics.DumpMaxAgeDays);
        Assert.Equal(10, diagnostics.DumpMaxCount);
        Assert.Equal(14, diagnostics.LogMaxAgeDays);
        Assert.Equal(30, diagnostics.LogMaxCount);
    }

    [Fact]
    public void ASchema5Save_writesTheDiagnosticsBlock_andReloadsIt()
    {
        var store = new JsonSettingsStore(ConfigPath);
        var loaded = store.Load();
        var changed = loaded with
        {
            Diagnostics = loaded.Diagnostics with
            {
                RetentionEnabled = false,
                DumpMaxAgeDays = 3,
                DumpMaxCount = 5,
                LogMaxAgeDays = 21,
                LogMaxCount = 12,
            },
        };

        store.Save(changed);
        var reloaded = new JsonSettingsStore(ConfigPath).Load();

        Assert.False(reloaded.Diagnostics.RetentionEnabled);
        Assert.Equal(3, reloaded.Diagnostics.DumpMaxAgeDays);
        Assert.Equal(5, reloaded.Diagnostics.DumpMaxCount);
        Assert.Equal(21, reloaded.Diagnostics.LogMaxAgeDays);
        Assert.Equal(12, reloaded.Diagnostics.LogMaxCount);
    }

    [Fact]
    public void RetentionClampsOutOfRangeValues()
    {
        // Days clamp to 1-365, counts clamp to 1-200; nothing throws.
        var diagnostics = new DiagnosticsSettings(
            RetentionEnabled: true,
            DumpMaxAgeDays: 0,
            DumpMaxCount: 999,
            LogMaxAgeDays: 1000,
            LogMaxCount: -5);

        var clamped = JsonSettingsStore.Clamp(
            SettingsDefaults.Current with { Diagnostics = diagnostics }, []);

        Assert.Equal(1, clamped.Diagnostics.DumpMaxAgeDays);
        Assert.Equal(200, clamped.Diagnostics.DumpMaxCount);
        Assert.Equal(365, clamped.Diagnostics.LogMaxAgeDays);
        Assert.Equal(1, clamped.Diagnostics.LogMaxCount);
    }

    [Fact]
    public void TheDiagnosticsClamps_match_the_task_book()
    {
        Assert.Equal(1, SettingsDefaults.MinDiagnosticsMaxAgeDays);
        Assert.Equal(365, SettingsDefaults.MaxDiagnosticsMaxAgeDays);
        Assert.Equal(1, SettingsDefaults.MinDiagnosticsMaxCount);
        Assert.Equal(200, SettingsDefaults.MaxDiagnosticsMaxCount);
    }

    [Fact]
    public void AFileWithTheDiagnosticsBlock_keepsItsExplicitValues()
    {
        File.WriteAllText(
            ConfigPath,
            """
            {
              "schemaVersion": 5,
              "diagnostics": { "retentionEnabled": false, "dumpMaxAgeDays": 2, "dumpMaxCount": 4, "logMaxAgeDays": 9, "logMaxCount": 7 }
            }
            """,
            Encoding.UTF8);

        var loaded = new JsonSettingsStore(ConfigPath).Load();

        Assert.False(loaded.Diagnostics.RetentionEnabled);
        Assert.Equal(2, loaded.Diagnostics.DumpMaxAgeDays);
        Assert.Equal(4, loaded.Diagnostics.DumpMaxCount);
        Assert.Equal(9, loaded.Diagnostics.LogMaxAgeDays);
        Assert.Equal(7, loaded.Diagnostics.LogMaxCount);
    }
}
