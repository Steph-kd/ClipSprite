using ClipSprite.Sprites.Render;
using SkiaSharp;
using Xunit;

namespace ClipSprite.Sprites.Tests.Render;

public sealed class HaloGeometryTests
{
    private static readonly SKRectI Content = new(100, 200, 300, 400);

    [Fact]
    public void Build_ZeroThickness_LeavesTheContentRectAlone()
    {
        using var round = HaloGeometry.Build(Content, new HaloOptions(true, 0xFFFF0000, 0, 0, 1.0));

        Assert.Equal(100f, round.Rect.Left);
        Assert.Equal(200f, round.Rect.Top);
        Assert.Equal(300f, round.Rect.Right);
        Assert.Equal(400f, round.Rect.Bottom);
    }

    [Fact]
    public void Build_SplitsTheThicknessAcrossBothSides()
    {
        using var round = HaloGeometry.Build(Content, new HaloOptions(true, 0xFFFF0000, 24, 0, 1.0));

        Assert.Equal(88f, round.Rect.Left);
        Assert.Equal(188f, round.Rect.Top);
        Assert.Equal(312f, round.Rect.Right);
        Assert.Equal(412f, round.Rect.Bottom);
    }

    [Fact]
    public void InflationFor_IsHalfTheThickness()
    {
        Assert.Equal(12, HaloGeometry.InflationFor(24));
        Assert.Equal(0, HaloGeometry.InflationFor(1));
    }

    [Theory]
    [InlineData(-24)]
    [InlineData(0)]
    public void Build_NonPositiveThickness_ReadsAsZero(int thickness)
    {
        using var round = HaloGeometry.Build(Content, new HaloOptions(true, 0xFFFF0000, thickness, 0, 1.0));

        Assert.Equal(100f, round.Rect.Left);
        Assert.Equal(400f, round.Rect.Bottom);
    }

    [Fact]
    public void Build_NegativeCornerRadius_ReadsAsZero()
    {
        using var withNegative = HaloGeometry.Build(Content, new HaloOptions(true, 0xFFFF0000, 24, -50, 1.0));
        using var withZero = HaloGeometry.Build(Content, new HaloOptions(true, 0xFFFF0000, 24, 0, 1.0));

        Assert.Equal(withZero.Radii[0].X, withNegative.Radii[0].X);
        Assert.Equal(withZero.Radii[0].Y, withNegative.Radii[0].Y);
    }

    [Fact]
    public void Build_CornerRadiusGrowsWithTheInflation()
    {
        using var round = HaloGeometry.Build(Content, new HaloOptions(true, 0xFFFF0000, 24, 12, 1.0));

        Assert.Equal(12f + 12f, round.Radii[0].X);
    }

    [Fact]
    public void Build_RadiusIsClampedToHalfTheShorterSide()
    {
        var small = new SKRectI(0, 0, 40, 20);

        using var round = HaloGeometry.Build(small, new HaloOptions(true, 0xFFFF0000, 0, 500, 1.0));

        Assert.Equal(10f, round.Radii[0].X);
        Assert.Equal(10f, round.Radii[0].Y);
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(-40, 20)]
    [InlineData(40, -20)]
    public void Build_ContentWithNoArea_YieldsAnEmptyOutlineAtTheSameAnchor(int width, int height)
    {
        var degenerate = new SKRectI(150, 250, 150 + width, 250 + height);

        using var round = HaloGeometry.Build(degenerate, new HaloOptions(true, 0xFFFF0000, 24, 12, 1.0));

        Assert.Equal(150f, round.Rect.Left);
        Assert.Equal(250f, round.Rect.Top);
        Assert.Equal(0f, round.Rect.Width);
        Assert.Equal(0f, round.Rect.Height);
    }
}
