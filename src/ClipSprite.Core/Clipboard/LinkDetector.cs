using System.Text;

namespace ClipSprite.Core.Clipboard;

/// <summary>
/// Recognises the one text shape that deserves its own history kind: a single
/// absolute http/https URL.
/// </summary>
/// <remarks>
/// <para>
/// The rule is deliberately narrow. "Visit https://example.com now" is a
/// sentence, not a link, and storing it as a link would put a useless "open"
/// action on a text item. So the whole trimmed text must be one URL, must
/// contain no whitespace at all (a space inside means two things were pasted),
/// must parse as absolute, must be http or https, and must have a host.
/// </para>
/// <para>
/// Only ASCII whitespace and the Unicode space separators are rejected: a
/// zero-width character inside a path is a valid, if unusual, URL character and
/// rejecting it would break real links.
/// </para>
/// </remarks>
public static class LinkDetector
{
    /// <summary>Longest preview <see cref="FormatPreview"/> returns, ellipsis included.</summary>
    public const int MaxPreviewScalars = 120;

    /// <summary>The ellipsis appended exactly once when a preview is cut.</summary>
    public const string Ellipsis = "…";

    /// <summary>
    /// True when <paramref name="text"/> is exactly one absolute http/https URL.
    /// </summary>
    public static bool IsSingleAbsoluteUrl(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        var trimmed = text.Trim();
        foreach (var rune in trimmed.EnumerateRunes())
        {
            if (Rune.IsWhiteSpace(rune) || Rune.IsControl(rune))
            {
                return false;
            }
        }

        if (!Uri.TryCreate(trimmed, UriKind.Absolute, out var uri))
        {
            return false;
        }

        var scheme = uri.Scheme;
        if (!string.Equals(scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return !string.IsNullOrEmpty(uri.Host);
    }

    /// <summary>
    /// The short form a history row shows for <paramref name="url"/>: host plus
    /// path, with the scheme and query dropped.
    /// </summary>
    /// <remarks>
    /// The scheme is noise in a 420 px row and the query is noise in every row;
    /// the host is what the user scans for. "www." is kept because
    /// <c>www.example.com</c> and <c>example.com</c> are different sites to the
    /// person who copied the link.
    /// </remarks>
    public static string FormatPreview(string url)
    {
        if (string.IsNullOrWhiteSpace(url))
        {
            return string.Empty;
        }

        if (!Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri) || string.IsNullOrEmpty(uri.Host))
        {
            return Truncate(url.Trim());
        }

        var path = uri.AbsolutePath;
        var preview = string.IsNullOrEmpty(path) || path == "/"
            ? uri.Host
            : uri.Host + path;

        return Truncate(preview);
    }

    private static string Truncate(string value)
    {
        var scalars = 0;
        foreach (var _ in value.EnumerateRunes())
        {
            scalars++;
        }

        if (scalars <= MaxPreviewScalars)
        {
            return value;
        }

        var builder = new StringBuilder(value.Length);
        var kept = 0;
        var limit = MaxPreviewScalars - 1; // one scalar is the ellipsis
        foreach (var rune in value.EnumerateRunes())
        {
            if (kept == limit)
            {
                break;
            }

            builder.Append(rune.ToString());
            kept++;
        }

        builder.Append(Ellipsis);
        return builder.ToString();
    }

    /// <summary>Scalar length, exposed for callers that report a preview size.</summary>
    public static int ScalarCount(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return 0;
        }

        var count = 0;
        foreach (var _ in value.EnumerateRunes())
        {
            count++;
        }

        return count;
    }
}
