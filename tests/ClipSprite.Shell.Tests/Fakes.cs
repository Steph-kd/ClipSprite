using System.IO;
using ClipSprite.Shell.App;
using ClipSprite.Shell.Settings;
using ClipSprite.Shell.SingleInstance;
using ClipSprite.Shell.Tray;

namespace ClipSprite.Shell.Tests;

internal sealed class RecordingCapture : ICaptureShutdown
{
    private readonly List<string> _log;

    public RecordingCapture(List<string> log) => _log = log;

    public bool ThrowOnStop { get; set; }

    public bool Timeout { get; set; }

    public int StopCount { get; private set; }

    public int WaitCount { get; private set; }

    public void Stop()
    {
        StopCount++;
        _log.Add("capture-stop");
        if (ThrowOnStop)
        {
            throw new InvalidOperationException("capture stop failed");
        }
    }

    public Task WaitForIdleAsync(TimeSpan timeout, CancellationToken cancellationToken = default)
    {
        WaitCount++;
        _log.Add("capture-wait");
        return Timeout
            ? Task.FromException(new TimeoutException("capture did not go idle"))
            : Task.CompletedTask;
    }
}

internal sealed class RecordingDisposable : IDisposable
{
    private readonly List<string> _log;
    private readonly string _name;

    public RecordingDisposable(List<string> log, string name)
    {
        _log = log;
        _name = name;
    }

    public int DisposeCount { get; private set; }

    public void Dispose()
    {
        DisposeCount++;
        _log.Add(_name);
    }
}

#pragma warning disable CS0067 // The events exist to satisfy the contract; tests raise none.
internal sealed class FakeTrayIcon : ITrayIcon
{
    private readonly List<string> _log;

    public FakeTrayIcon(List<string> log) => _log = log;

    public int DisposeCount { get; private set; }

    public event EventHandler? LeftClick;
    public event EventHandler? ExitRequested;
    public event EventHandler? SettingsRequested;
    public event EventHandler<bool>? PauseToggled;
    public event EventHandler<bool>? StartupToggled;
    public event EventHandler? RestartRequested;

    public int WarningCount { get; private set; }

    public int ExitWarningCount { get; private set; }

    public string? LastBalloon { get; private set; }

    public void Show() => _log.Add("tray-show");

    public void Hide() => _log.Add("tray-hide");

    public void SetTooltip(string text) => _log.Add("tray-tooltip:" + text);

    public void EnterWarningState(string balloonText)
    {
        WarningCount++;
        LastBalloon = balloonText;
        _log.Add("tray-warning:" + balloonText);
    }

    public void ExitWarningState()
    {
        ExitWarningCount++;
        _log.Add("tray-warning-clear");
    }

    public void Dispose()
    {
        DisposeCount++;
        _log.Add("tray");
    }
}
#pragma warning restore CS0067

internal sealed class FakeSingleInstanceChannel : ISingleInstanceChannel
{
    private readonly List<string> _log;

    public FakeSingleInstanceChannel(List<string> log, bool isPrimary = true)
    {
        _log = log;
        IsPrimary = isPrimary;
        Names = new SingleInstanceNames(@"Local\fake-mutex", @"Local\fake-event");
    }

    public bool IsPrimary { get; }

    public SingleInstanceNames Names { get; }

    public int DisposeCount { get; private set; }

    public event EventHandler? Activated;

    public bool TrySignalPrimary() => false;

    public void RaiseActivated() => Activated?.Invoke(this, EventArgs.Empty);

    public void Dispose()
    {
        DisposeCount++;
        _log.Add("mutex");
    }
}

internal sealed class FakeSettingsStore : ISettingsStore
{
    public ClipSpriteSettings Current { get; set; } = SettingsDefaults.Current;

    public int SaveCount { get; private set; }

    public Exception? SaveFailure { get; set; }

    public ClipSpriteSettings Load() => Current;

    public void Save(ClipSpriteSettings value)
    {
        SaveCount++;
        if (SaveFailure is not null)
        {
            throw SaveFailure;
        }

        Current = value;
    }

    public static string NewConfigPath(TempDirectory directory)
        => Path.Combine(directory.Path, "config.json");
}
