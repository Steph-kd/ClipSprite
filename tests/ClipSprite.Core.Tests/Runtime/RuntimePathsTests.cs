using ClipSprite.Core.Runtime;
using Xunit;

namespace ClipSprite.Core.Tests.Runtime;

public class RuntimePathsTests
{
    [Fact]
    public void Create_Composes_Every_Path_Under_The_Root()
    {
        var layout = RuntimePaths.Create(@"E:\TestRoot\data");

        Assert.Equal(@"E:\TestRoot\data", layout.DataRoot);
        Assert.Equal(@"E:\TestRoot\data\config.json", layout.ConfigPath);
        Assert.Equal(@"E:\TestRoot\data\history.db", layout.DatabasePath);
        Assert.Equal(@"E:\TestRoot\data\blobs", layout.BlobsDirectory);
        Assert.Equal(@"E:\TestRoot\data\sprites\custom", layout.CustomSpritesDirectory);
        Assert.Equal(@"E:\TestRoot\data\logs", layout.LogsDirectory);
        Assert.Equal(@"E:\TestRoot\data\tmp", layout.TempDirectory);
    }

    [Fact]
    public void Create_Never_Doubles_A_Separator()
    {
        var layout = RuntimePaths.Create(@"E:\TestRoot\data\");

        foreach (var value in new[]
                 {
                     layout.DataRoot,
                     layout.ConfigPath,
                     layout.DatabasePath,
                     layout.BlobsDirectory,
                     layout.CustomSpritesDirectory,
                     layout.LogsDirectory,
                     layout.TempDirectory,
                 })
        {
            Assert.DoesNotContain(@"\\", value, StringComparison.Ordinal);
            Assert.DoesNotContain("//", value, StringComparison.Ordinal);
        }
    }

    [Theory]
    [InlineData(@"\server\share\data")]
    [InlineData("relative")]
    public void Create_Rejects_Invalid_Roots(string candidate)
    {
        var error = Assert.Throws<ArgumentException>(() => RuntimePaths.Create(candidate));

        Assert.Contains("data-root-invalid", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void EnsureCreated_Makes_Directories_Only_And_Is_Idempotent()
    {
        using var temp = new TempDirectory();
        var root = Path.Combine(temp.Path, "data");

        var first = RuntimePaths.EnsureCreated(root);
        var second = RuntimePaths.EnsureCreated(root);

        Assert.True(Directory.Exists(first.DataRoot));
        Assert.True(Directory.Exists(first.BlobsDirectory));
        Assert.True(Directory.Exists(first.CustomSpritesDirectory));
        Assert.True(Directory.Exists(first.LogsDirectory));
        Assert.True(Directory.Exists(first.TempDirectory));

        Assert.False(File.Exists(first.ConfigPath));
        Assert.False(File.Exists(first.DatabasePath));

        Assert.Equal(first, second);
        Assert.Equal(5, Directory.GetDirectories(root, "*", SearchOption.AllDirectories).Length);
    }

    [Fact]
    public void Development_Default_Is_Data_Under_The_Development_Root()
    {
        using var temp = new TempDirectory();
        var developmentRoot = Path.Combine(temp.Path, "repo");
        Directory.CreateDirectory(developmentRoot);

        var resolved = RuntimePaths.ResolveForDevelopment(null, developmentRoot);

        Assert.Equal(Path.Combine(developmentRoot, "data"), resolved);
    }

    [Fact]
    public void Development_Explicit_Nested_Value_Is_Used_Verbatim()
    {
        using var temp = new TempDirectory();
        var developmentRoot = Path.Combine(temp.Path, "repo");
        var configured = Path.Combine(developmentRoot, "alt-data");
        Directory.CreateDirectory(developmentRoot);

        var resolved = RuntimePaths.ResolveForDevelopment(configured, developmentRoot);

        Assert.Equal(configured, resolved);
    }

    [Fact]
    public void Development_Rejects_DotDot_Escape()
    {
        using var temp = new TempDirectory();
        var developmentRoot = Path.Combine(temp.Path, "repo");
        Directory.CreateDirectory(developmentRoot);
        var configured = Path.Combine(developmentRoot, "..", "outside");

        var error = Assert.Throws<InvalidOperationException>(
            () => RuntimePaths.ResolveForDevelopment(configured, developmentRoot));

        Assert.Contains("development-root-escape", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Development_Rejects_Sibling_Directories()
    {
        using var temp = new TempDirectory();
        var developmentRoot = Path.Combine(temp.Path, "repo");
        Directory.CreateDirectory(developmentRoot);
        var configured = Path.Combine(temp.Path, "other", "data");

        var error = Assert.Throws<InvalidOperationException>(
            () => RuntimePaths.ResolveForDevelopment(configured, developmentRoot));

        Assert.Contains("development-root-escape", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Development_Rejects_The_Development_Root_Itself()
    {
        using var temp = new TempDirectory();
        var developmentRoot = Path.Combine(temp.Path, "repo");
        Directory.CreateDirectory(developmentRoot);

        var error = Assert.Throws<InvalidOperationException>(
            () => RuntimePaths.ResolveForDevelopment(developmentRoot, developmentRoot));

        Assert.Contains("development-root-escape", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Development_Rejects_Dot_Segment()
    {
        using var temp = new TempDirectory();
        var developmentRoot = Path.Combine(temp.Path, "repo");
        Directory.CreateDirectory(developmentRoot);
        var configured = developmentRoot + Path.DirectorySeparatorChar + ".";

        var error = Assert.Throws<InvalidOperationException>(
            () => RuntimePaths.ResolveForDevelopment(configured, developmentRoot));

        Assert.Contains("development-root-escape", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Development_Rejects_Empty_Relative_Value()
    {
        // Path.GetRelativePath returns "." rather than "" for equal paths, but
        // the guard must not rely on that: an empty relative value does not
        // stay strictly below the development root.
        Assert.True(RuntimePaths.IsEscape(string.Empty));
    }

    [Fact]
    public void Development_Still_Accepts_A_Strict_Child()
    {
        using var temp = new TempDirectory();
        var developmentRoot = Path.Combine(temp.Path, "repo");
        var configured = Path.Combine(developmentRoot, "data");
        Directory.CreateDirectory(developmentRoot);

        var resolved = RuntimePaths.ResolveForDevelopment(configured, developmentRoot);

        Assert.Equal(configured, resolved);
    }

    [Theory]
    [InlineData(@"\\server\share")]
    [InlineData("relative-root")]
    public void Development_Rejects_An_Invalid_Development_Root(string developmentRoot)
    {
        var error = Assert.Throws<InvalidOperationException>(
            () => RuntimePaths.ResolveForDevelopment(null, developmentRoot));

        Assert.Contains("development-root-invalid", error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(@"C:\Anywhere")]
    [InlineData(@"C:\")]
    [InlineData(@"E:\")]
    public void Product_Accepts_C_Drive_And_Drive_Root(string configured)
    {
        // H-7: only the network rejection is left, so every local path is a
        // legal product data root - C: and a bare drive root included.
        var resolved = RuntimePaths.ResolveForProduct(configured, @"E:\Program Files\ClipSprite");

        Assert.False(string.IsNullOrEmpty(resolved));
    }

    [Fact]
    public void Product_Rejects_Network_Location()
    {
        var error = Assert.Throws<InvalidOperationException>(
            () => RuntimePaths.ResolveForProduct(@"\\server\share\data", @"E:\Program Files\ClipSprite"));

        Assert.Contains("data-root-invalid:unc-path", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Product_Accepts_An_Explicit_Non_C_Drive()
    {
        var resolved = RuntimePaths.ResolveForProduct(@"E:\Chosen", @"C:\Program Files\ClipSprite");

        Assert.Equal(@"E:\Chosen", resolved);
    }

    [Theory]
    [InlineData(@"C:\Program Files\ClipSprite")]
    [InlineData(@"E:\Portable\ClipSprite")]
    public void Product_Without_Configuration_Asks_Instead_Of_Guessing(string applicationDirectory)
    {
        var error = Assert.Throws<InvalidOperationException>(
            () => RuntimePaths.ResolveForProduct(null, applicationDirectory));

        Assert.Contains("data-root-must-be-chosen", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Product_Without_Configuration_Ignores_Whitespace()
    {
        var error = Assert.Throws<InvalidOperationException>(
            () => RuntimePaths.ResolveForProduct("   ", @"E:\Portable"));

        Assert.Contains("data-root-must-be-chosen", error.Message, StringComparison.Ordinal);
    }

    private sealed class TempDirectory : IDisposable
    {
        public TempDirectory()
        {
            Path = System.IO.Path.Combine(
                System.IO.Path.GetTempPath(),
                "clipsprite-m1-0-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path);
        }

        public string Path { get; }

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
                // A locked temp directory must not turn a passing test red.
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
    }
}
