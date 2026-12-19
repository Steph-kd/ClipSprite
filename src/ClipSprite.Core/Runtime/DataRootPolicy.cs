namespace ClipSprite.Core.Runtime;

/// <summary>Why a candidate data root was refused.</summary>
/// <remarks>
/// Task M2-4H H-7 deleted the <c>CDrive</c> and <c>DriveRoot</c> rejections: a
/// portable install on a drive root is the user's choice, and refusing every
/// path on C: refused the ordinary per-user location
/// <c>C:\Users\&lt;name&gt;\AppData\Local\...</c> for no reason. The network
/// rejection stays - a UNC data root breaks the single-instance lock and the
/// blob paths - and it is the only policy rejection left.
/// </remarks>
public enum DataRootRejection
{
    None = 0,
    Empty,
    RelativePath,
    UncPath,
    InvalidPath,
}

/// <summary>Outcome of <see cref="DataRootPolicy.Validate"/>.</summary>
/// <param name="IsValid">True when <paramref name="NormalizedPath"/> may be used.</param>
/// <param name="NormalizedPath">Absolute, drive-letter-uppercased path; empty when invalid.</param>
/// <param name="Rejection">Stable enum for callers; <see cref="DataRootRejection.None"/> when valid.</param>
/// <param name="Reason">Stable English short code for logs; empty when valid.</param>
public readonly record struct DataRootValidation(
    bool IsValid,
    string NormalizedPath,
    DataRootRejection Rejection,
    string Reason);

/// <summary>
/// Decides whether a string may be used as the ClipSprite data root.
/// </summary>
/// <remarks>
/// Task M2-4H H-7: the only policy rejection left is a UNC share. The drive is
/// the user's choice, so C: and a drive root such as <c>E:\</c> are both
/// accepted; a relative path is still refused because it depends on wherever
/// the process happened to start.
///
/// Windows returns <c>true</c> from <c>Path.IsPathFullyQualified</c> for
/// root-relative input such as <c>\data</c>, which would let a
/// current-drive-dependent path through. The explicit prefix rules below do not
/// have that hole, which is why the type is not used here.
/// </remarks>
public static class DataRootPolicy
{
    /// <summary>Stable reason code for an empty or whitespace-only candidate.</summary>
    public const string ReasonEmpty = "empty";

    /// <summary>Stable reason code for a relative or drive-relative path.</summary>
    public const string ReasonRelativePath = "relative-path";

    /// <summary>Stable reason code for a UNC share.</summary>
    public const string ReasonUncPath = "unc-path";

    /// <summary>Stable reason code for an extended prefix or a malformed path.</summary>
    public const string ReasonInvalidPath = "invalid-path";

    /// <summary>Validates a candidate data root. Never touches the disk.</summary>
    public static DataRootValidation Validate(string? candidate)
    {
        // 1. Nothing to work with.
        if (string.IsNullOrWhiteSpace(candidate))
        {
            return Invalid(DataRootRejection.Empty, ReasonEmpty);
        }

        // 2. Extended (\\?\) and device (\\.\) prefixes are not supported; the
        //    path is not normalised further because those forms mean something
        //    different to the file system.
        if (candidate.StartsWith(@"\\?\", StringComparison.Ordinal) ||
            candidate.StartsWith(@"\\.\", StringComparison.Ordinal))
        {
            return Invalid(DataRootRejection.InvalidPath, ReasonInvalidPath);
        }

        // 3. UNC share: \\server\share.
        if (candidate.StartsWith(@"\\", StringComparison.Ordinal))
        {
            return Invalid(DataRootRejection.UncPath, ReasonUncPath);
        }

        // 4. Root-relative: \data or /data depends on the current drive.
        if (candidate.StartsWith('\\') || candidate.StartsWith('/'))
        {
            return Invalid(DataRootRejection.RelativePath, ReasonRelativePath);
        }

        // 5. Everything that is not drive-qualified and separated. This covers
        //    "data", "temp\data" and the drive-relative "E:temp".
        if (!IsDriveQualified(candidate))
        {
            return Invalid(DataRootRejection.RelativePath, ReasonRelativePath);
        }

        // 6. Normalise; malformed input (bad characters, too long) must not
        //    escape as an exception.
        string full;
        try
        {
            full = Path.GetFullPath(candidate);
        }
        catch (Exception)
        {
            return Invalid(DataRootRejection.InvalidPath, ReasonInvalidPath);
        }

        var root = Path.GetPathRoot(full);
        if (string.IsNullOrEmpty(root))
        {
            return Invalid(DataRootRejection.InvalidPath, ReasonInvalidPath);
        }

        // 7. Valid. H-7: any drive, including C: and a bare drive root, is the
        //    user's choice; the only rejection left is the UNC share above.
        return new DataRootValidation(true, Normalize(full), DataRootRejection.None, string.Empty);
    }

    private static bool IsDriveQualified(string candidate)
    {
        if (candidate.Length < 3)
        {
            return false;
        }

        return char.IsAsciiLetter(candidate[0]) &&
               candidate[1] == ':' &&
               (candidate[2] == '\\' || candidate[2] == '/');
    }

    private static string Normalize(string full)
    {
        var trimmed = TrimTrailingSeparators(full);

        // "e:/data" and "E:\data" must produce the same string.
        if (trimmed.Length >= 2 && char.IsAsciiLetter(trimmed[0]) && trimmed[1] == ':')
        {
            trimmed = string.Concat(char.ToUpperInvariant(trimmed[0]).ToString(), trimmed.AsSpan(1));
        }

        // A bare drive root keeps its separator: "E:" alone is drive-relative,
        // and Path.Combine("E:", "config.json") would produce "E:config.json"
        // in whatever directory the process happens to start in. H-7.
        if (trimmed.Length == 2 && trimmed[1] == ':')
        {
            return trimmed + Path.DirectorySeparatorChar;
        }

        return trimmed;
    }

    private static string TrimTrailingSeparators(string path)
    {
        var end = path.Length;
        while (end > 0 && (path[end - 1] == Path.DirectorySeparatorChar || path[end - 1] == Path.AltDirectorySeparatorChar))
        {
            end--;
        }

        return end == 0 ? path : path[..end];
    }

    private static DataRootValidation Invalid(DataRootRejection rejection, string reason)
        => new(false, string.Empty, rejection, reason);
}
