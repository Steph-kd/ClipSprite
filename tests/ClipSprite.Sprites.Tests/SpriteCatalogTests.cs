using Xunit;

namespace ClipSprite.Sprites.Tests;

public sealed class SpriteCatalogTests
{
    [Fact]
    public void BuiltInEmoji_HasAtLeastTwelveEntries()
    {
        Assert.True(
            SpriteCatalog.BuiltInEmoji.Count >= 12,
            $"only {SpriteCatalog.BuiltInEmoji.Count} built-in emoji");
    }

    [Fact]
    public void BuiltInEmoji_AreAllSystemEmoji()
    {
        Assert.All(SpriteCatalog.BuiltInEmoji, sprite => Assert.Equal(SpriteSourceKind.SystemEmoji, sprite.Kind));
        Assert.All(SpriteCatalog.BuiltInEmoji, sprite => Assert.True(sprite.IsBuiltIn));
    }

    [Fact]
    public void BuiltInEmoji_HaveUniqueIds()
    {
        var ids = SpriteCatalog.BuiltInEmoji.Select(sprite => sprite.Id).ToArray();

        Assert.Equal(ids.Length, ids.Distinct(StringComparer.Ordinal).Count());
    }

    [Fact]
    public void BuiltInEmoji_AllCarryAnIdAndAGlyph()
    {
        Assert.All(SpriteCatalog.BuiltInEmoji, sprite =>
        {
            Assert.False(string.IsNullOrWhiteSpace(sprite.Id));
            Assert.False(string.IsNullOrWhiteSpace(sprite.DisplayName));

            // The payload of a built-in is the glyph itself: there is no file.
            Assert.False(string.IsNullOrWhiteSpace(sprite.PayloadPath));
            Assert.False(sprite.PayloadPath.Contains('\\', StringComparison.Ordinal));
        });
    }

    [Fact]
    public void Default_IsTheFirstBuiltIn()
    {
        Assert.Equal(SpriteCatalog.BuiltInEmoji[0], SpriteCatalog.Default);
    }

    [Fact]
    public void Find_KnownBuiltInId_ReturnsThatSprite()
    {
        var wanted = SpriteCatalog.BuiltInEmoji[3];

        Assert.Equal(wanted, SpriteCatalog.Find(wanted.Id, dataRoot: string.Empty));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("emoji-0000")]
    [InlineData("custom-ffffffffffffffffffffffffffffffff")]
    public void Find_UnknownId_FallsBackToTheFirstBuiltIn(string? id)
    {
        Assert.Equal(SpriteCatalog.Default, SpriteCatalog.Find(id, dataRoot: string.Empty));
    }

    [Fact]
    public void Find_IsCaseInsensitive()
    {
        var wanted = SpriteCatalog.BuiltInEmoji[2];

        Assert.Equal(wanted, SpriteCatalog.Find(wanted.Id.ToUpperInvariant(), dataRoot: string.Empty));
    }

    [Fact]
    public void ListCustom_MissingDataRoot_IsEmpty()
    {
        using var scratch = TempDirectory.Create();

        Assert.Empty(SpriteCatalog.ListCustom(scratch.Path));
    }

    [Fact]
    public void All_StartsWithTheBuiltIns()
    {
        using var scratch = TempDirectory.Create();

        var all = SpriteCatalog.All(scratch.Path);

        Assert.Equal(SpriteCatalog.BuiltInEmoji.Count + SpriteCatalog.BuiltInImages.Count, all.Count);
        Assert.Equal(SpriteCatalog.BuiltInEmoji[0], all[0]);
    }

    [Fact]
    public void BuiltInImages_IncludeRedPandaAndCheeringPuppy_AndLoadBytes()
    {
        Assert.Contains(SpriteCatalog.BuiltInImages, s => s.Id == "builtin-red-panda" && s.DisplayName == "小熊猫");
        Assert.Contains(SpriteCatalog.BuiltInImages, s => s.Id == "builtin-cheering-puppy" && s.DisplayName == "欢呼小狗");

        foreach (var sprite in SpriteCatalog.BuiltInImages)
        {
            Assert.True(sprite.IsBuiltIn);
            Assert.True(sprite.IsBuiltInImage);
            Assert.False(sprite.IsCustom);
            var bytes = SpriteCatalog.ReadBuiltInImageBytes(sprite.PayloadPath);
            Assert.NotNull(bytes);
            Assert.True(bytes.Length > 1024);
            Assert.Equal(sprite, SpriteCatalog.Find(sprite.Id, string.Empty));
        }
    }
}
