using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using ClipSprite.App;
using ClipSprite.App.Views;
using ClipSprite.Shell.Settings;
using ClipSprite.Sprites;
using Xunit;

namespace ClipSprite.Shell.Tests.App;

/// <summary>
/// Task M2-4K-R2: the unsaved-settings prompt must make itself seen, and a
/// repeat request must not stack a second copy behind it.
/// </summary>
/// <remarks>
/// On 2026-11-26 the Owner clicked tray 退出 and nothing happened for ten
/// minutes. The prompt was open the whole time, but it sat behind VS Code,
/// never topmost or foreground, and each further click opened another one on
/// top of the last. Both halves of that are covered here: the flag the prompt
/// sets on itself, and the guard that keeps a second request from stacking.
/// </remarks>
public sealed class UnsavedPromptAttentionTests
{
    /// <summary>WS_EX_TOPMOST.</summary>
    private const long WsExTopmost = 0x00000008;

    [Fact]
    public void ThePromptIsTopmostAsSoonAsItIsShown()
    {
        var topmost = StaUi.Run(() =>
        {
            var dialog = new UnsavedChangesDialog(UnsavedPromptPurpose.Close);
            dialog.Show();
            try
            {
                var handle = new WindowInteropHelper(dialog).Handle;
                return (NativeWindowStyles.GetExtendedStyle(handle) & WsExTopmost) != 0;
            }
            finally
            {
                dialog.Close();
            }
        });

        Assert.True(topmost, "the prompt must be above other applications, not behind them");
    }

    [Fact]
    public void ASecondExitRequestWhileThePromptIsOpenDoesNotStackAnother()
    {
        var result = StaUi.Run(() =>
        {
            var window = CreateWindow();
            ((ToggleButton)window.FindName("HaloToggle")).IsChecked = false;

            var prompts = 0;
            var inner = true;
            window.UnsavedPromptOverride = () =>
            {
                prompts++;

                // What a second tray click does: it arrives while the first
                // prompt is still unanswered.
                inner = window.TryCloseForExit();
                return UnsavedCloseChoice.Cancel;
            };

            var outer = window.TryCloseForExit();
            return (outer, inner, prompts);
        });

        Assert.False(result.outer, "cancel keeps the app running");
        Assert.False(result.inner, "the stacked request is refused too");
        Assert.Equal(1, result.prompts);
    }

    private static MainWindow CreateWindow()
    {
        var window = new MainWindow();
        window.Bind(
            SettingsDefaults.Current,
            "E:\\ClipSprite\\artifacts\\tmp\\task-m2-4k\\data",
            _ => null,
            () => { },
            _ => throw new InvalidOperationException("No sprite import in this test."),
            (_, _) => new SpriteDeleteResult(false, "not-found", false));
        return window;
    }

    private static class NativeWindowStyles
    {
        private const int GwlExStyle = -20;

        internal static long GetExtendedStyle(IntPtr handle)
        {
            if (handle == IntPtr.Zero)
            {
                return 0;
            }

            return Environment.Is64BitProcess
                ? GetWindowLongPtrW(handle, GwlExStyle).ToInt64()
                : GetWindowLongW(handle, GwlExStyle);
        }

        [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW", SetLastError = true)]
        private static extern IntPtr GetWindowLongPtrW(IntPtr hWnd, int index);

        [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "GetWindowLongW", SetLastError = true)]
        private static extern int GetWindowLongW(IntPtr hWnd, int index);
    }
}