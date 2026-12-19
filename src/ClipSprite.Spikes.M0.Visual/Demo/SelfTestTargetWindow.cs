using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Threading;

namespace ClipSprite.Spikes.M0.Visual.Demo;

/// <summary>
/// A real, visible window with a real text selection, for the demo to point at.
/// </summary>
/// <remarks>
/// <para>
/// The window runs on its own STA thread with its own dispatcher, because the
/// demo thread has to keep pumping messages for the layered overlay. The two
/// threads are in the same process, but the selection is read through UI
/// Automation exactly as it would be for another application - the probe does
/// not know where the window lives.
/// </para>
/// <para>
/// This is the "a human can see it" part of the task: without a target on
/// screen the demo would only be able to prove that pixels were produced, not
/// that they were produced next to a selection somebody made.
/// </para>
/// </remarks>
internal sealed class SelfTestTargetWindow : IDisposable
{
    private readonly Thread _thread;
    private readonly ManualResetEventSlim _ready = new(false);
    private readonly string _title;
    private readonly string _text;
    private readonly int _selectionStart;
    private readonly int _selectionLength;

    private IntPtr _handle;
    private Dispatcher? _dispatcher;
    private Window? _window;

    private SelfTestTargetWindow(string title, string text, int selectionStart, int selectionLength)
    {
        _title = title;
        _text = text;
        _selectionStart = selectionStart;
        _selectionLength = selectionLength;

        _thread = new Thread(Run)
        {
            IsBackground = true,
            Name = "ClipSprite demo target window",
        };
        _thread.SetApartmentState(ApartmentState.STA);
    }

    /// <summary>The target window handle, valid once <see cref="Start"/> returns.</summary>
    public IntPtr Handle => _handle;

    /// <summary>Starts the window and waits until it has been shown and selected.</summary>
    public static SelfTestTargetWindow Start(string title, string text, int selectionStart, int selectionLength)
    {
        var window = new SelfTestTargetWindow(title, text, selectionStart, selectionLength);
        window._thread.Start();

        if (!window._ready.Wait(TimeSpan.FromSeconds(15)))
        {
            throw new InvalidOperationException("the self-test window did not appear within 15s");
        }

        return window;
    }

    private void Run()
    {
        var box = new TextBox
        {
            Text = _text,
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap,
            FontSize = 20,
            Margin = new Thickness(16),
        };

        var window = new Window
        {
            Title = _title,
            Width = 560,
            Height = 220,
            WindowStartupLocation = WindowStartupLocation.CenterScreen,
            Content = box,
            Topmost = true,
        };

        window.Loaded += (_, _) =>
        {
            box.Focus();
            box.Select(_selectionStart, _selectionLength);
            window.Activate();

            _handle = new WindowInteropHelper(window).Handle;
            _dispatcher = Dispatcher.CurrentDispatcher;
            _ready.Set();
        };

        _window = window;
        window.Show();
        Dispatcher.Run();
    }

    /// <summary>Closes the window and waits for its thread.</summary>
    public void Dispose()
    {
        try
        {
            _dispatcher?.Invoke(() => _window?.Close());
            _dispatcher?.InvokeShutdown();
        }
        catch (InvalidOperationException)
        {
            // The dispatcher already shut down: nothing left to close.
        }
        catch (TaskCanceledException)
        {
            // Shutdown raced with the close request; the window is going away
            // either way.
        }

        _thread.Join(TimeSpan.FromSeconds(5));
        _ready.Dispose();
    }
}
