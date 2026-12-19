using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

namespace ClipSprite.Shell.SingleInstance;

/// <summary>
/// One ClipSprite process's claim on the single-instance name pair.
/// </summary>
/// <remarks>
/// A second process calls <see cref="TrySignalPrimary"/> instead of showing a
/// window; the primary hears it through <see cref="Activated"/>. The names carry
/// a hash of the executable path so two portable copies on one machine never
/// see each other (ADR-0009 §2.2).
/// </remarks>
public interface ISingleInstanceChannel : IDisposable
{
    /// <summary>True when this process created the mutex.</summary>
    bool IsPrimary { get; }

    /// <summary>Asks the primary process to show itself. False when it could not be reached.</summary>
    bool TrySignalPrimary();

    /// <summary>Raised in the primary process, on a thread-pool thread.</summary>
    event EventHandler? Activated;

    /// <summary>The names this channel owns, for logs.</summary>
    SingleInstanceNames Names { get; }
}

/// <summary>The named kernel objects used by one executable.</summary>
public readonly record struct SingleInstanceNames(string MutexName, string ActivateEventName)
{
    /// <summary>Number of hex characters taken from the executable path hash.</summary>
    public const int HashLength = 8;

    /// <summary>Builds the names for a full executable path.</summary>
    public static SingleInstanceNames ForExecutable(string executablePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(executablePath);

        var normalized = Path.GetFullPath(executablePath).ToUpperInvariant();
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(normalized));
        var suffix = Convert.ToHexString(hash)[..HashLength];

        return new SingleInstanceNames(
            @"Local\ClipSprite.SingleInstance." + suffix,
            @"Local\ClipSprite.Activate." + suffix);
    }
}

/// <summary>
/// Single-instance channel built from a named <see cref="Mutex"/> and a named
/// <see cref="EventWaitHandle"/>.
/// </summary>
/// <remarks>
/// The task book permits a named pipe but accepts a mutex plus event; the
/// event pair is used because it needs no listener thread of its own and the
/// signal is a single non-blocking set. The type keeps the contract name
/// <c>NamedPipeSingleInstanceChannel</c> only in the task text - the name here
/// says what it actually is, so a later pipe implementation can take the other
/// name without renaming call sites.
/// </remarks>
public sealed class MutexSingleInstanceChannel : ISingleInstanceChannel
{
    private readonly Mutex _mutex;
    private readonly EventWaitHandle _activateEvent;
    private readonly Action<string>? _log;
    private RegisteredWaitHandle? _registration;
    private bool _disposed;

    /// <summary>Creates the channel for <paramref name="executablePath"/>.</summary>
    /// <param name="executablePath">Full path of the running executable.</param>
    /// <param name="log">Receives diagnostic lines; null discards them.</param>
    public MutexSingleInstanceChannel(string executablePath, Action<string>? log = null)
        : this(SingleInstanceNames.ForExecutable(executablePath), log)
    {
    }

    /// <summary>Creates the channel from already-computed names (used by tests).</summary>
    public MutexSingleInstanceChannel(SingleInstanceNames names, Action<string>? log = null)
    {
        Names = names;
        _log = log;

        _mutex = new Mutex(initiallyOwned: false, names.MutexName);
        bool created;
        try
        {
            created = _mutex.WaitOne(0);
        }
        catch (AbandonedMutexException)
        {
            // The previous owner died without releasing. The mutex is ours now,
            // and taking it is exactly the right recovery.
            created = true;
            _log?.Invoke("single-instance: took over an abandoned mutex");
        }

        IsPrimary = created;

        _activateEvent = new EventWaitHandle(
            initialState: false,
            EventResetMode.AutoReset,
            names.ActivateEventName);

        if (IsPrimary)
        {
            _registration = ThreadPool.RegisterWaitForSingleObject(
                _activateEvent,
                (_, _) => RaiseActivated(),
                state: null,
                Timeout.Infinite,
                executeOnlyOnce: false);
        }

        // A non-primary channel never acquired the mutex, so it must not
        // release it: releasing a mutex this thread does not own throws.
    }

    /// <inheritdoc />
    public SingleInstanceNames Names { get; }

    /// <inheritdoc />
    public bool IsPrimary { get; }

    /// <inheritdoc />
    public event EventHandler? Activated;

    /// <inheritdoc />
    public bool TrySignalPrimary()
    {
        if (_disposed)
        {
            return false;
        }

        try
        {
            return _activateEvent.Set();
        }
        catch (ObjectDisposedException)
        {
            _log?.Invoke("single-instance: activate event is already closed");
            return false;
        }
        catch (Exception error) when (error is UnauthorizedAccessException or IOException)
        {
            _log?.Invoke("single-instance: signal failed: " + error.GetType().Name + ": " + error.Message);
            return false;
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;

        var registration = _registration;
        _registration = null;
        registration?.Unregister(null);

        _activateEvent.Dispose();

        if (IsPrimary)
        {
            try
            {
                _mutex.ReleaseMutex();
            }
            catch (ApplicationException)
            {
                // Not held on this thread (e.g. disposed on another thread);
                // closing the handle below still releases the name.
            }
        }

        _mutex.Dispose();
    }

    private void RaiseActivated()
    {
        try
        {
            Activated?.Invoke(this, EventArgs.Empty);
        }
        catch (Exception error)
        {
            _log?.Invoke(
                "single-instance: activation handler failed: " +
                error.GetType().Name + ": " + error.Message);
        }
    }
}
