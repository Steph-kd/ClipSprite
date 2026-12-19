using ClipSprite.Spikes.M0.Visual.Cli;
using ClipSprite.Spikes.M0.Visual.Demo;
using ClipSprite.Spikes.M0.Visual.Emoji;
using ClipSprite.Spikes.M0.Visual.Overlay;
using ClipSprite.Spikes.M0.Visual.Sprites;
using ClipSprite.Spikes.M0.Visual.Storage;
using ClipSprite.Spikes.M0.Visual.Uia;

namespace ClipSprite.Spikes.M0.Visual;

/// <summary>
/// Console host for the 0.2B-1 visual spikes.
/// </summary>
/// <remarks>
/// <para>
/// The project is an <c>Exe</c> and not a <c>WinExe</c> so that metrics printed
/// here survive to the caller's console and the process can return an exit
/// code; a <c>WinExe</c> would swallow stdout.
/// </para>
/// <para>
/// <c>[STAThread]</c> is required: with <c>UseWPF</c>, both the WPF window in
/// route A and the <c>UpdateLayeredWindow</c> popup in route B must be created
/// on a single-threaded-apartment thread, and UI Automation is happier when the
/// process is not MTA at entry.
/// </para>
/// </remarks>
public static class Program
{
    /// <summary>Command dispatch, in the shape the M0 console spike already uses.</summary>
    [STAThread]
    public static int Main(string[] args)
    {
        var options = CommandLineOptions.Parse(args);
        var command = options.Positional.Count > 0 ? options.Positional[0].ToLowerInvariant() : "help";

        return command switch
        {
            "overlay" => OverlayScenario.Run(options),
            "uia" => UiaScenario.Run(options),
            "demo" => DemoScenario.Run(options),
            "storage" => StorageScenario.Run(options),
            "decode" => SpriteScenario.Run(options),
            "emoji" => EmojiScenario.Run(options),
            "zwj" => ZwjScenario.Run(options),
            "demo-live" => DemoLiveScenario.Run(options),
            "dwdiag" => DWriteDiagnostics.Run(),
            "uia-target" => UiaTarget.Run(options),
            "hung-window" => HungWindow.Run(options),
            "help" => PrintHelp(),
            _ => Unknown(command),
        };
    }

    private static int PrintHelp()
    {
        Console.WriteLine("ClipSprite 0.2B-1 visual spike host");
        Console.WriteLine();
        Console.WriteLine("  overlay --route a|b [--seconds 3] [--samples 20] [--out <dir>] [--no-click-probe]");
        Console.WriteLine("  uia [--self-test] [--hwnd <n>] [--timeout-ms 150] [--out <dir>]");
        Console.WriteLine("  uia-target [--seconds 30]");
        Console.WriteLine("  hung-window [--visible-ms 600]");
        Console.WriteLine("  decode [--out <dir>]");
        Console.WriteLine("  storage [--out <dir>]");
        Console.WriteLine("  demo [--out <dir>]");
        Console.WriteLine("  emoji [--text <s>] [--size 96] [--out <dir>]");
        Console.WriteLine("  zwj [--size 96] [--out <dir>]");
        Console.WriteLine("  demo-live [--self-test] [--target-title <text>] [--rect L,T,W,H] [--sprite <png>] [--seconds 1.5] [--out <dir>]");
        Console.WriteLine("  dwdiag");
        Console.WriteLine();
        return 0;
    }

    private static int Unknown(string command)
    {
        Console.Error.WriteLine($"unknown command '{command}'; run with 'help' to list the commands.");
        return 2;
    }
}
