using ClipSprite.Core.Clipboard;

namespace ClipSprite.Platform.Windows.Clipboard;

/// <summary>
/// Reads the paths out of a CF_HDROP handle (task book §5.3, §5.6).
/// </summary>
/// <remarks>
/// The handle is a DROPFILES block followed by a double-null-terminated list of
/// full paths; DragQueryFileW is the only supported way to walk it. The count is
/// capped at <see cref="FileListPayload.MaxEntries"/> so a drag of ten thousand
/// files cannot make the history row unbounded.
/// </remarks>
internal static class ClipboardFileListReader
{
    /// <summary>DragQueryFileW's "give me the count" index.</summary>
    internal const uint WholeDrop = 0xFFFFFFFF;

    internal static unsafe IReadOnlyList<string> Read(IntPtr hDrop)
    {
        var paths = new List<string>();
        if (hDrop == IntPtr.Zero)
        {
            return paths;
        }

        var count = NativeMethods.DragQueryFile(hDrop, WholeDrop, null, 0);
        var take = Math.Min(count, (uint)FileListPayload.MaxEntries);

        for (var index = 0u; index < take; index++)
        {
            var length = NativeMethods.DragQueryFile(hDrop, index, null, 0);
            if (length == 0)
            {
                continue;
            }

            var buffer = new char[length + 1];
            fixed (char* pointer = buffer)
            {
                var copied = NativeMethods.DragQueryFile(hDrop, index, pointer, (uint)buffer.Length);
                if (copied == 0)
                {
                    continue;
                }

                paths.Add(new string(pointer, 0, (int)copied));
            }
        }

        return paths;
    }
}
