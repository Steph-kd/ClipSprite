using ClipSprite.TestSupport;

namespace ClipSprite.Sprites.Tests;

/// <summary>
/// Where tests that need real files put them.
/// </summary>
/// <remarks>
/// <para>
/// Deliberately not the process temp directory. F-1 (M2-4I-R2) routes the
/// default through <see cref="TestWorkspace"/>, so scratch data lands under the
/// run's scratch root (<c>CLIPSPRITE_TEST_TMP</c>) or, when that is unset,
/// <c>&lt;repo&gt;\artifacts\tmp\tests\sprites</c> — never in frozen audit
/// evidence and never in an earlier task's directory. There is no fallback to
/// the system temp directory.
/// </para>
/// <para>
/// The repository root is found by walking up from the test binary until a
/// directory holding <c>ClipSprite.sln</c> appears, which keeps the answer right
/// whether the tests run from the usual output folder or from a copy.
/// </para>
/// </remarks>
internal static class TestTempRoot
{
    /// <summary>Overrides the scratch root for one run.</summary>
    public const string EnvironmentVariableName = "CLIPSPRITE_SPRITES_TEMP_ROOT";

    /// <summary>The repository root, or null when the walk finds no solution file.</summary>
    public static string? RepositoryRoot()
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

        return null;
    }

    /// <summary>The directory scratch files go under, created on demand.</summary>
    public static string Resolve()
    {
        var configured = Environment.GetEnvironmentVariable(EnvironmentVariableName);
        if (!string.IsNullOrWhiteSpace(configured))
        {
            return Path.GetFullPath(configured);
        }

        return TestWorkspace.For("sprites");
    }
}

/// <summary>A unique scratch directory that deletes itself.</summary>
internal sealed class TempDirectory : IDisposable
{
    private TempDirectory(string path) => Path = path;

    /// <summary>Absolute path of the directory.</summary>
    public string Path { get; }

    /// <summary>Creates a fresh directory under <see cref="TestTempRoot.Resolve"/>.</summary>
    public static TempDirectory Create()
    {
        var path = System.IO.Path.Combine(
            TestTempRoot.Resolve(),
            Guid.NewGuid().ToString("n"));

        Directory.CreateDirectory(path);
        return new TempDirectory(path);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        try
        {
            if (Directory.Exists(Path))
            {
                Directory.Delete(Path, recursive: true);
            }
        }
        catch (IOException)
        {
            // A file still open is not worth failing a green test over; the
            // directory is scratch and gets cleaned up by the next full run.
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}
