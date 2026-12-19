using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using ClipSprite.App;
using ClipSprite.Shell.Settings;
using ClipSprite.Shell.Tests.App;
using Xunit;

namespace ClipSprite.Shell.Tests.Settings;

/// <summary>
/// Task M2-4I-R1: B-2 (the colour-dot pencils must not paint a hover plate)
/// and B-6 (an older schema is "older", not "unknown").
/// </summary>
public sealed class R1FixTests : IDisposable
{
    private readonly TempDirectory _directory = new("m24i-r1");

    public void Dispose() => _directory.Dispose();

    [Fact]
    public void PencilButtonTemplateHasNoHoverPlate()
    {
        var state = StaUi.Run(() =>
        {
            // The style lives in the app's merged dictionaries; a real window
            // resolves it the same way the pencils do.
            var window = new MainWindow();
            var style = (Style)window.FindResource("CsPencilButton");

            var template = style.Setters
                .OfType<Setter>()
                .First(s => s.Property == System.Windows.Controls.Control.TemplateProperty)
                .Value is ControlTemplate controlTemplate
                ? controlTemplate
                : throw new InvalidOperationException("CsPencilButton has no template setter");
            var triggers = template.Triggers.OfType<Trigger>().ToArray();

            // B-2: no IsMouseOver trigger may set the Chrome background — that
            // plate was what covered ~40% of the 24 px colour dot.
            var hoverPlates = triggers
                .Where(t => t.Property == UIElement.IsMouseOverProperty)
                .SelectMany(t => t.Setters.OfType<Setter>())
                .Where(s => s.Property == System.Windows.Controls.Control.BackgroundProperty)
                .ToArray();

            // The pencil's own geometry, as BuildHaloSlots / BuildAccentSwatches
            // create it: a 20×20 button whose content is a 10×10 border.
            var pencil = new Button
            {
                Style = style,
                Width = 20,
                Height = 20,
                Content = new Border { Width = 10, Height = 10 },
            };
            pencil.ApplyTemplate();
            var contentBorder = pencil.Content as Border;

            return (
                hoverPlateCount: hoverPlates.Length,
                anyTriggerAtAll: triggers.Any(t => t.Property == UIElement.IsMouseOverProperty),
                width: pencil.Width,
                height: pencil.Height,
                borderSize: contentBorder is null ? (0.0, 0.0) : (contentBorder.Width, contentBorder.Height));
        });

        Assert.Equal(0, state.hoverPlateCount);
        Assert.False(state.anyTriggerAtAll);
        Assert.Equal(20, state.width);
        Assert.Equal(20, state.height);
        Assert.Equal((10.0, 10.0), state.borderSize);
    }

    [Fact]
    public void AnOlderSchemaIsReportedAsOlderNotUnknown()
    {
        // v7 is a known older version: the loader upgrades it on the next save,
        // so the warning must say "older", not "unknown" (B-6).
        var olderPath = Path.Combine(_directory.Path, "older.json");
        File.WriteAllText(olderPath, """{ "schemaVersion": 7, "history": { "retentionCount": 20 } }""", Encoding.UTF8);
        var older = new JsonSettingsStore(olderPath).LoadWithOutcome();

        Assert.Equal(20, older.Settings.History.RetentionCount);
        Assert.Contains("schema-version-older:7", older.Outcome.Warnings);
        Assert.DoesNotContain(older.Outcome.Warnings, w => w.StartsWith("schema-version-unknown", StringComparison.Ordinal));

        // A schema above the current one is genuinely unknown to this build.
        var unknownPath = Path.Combine(_directory.Path, "unknown.json");
        File.WriteAllText(unknownPath, """{ "schemaVersion": 99 }""", Encoding.UTF8);
        var unknown = new JsonSettingsStore(unknownPath).LoadWithOutcome();

        Assert.Contains("schema-version-unknown:99", unknown.Outcome.Warnings);
        Assert.DoesNotContain(unknown.Outcome.Warnings, w => w.StartsWith("schema-version-older", StringComparison.Ordinal));
    }

    [Fact]
    public void SavingAfterEditingASlotRoundTripsThroughDisk()
    {
        var path = Path.Combine(_directory.Path, "slots-roundtrip.json");
        var slots = "#7CCD7C|#F5A524|#7C9CFF|#118AB2|#EF476F|#6B7280";
        var written = SettingsDefaults.Current with
        {
            SchemaVersion = SettingsDefaults.CurrentSchemaVersion,
            App = SettingsDefaults.Current.App with
            {
                AccentSlots = slots,
                AccentSlotIndex = 2,
            },
        };

        var store = new JsonSettingsStore(path);
        store.Save(written);

        var reloaded = new JsonSettingsStore(path).Load();
        Assert.Equal(slots, reloaded.App.AccentSlots);
        Assert.Equal(2, reloaded.App.AccentSlotIndex);
        Assert.Equal(written.App, reloaded.App);
    }

    [Fact]
    public void SavedConfigContainsAccentSlotsKey()
    {
        var path = Path.Combine(_directory.Path, "slots-keys.json");
        var store = new JsonSettingsStore(path);
        store.Save(SettingsDefaults.Current with { SchemaVersion = SettingsDefaults.CurrentSchemaVersion });

        var text = File.ReadAllText(path, Encoding.UTF8);
        Assert.Contains("\"accentSlots\"", text, StringComparison.Ordinal);
        Assert.Contains("\"accentSlotIndex\"", text, StringComparison.Ordinal);
    }
}
