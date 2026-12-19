namespace ClipSprite.Spikes.M0.Visual.Cli;

/// <summary>
/// Minimal <c>--name value</c> / <c>--name=value</c> / <c>--flag</c> parser.
/// </summary>
/// <remarks>
/// Hand-rolled on purpose: the task book forbids pulling a command-line parsing
/// package into a spike, and the M0 console spike already parses its arguments
/// this way, so the two hosts stay consistent.
/// </remarks>
public sealed class CommandLineOptions
{
    private readonly Dictionary<string, string> _values;
    private readonly List<string> _positional;

    private CommandLineOptions(List<string> positional, Dictionary<string, string> values)
    {
        _positional = positional;
        _values = values;
    }

    /// <summary>Arguments that did not start with <c>--</c>, in order.</summary>
    public IReadOnlyList<string> Positional => _positional;

    /// <summary>Parses raw <c>Main</c> arguments.</summary>
    public static CommandLineOptions Parse(IReadOnlyList<string> args)
    {
        ArgumentNullException.ThrowIfNull(args);

        var positional = new List<string>();
        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        for (var i = 0; i < args.Count; i++)
        {
            var arg = args[i];
            if (!arg.StartsWith("--", StringComparison.Ordinal))
            {
                positional.Add(arg);
                continue;
            }

            var body = arg[2..];
            if (body.Length == 0)
            {
                positional.Add(arg);
                continue;
            }

            var separator = body.IndexOf('=', StringComparison.Ordinal);
            if (separator >= 0)
            {
                values[body[..separator]] = body[(separator + 1)..];
                continue;
            }

            if (i + 1 < args.Count && !args[i + 1].StartsWith("--", StringComparison.Ordinal))
            {
                values[body] = args[++i];
                continue;
            }

            values[body] = "true";
        }

        return new CommandLineOptions(positional, values);
    }

    /// <summary>True when the option was present, whatever its value.</summary>
    public bool Has(string name) => _values.ContainsKey(name);

    /// <summary>Reads a raw value.</summary>
    public bool TryGet(string name, out string value) => _values.TryGetValue(name, out value!);

    /// <summary>Reads a value, falling back to <paramref name="fallback"/>.</summary>
    public string Get(string name, string fallback) =>
        _values.TryGetValue(name, out var value) ? value : fallback;

    /// <summary>Reads an integer value, falling back to <paramref name="fallback"/>.</summary>
    public int GetInt(string name, int fallback) =>
        _values.TryGetValue(name, out var value) && int.TryParse(value, out var parsed) ? parsed : fallback;

    /// <summary>Reads a double value, falling back to <paramref name="fallback"/>.</summary>
    public double GetDouble(string name, double fallback) =>
        _values.TryGetValue(name, out var value) && double.TryParse(value, out var parsed) ? parsed : fallback;
}
