using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using ClipSprite.Core.Runtime;
using Microsoft.Win32;

namespace ClipSprite.App.Views;

/// <summary>
/// Three-step first-run setup dialog:
/// 1) User chooses a data folder (empty by default with a placeholder hint);
/// 2) Animated 0% -> 100% progress while running the real setup callback;
/// 3) Completion screen with two independent optional checkboxes (create desktop
///    shortcut / launch ClipSprite).
/// </summary>
public partial class FirstRunDialog : Window
{
    private readonly Func<string, Task>? _applyDataRoot;
    private bool _installing;
    private bool _installed;

    /// <summary>Creates the dialog without an install callback (tests/harness).</summary>
    public FirstRunDialog()
        : this(applyDataRoot: null)
    {
    }

    /// <summary>Creates the dialog with the real folder/pointer setup callback.</summary>
    public FirstRunDialog(Func<string, Task>? applyDataRoot)
    {
        _applyDataRoot = applyDataRoot;
        InitializeComponent();

        // Start empty: never force a default install/data path on the user.
        PathBox.Text = string.Empty;
        UpdatePlaceholder();
        Loaded += (_, _) => PathBox.Focus();
    }

    /// <summary>The validated data root chosen by the user.</summary>
    public string? SelectedDataRoot { get; private set; }

    /// <summary>True if setup finished and wrote the data root.</summary>
    public bool InstallationCompleted => _installed;

    /// <summary>True if the user opted to create a desktop shortcut.</summary>
    public bool ShouldCreateDesktopShortcut => CreateShortcutCheck.IsChecked == true;

    /// <summary>True if the user opted to launch ClipSprite immediately.</summary>
    public bool ShouldLaunchApp => LaunchAppCheck.IsChecked == true;

    /// <summary>Pre-fills the box; used by tests and screenshot harnesses.</summary>
    public void SetPath(string path) => PathBox.Text = path;

    /// <summary>Surfaces a validation message without closing.</summary>
    public void ShowValidationError(string message)
    {
        ErrorText.Text = message;
        ErrorText.Visibility = Visibility.Visible;
    }

    private void UpdatePlaceholder()
    {
        if (PathPlaceholder is not null && PathBox is not null)
        {
            PathPlaceholder.Visibility = string.IsNullOrEmpty(PathBox.Text)
                ? Visibility.Visible
                : Visibility.Collapsed;
        }
    }

    private void OnPathChanged(object sender, TextChangedEventArgs e)
    {
        UpdatePlaceholder();
        if (ErrorText is not null)
        {
            ErrorText.Visibility = Visibility.Collapsed;
        }
    }

    private void OnHeaderDrag(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Left)
        {
            return;
        }

