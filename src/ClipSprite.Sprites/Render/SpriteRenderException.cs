namespace ClipSprite.Sprites.Render;

/// <summary>A sprite could not be turned into pixels.</summary>
/// <remarks>
/// Carries a short machine-readable <see cref="Reason"/> rather than only a
/// message: the feedback path treats "the file is gone" and "the file is not a
/// picture" differently when it decides whether to keep retrying, and matching
/// on prose would be fragile.
/// </remarks>
public sealed class SpriteRenderException : Exception
{
    /// <summary>Creates the exception with a reason code and a human message.</summary>
    public SpriteRenderException(string reason, string message, Exception? innerException = null)
        : base(message, innerException) => Reason = reason;

    /// <summary>A short code such as <c>sprite-file-missing</c>.</summary>
    public string Reason { get; }
}
