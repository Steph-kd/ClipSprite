using ClipSprite.Core.Runtime;
using Xunit;

namespace ClipSprite.Core.Tests.Runtime;

public class DataRootPolicyTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Empty_Candidates_AreRejected(string? candidate)
    {
        var result = DataRootPolicy.Validate(candidate);

        Assert.False(result.IsValid);
        Assert.Equal(DataRootRejection.Empty, result.Rejection);
        Assert.Equal("empty", result.Reason);
        Assert.Equal(string.Empty, result.NormalizedPath);
    }

    [Theory]
    [InlineData("data")]
    [InlineData("temp\\data")]
    [InlineData("E:temp")]
    [InlineData("\\data")]
    public void Relative_Candidates_AreRejected(string candidate)
    {
        var result = DataRootPolicy.Validate(candidate);

        Assert.False(result.IsValid);
        Assert.Equal(DataRootRejection.RelativePath, result.Rejection);
        Assert.Equal("relative-path", result.Reason);
    }

    [Theory]
    [InlineData("\\\\?\\E:\\data")]
    [InlineData("\\\\.\\E:\\data")]
    public void Extended_And_Device_Prefixes_AreInvalid(string candidate)
    {
        var result = DataRootPolicy.Validate(candidate);

        Assert.False(result.IsValid);
        Assert.Equal(DataRootRejection.InvalidPath, result.Rejection);
        Assert.Equal("invalid-path", result.Reason);
    }

    [Fact]
    public void Unc_Share_IsRejected()
    {
        var result = DataRootPolicy.Validate(@"\\server\share");

        Assert.False(result.IsValid);
        Assert.Equal(DataRootRejection.UncPath, result.Rejection);
        Assert.Equal("unc-path", result.Reason);
    }

    [Fact]
    public void DriveRootIsAccepted()
    {
        // H-7: a portable install on a drive root is a legitimate choice.
        var result = DataRootPolicy.Validate(@"E:\");

        Assert.True(result.IsValid);
        Assert.Equal(DataRootRejection.None, result.Rejection);
        Assert.Equal(@"E:\", result.NormalizedPath);
    }

    [Theory]
    [InlineData(@"C:\")]
    [InlineData(@"C:\Anywhere")]
    [InlineData(@"c:\temp")]
    [InlineData(@"C:\Users\someone\AppData\Local\ClipSpriteTest")]
    public void CDriveSubdirectoryIsAccepted(string candidate)
    {
        // H-7: every path on C: is accepted, the drive root included.
        var result = DataRootPolicy.Validate(candidate);

        Assert.True(result.IsValid);
        Assert.Equal(DataRootRejection.None, result.Rejection);
        Assert.Equal(string.Empty, result.Reason);
    }

    [Fact]
    public void NetworkPathIsRejected()
    {
        // H-7: the UNC rejection is the only one left.
        var result = DataRootPolicy.Validate(@"\\server\share\data");

        Assert.False(result.IsValid);
        Assert.Equal(DataRootRejection.UncPath, result.Rejection);
        Assert.Equal("unc-path", result.Reason);
    }

    [Fact]
    public void Valid_Root_IsAccepted_WithCleanReason()
    {
        var result = DataRootPolicy.Validate(@"D:\ClipSprite\data");

        Assert.True(result.IsValid);
        Assert.Equal(DataRootRejection.None, result.Rejection);
        Assert.Equal(string.Empty, result.Reason);
        Assert.Equal(@"D:\ClipSprite\data", result.NormalizedPath);
    }

    [Theory]
    [InlineData("e:/data")]
    [InlineData(@"E:\data\")]
    [InlineData(@"E:\data")]
    public void Case_And_Separator_Variants_Normalize_To_The_Same_Path(string candidate)
    {
        var result = DataRootPolicy.Validate(candidate);

        Assert.True(result.IsValid);
        Assert.Equal(@"E:\data", result.NormalizedPath);
    }

    [Fact]
    public void Invalid_Result_Always_Has_An_Empty_NormalizedPath()
    {
        // H-7: C:\ and E:\ are valid now, so they are not in this list.
        string?[] invalid = [null, "", "data", @"\data", @"\\server\share", @"\\?\E:\data"];

        Assert.All(invalid, candidate => Assert.Equal(string.Empty, DataRootPolicy.Validate(candidate).NormalizedPath));
    }

    [Fact]
    public void Valid_Result_Is_Pure_For_Repeated_Calls()
    {
        var first = DataRootPolicy.Validate(@"D:\ClipSprite\data");
        for (var i = 0; i < 100; i++)
        {
            Assert.Equal(first, DataRootPolicy.Validate(@"D:\ClipSprite\data"));
        }
    }
}
