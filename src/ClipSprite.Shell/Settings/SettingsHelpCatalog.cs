namespace ClipSprite.Shell.Settings;

/// <summary>One settings row's help text.</summary>
/// <param name="Id">Stable id, matching the row's Tag.</param>
/// <param name="Title">The row title shown in the window.</param>
/// <param name="Help">Concise plain-language explanation shown on title hover.</param>
public sealed record SettingsHelpEntry(string Id, string Title, string Help);

/// <summary>
/// Hover help for every settings row and page title. Kept concise and natural
/// so tooltips explain what a setting does at a glance without clutter.
/// </summary>
public static class SettingsHelpCatalog
{
    /// <summary>Minimum help length enforced by tests (prevents blank/placeholder tips).</summary>
    public const int MinimumHelpLength = 12;

    /// <summary>Every row, in page order.</summary>
    public static readonly IReadOnlyList<SettingsHelpEntry> Rows =
    [
        // 高亮
        Row("HaloEnabled", "光晕高亮", "复制后在内容周围显示发光提示，关闭不影响精灵和历史。"),
        Row("HaloScope", "高亮范围", "仅照亮选中的文字，或照亮整个活动窗口边框。"),
        Row("HaloEdges", "边框（整窗）", "仅“整个窗口”模式可用，选择要照亮的窗口边缘。"),
        Row("HaloStyle", "光晕样式", "柔光向外晕开，内辉沿内缘发光，实边为清晰描边。"),
        Row("HaloColor", "光晕颜色", "点击选用色卡；再次点击当前颜色可打开色轮或屏幕取色。"),
        Row("HaloIntensity", "强度", "控制光晕的明亮与醒目程度。"),
        Row("HaloSpread", "扩散", "光晕向外散开的范围，仅柔光样式最明显。"),
        Row("HaloThickness", "粗细（内辉/实边）", "内辉和实边样式下光带的宽度。"),

        // 精灵
        Row("SpriteEnabled", "显示精灵", "复制后配合光晕弹出小图标或贴纸，可单独开启。"),
        Row("SpriteChoice", "选择精灵", "切换内置图标或你上传的图片，选中后即时预览。"),
        Row("SpriteAnchor", "弹出位置", "“选中文字”贴合选区弹出；“鼠标位置”跟随光标弹出。"),
        Row("SpriteDirection", "方向", "精灵相对内容出现的一侧，空间不足时自动避让。"),
        Row("SpriteSize", "大小", "精灵的显示高度，宽度按原图比例自动缩放。"),
        Row("SpriteGap", "与文字间距", "内容边缘到精灵之间的距离。"),
        Row("SpriteOpacity", "不透明度", "精灵整体的透明程度，数值越低越柔和。"),
        Row("MotionPreset", "动画方案", "精灵出现时的缓动节奏与弹性效果。"),
        Row("TotalDuration", "总显示时长", "反馈从出现到完全消失的总时间。"),

        // 历史记录
        Row("Retention", "保留条数", "历史列表最多保留的记录数，超出后淘汰最早条目。"),
        Row("PreviewLines", "预览行数", "每条记录在列表中显示的文字行数。"),
        Row("PreviewChars", "每行字符", "每行预览最多显示的字符数，超出部分自动省略。"),

        // 捕获与隐私
        Row("Paused", "暂停捕获", "开启后不再记录新复制的内容，已有历史保留不变。"),
        Row("Privacy", "隐私保护", "开启后跳过密码管理器等带隐私标记的内容（不记录历史也不弹反馈）；关闭后照常记录与反馈。"),

        // 常规
        Row("ThemeStyle", "主题风格", "切换晴空云母、机能仪表、灵动波普与赛博终端四套界面风格。"),
        Row("AccentColor", "主题色", "控制界面强调色、开关和选中态，不影响光晕颜色。"),
        Row("RunAtStartup", "开机启动", "登录系统后自动在托盘后台启动。"),
        Row("HotKeyLabel", "打开历史弹窗的快捷键", "随时呼出历史弹窗的全局快捷键，点击“录制”即可修改。"),
        Row("StartupAnnouncementLabel", "启动时显示提示", "启动时播放开场引导动画并提示托盘位置。"),
        Row("CloseBehavior", "关闭窗口时", "选择点关闭按钮是隐藏到托盘，还是直接退出程序。"),

        // 存储与数据
        Row("DataRoot", "数据目录", "历史库、图片和配置文件所在的本地目录（只读）。"),
        Row("DiskQuota", "历史容量上限", "历史与图片总磁盘占用上限，超出后自动淘汰旧内容。"),
        Row("MaxItem", "单条上限", "允许记录的单条内容最大体积，超过则自动跳过。"),
        Row("Usage", "当前用量（只读）", "历史库与图片当前实际占用的磁盘空间。"),
        Row("ClearHistory", "清空历史记录", "删除全部历史记录和无引用图片，操作不可撤销。"),
        Row("FileList", "文件清单", "列出诊断转储与日志文件，可直接定位或清理。"),
        Row("AutoCleanup", "自动清理", "按天数和份数自动清理旧日志与转储文件。"),
        Row("DumpDays", "转储天数", "诊断转储文件的最长保留天数。"),
        Row("DumpCount", "转储份数", "诊断转储文件的最多保留份数。"),
        Row("LogDays", "日志天数", "运行日志文件的最长保留天数。"),
        Row("LogCount", "日志份数", "运行日志文件的最多保留份数。"),

        // 关于
        Row("Version", "版本", "当前 ClipSprite 版本号，反馈问题时请一并提供。"),
        Row("License", "许可", "软件的授权与使用协议说明。"),
        Row("LogDir", "日志目录", "运行日志存放位置，点击可在资源管理器中打开。"),
        Row("Diagnostics", "诊断信息", "只读运行状态摘要，不包含任何剪贴板正文。"),
    ];

    /// <summary>Page title → concise one-line description shown on hover.</summary>
    public static readonly IReadOnlyDictionary<string, string> PageNotes =
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["高亮"] = "复制后的发光边框样式与颜色。",
            ["精灵"] = "复制后弹出的图标、位置与动画。",
            ["历史记录"] = "历史列表保留数量与预览格式。",
            ["捕获与隐私"] = "捕获开关与自动隐私排除规则。",
            ["常规"] = "主题外观、快捷键与启动行为。",
            ["存储与数据"] = "数据目录、容量上限与日志清理。",
            ["关于 ClipSprite"] = "版本、许可与运行诊断信息。",
        };

    /// <summary>Look up a row's help by id.</summary>
    public static SettingsHelpEntry? Find(string id)
        => Rows.FirstOrDefault(row => string.Equals(row.Id, id, StringComparison.Ordinal));

    /// <summary>Look up a row's help by its title text (used for wiring).</summary>
    public static SettingsHelpEntry? FindByTitle(string title)
        => Rows.FirstOrDefault(row => string.Equals(row.Title, title, StringComparison.Ordinal));

    private static SettingsHelpEntry Row(string id, string title, string help) => new(id, title, help);
}
