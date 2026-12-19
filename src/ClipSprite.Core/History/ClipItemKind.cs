namespace ClipSprite.Core.History;

/// <summary>What kind of thing was copied.</summary>
/// <remarks>
/// Stored as an integer, and the numbers are part of the on-disk format: the
/// history database outlives the build that wrote it, so these values may be
/// appended to but never renumbered.
/// </remarks>
public enum ClipItemKind
{
    /// <summary>Plain text or rich text flattened to text.</summary>
    Text = 0,

    /// <summary>An image or sprite.</summary>
    Image = 1,

    /// <summary>A list of files copied from Explorer.</summary>
    FileList = 2,

    /// <summary>
    /// A single absolute http/https URL. Appended by M2-1, so the three earlier
    /// numbers keep the values already written to existing databases.
    /// </summary>
    Link = 3,

    /// <summary>Something recognised but not understood, kept rather than dropped.</summary>
    Unknown = 9,
}
