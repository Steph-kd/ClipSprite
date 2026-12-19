using ClipSprite.Shell.Settings;
using Xunit;

namespace ClipSprite.Shell.Tests.Settings;

/// <summary>M2-4B §4.1: the four-row close rule.</summary>
public sealed class UnsavedClosePolicyTests
{
    [Theory]
    [InlineData(false, false, true, UnsavedCloseAction.CloseWithoutPrompt)]
    [InlineData(true, true, true, UnsavedCloseAction.CloseWithoutPrompt)]
    [InlineData(true, false, true, UnsavedCloseAction.SaveAndClose)]
    [InlineData(true, false, false, UnsavedCloseAction.DiscardAndClose)]
    public void Decide_followsTheFourRows(
        bool isDirty,
        bool isSystemSessionEnding,
        bool canSave,
        UnsavedCloseAction expected)
    {
        Assert.Equal(expected, UnsavedClosePolicy.Decide(isDirty, isSystemSessionEnding, canSave));
    }

    [Fact]
    public void ASystemSessionEnding_neverBlocksShutdown_evenWhenSavingIsPossible()
    {
        Assert.Equal(
            UnsavedCloseAction.CloseWithoutPrompt,
            UnsavedClosePolicy.Decide(isDirty: true, isSystemSessionEnding: true, canSave: true));
    }
}

/// <summary>M2-4B §8.1: six presets, in a fixed order, plus the soft surface.</summary>
public sealed class AccentPaletteTests
{
    [Fact]
    public void Presets_areTheSixProductColoursInOrder()
    {
        Assert.Equal(6, AccentPalette.Presets.Count);
        Assert.Equal(
            new uint[] { 0xFF4FA9EB, 0xFFF05A22, 0xFF19B394, 0xFFFF2E97, 0xFF00C2DB, 0xFF8470FF },
            AccentPalette.Presets.ToArray());
        Assert.Equal(
            new[] { "冰蓝", "机能橙", "薄荷绿", "霓虹洋红", "电光青", "幻影紫" },
            AccentPalette.PresetNames.ToArray());
        Assert.Equal(AccentPalette.Presets.Count, AccentPalette.PresetNames.Count);
    }

    [Fact]
    public void Default_isGrassGreen_andMatchesTheFirstPreset()
    {
        // Scheme C (Frosted Glass / Mica): the default accent is glacier blue.
        Assert.Equal(AccentPalette.Default, 0xFF4FA9EBu);
        Assert.Equal(AccentPalette.Default, AccentPalette.Presets[0]);
        Assert.Equal("#4FA9EB", SettingsDefaults.Current.App.AccentColor);
    }

    [Fact]
    public void SoftMix_atZero_isWhite()
    {
        Assert.Equal(0xFFFFFFFFu, AccentPalette.SoftMix(0xFF118AB2, 0.0));
    }

    [Fact]
    public void SoftMix_atOne_isTheAccentItself()
    {
        Assert.Equal(0xFF118AB2u, AccentPalette.SoftMix(0xFF118AB2, 1.0));
    }

    [Theory]
    [InlineData(-1.0)]
    [InlineData(2.0)]
    public void SoftMix_clampsWeightsOutsideZeroToOne(double weight)
    {
        var expected = weight < 0 ? 0xFFFFFFFFu : 0xFF118AB2u;

        Assert.Equal(expected, AccentPalette.SoftMix(0xFF118AB2, weight));
    }

    [Fact]
    public void SoftMix_atTwelvePercent_isTheDocumentedWash()
    {
        // 0x11 * .12 + 0xFF * .88 = 226.44 -> 226 (E2); 0x8A -> 240.96 -> 241 (F1);
        // 0xB2 -> 245.76 -> 246 (F6), with an opaque alpha.
        Assert.Equal(0xFFE2F1F6u, AccentPalette.SoftMix(0xFF118AB2));
    }

    [Theory]
    [InlineData("#118AB2", 0xFF118AB2u)]
    [InlineData("#ff7a59", 0xFFFF7A59u)]
    [InlineData("  	#06D6A0  ", 0xFF06D6A0u)]
    public void ParseOrDefault_readsARGBHex(string text, uint expected)
    {
        Assert.Equal(expected, AccentPalette.ParseOrDefault(text));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("not-a-colour")]
    [InlineData("#12")]
    public void ParseOrDefault_fallsBackToCoral(string? text)
    {
        Assert.Equal(AccentPalette.Default, AccentPalette.ParseOrDefault(text));
    }

    [Fact]
    public void ToHex_isCanonicalUppercaseRgb()
    {
        Assert.Equal("#118AB2", AccentPalette.ToHex(0xFF118AB2));
        Assert.Equal("#FF7A59", AccentPalette.ToHex(0xFFFF7A59));
    }
}

/// <summary>M2-4B §4.2: the four bottom-bar states.</summary>
public sealed class SettingsBarStatusTests
{
    private static readonly DateTime SavedAt = new(2026, 11, 15, 20, 58, 0);

    [Fact]
    public void Saved_withoutATime_saysOnlySaved()
    {
        Assert.Equal("已保存", SettingsBarStatus.Text(SettingsSaveState.Saved, savedAt: null));
        Assert.False(SettingsBarStatus.CanSave(SettingsSaveState.Saved));
        Assert.False(SettingsBarStatus.CanCancel(SettingsSaveState.Saved));
        Assert.False(SettingsBarStatus.IsError(SettingsSaveState.Saved));
    }

    [Fact]
    public void Saved_withATime_showsWhen()
    {
        Assert.Equal("已保存 20:58", SettingsBarStatus.Text(SettingsSaveState.Saved, SavedAt));
    }

    [Fact]
    public void Dirty_showsTheDot_andEnablesBothButtons()
    {
        Assert.Equal("● 有未保存的更改", SettingsBarStatus.Text(SettingsSaveState.Dirty, SavedAt));
        Assert.True(SettingsBarStatus.CanSave(SettingsSaveState.Dirty));
        Assert.True(SettingsBarStatus.CanCancel(SettingsSaveState.Dirty));
        Assert.False(SettingsBarStatus.IsError(SettingsSaveState.Dirty));
    }

    [Fact]
    public void Saving_disablesBothButtons()
    {
        Assert.Equal("正在保存…", SettingsBarStatus.Text(SettingsSaveState.Saving, SavedAt));
        Assert.False(SettingsBarStatus.CanSave(SettingsSaveState.Saving));
        Assert.False(SettingsBarStatus.CanCancel(SettingsSaveState.Saving));
    }

    [Fact]
    public void SaveFailed_showsTheReason_inDanger_andKeepsButtonsLive()
    {
        Assert.Equal("保存失败：磁盘只读", SettingsBarStatus.Text(
            SettingsSaveState.SaveFailed,
            SavedAt,
            "磁盘只读"));
        Assert.Equal("保存失败：未知错误", SettingsBarStatus.Text(
            SettingsSaveState.SaveFailed,
            SavedAt,
            null));
        Assert.True(SettingsBarStatus.IsError(SettingsSaveState.SaveFailed));
        Assert.True(SettingsBarStatus.CanSave(SettingsSaveState.SaveFailed));
        Assert.True(SettingsBarStatus.CanCancel(SettingsSaveState.SaveFailed));
    }
}
