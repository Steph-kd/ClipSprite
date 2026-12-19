using System.IO;
using System.Text;
using ClipSprite.Shell.Bootstrap;
using Xunit;

namespace ClipSprite.Shell.Tests;

public sealed class BootstrapTests : IDisposable
{
    private readonly TempDirectory _directory = new("bootstrap");

    [Fact]
    public void EnvironmentWinsOverPointer()
    {
        var result = BootstrapResolver.Resolve(@"E:\FromEnv", """{ "schemaVersion": 1, "dataRoot": "E:\\FromPointer" }""");

        Assert.Equal(BootstrapSource.Environment, result.Source);
        Assert.Equal(@"E:\FromEnv", result.DataRoot);
        Assert.Equal(string.Empty, result.Reason);
    }

    [Fact]
    public void PointerIsUsedWhenEnvironmentIsEmpty()
    {
        var result = BootstrapResolver.Resolve("  ", """{ "schemaVersion": 1, "dataRoot": "E:\\FromPointer" }""");

        Assert.Equal(BootstrapSource.Pointer, result.Source);
        Assert.Equal(@"E:\FromPointer", result.DataRoot);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void NothingConfiguredNeedsFirstRun(string? environment)
    {
        var result = BootstrapResolver.Resolve(environment, null);

        Assert.Equal(BootstrapSource.NeedsFirstRun, result.Source);
        Assert.Null(result.DataRoot);
        Assert.Equal("no-pointer", result.Reason);
    }

    [Theory]
    [InlineData(@"data", "relative-path")]
    [InlineData(@"E:data", "relative-path")]
    [InlineData(@"\\server\share\data", "unc-path")]
    [InlineData(@"\\?\E:\data", "invalid-path")]
    public void InvalidEnvironmentValueIsRejectedWithPolicyReason(string value, string reason)
    {
        var result = BootstrapResolver.Resolve(value, """{ "schemaVersion": 1, "dataRoot": "E:\\Valid" }""");

        Assert.Equal(BootstrapSource.NeedsFirstRun, result.Source);
        Assert.Null(result.DataRoot);
        Assert.Equal("invalid-data-root:" + reason, result.Reason);
    }

    [Fact]
    public void InvalidEnvironmentDoesNotFallBackToThePointer()
    {
        // H-7: C: is a legal data root now, so the invalid value here is a UNC
        // share - the only rejection the policy still makes.
        var result = BootstrapResolver.Resolve(
            @"\\server\share\data",
            """{ "schemaVersion": 1, "dataRoot": "E:\\Valid" }""");

        Assert.Equal(BootstrapSource.NeedsFirstRun, result.Source);
        Assert.Equal("invalid-data-root:unc-path", result.Reason);
    }

    [Theory]
    [InlineData(@"C:\data")]
    [InlineData(@"C:\Users\someone\AppData\Local\ClipSpriteTest")]
    [InlineData(@"E:\")]
    public void EnvironmentValueOnAnyLocalDriveIsAccepted(string value)
    {
        // H-7: the drive, and a drive root, are the user's choice.
        var result = BootstrapResolver.Resolve(
            value,
            """{ "schemaVersion": 1, "dataRoot": "E:\\Valid" }""");

        Assert.Equal(BootstrapSource.Environment, result.Source);
        Assert.False(string.IsNullOrEmpty(result.DataRoot));
    }

    [Fact]
    public void CorruptPointerNeedsFirstRun()
    {
        var result = BootstrapResolver.Resolve(null, "{ broken");

        Assert.Equal(BootstrapSource.NeedsFirstRun, result.Source);
        Assert.Equal("pointer-corrupt", result.Reason);
    }

    [Fact]
    public void PointerWithoutDataRootIsCorrupt()
    {
        var result = BootstrapResolver.Resolve(null, """{ "schemaVersion": 1 }""");

        Assert.Equal("pointer-corrupt", result.Reason);
    }

    [Fact]
    public void PointerWithEmptyDataRootIsAnInvalidRoot()
    {
        var result = BootstrapResolver.Resolve(null, """{ "schemaVersion": 1, "dataRoot": "" }""");

        Assert.Equal("invalid-data-root:empty", result.Reason);
    }

    [Fact]
    public void PointerWithUnknownSchemaIsCorrupt()
    {
        var result = BootstrapResolver.Resolve(null, """{ "schemaVersion": 2, "dataRoot": "E:\\Data" }""");

        Assert.Equal("pointer-corrupt", result.Reason);
    }

    [Theory]
    [InlineData("e:/data", @"E:\data")]
    [InlineData(@"E:\Data\Sub\", @"E:\Data\Sub")]
    [InlineData(@"E:\Data\Sub", @"E:\Data\Sub")]
    public void ValidRootIsNormalized(string input, string expected)
    {
        var result = BootstrapResolver.Resolve(input, null);

        Assert.True(result.Source == BootstrapSource.Environment);
        Assert.Equal(expected, result.DataRoot);
    }

    [Fact]
    public void PortablePointerFileRoundTripsAtomically()
    {
        var path = Path.Combine(_directory.Path, "portable.json");
        var file = new PortablePointerFile(path);

        file.Write(@"D:\ClipSprite\data");

        Assert.True(File.Exists(path));
        Assert.False(File.Exists(path + ".tmp"));
        Assert.Equal(@"D:\ClipSprite\data", file.ResolveFromPointer().DataRoot);
        Assert.Equal("pointer", file.ResolveFromPointer().Source.ToString().ToLowerInvariant());

        var bytes = File.ReadAllBytes(path);
        Assert.False(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF);
    }

    [Fact]
    public void PortablePointerFileRejectsAnInvalidRoot()
    {
        var file = new PortablePointerFile(Path.Combine(_directory.Path, "portable.json"));

        Assert.Throws<ArgumentException>(() => file.Write(@"\server\share\data"));
        Assert.False(File.Exists(file.Path));
    }

    [Fact]
    public void MissingPointerFileResolvesNoPointer()
    {
        var file = new PortablePointerFile(Path.Combine(_directory.Path, "portable.json"));

        var result = file.ResolveFromPointer();

        Assert.Equal("no-pointer", result.Reason);
    }

    public void Dispose() => _directory.Dispose();
}
