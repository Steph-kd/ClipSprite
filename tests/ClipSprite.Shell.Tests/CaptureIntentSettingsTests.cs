using System.IO;
using System.Text.Json;
using ClipSprite.Core.Clipboard;
using ClipSprite.Shell.Settings;
using Xunit;

namespace ClipSprite.Shell.Tests;

/// <summary>
/// The intent mode is stored as a token so a third mode can exist later, which
/// means the store owes the same guarantees as any other enum-like field: a
/// default, a round trip and a safe answer for a hand-edited value.
/// </summary>
public sealed class CaptureIntentSettingsTests : IDisposable
{
    private readonly TempDirectory _directory = new("capture-intent-settings");

    private string ConfigPath => Path.Combine(_directory.Path, "config.json");

    [Fact]
    public void TheDefaultIsStrict()
    {
        Assert.Equal(CopyIntentPolicy.StrictText, SettingsDefaults.Current.Capture.IntentMode);
        Assert.Equal(CopyIntentMode.Strict, CopyIntentPolicy.ParseMode(SettingsDefaults.Current.Capture.IntentMode));
    }

    [Fact]
    public void TheModeIsWrittenAsACamelCaseToken()
    {
        new JsonSettingsStore(ConfigPath).Save(SettingsDefaults.Current with
        {
            Capture = SettingsDefaults.Current.Capture with { IntentMode = CopyIntentPolicy.LooseText },
        });

        using var document = JsonDocument.Parse(File.ReadAllText(ConfigPath));

        Assert.Equal("loose", document.RootElement.GetProperty("capture").GetProperty("intentMode").GetString());
    }

    [Fact]
    public void LooseRoundTrips()
    {
        new JsonSettingsStore(ConfigPath).Save(SettingsDefaults.Current with
        {
            Capture = SettingsDefaults.Current.Capture with { IntentMode = CopyIntentPolicy.LooseText },
        });

        var loaded = new JsonSettingsStore(ConfigPath).Load();

        Assert.Equal("loose", loaded.Capture.IntentMode);
    }

    [Fact]
    public void AnUnreadableModeBecomesStrictAndSaysSo()
    {
        File.WriteAllText(
            ConfigPath,
            """{ "schemaVersion": 3, "capture": { "paused": false, "strictMode": false, "intentMode": "loos" } }""");

        var store = new JsonSettingsStore(ConfigPath);
        var loaded = store.Load();

        // A typo may not widen the gate.
        Assert.Equal("strict", loaded.Capture.IntentMode);
        Assert.Contains(store.LastOutcome.Warnings, warning => warning.Contains("capture.intentMode", StringComparison.Ordinal));
    }

    [Fact]
    public void AnOlderFileWithoutTheModeLoadsAsStrict()
    {
        File.WriteAllText(
            ConfigPath,
            """{ "schemaVersion": 2, "capture": { "paused": true, "strictMode": true } }""");

        var loaded = new JsonSettingsStore(ConfigPath).Load();

        Assert.True(loaded.Capture.Paused);
        Assert.Equal("strict", loaded.Capture.IntentMode);
    }

    public void Dispose() => _directory.Dispose();
}
