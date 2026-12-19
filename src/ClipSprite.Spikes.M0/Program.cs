using ClipSprite.Spikes.M0.Cli;
using ClipSprite.Spikes.M0.Scenarios;

namespace ClipSprite.Spikes.M0;

/// <summary>
/// Spike host entry point. Hand-rolled dispatch: the task book forbids adding a
/// command line parser package, and the surface is small enough to keep flat.
/// </summary>
public static class Program
{
    public static int Main(string[] args)
    {
        if (args.Length == 0)
        {
            PrintUsage();
            return 2;
        }

        try
        {
            var options = CommandLineOptions.Parse(args);

            // Internal child roles, not part of the public command table.
            if (options.TryGet("role", out var role))
            {
                return ChildRoles.Run(role, options);
            }

            var group = args.Length > 0 ? args[0] : string.Empty;
            var command = args.Length > 1 ? args[1] : string.Empty;

            return (group, command) switch
            {
                ("clipboard", "watch") => ClipboardScenarios.Watch(options),
                ("clipboard", "select-only") => ClipboardScenarios.SelectOnly(options),
                ("clipboard", "copy-edit") => ClipboardScenarios.CopyEdit(options),
                ("clipboard", "fixed-repeat") => ClipboardScenarios.FixedRepeat(options),
                ("clipboard", "self-write") => ClipboardScenarios.SelfWrite(options),
                ("clipboard", "foreign-write") => ClipboardScenarios.ForeignWrite(options),
                ("clipboard", "busy") => ClipboardScenarios.Busy(options),
                ("clipboard", "all") => ClipboardScenarios.All(options),
                ("keyboard", "hook") => KeyboardScenarios.Hook(options),
                ("keyboard", "rawinput") => KeyboardScenarios.RawInput(options),
                ("keyboard", "fallback") => KeyboardScenarios.Fallback(options),
                ("keyboard", "all") => KeyboardScenarios.Hook(options),
                _ => Unknown(group, command),
            };
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine("spike error: " + ex);
            return 1;
        }
    }

    private static int Unknown(string group, string command)
    {
        Console.Error.WriteLine($"unknown command: '{group} {command}'");
        PrintUsage();
        return 2;
    }

    private static void PrintUsage()
    {
        Console.WriteLine("ClipSprite.Spikes.M0 - M0 spike host");
        Console.WriteLine("  clipboard watch        --seconds <n> --out <path.jsonl>");
        Console.WriteLine("  clipboard select-only  --repeat <n> --out <path.jsonl>");
        Console.WriteLine("  clipboard copy-edit    --stimulus wm-copy|ctrl+c|human --repeat <n> [--allow-fallback] [--timeout-seconds <n>] --out <path.jsonl>");
        Console.WriteLine("  clipboard self-write   --text <t> --repeat <n> --out <path.jsonl>");
        Console.WriteLine("  clipboard foreign-write --text <t> --repeat <n> --out <path.jsonl>");
        Console.WriteLine("  clipboard busy         --hold-ms <a,b,c,d> --out <path.jsonl>");
        Console.WriteLine("  clipboard all          --out-dir <dir>");
        Console.WriteLine("  keyboard hook          --seconds <n> --out <path.jsonl>");
        Console.WriteLine("  keyboard rawinput      --seconds <n> --out <path.jsonl>");
        Console.WriteLine("  keyboard fallback      --out <path.jsonl>");
        Console.WriteLine("  keyboard all           --out-dir <dir>");
    }
}
