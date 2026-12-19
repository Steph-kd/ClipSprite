using Xunit;

namespace ClipSprite.Sprites.Tests;

/// <summary>M2-4B §6.4: custom sprites can be deleted; built-ins cannot.</summary>
public sealed class CustomSpriteDeleteTests
{
    [Fact]
    public void Delete_removesTheManifestEntryAndTheBlob()
    {
        using var scratch = TempDirectory.Create();
        var imported = ImportOne(scratch);

        var result = CustomSpriteStore.Delete(scratch.Path, imported.Sprite!.Id);

        Assert.True(result.Deleted, result.Reason);
        Assert.False(result.WasSelected);
        Assert.Null(result.Reason);
        Assert.Empty(CustomSpriteStore.ReadManifest(scratch.Path).Entries);
        Assert.False(File.Exists(imported.Sprite.PayloadPath));
    }

    [Fact]
    public void Delete_reportsWhenTheDeletedSpriteWasTheSelectedOne()
    {
        using var scratch = TempDirectory.Create();
        var imported = ImportOne(scratch);

        var result = CustomSpriteStore.Delete(scratch.Path, imported.Sprite!.Id, selectedId: imported.Sprite.Id);

        Assert.True(result.Deleted);
        Assert.True(result.WasSelected);
    }

    [Fact]
    public void Delete_refusesABuiltIn_withAStableReason_andChangesNothing()
    {
        using var scratch = TempDirectory.Create();
        var before = CustomSpriteStore.ReadManifest(scratch.Path);

        var result = CustomSpriteStore.Delete(scratch.Path, "emoji-1f600", selectedId: "emoji-1f600");

        Assert.False(result.Deleted);
        Assert.Equal("builtin-not-deletable", result.Reason);
        Assert.True(result.WasSelected);
        Assert.Equal(before.Entries.Count, CustomSpriteStore.ReadManifest(scratch.Path).Entries.Count);
    }

    [Fact]
    public void Delete_anUnknownId_isNotFound_andWritesNothing()
    {
        using var scratch = TempDirectory.Create();
        var imported = ImportOne(scratch);

        var result = CustomSpriteStore.Delete(scratch.Path, "custom-00000000");

        Assert.False(result.Deleted);
        Assert.Equal("not-found", result.Reason);
        Assert.Single(CustomSpriteStore.ReadManifest(scratch.Path).Entries);
        Assert.True(File.Exists(imported.Sprite!.PayloadPath));
    }

    [Fact]
    public void Delete_oneOfTwo_leavesTheOtherEntryAndBlob()
    {
        using var scratch = TempDirectory.Create();
        var first = ImportOne(scratch, "first", 64);
        var second = ImportOne(scratch, "second", 48);

        var result = CustomSpriteStore.Delete(scratch.Path, first.Sprite!.Id);

        Assert.True(result.Deleted);
        var remaining = Assert.Single(CustomSpriteStore.ReadManifest(scratch.Path).Entries);
        Assert.Equal(second.Sprite!.Id, remaining.Id);
        Assert.False(File.Exists(first.Sprite.PayloadPath));
        Assert.True(File.Exists(second.Sprite.PayloadPath));
    }

    [Fact]
    public void Delete_matchesIdsCaseInsensitively_soAStoredIdCannotEscape()
    {
        using var scratch = TempDirectory.Create();
        var imported = ImportOne(scratch);
        var upper = imported.Sprite!.Id.ToUpperInvariant();

        var result = CustomSpriteStore.Delete(scratch.Path, upper);

        Assert.True(result.Deleted, result.Reason);
        Assert.Empty(CustomSpriteStore.ReadManifest(scratch.Path).Entries);
    }

    [Fact]
    public void Delete_blankId_isRefusedBeforeTheManifestIsRead()
    {
        using var scratch = TempDirectory.Create();

        var result = CustomSpriteStore.Delete(scratch.Path, "   ");

        Assert.False(result.Deleted);
        Assert.Equal("not-found", result.Reason);
    }

    private static ImportResult ImportOne(TempDirectory scratch, string name = "sprite", int size = 64)
    {
        var path = Path.Combine(scratch.Path, name + ".png");
        File.WriteAllBytes(path, TestAssets.CreatePng(size));
        var result = new CustomSpriteStore().Import(path, scratch.Path);
        Assert.True(result.IsAccepted, result.Reason);
        return result;
    }
}
