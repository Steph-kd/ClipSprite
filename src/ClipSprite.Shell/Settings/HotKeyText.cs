using System.Globalization;

namespace ClipSprite.Shell.Settings;

/// <summary>A parsed global hot-key combination (task M2-4F S3).</summary>
/// <param name="Ctrl">Control modifier.</param>
/// <param name="Alt">Alt modifier.</param>
/// <param name="Shift">Shift modifier.</param>
/// <param name="Win">Windows/Super modifier.</param>
/// <param name="Key">The single main key, canonical (e.g. "V", "F1", "Space").</param>
public readonly record struct HotKeySpec(bool Ctrl, bool Alt, bool Shift, bool Win, string Key)
{
    public int ModifierCount => (Ctrl ? 1 : 0) + (Alt ? 1 : 0) + (Shift ? 1 : 0) + (Win ? 1 : 0);
}

/// <summary>
/// Parse / format / validate hot-key text. Pure logic, no Win32, so it is
/// fully unit-testable. "Ctrl" and "Control" are synonyms; parsing is
/// case-insensitive; an unknown key is reported as <c>unknown-key:&lt;name&gt;</c>.
/// </summary>
public static class HotKeyText
{
    // Stored in the canonical identity form produced by Identity(): fixed
    // modifier order + canonical key (Del -> Delete, Escape -> Esc).
    private static readonly string[] Reserved =
    [
        "Ctrl+Alt+Delete", "Ctrl+Shift+Esc", "Alt+Tab", "Alt+Esc", "Win+L", "Win+Tab",
    ];

    // Keys the recorder can produce. Extensible; deliberately explicit so that
    // a garbage token is reported rather than silently accepted.
    private static readonly HashSet<string> KnownKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        "A","B","C","D","E","F","G","H","I","J","K","L","M","N","O","P","Q","R","S","T","U","V","W","X","Y","Z",
        "0","1","2","3","4","5","6","7","8","9",
        "F1","F2","F3","F4","F5","F6","F7","F8","F9","F10","F11","F12",
        "Space","Enter","Tab","Backspace","Esc","Escape","Delete","Del","Insert","Home","End","PageUp","PageDown",
        "Up","Down","Left","Right","OemPlus","OemMinus","OemComma","OemPeriod","Tilde","Backtick",
    };

    /// <summary>Parses text like "Win+Alt+V" into a spec.</summary>
    public static (bool Ok, HotKeySpec Spec, string Reason) Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return (true, default, string.Empty); // empty disables registration
        }

        var tokens = text.Split('+', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (tokens.Length == 0)
        {
            return (true, default, string.Empty);
        }

        var ctrl = false;
        var alt = false;
        var shift = false;
        var win = false;
        string? key = null;

        foreach (var token in tokens)
        {
            if (IsModifier(token, out var which))
            {
                switch (which)
                {
                    case "ctrl": ctrl = true; break;
                    case "alt": alt = true; break;
                    case "shift": shift = true; break;
                    case "win": win = true; break;
                }

                continue;
            }

            if (key is not null)
            {
                return (false, default, "multiple-main-keys");
            }

            if (!KnownKeys.Contains(token))
            {
                return (false, default, "unknown-key:" + token);
            }

            key = CanonicalKey(token);
        }

        var spec = new HotKeySpec(ctrl, alt, shift, win, key ?? string.Empty);
        var (ok, reason) = Validate(spec);
        return (ok, spec, reason);
    }

    /// <summary>Formats a spec to the canonical "Win+Alt+V" text.</summary>
    public static string Format(HotKeySpec spec)
    {
        if (spec == default)
        {
            return string.Empty;
        }

        var parts = new List<string>(5);
        if (spec.Win) parts.Add("Win");
        if (spec.Ctrl) parts.Add("Ctrl");
        if (spec.Alt) parts.Add("Alt");
        if (spec.Shift) parts.Add("Shift");
        if (spec.Key.Length > 0) parts.Add(spec.Key);
        return string.Join("+", parts);
    }

    /// <summary>
    /// Validates a spec: at least one modifier, exactly one non-modifier key,
    /// and no reserved system combination.
    /// </summary>
    public static (bool Ok, string Reason) Validate(HotKeySpec spec)
    {
        if (spec.Key.Length == 0)
        {
            return (false, "key-only-or-empty");
        }

        if (spec.ModifierCount == 0)
        {
            return (false, "modifier-required");
        }

        var identity = Identity(spec);
        foreach (var reserved in Reserved)
        {
            if (string.Equals(identity, reserved, StringComparison.OrdinalIgnoreCase))
            {
                return (false, "reserved-combination:" + reserved);
            }
        }

        return (true, string.Empty);
    }

    /// <summary>
    /// Stable identity with fixed modifier order and canonical key, used for
    /// reserved-combination matching regardless of the order the user typed.
    /// </summary>
    private static string Identity(HotKeySpec spec)
    {
        var parts = new List<string>(5);
        if (spec.Ctrl) parts.Add("Ctrl");
        if (spec.Alt) parts.Add("Alt");
        if (spec.Shift) parts.Add("Shift");
        if (spec.Win) parts.Add("Win");
        var key = CanonicalKey(spec.Key);
        if (key.Length > 0) parts.Add(key);
        return string.Join("+", parts);
    }

    private static bool IsModifier(string token, out string which)
    {
        switch (token.ToLowerInvariant())
        {
            case "ctrl":
            case "control": which = "ctrl"; return true;
            case "alt": which = "alt"; return true;
            case "shift": which = "shift"; return true;
            case "win":
            case "super":
            case "meta": which = "win"; return true;
            default: which = string.Empty; return false;
        }
    }

    private static string CanonicalKey(string token)
    {
        var lower = token.ToLowerInvariant();
        return lower switch
        {
            "control" => "Ctrl",
            "escape" => "Esc",
            "del" => "Delete",
            "backtick" => "Tilde",
            _ when token.Length == 1 && char.IsLetter(token[0]) => token.ToUpperInvariant(),
            _ => token,
        };
    }
}
