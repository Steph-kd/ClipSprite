namespace ClipSprite.App.Services;

/// <summary>The switches this build understands.</summary>
/// <param name="Autostart">Started from the Run key: no first-run dialog, no popup.</param>
/// <param name="PrintStartupCommand">Dry run: print the Run command and exit.</param>
/// <param name="Diagnostic">Name of a <c>--diagnose</c> run, or null.</param>
/// <param name="DiagnosticOutputPath">Where that run writes its JSON, or null.</param>
/// <param name="DiagnosticArgument">
/// Optional third value for diagnostics that take one (task M2-4C D3:
/// <c>--diagnose ui-stall &lt;path&gt; &lt;ms&gt;</c>), or null.
/// </param>
/// <param name="RestartedBySupervisor">
/// Set by the supervisor when it relaunches the app (task M2-4H, H-2): the
/// opening animation is skipped and no second supervisor is spawned.
/// </param>
/// <param name="SupervisorPid">
/// The supervisor already watching this process, as a string, or null.
/// </param>
/// <param name="ShowHelp">Print the usage (including every diagnostic name) and exit.</param>
public readonly record struct CommandLineOptions(
    bool Autostart,
    bool PrintStartupCommand,
    string? Diagnostic = null,
    string? DiagnosticOutputPath = null,
    string? DiagnosticArgument = null,
    bool RestartedBySupervisor = false,
    string? SupervisorPid = null,
    bool ShowHelp = false)
{
    /// <summary>
    /// S9 (R2 B-05): merges one data root's history into another and exits.
    /// Handled before the single instance, so it runs while the app is live.
    /// </summary>
    public const string MergeDataRootSwitch = "--merge-data-root";

    /// <summary>
    /// The non-switch values after a <c>--diagnose</c> output path, at most
    /// three, in order; element 0 is the same value as
    /// <see cref="DiagnosticArgument"/>. Never null.
    /// </summary>
    public IReadOnlyList<string> ExtraArguments { get; init; } = Array.Empty<string>();

    /// <summary>Switch written into the startup registration.</summary>
    public const string AutostartSwitch = "--autostart";

    /// <summary>Switch that prints the startup command without writing the registry.</summary>
    public const string PrintStartupSwitch = "--print-startup-command";

    /// <summary>Switch that runs one measurement and exits (§5.15).</summary>
    public const string DiagnoseSwitch = "--diagnose";

    /// <summary>Switch that prints the usage.</summary>
    public const string HelpSwitch = "--help";

    /// <summary>
    /// Switch the supervisor adds when it relaunches the app (task M2-4H,
    /// H-2). The old in-process restart helper is gone: a second process cannot
    /// be relaunched from the process that is hung, so the supervisor owns it.
    /// </summary>
    public const string RestartedBySupervisorSwitch = ClipSprite.Core.Supervision.SupervisorContract.RestartedBySupervisorSwitch;

    /// <summary>Switch carrying the pid of the supervisor already watching us.</summary>
    public const string SupervisorPidSwitch = ClipSprite.Core.Supervision.SupervisorContract.SupervisorPidSwitch;

    /// <summary>Parses the arguments, ignoring anything unrecognised.</summary>
    public static CommandLineOptions Parse(IReadOnlyList<string> arguments)
    {
        var autostart = false;
        var print = false;
        var help = false;
        var restartedBySupervisor = false;
        string? supervisorPid = null;
        string? diagnostic = null;
        string? diagnosticOutput = null;
        string? diagnosticArgument = null;
        IReadOnlyList<string> extraArguments = Array.Empty<string>();

        for (var index = 0; index < arguments.Count; index++)
        {
            var argument = arguments[index];

            if (string.Equals(argument, AutostartSwitch, StringComparison.OrdinalIgnoreCase))
            {
                autostart = true;
            }
            else if (string.Equals(argument, PrintStartupSwitch, StringComparison.OrdinalIgnoreCase))
            {
                print = true;
            }
            else if (string.Equals(argument, HelpSwitch, StringComparison.OrdinalIgnoreCase))
            {
                help = true;
            }
            else if (string.Equals(argument, RestartedBySupervisorSwitch, StringComparison.OrdinalIgnoreCase))
            {
                restartedBySupervisor = true;
            }
            else if (string.Equals(argument, SupervisorPidSwitch, StringComparison.OrdinalIgnoreCase))
            {
                if (index + 1 < arguments.Count && int.TryParse(arguments[index + 1], out var pid) && pid > 0)
                {
                    supervisorPid = pid.ToString(System.Globalization.CultureInfo.InvariantCulture);
                    index += 1;
                }
            }
            else if (string.Equals(argument, DiagnoseSwitch, StringComparison.OrdinalIgnoreCase))
            {
                // --diagnose <name> <outputPath> [arg]: name and path are
                // required, and a missing one must not silently turn into a
                // normal start. The third value is optional and only some
                // diagnostics take one (ui-stall's blocking duration).
                if (index + 2 < arguments.Count)
                {
                    diagnostic = arguments[index + 1];
                    diagnosticOutput = arguments[index + 2];
                    index += 2;

                    // R2 B-05: up to three values may follow the output path.
                    // Element 0 stays DiagnosticArgument, so every diagnostic
                    // that takes one argument reads exactly what it did before;
                    // merge-plan reads the pair from ExtraArguments.
                    var extra = new List<string>(3);
                    while (extra.Count < 3 &&
                        index + 1 < arguments.Count &&
                        !arguments[index + 1].StartsWith("--", StringComparison.Ordinal))
                    {
                        extra.Add(arguments[index + 1]);
                        index += 1;
                    }

                    if (extra.Count > 0)
                    {
                        diagnosticArgument = extra[0];
                        extraArguments = extra;
                    }
                }
                else
                {
                    diagnostic = string.Empty;
                }
            }
        }

        return new CommandLineOptions(
            autostart,
            print,
            diagnostic,
            diagnosticOutput,
            diagnosticArgument,
            restartedBySupervisor,
            supervisorPid,
            help)
        {
            ExtraArguments = extraArguments,
        };
    }

    /// <summary>The usage text, listing every diagnostic by name.</summary>
    public static string Usage { get; } = string.Join(
        Environment.NewLine,
        "ClipSprite",
        "  " + AutostartSwitch + "                     started from the Run key",
        "  " + PrintStartupSwitch + "     print the startup command and exit",
        "  " + HelpSwitch + "                       print this text and exit",
        "  " + DiagnoseSwitch + " <name> <path> [arg]   run one measurement, write JSON to <path>, exit 0",
        "  " + RestartedBySupervisorSwitch + "      set by the supervisor; skips the opening animation",
        "  " + SupervisorPidSwitch + " <pid>         reuse the supervisor already watching this process",
        "  " + MergeDataRootSwitch + " <report> <source> <target>   merge a data root's history and exit",
        "    names: " + string.Join(", ", DiagnosticCommands.All),
        "    settings-window and diagnostics-retention require an explicit data root as [arg];",
        "    without it they exit 2 (data-root-required) and touch nothing.");
}
