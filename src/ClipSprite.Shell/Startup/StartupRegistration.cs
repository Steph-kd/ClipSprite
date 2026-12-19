using System.Globalization;

namespace ClipSprite.Shell.Startup;

/// <summary>Reads and writes the per-user startup registration.</summary>
public interface IStartupRegistration
{
    /// <summary>True when the current user's Run key has the value.</summary>
    bool IsEnabled();

    /// <summary>Creates or removes the Run value.</summary>
    void SetEnabled(bool enabled);

    /// <summary>The exact command line the Run value would hold.</summary>
    string BuildCommand(string executablePath);
}

/// <summary>Builds the Run command line.</summary>
public static class StartupCommand
{
    /// <summary>Argument appended to the executable path.</summary>
    public const string AutostartArgument = "--autostart";

    /// <summary>
    /// Formats <c>"&lt;exe&gt;" --autostart</c>. The path is always quoted:
    /// Windows accepts quotes on paths without spaces, and quoting
    /// unconditionally means a path cannot become unquoted by accident when a
    /// user later moves the file into a directory with spaces.
    /// </summary>
    /// <exception cref="ArgumentException">The path is empty, relative, or contains a quote.</exception>
    public static string Build(string executablePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(executablePath);

        if (!Path.IsPathFullyQualified(executablePath))
        {
            throw new ArgumentException(
                "executable-path-must-be-absolute:" + executablePath,
                nameof(executablePath));
        }

        if (executablePath.Contains('"', StringComparison.Ordinal))
        {
            throw new ArgumentException(
                "executable-path-contains-quote:" + executablePath,
                nameof(executablePath));
        }

        return "\"" + Path.GetFullPath(executablePath) + "\" " + AutostartArgument;
    }

    /// <summary>Extracts the executable path from a command line, or null.</summary>
    public static string? TryGetExecutablePath(string? command)
    {
        if (string.IsNullOrWhiteSpace(command))
        {
            return null;
        }

        var trimmed = command.TrimStart();
        if (trimmed.StartsWith('"'))
        {
            var end = trimmed.IndexOf('"', 1);
            return end > 1 ? trimmed[1..end] : null;
        }

        var space = trimmed.IndexOf(' ', StringComparison.Ordinal);
        return space > 0 ? trimmed[..space] : trimmed;
    }
}

/// <summary>
/// The real <c>HKCU\Software\Microsoft\Windows\CurrentVersion\Run</c>
/// registration.
/// </summary>
/// <remarks>
/// Task M2-4J F-12: this is the only place the product writes the registry,
/// and it writes exactly one value - <c>ClipSprite</c> under the per-user Run
/// key. The store is injected so unit tests exercise the same code against a
/// dictionary instead of the real key.
/// </remarks>
public sealed class RunKeyStartupRegistration : IStartupRegistration
{
    /// <summary>Run key path under HKCU.</summary>
    public const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";

    /// <summary>Value name within the Run key.</summary>
    public const string ValueName = "ClipSprite";

    private readonly IRegistryStore _store;

    /// <summary>Creates the registration for the current user.</summary>
    public RunKeyStartupRegistration(
        IRegistryStore? store = null,
        string valueName = ValueName,
        string keyPath = RunKeyPath)
    {
        _store = store ?? new RegistryStore();
        ValueNameOverride = valueName;
        KeyPathOverride = keyPath;
    }

    /// <summary>Value name used by this instance.</summary>
    public string ValueNameOverride { get; }

    /// <summary>Run key path used by this instance.</summary>
    public string KeyPathOverride { get; }

    /// <inheritdoc />
    public bool IsEnabled()
    {
        try
        {
            var value = _store.GetString(KeyPathOverride, ValueNameOverride);
            return !string.IsNullOrWhiteSpace(value);
        }
        catch (Exception error) when (error is System.Security.SecurityException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <inheritdoc />
    public void SetEnabled(bool enabled)
    {
        if (enabled)
        {
            var command = BuildCommand(Environment.ProcessPath
                ?? throw new InvalidOperationException("process-path-unavailable"));
            _store.SetString(KeyPathOverride, ValueNameOverride, command);
        }
        else
        {
            _store.DeleteValue(KeyPathOverride, ValueNameOverride);
        }
    }

    /// <inheritdoc />
    public string BuildCommand(string executablePath) => StartupCommand.Build(executablePath);
}
