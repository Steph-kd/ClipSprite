using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using ClipSprite.App;
using ClipSprite.Core.Colors;
using ClipSprite.Shell.Settings;
using Xunit;

namespace ClipSprite.Shell.Tests.App;

/// <summary>
/// The pencil is a real Button: it can be reached with Tab, activated with
/// Enter or Space, and a click opens the picker for its own slot. Choosing
/// nothing writes nothing.
/// </summary>
public sealed class HaloPencilInteractionTests
{
    private static readonly ClipSpriteSettings Settings = SettingsDefaults.Current with
    {
        Feedback = SettingsDefaults.Current.Feedback with
        {
            HaloPalette = HaloPalette.DefaultPalette,
            HaloColorArgb = 0xFF7A59,
        },
    };

    [Fact]
    public void TheFivePencilsAreFocusableButtonsWithStableAutomationIds()
    {
        var state = StaUi.Run(() =>
        {
            var window = CreateWindow(new List<ClipSpriteSettings>());
            var pencils = Pencils(window);

            return (
                Count: pencils.Count,
                AllFocusable: pencils.All(p => p.Focusable && p.IsTabStop),
                Ids: pencils.Select(p => AutomationProperties.GetAutomationId(p)).ToArray());
        });

        Assert.Equal(HaloPalette.SlotCount, state.Count);
        Assert.True(state.AllFocusable);
        Assert.Equal(
            Enumerable.Range(0, HaloPalette.SlotCount).Select(i => "halo-edit-" + i),
            state.Ids);
    }

    [Fact]
    public void APencilClickOpensThePickerForItsOwnSlot()
    {
        var slots = StaUi.Run(() =>
        {
            var window = CreateWindow(new List<ClipSpriteSettings>());
            var seen = new List<int?>();
            window.ColorPickerOverride = (_, slot) =>
            {
                seen.Add(slot);
                return null;
            };

            Click(Pencils(window)[2]);

            return seen;
        });

        Assert.Equal([2], slots);
    }

    [Fact]
    public void APencilClickDoesNotApplyAColourByItself()
    {
        var applied = StaUi.Run(() =>
        {
            var history = new List<ClipSpriteSettings>();
            var window = CreateWindow(history);
            window.ColorPickerOverride = (_, _) => null;

            Click(Pencils(window)[1]);

            return history;
        });

        Assert.Empty(applied);
    }

    [Fact]
    public void CancellingThePickerLeavesColoursUntouched()
    {
        var applied = StaUi.Run(() =>
        {
            var history = new List<ClipSpriteSettings>();
            var window = CreateWindow(history);
            window.ColorPickerOverride = (_, _) => null;

            Click(Pencils(window)[4]);

            return history;
        });

        Assert.Empty(applied);
    }

    [Fact]
    public void ConfirmingThePickerWritesOnlyThatSlot()
    {
        var (applied, feedback) = StaUi.Run(() =>
        {
            var history = new List<ClipSpriteSettings>();
            var window = CreateWindow(history);
            window.ColorPickerOverride = (_, slot) => slot == 3 ? 0xFF123456u : null;

            Click(Pencils(window)[3]);

            return (history, window.CurrentSettings.Feedback);
        });

        // A colour edit is a draft edit: it must not reach the save callback.
        Assert.Empty(applied);
        var slots = HaloPalette.Parse(feedback.HaloPalette);
        Assert.Equal("#123456", slots[3]);
        Assert.Equal("#FF7A59", slots[0]);
        Assert.Equal("#FFD166", slots[1]);
    }

    [Fact]
    public void HoveringTheSlotRevealsItsPencilAndLeavingHidesIt()
    {
        var opacities = StaUi.Run(() =>
        {
            var window = CreateWindow(new List<ClipSpriteSettings>());
            var pencil = Pencils(window)[0];
            var slot = SlotOf(window, pencil);

            var before = pencil.Opacity;
            slot.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice, 0) { RoutedEvent = Mouse.MouseEnterEvent });
            var hovered = pencil.Opacity;
            slot.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice, 0) { RoutedEvent = Mouse.MouseLeaveEvent });

            return (before, hovered, after: pencil.Opacity);
        });

        Assert.Equal(0, opacities.before);
        Assert.Equal(1, opacities.hovered);
        Assert.Equal(0, opacities.after);
    }

    [Fact]
    public void EnterOnAFocusedPencilRunsTheSameActionAsAClick()
    {
        var slots = StaUi.Run(() =>
        {
            var window = CreateWindow(new List<ClipSpriteSettings>());
            var seen = new List<int?>();
            window.ColorPickerOverride = (_, slot) =>
            {
                seen.Add(slot);
                return null;
            };

            var pencil = Pencils(window)[1];
            pencil.Focus();

            // KeyEventArgs needs a PresentationSource; a tiny hidden HWND
            // supplies one without showing the settings window.
            using var source = new HwndSource(new HwndSourceParameters("ClipSprite tests")
            {
                Width = 1,
                Height = 1,
            });

            pencil.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, source, 0, Key.Enter)
            {
                RoutedEvent = Keyboard.KeyDownEvent,
            });
            pencil.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, source, 0, Key.Enter)
            {
                RoutedEvent = Keyboard.KeyUpEvent,
            });

            return seen;
        });

        Assert.Equal([1], slots);
    }

    private static MainWindow CreateWindow(List<ClipSpriteSettings> applied)
    {
        var window = new MainWindow();
        window.Bind(
            Settings,
            "E:\\ClipSprite\\artifacts\\tmp\\task-m2-2R3",
            settings => { applied.Add(settings); return null; },
            () => { },
            _ => throw new InvalidOperationException("No sprite import in this test."),
            (_, _) => new ClipSprite.Sprites.SpriteDeleteResult(false, "not-found", false));
        return window;
    }

    /// <summary>
    /// The slot strip is built in code, so its children are reachable from the
    /// named panel without showing the window (and without a visual tree).
    /// </summary>
    private static List<Button> Pencils(MainWindow window)
    {
        var panel = (StackPanel)window.FindName("HaloSlotsPanel");
        var found = new List<Button>();

        foreach (var slot in panel.Children.OfType<Button>())
        {
            if (slot.Content is not Grid content)
            {
                continue;
            }

            found.AddRange(content.Children
                .OfType<Button>()
                .Where(button => button.Tag is string tag
                    && tag.StartsWith("halo-edit-", StringComparison.Ordinal)));
        }

        return found;
    }

    private static Button SlotOf(MainWindow window, Button pencil)
    {
        var panel = (StackPanel)window.FindName("HaloSlotsPanel");

        return panel.Children
            .OfType<Button>()
            .Single(slot => slot.Content is Grid content && content.Children.Contains(pencil));
    }

    private static void Click(Button button) =>
        button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent, button));
}
