using System.Runtime.InteropServices;

namespace ClipSprite.Platform.Windows.Clipboard;

/// <summary>
/// Registers a message window for <c>WM_CLIPBOARDUPDATE</c> and unregisters it
/// again on dispose.
/// </summary>
/// <remarks>
/// A failed registration must be reported, not swallowed: without the listener
/// the application silently stops seeing copies. <see cref="TryAttach"/> returns
/// false plus the Win32 error so the caller can degrade or log it.
/// </remarks>
public sealed class ClipboardWatcher : IDisposable
{
    private readonly ClipboardMessageWindow _window;
    private bool _attached;

    public ClipboardWatcher(ClipboardMessageWindow window)
    {
        ArgumentNullException.ThrowIfNull(window);
        _window = window;
    }

    /// <summary>True when the listener is registered.</summary>
    public bool IsAttached => _attached;

    /// <summary>Raised for every clipboard update.</summary>
    public event Action? ClipboardUpdate
    {
        add => _window.ClipboardUpdate += value;
        remove => _window.ClipboardUpdate -= value;
    }

    /// <summary>Registers the listener. Returns false and the error code on failure.</summary>
    public bool TryAttach(out int errorCode) => TryAttach(_window.Handle, out errorCode);

    /// <summary>Registers the listener for an arbitrary window handle.</summary>
    public static bool TryAttach(IntPtr windowHandle, out int errorCode)
    {
        errorCode = 0;
        if (windowHandle == IntPtr.Zero)
        {
            // AddClipboardFormatListener(NULL) fails with ERROR_INVALID_WINDOW_HANDLE;
            // this early exit keeps the failure path testable without a window.
            errorCode = 1400;
            return false;
        }

        if (NativeMethods.AddClipboardFormatListener(windowHandle))
        {
            return true;
        }

        errorCode = Marshal.GetLastWin32Error();
        return false;
    }

    /// <summary>Attaches and throws when the platform refuses.</summary>
    public void Attach()
    {
        if (_attached)
        {
            return;
        }

        if (!TryAttach(out var errorCode))
        {
            throw new InvalidOperationException(
                "AddClipboardFormatListener failed with error " + errorCode.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }

        _attached = true;
    }

    /// <summary>Detaches if attached. Never throws.</summary>
    public void Detach()
    {
        if (!_attached)
        {
            return;
        }

        _attached = false;
        _ = NativeMethods.RemoveClipboardFormatListener(_window.Handle);
    }

    public void Dispose() => Detach();
}
