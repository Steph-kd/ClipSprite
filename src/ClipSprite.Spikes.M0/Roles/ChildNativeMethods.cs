using System.Runtime.InteropServices;

namespace ClipSprite.Spikes.M0.Roles;

/// <summary>
/// The two clipboard calls the busy-holder child needs and that the product does
/// not expose publicly: it must be able to hold the clipboard open on purpose.
/// </summary>
/// <remarks>
/// Spike-only. The product's <c>ClipboardWriter</c> opens and closes inside one
/// call by design, so it cannot produce the "another application is holding the
/// clipboard" condition that S6 measures.
/// </remarks>
internal static partial class ChildNativeMethods
{
    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool OpenClipboard(IntPtr hWndNewOwner);

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool CloseClipboard();
}
