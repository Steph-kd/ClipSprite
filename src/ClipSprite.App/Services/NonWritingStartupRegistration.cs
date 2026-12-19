using ClipSprite.Shell.Startup;

namespace ClipSprite.App.Services;

/// <summary>
/// Reads the real startup registration but refuses to write it.
/// </summary>
/// <remarks>
/// M1-2A must not write the registry at all (§1.3): the real
/// <see cref="RunKeyStartupRegistration"/> is compiled and its
/// <c>IsEnabled</c> read path is exercised, while the write path stays
/// unreachable until a human accepts it before release. Refusing here - rather
/// than hiding the toggle - keeps the tray menu's five items honest: the user
/// sees the switch, toggles it in memory for this session, and gets told why
/// nothing was persisted.
/// </remarks>
public sealed class NonWritingStartupRegistration : IStartupRegistration
{
    private readonly IStartupRegistration _inner;
    private readonly Action<string> _log;
    private readonly Action _onWriteRefused;
    private bool _sessionValue;

    /// <summary>Wraps a registration so only reads reach it.</summary>
    public NonWritingStartupRegistration(
        IStartupRegistration inner,
        Action<string> log,
        Action onWriteRefused)
    {
        _inner = inner ?? throw new ArgumentNullException(nameof(inner));
        _log = log ?? (_ => { });
        _onWriteRefused = onWriteRefused ?? (() => { });
    }

    /// <summary>Number of write attempts refused; the evidence records this is non-zero only if a test tried.</summary>
    public int RefusedWrites { get; private set; }

    /// <inheritdoc />
    public bool IsEnabled()
    {
        try
        {
            return _inner.IsEnabled() || _sessionValue;
        }
        catch (Exception error)
        {
            _log("startup-read-failed:" + error.GetType().Name + ": " + error.Message);
            return _sessionValue;
        }
    }

    /// <inheritdoc />
    public void SetEnabled(bool enabled)
    {
        // Never reaches the registry: this build is not allowed to write it.
        RefusedWrites++;
        _sessionValue = enabled;
        _log("startup-write-refused: enabled=" + enabled + " (registry untouched, M1-2A boundary)");
        _onWriteRefused();
    }

    /// <inheritdoc />
    public string BuildCommand(string executablePath) => _inner.BuildCommand(executablePath);
}
