using ClipSprite.Spikes.M0.Roles;

namespace ClipSprite.Spikes.M0.Cli;

/// <summary>
/// Internal child modes. Reached only through <c>--role</c>, never through the
/// public command table, and they never appear in the usage text.
/// </summary>
public static class ChildRoles
{
    public static int Run(string role, CommandLineOptions options) => role.ToLowerInvariant() switch
    {
        "foreign-writer" => ClipboardChildRoles.ForeignWriter(options),
        "busy-holder" => ClipboardChildRoles.BusyHolder(options),
        _ => Unknown(role),
    };

    private static int Unknown(string role)
    {
        Console.Error.WriteLine($"unknown child role: {role}");
        return 2;
    }
}
