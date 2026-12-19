using ClipSprite.Core.History;

namespace ClipSprite.Shell.Popup;

/// <summary>The type marker a history row shows when it has no picture (§5.13).</summary>
/// <remarks>
/// A link gets an arrow rather than "T", because the row's whole value is that
/// it opens something; a file list gets a list mark; an image falls back to a
/// picture mark only when its thumbnail could not be produced.
/// </remarks>
public static class ItemGlyphs
{
    /// <summary>Marker for plain text.</summary>
    public const string Text = "T";

    /// <summary>Marker for a single URL (U+2197 north-east arrow).</summary>
    public const string Link = "↗";

    /// <summary>Marker for an image whose thumbnail is missing.</summary>
    public const string Image = "▣";

    /// <summary>Marker for a file list.</summary>
    public const string FileList = "▤";

    /// <summary>Marker for a kind this build does not know.</summary>
    public const string Unknown = "?";

    /// <summary>Returns the marker for a kind.</summary>
    public static string For(ClipItemKind kind) => kind switch
    {
        ClipItemKind.Text => Text,
        ClipItemKind.Link => Link,
        ClipItemKind.Image => Image,
        ClipItemKind.FileList => FileList,
        _ => Unknown,
    };
}
