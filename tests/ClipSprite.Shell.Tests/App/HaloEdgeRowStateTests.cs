using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using ClipSprite.App;
using ClipSprite.Shell.Settings;
using Xunit;

namespace ClipSprite.Shell.Tests.App;

/// <summary>
/// M2-3-R2 M2: the "边框（整窗）" row is not hidden while the halo follows the
/// selection - it stays in the layout, disabled and dimmed to the demo's .55.
/// </summary>
/// <remarks>
/// Collapsing the row removed the control, so a user in "选中文字" mode could
/// not see that a border setting exists and merely does not apply yet. The
/// three properties are pinned together because any one of them alone is a
/// different (and wrong) statement: <c>Visibility</c> says "the control is
/// there", <c>IsEnabled</c> says "it cannot be used", and <c>Opacity</c> says
/// "it is visibly inactive".
/// </remarks>
public sealed class HaloEdgeRowStateTests
{
    private const string RowName = "HaloEdgesRow";

    [Fact]
    public void InSelectionScope_theRowStaysVisible_andIsDisabledAndDimmed()
    {
        var state = StaUi.Run(() => ReadRow(SettingsFor("selection")));

        Assert.Equal(Visibility.Visible, state.Visibility);
        Assert.False(state.IsEnabled);
        Assert.Equal(0.55, state.Opacity, 3);
        Assert.Equal(MainWindow.DisabledRowOpacity, state.Opacity, 6);
    }

    [Fact]
    public void InWindowScope_theRowIsEnabledAndFullyOpaque()
    {
        var state = StaUi.Run(() => ReadRow(SettingsFor("window")));

        Assert.Equal(Visibility.Visible, state.Visibility);
        Assert.True(state.IsEnabled);
        Assert.Equal(1.0, state.Opacity, 6);
    }

    [Fact]
    public void SwitchingScope_backAndForth_leavesNoStaleDimmming()
    {
        var states = StaUi.Run(() =>
        {
            var window = CreateWindow(SettingsFor("selection"));
            var row = Row(window);

            var selection = Snapshot(row);

            // Flipping the radio button is what a user does; the handler must
            // re-derive the row from the new scope, not from what it was.
            ((RadioButton)window.FindName("HaloScopeWindow")).IsChecked = true;
            var windowScope = Snapshot(row);

            ((RadioButton)window.FindName("HaloScopeSelection")).IsChecked = true;
            var backToSelection = Snapshot(row);

            return (selection, windowScope, backToSelection);
        });

        Assert.Equal(Visibility.Visible, states.selection.Visibility);
        Assert.False(states.selection.IsEnabled);

        Assert.Equal(Visibility.Visible, states.windowScope.Visibility);
        Assert.True(states.windowScope.IsEnabled);
        Assert.Equal(1.0, states.windowScope.Opacity, 6);

        Assert.Equal(states.selection, states.backToSelection);
    }

    [Fact]
    public void TheEdgeAllChip_inheritsTheDisabledRow()
    {
        // "四边全开" is one of the five chips inside the row, so the same rule
        // has to reach it; a row that dimmed but still accepted clicks would
        // let a user change a mask that the current scope ignores.
        var chips = StaUi.Run(() =>
        {
            var window = CreateWindow(SettingsFor("selection"));
            var row = (Border)window.FindName(RowName);

            return new[]
            {
                (ToggleButton)window.FindName("HaloEdgeAll"),
                (ToggleButton)window.FindName("HaloEdgeTop"),
                (ToggleButton)window.FindName("HaloEdgeRight"),
                (ToggleButton)window.FindName("HaloEdgeBottom"),
                (ToggleButton)window.FindName("HaloEdgeLeft"),
            }.Select(chip => (chip.Name, Enabled: chip.IsEnabled, Inherits: row.IsEnabled)).ToArray();
        });

        Assert.Equal(5, chips.Length);
        Assert.All(chips, chip => Assert.False(chip.Enabled));
        Assert.Equal("HaloEdgeAll", chips[0].Name);
    }

    private static ClipSpriteSettings SettingsFor(string anchor) => SettingsDefaults.Current with
    {
        Feedback = SettingsDefaults.Current.Feedback with { HaloAnchor = anchor },
    };

    private static (Visibility Visibility, bool IsEnabled, double Opacity) ReadRow(ClipSpriteSettings settings)
    {
        var window = CreateWindow(settings);
        return Snapshot(Row(window));
    }

    private static (Visibility Visibility, bool IsEnabled, double Opacity) Snapshot(Border row) =>
        (row.Visibility, row.IsEnabled, row.Opacity);

    private static Border Row(MainWindow window) => (Border)window.FindName(RowName);

    private static MainWindow CreateWindow(ClipSpriteSettings settings)
    {
        var window = new MainWindow();
        window.Bind(
            settings,
            "E:\\ClipSprite\\artifacts\\tmp\\task-m2-3-r2",
            _ => null,
            () => { },
            _ => throw new InvalidOperationException("No sprite import in this test."),
            (_, _) => new ClipSprite.Sprites.SpriteDeleteResult(false, "not-found", false));
        return window;
    }
}
