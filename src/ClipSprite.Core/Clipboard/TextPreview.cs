using System.Globalization;
using System.Text;

namespace ClipSprite.Core.Clipboard;

/// <summary>
/// Builds the short preview stored for a clipboard text item.
/// </summary>
/// <remarks>
/// Rules that matter for correctness:
/// <list type="bullet">
/// <item>Length is counted in Unicode scalar values (<see cref="Rune"/>), never in
/// <see cref="char"/>, so a surrogate pair counts as one unit.</item>
/// <item>A grapheme cluster is kept whole or dropped whole. Truncating inside an
/// emoji ZWJ sequence (family emoji) or inside a surrogate pair would leave a
/// broken code point in the preview.</item>
/// <item>Newlines are normalized to <c>\n</c>; every other control character
/// (including <c>\0</c>, <c>\t</c>) becomes a space, because a preview is
/// rendered on one or more lines and must never carry control codes.</item>
/// <item>No ellipsis is appended - the UI decides how to show truncation.</item>
/// </list>
/// </remarks>
public static class TextPreview
{
    public const int DefaultMaxScalars = 500;

    /// <summary>
    /// Returns <paramref name="text"/> normalized and cut to at most
    /// <paramref name="maxScalars"/> Unicode scalar values.
    /// </summary>
    public static string Truncate(string? text, int maxScalars = DefaultMaxScalars)
    {
        if (string.IsNullOrEmpty(text) || maxScalars <= 0)
        {
            return string.Empty;
        }

        var normalized = Normalize(text);
        if (normalized.Length == 0)
        {
            return string.Empty;
        }

        if (CountRunes(normalized) <= maxScalars)
        {
            return normalized;
        }

        // Cut on grapheme cluster boundaries: append while the whole cluster
        // still fits, stop at the first cluster that would overflow.
        var builder = new StringBuilder(normalized.Length);
        var used = 0;
        var enumerator = StringInfo.GetTextElementEnumerator(normalized);
        while (enumerator.MoveNext())
        {
            var element = (string)enumerator.Current;
            var elementRunes = CountRunes(element);
            if (used + elementRunes > maxScalars)
            {
                break;
            }

            builder.Append(element);
            used += elementRunes;
        }

        return builder.ToString();
    }

    private static string Normalize(string text)
    {
        // "\r\n" first so the pair becomes one newline, then any surviving lone
        // '\r' is treated as a newline as well.
        var replaced = text.Replace("\r\n", "\n", StringComparison.Ordinal);
        var builder = new StringBuilder(replaced.Length);

        foreach (var rune in replaced.EnumerateRunes())
        {
            if (rune.Value == '\n')
            {
                builder.Append('\n');
                continue;
            }

            if (rune.Value == '\r')
            {
                builder.Append('\n');
                continue;
            }

            // Invalid UTF-16 in the input surfaces here as U+FFFD; it is not a
            // control character and is kept as-is.
            if (Rune.IsControl(rune))
            {
                builder.Append(' ');
                continue;
            }

            builder.Append(rune);
        }

        return builder.ToString();
    }

    private static int CountRunes(string value)
    {
        var count = 0;
        foreach (var _ in value.EnumerateRunes())
        {
            count++;
        }

        return count;
    }
}
