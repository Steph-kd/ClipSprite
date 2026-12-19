using System.Windows;
using System.Windows.Threading;

namespace ClipSprite.Shell.Tests.App;

/// <summary>
/// One STA thread with a WPF Application and a running dispatcher, shared by
/// the settings-window interaction tests. WPF allows only one Application per
/// process, so the thread is created once and reused.
/// </summary>
internal static class StaUi
{
    private static readonly Lock Gate = new();
    private static Dispatcher? _dispatcher;
    private static Exception? _startupFailure;

    public static Dispatcher Dispatcher
    {
        get
        {
            lock (Gate)
            {
                if (_dispatcher is not null)
                {
                    return _dispatcher;
                }

                using var ready = new ManualResetEventSlim();
                var thread = new Thread(() =>
                {
                    try
                    {
                        var app = new ClipSprite.App.App();
                        app.InitializeComponent();
                        _dispatcher = Dispatcher.CurrentDispatcher;
                    }
                    catch (Exception ex)
                    {
                        _startupFailure = ex;
                    }
                    finally
                    {
                        ready.Set();
                    }

                    Dispatcher.Run();
                })
                {
                    IsBackground = true,
                    Name = "ClipSprite STA UI",
                };

                thread.SetApartmentState(ApartmentState.STA);
                thread.Start();
                ready.Wait();

                if (_startupFailure is not null)
                {
                    throw new InvalidOperationException("WPF test host failed to start.", _startupFailure);
                }

                return _dispatcher!;
            }
        }
    }

    public static T Run<T>(Func<T> action) => Dispatcher.Invoke(action);

    public static void Run(Action action) => Dispatcher.Invoke(action);
}
