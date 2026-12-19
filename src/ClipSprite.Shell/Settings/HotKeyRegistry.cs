using ClipSprite.Platform.Windows.Input;
using ClipSprite.Shell.Tray;

namespace ClipSprite.Shell.Settings;

/// <summary>
/// A global hot-key registration surface. The Win32 implementation lives in
/// ClipSprite.Platform.Windows and registers on the tray thread; this
/// interface lets the App and tests depend on the contract only (task M2-4F S3).
/// </summary>
public interface IHotKeyRegistry : IDisposable
{
    /// <summary>Raised on the owning thread when the combination is pressed.</summary>
    event Action? Triggered;

    /// <summary>
    /// Registers the combination. Returns true on success; on failure
    /// <paramref name="error"/> carries a user-facing reason (1409 → the
    /// "already used by another program" text).
    /// </summary>
    bool TryRegister(HotKeySpec spec, out string error);

    /// <summary>Unregisters the current combination, if any.</summary>
    void Unregister();
}

/// <summary>
/// The real registry: delegates Win32 registration to the tray thread (which
/// owns the HWND and message loop). Keeps the old spec on a failed register so
/// the caller can roll back (task S3 "keep old combination when new fails").
/// </summary>
public sealed class TrayHotKeyRegistry : IHotKeyRegistry
{
    internal delegate bool RegisterHotKeyDelegate(uint modifiers, ushort virtualKey, out string error);

    private readonly RegisterHotKeyDelegate _register;
    private readonly Action _unregister;
    private HotKeySpec _current;
    private bool _disposed;

    public TrayHotKeyRegistry(ShellNotifyIconTray tray)
    {
        if (tray is null) throw new ArgumentNullException(nameof(tray));
        _register = tray.TryRegisterHotKey;
        _unregister = tray.UnregisterHotKey;
    }

    /// <summary>Test seam: inject the tray-thread registration functions.</summary>
    internal TrayHotKeyRegistry(RegisterHotKeyDelegate register, Action unregister)
    {
        _register = register;
        _unregister = unregister;
    }

    public event Action? Triggered;

    public bool TryRegister(HotKeySpec spec, out string error)
    {
        error = string.Empty;
        if (_disposed)
        {
            error = "registry-disposed";
            return false;
        }

        // Empty spec disables registration (Validate would reject an empty key).
        if (spec == default)
        {
            _unregister();
            _current = default;
            return true;
        }

        var (ok, reason) = HotKeyText.Validate(spec);
        if (!ok)
        {
            error = reason;
            return false;
        }

        var modifiers = Win32HotKey.Modifiers(spec.Ctrl, spec.Alt, spec.Shift, spec.Win);
        var vk = Win32HotKey.VirtualKey(spec.Key);
        if (vk == 0)
        {
            error = "unknown-key:" + spec.Key;
            return false;
        }

        if (!_register(modifiers, vk, out error))
        {
            // Keep _current unchanged: the old working combination stays live.
            return false;
        }

        _current = spec;
        return true;
    }

    public void Unregister()
    {
        _unregister();
        _current = default;
    }

    /// <summary>Called by the App when WM_HOTKEY fires on the tray thread.</summary>
    internal void OnTriggered() => Triggered?.Invoke();

    /// <summary>The last successfully registered combination (for diagnostics).</summary>
    public HotKeySpec Current => _current;

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Unregister();
    }
}

/// <summary>A registry that registers nothing — used in diagnostics and tests.</summary>
public sealed class NullHotKeyRegistry : IHotKeyRegistry
{
    public event Action? Triggered;

    public bool TryRegister(HotKeySpec spec, out string error)
    {
        error = string.Empty;
        return true;
    }

    public void Unregister()
    {
    }

    public void Dispose()
    {
    }

    /// <summary>Test hook: raise the event without a real key press.</summary>
    internal void RaiseForTests() => Triggered?.Invoke();
}
