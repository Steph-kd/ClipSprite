using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ClipSprite.App.Views;
using ClipSprite.Shell.Tests.App;
using Xunit;

namespace ClipSprite.Shell.Tests.App;

/// <summary>
/// Task M2-4I K-1/K-3: the first-run dialog carries the product icon (not a
/// letter "C" on an accent tile) and no longer shows the permanent
/// "不能选择网络位置。" hint.
/// </summary>
public sealed class FirstRunDialogM24ITests
{
    [Fact]
    public void First_run_dialog_shows_the_product_icon()
    {
        var rendered = StaUi.Run(() =>
        {
            // Off screen and non-activating: the dialog must never flash over
            // the user's desktop; only its own rendered pixels are read.
            var dialog = new FirstRunDialog
            {
                WindowStartupLocation = WindowStartupLocation.Manual,
                Left = -3000,
                Top = -3000,
                ShowActivated = false,
            };
            dialog.Show();
            dialog.UpdateLayout();

            var bitmap = new RenderTargetBitmap(560, 400, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(dialog);
            bitmap.Freeze();
            dialog.Close();

            return bitmap;
        });

        // The 22×22 icon tile sits at (18, 15)-(40, 37) inside the window.
        // Sample its centre: a drawn icon has non-uniform pixels; the old
        // letter "C" tile was a flat accent fill with white text, and the
        // broken-resource case is uniformly transparent.
        var cropped = new CroppedBitmap(rendered, new Int32Rect(18, 15, 22, 22));
        var pixels = new byte[22 * 22 * 4];
        cropped.CopyPixels(pixels, 22 * 4, 0);

        var distinctColors = new HashSet<(byte, byte, byte, byte)>();
        for (var offset = 0; offset < pixels.Length; offset += 4)
        {
            distinctColors.Add((pixels[offset], pixels[offset + 1], pixels[offset + 2], pixels[offset + 3]));
        }

        Assert.True(distinctColors.Count > 3, $"the icon tile holds {distinctColors.Count} distinct colours");
        Assert.Contains(distinctColors, c => c.Item4 > 200);
    }

    [Fact]
    public void First_run_dialog_has_no_permanent_network_hint()
    {
        var texts = StaUi.Run(() =>
        {
            var dialog = new FirstRunDialog
            {
                WindowStartupLocation = WindowStartupLocation.Manual,
                Left = -3000,
                Top = -3000,
                ShowActivated = false,
            };
            dialog.Show();
            dialog.UpdateLayout();
            var found = Descendants(dialog)
                .OfType<System.Windows.Controls.TextBlock>()
                .Select(block => block.Text)
                .Where(text => !string.IsNullOrWhiteSpace(text))
                .ToArray();
            dialog.Close();
            return found;
        });

        Assert.DoesNotContain(texts, text => text.Contains("网络位置"));

        // The network path is still refused - the sentence moved to the error
        // line the 继续 button shows on a failed validation.
        Assert.Equal("不能使用网络位置。", FirstRunDialog.DescribeRejection("unc-path"));
    }

    private static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(root); index++)
        {
            var child = VisualTreeHelper.GetChild(root, index);
            yield return child;
            foreach (var deeper in Descendants(child))
            {
                yield return deeper;
            }
        }
    }
}
