namespace ClipSprite.Sprites;

/// <summary>
/// Thrown when bytes cannot be turned into a usable sprite.
/// </summary>
/// <remarks>
/// A dedicated type rather than <see cref="InvalidOperationException"/> so the
/// clipboard pipeline can tell "the user pasted something that is not an image"
/// (recoverable, show a normal item) apart from "the decoder is broken"
/// (a bug worth failing loudly).
/// </remarks>
public sealed class SpriteDecodeException : Exception
{
    /// <summary>Creates the exception with a message.</summary>
    public SpriteDecodeException(string message)
        : base(message)
    {
    }

    /// <summary>Creates the exception with a message and an inner cause.</summary>
    public SpriteDecodeException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
