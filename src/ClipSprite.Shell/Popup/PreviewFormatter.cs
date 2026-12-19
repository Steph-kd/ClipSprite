using System.Globalization;
using System.Text;

namespace ClipSprite.Shell.Popup;

/// <summary>
/// Turns stored text into the fixed-size preview a history row shows.
/// </summary>
/// <remarks>
/// The preview is bounded in both directions: at most <c>previewLines</c> lines
/// and at most <c>previewCharsPerLine</c> Unicode scalar values per line. A
/// single <c>…</c> marks that something was cut, whether the cut was horizontal
/// (the line was longer) or vertical (there were more lines). Control
/// characters never reach the UI.
/// </remarks>
public static class PreviewFormatter
{
    /// <summary>The ellipsis appended exactly once.</summary>
    public const string Ellipsis = "…";

    /// <summary>Builds the preview for <paramref name="text"/>.</summary>
    public static string Format(string? text, int previewLines, int charsPerLine)
    {
        if (string.IsNullOrEmpty(text))
        {
            return string.Empty;
        }

        var lines = Math.Clamp(previewLines, 1, 3);
        var perLine = Math.Clamp(charsPerLine, 1, 1000);

        var source = SplitLines(text);
        var builder = new StringBuilder();
        var cut = source.Count > lines;
        var lastVisible = Math.Min(lines, source.Count) - 1;

        for (var index = 0; index <= lastVisible; index++)
        {
            if (index > 0)
            {
                builder.Append('\n');
            }

            var line = source[index];
            if (index == lastVisible && cut)
            {
                // Something follows, so the ellipsis goes here: reserve one
                // character for it and never let it be truncated away.
                builder.Append(Take(line, Math.Max(perLine - 1, 1), out _));
                continue;
            }

            builder.Append(TakeWithRoom(line, perLine, out var horizontalCut));
            cut |= horizontalCut;
        }

        if (cut)
        {
            builder.Append(Ellipsis);
        }

        return builder.ToString();
    }

    /// <summary>Number of display lines in <paramref name="text"/> (always at least 1).</summary>
    public static int CountLines(string? text) => string.IsNullOrEmpty(text) ? 1 : SplitLines(text).Count;

    private static List<string> SplitLines(string text)
    {
        var normalized = text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');
        var lines = new List<string>();
        var builder = new StringBuilder();

        foreach (var rune in normalized.EnumerateRunes())
        {
            if (rune.Value == '\n')
            {
                lines.Add(builder.ToString());
                builder.Clear();
                continue;
            }

            // Tabs and other controls become a single space: a preview is not
            // a place for terminal control sequences.
            builder.Append(Rune.IsControl(rune) ? ' ' : rune.ToString());
        }

        lines.Add(builder.ToString());
        return lines;
    }

    /// <summary>
    /// Returns <paramref name="line"/> unchanged when it fits, otherwise cuts it
    /// to leave one character of room for the ellipsis the caller appends.
    /// </summary>
    private static string TakeWithRoom(string line, int perLine, out bool cut)
    {
        var count = 0;
        foreach (var _ in line.EnumerateRunes())
        {
            count++;
            if (count > perLine)
            {
                break;
            }
        }

        if (count <= perLine)
        {
            cut = false;
            return line;
        }

        cut = true;
        return Take(line, Math.Max(perLine - 1, 1), out _);
    }

    private static string Take(string line, int maxScalars, out bool cut)
    {
        var count = 0;
        foreach (var _ in line.EnumerateRunes())
        {
            count++;
            if (count > maxScalars)
            {
                break;
            }
        }

        if (count <= maxScalars)
        {
            cut = false;
            return line;
        }

        cut = true;
        var taken = 0;
        var builder = new StringBuilder(line.Length);
        foreach (var rune in line.EnumerateRunes())
        {
            if (taken == maxScalars)
            {
                break;
            }

            builder.Append(rune.ToString());
            taken++;
        }

        return builder.ToString();
    }

    /// <summary>Formats a capture time as a short local clock value.</summary>
    public static string FormatTime(DateTimeOffset value)
        => value.ToLocalTime().ToString("HH:mm", CultureInfo.CurrentCulture);
}
