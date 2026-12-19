namespace ClipSprite.Spikes.M0.Cli;

/// <summary>
/// Minimal "--name value" / "--flag" parser.
/// </summary>
/// <remarks>
/// The first two positional arguments are the command group and command name;
/// everything after them is a switch pair. Unknown switches are kept (the
/// scenario decides whether they matter) so that child roles can reuse the
/// same parser without a second grammar.
/// </remarks>
public sealed class CommandLineOptions
{
    private readonly Dictionary<string, string> _values;

    private CommandLineOptions(Dictionary<string, string> values, IReadOnlyList<string> positional)
    {
        _values = values;
        Positional = positional;
    }

    public IReadOnlyList<string> Positional { get; }

    public static CommandLineOptions Parse(IReadOnlyList<string> args)
    {
        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var positional = new List<string>();

        for (var i = 0; i < args.Count; i++)
        {
            var current = args[i];
            if (!current.StartsWith("--", StringComparison.Ordinal))
            {
                positional.Add(current);
                continue;
            }

            var name = current[2..];
            var equalsAt = name.IndexOf('=', StringComparison.Ordinal);
            if (equalsAt >= 0)
            {
                values[name[..equalsAt]] = name[(equalsAt + 1)..];
                continue;
            }

            if (i + 1 < args.Count && !args[i + 1].StartsWith("--", StringComparison.Ordinal))
            {
                values[name] = args[i + 1];
                i++;
            }
            else
            {
                values[name] = "true";
            }
        }

        return new CommandLineOptions(values, positional);
    }

    public bool TryGet(string name, out string value)
    {
        if (_values.TryGetValue(name, out var found))
        {
            value = found;
            return true;
        }

        value = string.Empty;
        return false;
    }

    public string Get(string name, string fallback) => _values.TryGetValue(name, out var value) ? value : fallback;

    public int GetInt(string name, int fallback) =>
        _values.TryGetValue(name, out var value) && int.TryParse(value, out var parsed) ? parsed : fallback;

    public bool Has(string name) => _values.ContainsKey(name);
}
