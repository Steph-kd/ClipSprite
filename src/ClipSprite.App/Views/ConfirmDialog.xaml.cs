using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace ClipSprite.App.Views;

/// <summary>Which button a confirm dialog puts the keyboard focus on when it opens.</summary>
public enum ConfirmDialogFocus
{
    /// <summary>The safe answer. Every confirm dialog in this app starts here.</summary>
    Cancel = 0,

    /// <summary>The destructive answer. Never used as the starting point.</summary>
    Confirm = 1,
}

/// <summary>What a key press means in a confirm dialog.</summary>
public enum ConfirmChoice
{
    /// <summary>The key is not one of the dialog's shortcuts; leave it to the focused control.</summary>
    None = 0,

    /// <summary>The user confirmed the action.</summary>
    Confirmed = 1,

    /// <summary>The user backed out.</summary>
    Cancelled = 2,
}

/// <summary>
/// The two-button prompt that guards a destructive action (M2-4B §6.4, F2).
/// </summary>
/// <remarks>
/// <para>
/// A window of our own rather than the system message box: that dialog cannot
/// use the app's font, colours or the accent-aware danger brush, and its button
/// order changes between Windows versions.
/// </para>
/// <para>
/// The safe answer is the default: the focus starts on 取消, and both Esc and
/// Enter cancel. A destructive action must never be one stray keystroke away —
/// the user has to aim at 删除 with the mouse or the Tab key.
/// </para>
/// </remarks>
public partial class ConfirmDialog : Window
{
    /// <summary>Where the focus starts. Pinned by tests so it cannot drift.</summary>
    public static ConfirmDialogFocus DefaultFocus => ConfirmDialogFocus.Cancel;

    /// <summary>Creates the dialog with its wording; the caller sets <see cref="Window.Owner"/>.</summary>
    public ConfirmDialog(string title, string message, string confirmText, string cancelText, bool danger)
    {
        InitializeComponent();

        // The window has no title bar (WindowStyle=None), but the title is what
        // assistive technology and screenshot probes read, so it repeats the
        // headline rather than a generic "确认".
        Title = title;
        HeadlineText.Text = title;
        MessageText.Text = message;
        ConfirmButton.Content = confirmText;
        CancelButton.Content = string.IsNullOrEmpty(cancelText) ? "取消" : cancelText;

        if (!danger)
        {
            ConfirmButton.SetResourceReference(Control.BackgroundProperty, "CsAccent");
            ConfirmButton.SetResourceReference(Control.BorderBrushProperty, "CsAccent");
        }
    }

    /// <summary>True only when the user pressed the confirm button.</summary>
    public bool Confirmed { get; private set; }

    /// <summary>
    /// Asks the question and returns the answer. Enter and Esc both answer no.
    /// </summary>
    public static bool Ask(
        Window? owner,
        string title,
        string message,
        string confirmText,
        string cancelText = "取消",
        bool danger = false)
    {
        var dialog = new ConfirmDialog(title, message, confirmText, cancelText, danger);
        if (owner is not null && owner.IsVisible)
        {
            dialog.Owner = owner;
        }

        return dialog.ShowDialog() == true;
    }

    /// <summary>
    /// The dialog's keyboard contract, kept as a pure function so it can be
    /// tested without showing a window.
    /// </summary>
    public static ConfirmChoice ResolveKey(Key key) => key switch
    {
        Key.Escape => ConfirmChoice.Cancelled,
        // Key.Return and Key.Enter are the same value; one arm covers both.
        Key.Enter => ConfirmChoice.Cancelled,
        _ => ConfirmChoice.None,
    };

    /// <inheritdoc />
    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        var choice = ResolveKey(e.Key);
        if (choice == ConfirmChoice.Cancelled)
        {
            e.Handled = true;
            Confirmed = false;
            DialogResult = false;
            return;
        }

        base.OnPreviewKeyDown(e);
    }

    /// <inheritdoc />
    protected override void OnContentRendered(EventArgs e)
    {
        base.OnContentRendered(e);

        // Focus, not just IsDefault: the ring has to be visible on 取消 so the
        // user can see where Enter would land.
        CancelButton.Focus();
        Keyboard.Focus(CancelButton);
    }

    private void OnConfirmClick(object sender, RoutedEventArgs e)
    {
        Confirmed = true;
        DialogResult = true;
    }

    private void OnCancelClick(object sender, RoutedEventArgs e)
    {
        Confirmed = false;
        DialogResult = false;
    }
}
