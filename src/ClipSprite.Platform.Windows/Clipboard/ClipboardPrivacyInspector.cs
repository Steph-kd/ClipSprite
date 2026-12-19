using System.Runtime.InteropServices;
using ClipSprite.Core.Clipboard;

namespace ClipSprite.Platform.Windows.Clipboard;

/// <summary>
/// Reads the three privacy markers from an open clipboard.
/// </summary>
/// <remarks>
/// ADR-0008 §2.5 splits "does the marker exist" by marker kind:
/// <list type="bullet">
/// <item>`ExcludeClipboardContentFromMonitorProcessing` and
/// `Clipboard Viewer Ignore` are flag formats. Windows marks them with
/// <c>SetClipboardData(id, NULL)</c>, so <c>GetClipboardData</c> returning 0 is
/// the normal state. Treating that as "unreadable" would disable both markers
/// permanently, so their presence is decided from the enumeration list only.</item>
/// <item>`CanIncludeInClipboardHistory` carries a DWORD. It must be read: a
/// present marker whose value cannot be read is refused conservatively.</item>
/// </list>
/// </remarks>
public static class ClipboardPrivacyInspector
{
    /// <summary>Must be called with the clipboard already open.</summary>
    /// <param name="formatsWhileOpen">
    /// The ids from the same <see cref="ClipboardFormats.EnumerateWhileOpen"/>
    /// call that produced the logged format list, so the decision and the
    /// evidence describe one instant.
    /// </param>
    public static ClipboardPrivacySnapshot ProbeWhileOpen(
        IReadOnlyCollection<uint> formatsWhileOpen)
    {
        ArgumentNullException.ThrowIfNull(formatsWhileOpen);

        var exclude = ProbeFlag(
            ClipboardFormats.ExcludeClipboardContentFromMonitorProcessing,
            formatsWhileOpen);

        var viewer = ProbeFlag(
            ClipboardFormats.ViewerIgnore,
            formatsWhileOpen);

        var history = ProbeValue(
            ClipboardFormats.CanIncludeInClipboardHistory,
            formatsWhileOpen,
            out var historyValue);

        return new ClipboardPrivacySnapshot(exclude, viewer, history, historyValue);
    }

    private static SensitivityMarker ProbeFlag(uint formatId, IReadOnlyCollection<uint> formatsWhileOpen)
    {
        if (formatId == 0)
        {
            return SensitivityMarker.RegistrationFailed;
        }

        return Contains(formatsWhileOpen, formatId)
            ? SensitivityMarker.Present
            : SensitivityMarker.Absent;
    }

    private static SensitivityMarker ProbeValue(
        uint formatId,
        IReadOnlyCollection<uint> formatsWhileOpen,
        out int value)
    {
        value = 0;

        if (formatId == 0)
        {
            return SensitivityMarker.RegistrationFailed;
        }

        if (!Contains(formatsWhileOpen, formatId))
        {
            return SensitivityMarker.Absent;
        }

        var handle = NativeMethods.GetClipboardData(formatId);
        if (handle == IntPtr.Zero)
        {
            return SensitivityMarker.Unreadable;
        }

        var pointer = NativeMethods.GlobalLock(handle);
        if (pointer == IntPtr.Zero)
        {
            return SensitivityMarker.Unreadable;
        }

        try
        {
            if (NativeMethods.GlobalSize(handle).ToUInt64() < sizeof(int))
            {
                return SensitivityMarker.Unreadable;
            }

            value = Marshal.ReadInt32(pointer);
            return SensitivityMarker.Present;
        }
        finally
        {
            // The handle belongs to the clipboard owner; unlock, never free.
            _ = NativeMethods.GlobalUnlock(handle);
        }
    }

    private static bool Contains(IReadOnlyCollection<uint> formats, uint formatId)
    {
        foreach (var candidate in formats)
        {
            if (candidate == formatId)
            {
                return true;
            }
        }

        return false;
    }
}
