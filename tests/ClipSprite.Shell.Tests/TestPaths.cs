using System.IO;
using ClipSprite.TestSupport;

namespace ClipSprite.Shell.Tests;

/// <summary>Locates the repository and the one writable test root.</summary>
internal static class TestPaths
{
    /// <summary>Repository root, found by walking up to <c>ClipSprite.sln</c>.</summary>
    public static string RepoRoot { get; } = FindRepoRoot();

    /// <summary>The only directory these tests may write to.</summary>
    /// <remarks>
    /// F-1 (M2-4I-R2): resolved through <see cref="TestWorkspace"/>, so a run
    /// writes under <c>CLIPSPRITE_TEST_TMP</c> (or
    /// <c>&lt;repo&gt;\artifacts\tmp\tests\shell</c> when it is unset) and never
    /// into frozen audit evidence or an earlier task's directory.
    /// </remarks>
    public static string TempRoot => TestWorkspace.For("shell");

    /// <summary>Creates a fresh unique directory under <see cref="TempRoot"/>.</summary>
    public static string NewDirectory(string prefix)
    {
        var path = Path.Combine(TempRoot, prefix + "-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        return path;
    }

    private static string FindRepoRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "ClipSprite.sln")))
            {
                return directory.FullName;
            }

            directory = directory.Parent;
        }

        throw new InvalidOperationException(
            "Could not find ClipSprite.sln above " + AppContext.BaseDirectory);
    }
}

/// <summary>A temporary directory that deletes itself.</summary>
internal sealed class TempDirectory : IDisposable
{
    public TempDirectory(string prefix) => Path = TestPaths.NewDirectory(prefix);

    public string Path { get; }

    public void Dispose()
    {
        try
        {
            Directory.Delete(Path, recursive: true);
        }
        catch (IOException)
        {
            // A locked test database is not worth failing the suite over.
        }
    }
}
