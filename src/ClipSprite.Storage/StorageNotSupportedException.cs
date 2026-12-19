namespace ClipSprite.Storage;

/// <summary>
/// Thrown when the database engine on this machine cannot provide something the
/// product depends on.
/// </summary>
/// <remarks>
/// Created for one case in particular: the history search is built on the FTS5
/// <c>trigram</c> tokenizer, and a build of SQLite without it must fail loudly
/// at open time rather than quietly degrade to a different tokenizer. A silent
/// downgrade would still return results - just not the substring results the
/// user asked for - and would make Chinese search appear broken with no signal
/// pointing at the cause.
/// </remarks>
public sealed class StorageNotSupportedException : Exception
{
    /// <summary>Creates the exception with a message.</summary>
    public StorageNotSupportedException(string message)
        : base(message)
    {
    }

    /// <summary>Creates the exception with a message and an inner cause.</summary>
    public StorageNotSupportedException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
