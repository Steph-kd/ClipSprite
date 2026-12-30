namespace ClipSprite.Platform.Windows.Input;

/// <summary>What a key press means for the clipboard.</summary>
public enum ClipboardChordKind
{
    /// <summary>Not a clipboard chord.</summary>
    None = 0,

    /// <summary>Ctrl+C or Ctrl+Insert.</summary>
    Copy,

    /// <summary>Ctrl+X or Shift+Delete.</summary>
    Cut,

    /// <summary>Ctrl+V or Shift+Insert.</summary>
    Paste,
}

/// <summary>
/// Classifies a key-down plus the modifier state into a clipboard chord. Pure,
/// so the rules are testable without a keyboard; the hook only feeds it facts.
/// </summary>
public static class ClipboardChord
{
    private const ushort VkC = 0x43;
    private const ushort VkV = 0x56;
    private const ushort VkX = 0x58;
    private const ushort VkInsert = 0x2D;
    private const ushort VkDelete = 0x2E;

    /// <summary>
    /// The chord that <paramref name="virtualKey"/> completes under the given
    /// modifiers. Alt and Win held means it is some other shortcut, so a
    /// Ctrl+Alt+C or Ctrl+Win+C is not a copy.
    /// </summary>
    public static ClipboardChordKind Classify(ushort virtualKey, bool ctrl, bool shift, bool alt, bool win = false)
    {
        if (alt || win)
        {
            return ClipboardChordKind.None;
        }

        // Shift with Ctrl still counts: Windows Terminal copies and pastes with
        // Ctrl+Shift+C / Ctrl+Shift+V.
        if (ctrl)
        {
            return virtualKey switch
            {
                VkC or VkInsert => ClipboardChordKind.Copy,
                VkX => ClipboardChordKind.Cut,
                VkV => ClipboardChordKind.Paste,
                _ => ClipboardChordKind.None,
            };
        }

        if (shift && !ctrl)
        {
            return virtualKey switch
            {
                VkDelete => ClipboardChordKind.Cut,
                VkInsert => ClipboardChordKind.Paste,
                _ => ClipboardChordKind.None,
            };
        }

        return ClipboardChordKind.None;
    }
}
