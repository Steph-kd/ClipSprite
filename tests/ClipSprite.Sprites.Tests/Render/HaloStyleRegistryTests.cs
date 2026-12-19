using ClipSprite.Sprites.Render;
using Xunit;

namespace ClipSprite.Sprites.Tests.Render;

public sealed class HaloStyleRegistryTests
{
    [Fact]
    public void IdsAreInFixedDisplayOrder()
    {
        Assert.Equal(["soft", "inner", "solid"], HaloStyleRegistry.Ids);
    }

    [Fact]
    public void TheDefaultIdIsSoft()
    {
        Assert.Equal("soft", HaloStyleRegistry.DefaultId);
        Assert.Equal(HaloStyleKind.Soft, HaloStyleRegistry.Resolve(null).Kind);
    }

    [Fact]
    public void ResolveReadsEveryRegisteredId()
    {
        Assert.Equal(HaloStyleKind.Soft, HaloStyleRegistry.Resolve("soft").Kind);
        Assert.Equal(HaloStyleKind.Inner, HaloStyleRegistry.Resolve("inner").Kind);
        Assert.Equal(HaloStyleKind.Solid, HaloStyleRegistry.Resolve("solid").Kind);
    }

    [Fact]
    public void ResolveIgnoresCase()
    {
        Assert.Equal(HaloStyleKind.Inner, HaloStyleRegistry.Resolve("INNER").Kind);
        Assert.Equal(HaloStyleKind.Solid, HaloStyleRegistry.Resolve("Solid").Kind);
    }

    [Fact]
    public void ResolveIgnoresSurroundingWhitespace()
    {
        Assert.Equal(HaloStyleKind.Inner, HaloStyleRegistry.Resolve("  inner\t").Kind);
    }

    [Fact]
    public void ResolveEmptyFallsBackToSoft()
    {
        Assert.Equal(HaloStyleKind.Soft, HaloStyleRegistry.Resolve(string.Empty).Kind);
        Assert.Equal(HaloStyleKind.Soft, HaloStyleRegistry.Resolve("   ").Kind);
    }

    [Fact]
    public void ResolveUnknownFallsBackToSoftWithoutThrowing()
    {
        Assert.Equal(HaloStyleKind.Soft, HaloStyleRegistry.Resolve("neon").Kind);
        Assert.Equal(HaloStyleKind.Soft, HaloStyleRegistry.Resolve("solid-neon-2").Kind);
    }

    [Fact]
    public void ResolvedStylesCarryTheirOwnId()
    {
        foreach (var id in HaloStyleRegistry.Ids)
        {
            var style = HaloStyleRegistry.Resolve(id);

            Assert.Equal(id, style.Id);
            Assert.Contains(style.Id, HaloStyleRegistry.Ids);
        }
    }
}