        try
        {
            DragMove();
        }
        catch (InvalidOperationException)
        {
            // Released before the drag started.
        }
    }

    private void OnBrowse(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog
        {
            Title = "选择 ClipSprite 安装文件夹",
            Multiselect = false,
        };

        var current = PathBox.Text.Trim();
        if (current.Length > 0 && System.IO.Directory.Exists(current))
        {
            dialog.InitialDirectory = current;
        }

        if (dialog.ShowDialog(this) == true && !string.IsNullOrWhiteSpace(dialog.FolderName))
        {
            PathBox.Text = dialog.FolderName;
            PathBox.CaretIndex = PathBox.Text.Length;
        }
    }

    private async void OnContinue(object sender, RoutedEventArgs e)
    {
        if (_installing || _installed)
        {
            return;
        }

        var candidate = PathBox.Text.Trim();
        var validation = DataRootPolicy.Validate(candidate);
        if (!validation.IsValid)
        {
            ShowValidationError(DescribeRejection(validation.Reason));
            return;
        }

        SelectedDataRoot = validation.NormalizedPath;
        await RunInstallAnimationAsync(validation.NormalizedPath);
    }

    private async Task RunInstallAnimationAsync(string dataRoot)
    {
        _installing = true;
        ChoosePanel.Visibility = Visibility.Collapsed;
        ProgressPanel.Visibility = Visibility.Visible;
        ExitButton.IsEnabled = false;
        ContinueButton.IsEnabled = false;
        HeaderCloseButton.IsEnabled = false;
        StepBadgeText.Text = "正在设置";
        FooterHintText.Text = "请稍候，正在准备运行环境…";
        ProgressPathHint.Text = "安装目录：" + dataRoot;

        // Track width is known after layout.
        UpdateLayout();
        var maxTrackWidth = ((FrameworkElement)ProgressFill.Parent).ActualWidth;
        if (maxTrackWidth <= 0)
        {
            maxTrackWidth = 480;
        }

        var steps = new (int TargetPercent, string Status, int DelayMs, bool ApplyWork)[]
        {
            (18, "正在校验目标目录权限…", 180, false),
            (46, "正在复制程序本体并创建数据目录…", 260, true),
            (78, "正在写入配置文件与基础资源…", 260, false),
            (100, "准备就绪！", 200, false),
        };

        var currentPercent = 0;
        try
        {
            foreach (var (target, status, durationMs, applyWork) in steps)
            {
                ProgressStatusText.Text = status;
                if (applyWork && _applyDataRoot is not null)
                {
                    await _applyDataRoot(dataRoot);
                }

                const int frames = 8;
                var frameDelay = Math.Max(16, durationMs / frames);
                var start = currentPercent;
                for (var i = 1; i <= frames; i++)
                {
                    var k = i / (double)frames;
                    var eased = 1.0 - Math.Pow(1.0 - k, 2.0);
                    currentPercent = (int)Math.Round(start + ((target - start) * eased));
                    ProgressPercentText.Text = currentPercent + "%";
                    ProgressFill.Width = Math.Max(0, (maxTrackWidth - 2) * (currentPercent / 100.0));
                    await Task.Delay(frameDelay);
                }
            }

            _installed = true;
            _installing = false;
            ShowCompletePanel(dataRoot);
        }
        catch (Exception error)
        {
            _installing = false;
            ProgressPanel.Visibility = Visibility.Collapsed;
            ChoosePanel.Visibility = Visibility.Visible;
            ExitButton.IsEnabled = true;
            ContinueButton.IsEnabled = true;
            HeaderCloseButton.IsEnabled = true;
            StepBadgeText.Text = "首次设置";
            FooterHintText.Text = string.Empty;
            ShowValidationError("初始化失败：" + error.Message);
        }
    }

    private void ShowCompletePanel(string dataRoot)
    {
        ProgressPanel.Visibility = Visibility.Collapsed;
        CompletePanel.Visibility = Visibility.Visible;
        CompletePathText.Text = "安装目录：" + dataRoot;
        StepBadgeText.Text = "已完成";
        FooterHintText.Text = "可按需勾选上方选项，也可都不选";
        ExitButton.Visibility = Visibility.Collapsed;
        ContinueButton.Visibility = Visibility.Collapsed;
        FinishButton.Visibility = Visibility.Visible;
        FinishButton.IsDefault = true;
        HeaderCloseButton.IsEnabled = true;
        FinishButton.Focus();
    }

    private void OnFinish(object sender, RoutedEventArgs e)
    {
        DialogResult = true;
    }

    private void OnExit(object sender, RoutedEventArgs e)
    {
        if (_installing)
        {
            return;
        }

        if (_installed)
        {
            // Installation already completed; closing via X simply respects the
            // unchecked/current options without rolling back the created folder.
            LaunchAppCheck.IsChecked = false;
            CreateShortcutCheck.IsChecked = false;
            DialogResult = true;
            return;
        }

        SelectedDataRoot = null;
        DialogResult = false;
    }

    /// <summary>Turns a policy reason code into a sentence for the user.</summary>
    public static string DescribeRejection(string reason) => reason switch
    {
        DataRootPolicy.ReasonEmpty => "请先选择一个文件夹。",
        DataRootPolicy.ReasonUncPath => "不能使用网络位置。",
        DataRootPolicy.ReasonRelativePath => "请输入完整的绝对路径，例如 D:\\ClipSprite\\data。",
        _ => "这个路径不可用（" + reason + "）。",
    };
}
