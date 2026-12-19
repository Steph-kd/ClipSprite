using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;

namespace ClipSprite.App.Views;

/// <summary>What the user answered in the unsaved-settings dialog.</summary>
public enum UnsavedCloseChoice
{
    /// <summary>Persist the draft, then close.</summary>
    Save = 0,

    /// <summary>Throw the draft away and close.</summary>
    Discard = 1,

    /// <summary>Keep the window open and keep editing.</summary>
    Cancel = 2,
}

/// <summary>Why the prompt is open, which decides its wording.</summary>
public enum UnsavedPromptPurpose
{
    /// <summary>The settings window is closing (保存并关闭).</summary>
    Close = 0,

    /// <summary>The app is restarting from the tray (保存并重启).</summary>
    Restart = 1,
}

/// <summary>
/// The three-button unsaved-settings prompt.
/// </summary>
/// <remarks>
/// A window of our own rather than <see cref="MessageBox"/>: the system dialog
/// cannot be styled, ignores the app's font and colours, and its button order
/// and wording differ between Windows versions. The task book requires the
/// exact labels 保存并关闭 / 不保存 / 取消 with 保存并关闭 as the default.
/// </remarks>
public partial class UnsavedChangesDialog : Window
{
    /// <summary>Creates the dialog; the caller sets <see cref="Window.Owner"/>.</summary>
    public UnsavedChangesDialog()
        : this(UnsavedPromptPurpose.Close)
    {
    }

    /// <summary>
    /// Creates the dialog for a purpose. A restart says so in the body and on
    /// the two buttons (M2-4H H-10: 保存并重启 / 不保存重启 / 取消), because
    /// "close" would be the wrong thing to promise when a restart follows.
    /// </summary>
    public UnsavedChangesDialog(UnsavedPromptPurpose purpose)
    {
        InitializeComponent();

        if (purpose == UnsavedPromptPurpose.Restart)
        {
            BodyText.Text = "重启后会丢失刚才的修改。";
            DiscardButton.Content = "不保存重启";
            SaveButton.Content = "保存并重启";
            Title = "有未保存的设置";
        }

        // Above every other window for as long as it asks (task M2-4K-R2). The
        // prompt is the only thing that explains why 退出 did nothing, so it
        // cannot be allowed to sit behind the browser like it did on
        // 2026-11-26.
        Topmost = true;
        Loaded += OnLoadedForAttention;
    }

    /// <summary>
    /// Answers a repeat request (task M2-4K-R2): a second tray 退出 while the
    /// prompt is already open re-raises this window instead of stacking another
    /// one behind it.
    /// </summary>
    public void RaiseForAttention() => Raise();

    /// <summary>
    /// Puts the prompt where it cannot be missed: topmost, then foreground.
    /// </summary>
    /// <remarks>
    /// The Owner reported clicking 退出 with no visible reaction
    /// (2026-11-26). The prompt was open the whole time, but it is borderless
    /// and the tray click does not give our process the right to take the
    /// foreground, so UpdateWindow's default placement left it behind the
    /// browser. Nothing else explains the refusal, so the prompt has to come up
    /// itself rather than wait to be found.
    /// </remarks>
    private void Raise()
    {
        var handle = new WindowInteropHelper(this).Handle;
        _ = ForegroundWindow.BringToFront(handle);
    }

    private void OnLoadedForAttention(object? sender, RoutedEventArgs e) => Raise();

    /// <summary>The button the user chose; <see cref="UnsavedCloseChoice.Cancel"/> until then.</summary>
    public UnsavedCloseChoice Choice { get; private set; } = UnsavedCloseChoice.Cancel;

    /// <inheritdoc />
    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            Choice = UnsavedCloseChoice.Cancel;
            DialogResult = false;
            return;
        }

        base.OnPreviewKeyDown(e);
    }

    private void OnSaveClick(object sender, RoutedEventArgs e)
    {
        Choice = UnsavedCloseChoice.Save;
        DialogResult = true;
    }

    private void OnDiscardClick(object sender, RoutedEventArgs e)
    {
        Choice = UnsavedCloseChoice.Discard;
        DialogResult = true;
    }

    private void OnCancelClick(object sender, RoutedEventArgs e)
    {
        Choice = UnsavedCloseChoice.Cancel;
        DialogResult = false;
    }
}
