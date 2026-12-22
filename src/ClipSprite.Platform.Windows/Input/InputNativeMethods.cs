using System.Runtime.InteropServices;

namespace ClipSprite.Platform.Windows.Input;

/// <summary>
/// Input-side Win32 surface: synthetic keystrokes for the spike, and later the
/// low-level keyboard hook and Raw Input registration.
/// </summary>
internal static partial class InputNativeMethods
{
    internal const uint INPUT_KEYBOARD = 1;
    internal const uint KEYEVENTF_KEYUP = 0x0002;
    internal const uint KEYEVENTF_EXTENDEDKEY = 0x0001;

    internal const ushort VK_CONTROL = 0x11;
    internal const ushort VK_C = 0x43;
    internal const ushort VK_X = 0x58;

    [StructLayout(LayoutKind.Sequential)]
    internal struct INPUT
    {
        public uint type;
        public INPUTUNION union;
    }

    // The union must be sized like the largest member (MOUSEINPUT, 32 bytes on
    // x64) so an array of INPUT has the exact layout SendInput expects.
    [StructLayout(LayoutKind.Explicit, Size = 32)]
    internal struct INPUTUNION
    {
        [FieldOffset(0)]
        public KEYBDINPUT keyboard;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct KEYBDINPUT
    {
        public ushort wVk;
        public ushort wScan;
        public uint dwFlags;
        public uint time;
        public IntPtr dwExtraInfo;
    }

    [LibraryImport("user32.dll", SetLastError = true)]
    internal static partial uint SendInput(uint cInputs, [In] INPUT[] pInputs, int cbSize);

    // ---- low-level keyboard hook (WH_KEYBOARD_LL) --------------------------
    internal const int WH_KEYBOARD_LL = 13;

    internal delegate IntPtr HookProcDelegate(int nCode, IntPtr wParam, IntPtr lParam);

    [LibraryImport("user32.dll", EntryPoint = "SetWindowsHookExW", SetLastError = true)]
    internal static partial IntPtr SetWindowsHookExW(int idHook, HookProcDelegate lpfn, IntPtr hMod, uint dwThreadId);

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool UnhookWindowsHookEx(IntPtr hhk);

    [LibraryImport("user32.dll", SetLastError = true)]
    internal static partial IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);

    [LibraryImport("kernel32.dll")]
    internal static partial uint GetCurrentThreadId();

    /// <summary>Physical state of a key right now; the high bit is "down".</summary>
    [LibraryImport("user32.dll")]
    internal static partial short GetAsyncKeyState(int vKey);

    // ---- raw input ---------------------------------------------------------
    internal const uint RID_INPUT = 0x10000003;
    internal const uint RIDEV_INPUTSINK = 0x00000100;
    internal const ushort HID_USAGE_PAGE_GENERIC = 0x01;
    internal const ushort HID_USAGE_GENERIC_KEYBOARD = 0x06;

    internal const uint WM_INPUT = 0x00FF;

    /// <summary>
    /// Accessibility providers are requested with this message. The raw-input
    /// sink window takes no part in UI automation, so its window procedure
    /// answers 0 ("no provider here") without consulting DefWindowProc - a UIA
    /// client must never be able to block this thread inside a provider call
    /// (task M2-4C, P0-B).
    /// </summary>
    internal const uint WM_GETOBJECT = 0x003D;

    internal const ushort RI_KEY_BREAK = 0x01;

    [StructLayout(LayoutKind.Sequential)]
    internal struct RAWINPUTDEVICE
    {
        public ushort usUsagePage;
        public ushort usUsage;
        public uint dwFlags;
        public IntPtr hwndTarget;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct RAWINPUTHEADER
    {
        public uint dwType;
        public uint dwSize;
        public IntPtr hDevice;
        public IntPtr wParam;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct RAWKEYBOARD
    {
        public ushort MakeCode;
        public ushort Flags;
        public ushort Reserved;
        public ushort VKey;
        public uint Message;
        public uint ExtraInformation;
    }

    /// <summary>Header plus a full keyboard record: one read buffer per WM_INPUT.</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct RAWINPUTKEYBOARD
    {
        public RAWINPUTHEADER Header;
        public RAWKEYBOARD Keyboard;
        public ulong Tail;
    }

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool RegisterRawInputDevices(
        [In] RAWINPUTDEVICE[] pRawInputDevices,
        uint uiNumDevices,
        uint cbSize);

    [LibraryImport("user32.dll", SetLastError = true)]
    internal static partial uint GetRawInputData(
        IntPtr hRawInput,
        uint uiCommand,
        ref RAWINPUTKEYBOARD pData,
        ref uint pcbSize,
        uint cbSizeHeader);

    [LibraryImport("user32.dll")]
    internal static partial IntPtr GetForegroundWindow();

    [LibraryImport("user32.dll", EntryPoint = "GetClassLongPtrW")]
    internal static partial IntPtr GetClassLongPtr(IntPtr hWnd, int nIndex);
}
