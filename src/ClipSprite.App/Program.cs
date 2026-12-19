using ClipSprite.Core.Supervision;

namespace ClipSprite.App;

/// <summary>
/// Custom entry point so a single-file <c>ClipSprite.exe</c> launched with
/// <c>--watch-pid</c> runs the out-of-process supervisor loop without loading
/// WPF, Direct3D or SkiaSharp.
/// </summary>
internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        if (SupervisorHost.IsRequested(args))
        {
            return SupervisorHost.Run(args);
        }

        var app = new App();
        app.InitializeComponent();
        return app.Run();
    }
}
