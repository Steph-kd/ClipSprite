using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using ClipSprite.App;
using ClipSprite.Shell.Settings;
using ClipSprite.Shell.Tests.App;
using Xunit;

namespace ClipSprite.Shell.Tests.Settings;

/// <summary>
/// Task M2-4I K-4: the six accent slots are editable, persist through
/// <c>app.accentSlots</c>/<c>app.accentSlotIndex</c>, and a custom colour from
/// the wheel belongs to no slot.
/// </summary>
public sealed class AccentSlotTests : IDisposable
{
    private readonly TempDirectory _directory = new("accent-slots");

    public void Dispose() => _directory.Dispose();

    [Fact]
    public void Accent_slots_default_to_the_six_preset_colours()
    {
        const string expected = "#4FA9EB|#F05A22|#19B394|#FF2E97|#00C2DB|#8470FF";
        Assert.Equal(expected, SettingsDefaults.Current.App.AccentSlots);
        Assert.Equal(0, SettingsDefaults.Current.App.AccentSlotIndex);

        var slots = SettingsDefaults.Current.App.AccentSlots.Split('|');
        Assert.Equal(6, slots.Length);
        for (var index = 0; index < slots.Length; index++)
        {
            Assert.Equal(AccentPalette.ToHex(AccentPalette.Presets[index]), slots[index]);
        }
    }

    [Fact]
    public void Editing_a_slot_replaces_only_that_slot()
    {
        var state = StaUi.Run(() =>
        {
            var window = CreateWindow();
            var panel = (StackPanel)window.FindName("AccentSwatchesPanel");
            var buttons = panel.Children.OfType<Button>().ToArray();
            var thirdPencil = ((Grid)buttons[2].Content).Children.OfType<Button>().Single();

            window.ColorPickerOverride = (_, _) => 0xFF7C9CFF;
            thirdPencil.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent, thirdPencil));

            return window.CurrentSettings.App;
        });

        var slots = state.AccentSlots.Split('|');
        Assert.Equal("#7C9CFF", slots[2]);
        Assert.Equal("#4FA9EB", slots[0]);
        Assert.Equal("#F05A22", slots[1]);
        Assert.Equal("#FF2E97", slots[3]);
        Assert.Equal("#00C2DB", slots[4]);
        Assert.Equal("#8470FF", slots[5]);
        Assert.Equal("#7C9CFF", state.AccentColor);
        Assert.Equal(2, state.AccentSlotIndex);
    }

    [Fact]
    public void Accent_slot_index_tracks_the_applied_colour()
    {
        var state = StaUi.Run(() =>
        {
            var window = CreateWindow();
            var panel = (StackPanel)window.FindName("AccentSwatchesPanel");
            var buttons = panel.Children.OfType<Button>().ToArray();

            buttons[2].RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent, buttons[2]));
            var afterSlot = window.CurrentSettings.App;

            var wheel = buttons[^1];
            window.ColorPickerOverride = (_, _) => 0xFF123456;
            wheel.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent, wheel));
            var afterCustom = window.CurrentSettings.App;

            return (afterSlot, afterCustom);
        });

        Assert.Equal(2, state.Item1.AccentSlotIndex);
        Assert.Equal("#19B394", state.Item1.AccentColor);
        Assert.Equal(-1, state.Item2.AccentSlotIndex);
        Assert.Equal("#123456", state.Item2.AccentColor);
    }

    [Fact]
    public void Schema_seven_config_without_slots_still_loads()
    {
        var path = Path.Combine(_directory.Path, "v7.json");
        File.WriteAllText(path, """
            {
              "schemaVersion": 7,
              "app": { "accentColor": "#00C2DB", "closeBehavior": "minimizeToTray" }
            }
            """);

        var store = new JsonSettingsStore(path);
        var loaded = store.Load();

        // A v7 file has no slot keys: the six defaults load, and the index is
        // recovered from the accent the file does carry.
        Assert.Equal(SettingsDefaults.DefaultAccentSlots, loaded.App.AccentSlots);
        Assert.Equal(4, loaded.App.AccentSlotIndex);
        Assert.Equal("#00C2DB", loaded.App.AccentColor);
        Assert.Equal(7, loaded.SchemaVersion);

        // Saving stamps the current version and keeps the recovered state.
        store.Save(loaded);
        var reloaded = new JsonSettingsStore(path).Load();
        Assert.Equal(9, reloaded.SchemaVersion);
        Assert.Equal(loaded.App, reloaded.App);
    }

    [Fact]
    public void Custom_accent_leaves_no_slot_selected()
    {
        var state = StaUi.Run(() =>
        {
            var window = CreateWindow();
            var panel = (StackPanel)window.FindName("AccentSwatchesPanel");
            var buttons = panel.Children.OfType<Button>().ToArray();

            window.ColorPickerOverride = (_, _) => 0xFFAB47BC;
            buttons[^1].RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent, buttons[^1]));

            // The ring is the swatch border; read which swatches carry it.
            var ringed = new List<int>();
            for (var index = 0; index < buttons.Length - 1; index++)
            {
                var fill = (System.Windows.Controls.Border)((Grid)buttons[index].Content).Children[0];
                if (fill.BorderBrush is not System.Windows.Media.SolidColorBrush brush
                    || brush.Color.ToString() != "#1D1D1F")
                {
                    continue;
                }

                ringed.Add(index);
            }

            return (ringed.ToArray(), window.CurrentSettings.App.AccentSlotIndex);
        });

        Assert.Empty(state.Item1);
        Assert.Equal(-1, state.Item2);
    }

    private MainWindow CreateWindow()
    {
        var window = new MainWindow();
        window.Bind(
            SettingsDefaults.Current,
            _directory.Path,
            _ => null,
            () => { },
            _ => throw new InvalidOperationException("No sprite import in this test."),
            (_, _) => new ClipSprite.Sprites.SpriteDeleteResult(false, "not-found", false));
        return window;
    }
}
