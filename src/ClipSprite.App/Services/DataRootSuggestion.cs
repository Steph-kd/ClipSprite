using System.IO;

namespace ClipSprite.App.Services;

/// <summary>Picks the folder the first-run dialog offers.</summary>
public static class DataRootSuggestion
{
    /// <summary>Folder name used under a drive root.</summary>
    public const string FolderName = "ClipSprite\\data";

    /// <summary>Suggestions in preference order; a suggestion is only offered when its drive exists.</summary>
    public static IReadOnlyList<string> Candidates { get; } =
    [
        @"E:\" + FolderName,
        @"D:\" + FolderName,
    ];

    /// <summary>
    /// The first candidate whose drive exists, or an empty string when neither
    /// drive does. Never returns a path on drive C: the data root must not be
    /// there (ADR-0008 §2.2).
    /// </summary>
    public static string ForThisMachine()
    {
        foreach (var candidate in Candidates)
        {
            var root = Path.GetPathRoot(candidate);
            if (!string.IsNullOrEmpty(root) && Directory.Exists(root))
            {
                return candidate;
            }
        }

        return string.Empty;
    }
}
