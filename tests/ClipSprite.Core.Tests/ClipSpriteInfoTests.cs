using ClipSprite.Core;
using Xunit;

namespace ClipSprite.Core.Tests;

public class ClipSpriteInfoTests
{
    [Fact]
    public void ProductName_Is_ClipSprite()
    {
        Assert.Equal("ClipSprite", ClipSpriteInfo.ProductName);
    }
}
