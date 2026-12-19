using System.Runtime.InteropServices;

namespace ClipSprite.Platform.Windows.Input;

/// <summary>
/// Win32 global hot-key primitives (task M2-4F S3). Deliberately takes native
/// values, not Shell types: this project does not reference ClipSprite.Shell.
/// The caller registers on the tray thread, which owns the HWND and the message
/// loop that receives WM_HOTKEY.
/// </summary>
public static class Win32HotKey
{
    public const uint ModAlt = 0x0001;
    public const uint ModControl = 0x0002;
    public const uint ModShift = 0x0004;
    public const uint ModWin = 0x0008;

    public const uint WmHotKey = 0x0312;

    /// <summary>ERROR_HOTKEY_ALREADY_REGISTERED.</summary>
    public const int ErrorHotKeyAlreadyRegistered = 1409;

    /// <summary>User-facing text for a 1409 conflict (task book S3).</summary>
    public const string ConflictMessage = "这个组合已被其他程序占用";

    /// <summary>Builds the MOD_* bitmask from the four modifier flags.</summary>
    public static uint Modifiers(bool ctrl, bool alt, bool shift, bool win)
        => (ctrl ? ModControl : 0)
           | (alt ? ModAlt : 0)
           | (shift ? ModShift : 0)
           | (win ? ModWin : 0);

    /// <summary>
    /// Maps a canonical key name to a virtual-key code. Unknown keys return 0
    /// and the caller must refuse to register.
    /// </summary>
    public static ushort VirtualKey(string key)
    {
        if (string.IsNullOrEmpty(key))
        {
            return 0;
        }

        var k = key.ToUpperInvariant();
        if (k.Length == 1)
        {
            if (k[0] >= 'A' && k[0] <= 'Z') return (ushort)k[0];
            if (k[0] >= '0' && k[0] <= '9') return (ushort)k[0];
        }

        if (k.StartsWith("F", StringComparison.Ordinal) && k.Length >= 2
            && int.TryParse(k[1..], out var fn) && fn >= 1 && fn <= 12)
        {
            return (ushort)(0x70 + fn - 1);
        }

        return k switch
        {
            "SPACE" => 0x20,
            "ENTER" => 0x0D,
            "TAB" => 0x09,
            "BACKSPACE" => 0x08,
            "ESC" => 0x1B,
            "DELETE" => 0x2E,
            "INSERT" => 0x2D,
            "HOME" => 0x24,
            "END" => 0x23,
            "PAGEUP" => 0x21,
            "PAGEDOWN" => 0x22,
            "UP" => 0x26,
            "DOWN" => 0x28,
            "LEFT" => 0x25,
            "RIGHT" => 0x27,
            "OEMPLUS" => 0xBB,
            "OEMMINUS" => 0xBD,
            "OEMCOMMA" => 0xBC,
            "OEMPERIOD" => 0xBE,
            "TILDE" => 0xC0,
            _ => 0,
        };
    }

    /// <summary>Registers a hot key; error text is localized for 1409.</summary>
    public static bool TryRegister(IntPtr hwnd, int id, uint modifiers, ushort virtualKey, out string error)
    {
        error = string.Empty;
        if (hwnd == IntPtr.Zero || virtualKey == 0)
        {
            error = "invalid-hot-key";
            return false;
        }

        if (RegisterHotKey(hwnd, id, modifiers, virtualKey))
        {
            return true;
        }

        var code = Marshal.GetLastWin32Error();
        error = code == ErrorHotKeyAlreadyRegistered
            ? ConflictMessage
            : "register-failed:" + code.ToString(System.Globalization.CultureInfo.InvariantCulture);
        return false;
    }

    public static bool Unregister(IntPtr hwnd, int id)
        => hwnd != IntPtr.Zero && UnregisterHotKey(hwnd, id);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnregisterHotKey(IntPtr hWnd, int id);
}
