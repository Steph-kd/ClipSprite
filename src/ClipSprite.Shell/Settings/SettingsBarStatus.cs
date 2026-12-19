using System.Globalization;

namespace ClipSprite.Shell.Settings;

/// <summary>
/// The words and button rules for the settings window's 52 px bottom bar.
/// </summary>
/// <remarks>
/// Kept out of the window so the four states can be asserted without creating
/// one. The bar is the only confirmation that a draft was saved once the
/// per-change "已保存" hint is gone.
/// </remarks>
public static class SettingsBarStatus
{
    /// <summary>The leading dot shown while the draft is dirty.</summary>
    public const string DirtyPrefix = "● ";

    /// <summary>Text on the left of the bar.</summary>
    public static string Text(SettingsSaveState state, DateTime? savedAt, string? error = null) => state switch
    {
        SettingsSaveState.Dirty => DirtyPrefix + "有未保存的更改",
        SettingsSaveState.Saving => "正在保存…",
        SettingsSaveState.SaveFailed => "保存失败：" + (string.IsNullOrWhiteSpace(error) ? "未知错误" : error),
        _ => savedAt is null
            ? "已保存"
            : "已保存 " + savedAt.Value.ToString("HH:mm", CultureInfo.InvariantCulture),
    };

    /// <summary>True when the save button is clickable.</summary>
    public static bool CanSave(SettingsSaveState state) =>
        state is SettingsSaveState.Dirty or SettingsSaveState.SaveFailed;

    /// <summary>True when the cancel button is clickable.</summary>
    public static bool CanCancel(SettingsSaveState state) =>
        state is SettingsSaveState.Dirty or SettingsSaveState.SaveFailed;

    /// <summary>True when the bar should paint its text in the danger colour.</summary>
    public static bool IsError(SettingsSaveState state) => state == SettingsSaveState.SaveFailed;
}
