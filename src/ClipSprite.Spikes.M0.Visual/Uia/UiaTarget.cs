using System.Diagnostics;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using ClipSprite.Platform.Windows.Overlay;
using ClipSprite.Spikes.M0.Visual.Cli;
using ClipSprite.Spikes.M0.Visual.Overlay;

namespace ClipSprite.Spikes.M0.Visual.Uia;

/// <summary>
/// A second process that shows one text box with a known selection, so the
/// parent can probe a window it does not own.
/// </summary>
/// <remarks>
/// <para>
/// The in-process self-test proves the geometry but not the cross-process path:
/// UIA serves same-process elements through the local provider, which is a
/// different code path from the proxy that talks to another process. This role
/// exists so the cross-process path is exercised against a real external
/// window, rather than being asserted.
/// </para>
/// <para>
/// The rectangle is computed here, by the process that owns the control, and
/// printed; the parent compares its probe against that number. Neither side
/// can quietly agree with the other by construction.
/// </para>
/// </remarks>
internal static class UiaTarget
{
    private const string Content = "0123456789ABCDEFGHIJ";
    private const int SelectionStart = 5;
    private const int SelectionEnd = 12;

    internal static int Run(CommandLineOptions options)
    {
        var seconds = options.GetInt("seconds", 30);

        var box = new TextBox
        {
            Text = Content,
            FontFamily = new FontFamily("Consolas"),
            FontSize = 20,
            Padding = new Thickness(8),
            Margin = new Thickness(12),
        };

        var window = new Window
        {
            Title = "ClipSprite UIA cross-process target",
            Width = 620,
            Height = 150,
            WindowStartupLocation = WindowStartupLocation.CenterScreen,
            Topmost = true,
            Content = box,
        };

        var dispatcher = Dispatcher.CurrentDispatcher;

        window.ContentRendered += async (_, _) =>
        {
            try
            {
                await Task.Delay(400);
                window.Activate();
                _ = box.Focus();
                box.Select(SelectionStart, SelectionEnd - SelectionStart);
                await Task.Delay(300);

                var hwnd = new WindowInteropHelper(window).Handle;
                var rect = ExpectedRect(box, SelectionStart, SelectionEnd);

                Console.WriteLine(string.Create(
                    CultureInfo.InvariantCulture,
                    $"uia-target hwnd={hwnd.ToInt64()} start={SelectionStart} end={SelectionEnd} left={rect.Left} top={rect.Top} width={rect.Width} height={rect.Height}"));
                Console.Out.Flush();

                var stop = new DispatcherTimer(
                    TimeSpan.FromSeconds(seconds),
                    DispatcherPriority.Send,
                    (_, _) => dispatcher.InvokeShutdown(),
                    dispatcher);

                stop.Start();
            }
#pragma warning disable CA1031 // A target that dies silently would look like a probe failure.
            catch (Exception ex)
#pragma warning restore CA1031
            {
                Console.Error.WriteLine("uia-target: " + ex);
                Console.Error.Flush();
                dispatcher.InvokeShutdown();
            }
        };

        window.Show();
        Dispatcher.Run();
        return 0;
    }

    private static PhysicalRect ExpectedRect(TextBox box, int start, int end)
    {
        double left = double.MaxValue, top = double.MaxValue;
        double right = double.MinValue, bottom = double.MinValue;

        for (var i = start; i < end; i++)
        {
            foreach (var trailing in (ReadOnlySpan<bool>)[false, true])
            {
                var rect = box.GetRectFromCharacterIndex(i, trailing);
                if (rect.IsEmpty)
                {
                    continue;
                }

                var topLeft = box.PointToScreen(rect.TopLeft);
                var bottomRight = box.PointToScreen(rect.BottomRight);

                left = Math.Min(left, topLeft.X);
                top = Math.Min(top, topLeft.Y);
                right = Math.Max(right, bottomRight.X);
                bottom = Math.Max(bottom, bottomRight.Y);
            }
        }

        if (right <= left || bottom <= top)
        {
            return default;
        }

        return new PhysicalRect(
            (int)Math.Round(left, MidpointRounding.AwayFromZero),
            (int)Math.Round(top, MidpointRounding.AwayFromZero),
            (int)Math.Round(right - left, MidpointRounding.AwayFromZero),
            (int)Math.Round(bottom - top, MidpointRounding.AwayFromZero));
    }
}
