using System.Runtime.InteropServices;

namespace ClipSprite.Platform.Windows.Input;

/// <summary>
/// Synthetic keystrokes for the spike's copy scenarios.
/// </summary>
/// <remarks>
/// Test-only path: it exists so the spike can produce a real USER32 copy
/// gesture. Each call reports how many events the system accepted, because
/// SendInput is silently dropped when the calling process is not allowed to
/// inject (a common failure in locked or elevated-elsewhere sessions), and a
/// scenario that does not check this would report a false negative.
/// </remarks>
public static class KeyInjector
{
    /// <summary>Virtual-key code of the Ctrl modifier.</summary>
    public const ushort VirtualKeyControl = 0x11;

    /// <summary>
    /// Handle of the window that currently has the keyboard focus. A keystroke
    /// goes there, and nowhere else, which is why the keyboard scenarios check it
    /// before sending a chord that could delete somebody's text.
    /// </summary>
    public static IntPtr GetForegroundWindowHandle() => InputNativeMethods.GetForegroundWindow();

    /// <summary>Sends Ctrl+C. Returns true when both events were accepted.</summary>
    public static bool SendCtrlC() => SendChord(InputNativeMethods.VK_CONTROL, InputNativeMethods.VK_C, out _);

    /// <summary>Sends Ctrl+X. Returns true when both events were accepted.</summary>
    public static bool SendCtrlX() => SendChord(InputNativeMethods.VK_CONTROL, InputNativeMethods.VK_X, out _);

    /// <summary>Sends Ctrl+C and reports the number of events accepted.</summary>
    public static bool SendCtrlC(out uint acceptedCount) =>
        SendChord(InputNativeMethods.VK_CONTROL, InputNativeMethods.VK_C, out acceptedCount);

    /// <summary>Sends Ctrl+X and reports the number of events accepted.</summary>
    public static bool SendCtrlX(out uint acceptedCount) =>
        SendChord(InputNativeMethods.VK_CONTROL, InputNativeMethods.VK_X, out acceptedCount);

    /// <summary>Types one virtual key down+up (used by the keyboard scenarios).</summary>
    public static bool SendKey(ushort virtualKey, out uint acceptedCount)
    {
        var events = new[]
        {
            MakeKeyboardEvent(virtualKey, keyUp: false),
            MakeKeyboardEvent(virtualKey, keyUp: true),
        };

        acceptedCount = InputNativeMethods.SendInput((uint)events.Length, events, Marshal.SizeOf<InputNativeMethods.INPUT>());
        return acceptedCount == (uint)events.Length;
    }

    private static bool SendChord(ushort modifier, ushort key, out uint acceptedCount)
    {
        var events = new[]
        {
            MakeKeyboardEvent(modifier, keyUp: false),
            MakeKeyboardEvent(key, keyUp: false),
            MakeKeyboardEvent(key, keyUp: true),
            MakeKeyboardEvent(modifier, keyUp: true),
        };

        acceptedCount = InputNativeMethods.SendInput((uint)events.Length, events, Marshal.SizeOf<InputNativeMethods.INPUT>());
        return acceptedCount == (uint)events.Length;
    }

    private static InputNativeMethods.INPUT MakeKeyboardEvent(ushort virtualKey, bool keyUp) => new()
    {
        type = InputNativeMethods.INPUT_KEYBOARD,
        union = new InputNativeMethods.INPUTUNION
        {
            keyboard = new InputNativeMethods.KEYBDINPUT
            {
                wVk = virtualKey,
                wScan = 0,
                dwFlags = keyUp ? InputNativeMethods.KEYEVENTF_KEYUP : 0,
                time = 0,
                dwExtraInfo = IntPtr.Zero,
            },
        },
    };
}
