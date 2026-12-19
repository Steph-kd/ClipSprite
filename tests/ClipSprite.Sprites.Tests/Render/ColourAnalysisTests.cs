using ClipSprite.Sprites.Render;
using Xunit;

namespace ClipSprite.Sprites.Tests.Render;

public sealed class ColourAnalysisTests
{
    [Fact]
    public void Analyze_HasSixSixtyDegreeBins()
    {
        var stats = ColourAnalysis.Analyze(Buffer([(0, 0, 255, 255)]), 1, 1);

        Assert.Equal(6, stats.HueBins.Length);
    }

    [Fact]
    public void Analyze_WhiteInk_IsNotColour()
    {
        var stats = ColourAnalysis.Analyze(Buffer(Fill(16, (255, 255, 255, 255))), 4, 4);

        Assert.Equal(16, stats.InkPixels);
        Assert.Equal(0, stats.SaturatedPixels);
        Assert.False(stats.IsColour);
    }

    [Fact]
    public void Analyze_GreyInk_IsNotColour()
    {
        var stats = ColourAnalysis.Analyze(Buffer(Fill(16, (128, 128, 128, 255))), 4, 4);

        Assert.Equal(16, stats.InkPixels);
        Assert.False(stats.IsColour);
    }

    [Fact]
    public void Analyze_ASingleHue_IsNotEnough()
    {
        var stats = ColourAnalysis.Analyze(Buffer(Fill(16, (0, 0, 255, 255))), 4, 4);

        Assert.Equal(16, stats.SaturatedPixels);
        Assert.False(stats.IsColour);
    }

    [Fact]
    public void Analyze_TwoHues_CountAsColour()
    {
        var pixels = new List<(byte, byte, byte, byte)>();
        pixels.AddRange(Fill(8, (0, 0, 255, 255)));   // red -> bin 0
        pixels.AddRange(Fill(8, (255, 0, 0, 255)));   // blue -> bin 4

        var stats = ColourAnalysis.Analyze(Buffer([.. pixels]), 4, 4);

        Assert.Equal(16, stats.SaturatedPixels);
        Assert.True(stats.IsColour);
        Assert.Equal(2, stats.HueBins.Count(count => count > 0));
    }

    [Fact]
    public void Analyze_DominantHue_IsTheBusiestBin()
    {
        var pixels = new List<(byte, byte, byte, byte)>();
        pixels.AddRange(Fill(3, (255, 0, 0, 255)));   // blue -> bin 4
        pixels.AddRange(Fill(1, (0, 0, 255, 255)));   // red -> bin 0

        var stats = ColourAnalysis.Analyze(Buffer([.. pixels]), 2, 2);

        Assert.Equal(270, stats.DominantHueDegrees);
    }

    [Fact]
    public void Analyze_FullyTransparentPixels_AreNotInk()
    {
        var stats = ColourAnalysis.Analyze(Buffer(Fill(4, (0, 0, 255, 0))), 2, 2);

        Assert.Equal(0, stats.InkPixels);
        Assert.False(stats.IsColour);
    }

    [Fact]
    public void Analyze_FaintSaturatedInk_StillCounts()
    {
        // Alpha 16 with the red channel premultiplied to match: the pixel is
        // barely there, but its colour is fully saturated.
        var stats = ColourAnalysis.Analyze(Buffer([(0, 0, 16, 16)]), 1, 1);

        Assert.Equal(1, stats.InkPixels);
        Assert.Equal(1, stats.SaturatedPixels);
        Assert.Equal(1.0, stats.MeanSaturation, precision: 6);
    }

    [Fact]
    public void Analyze_BufferSmallerThanTheGeometry_Throws()
    {
        Assert.Throws<ArgumentException>(() => ColourAnalysis.Analyze(new byte[4], 2, 2));
    }

    private static (byte, byte, byte, byte)[] Fill(int count, (byte, byte, byte, byte) pixel) =>
        [.. Enumerable.Repeat(pixel, count)];

    private static byte[] Buffer((byte B, byte G, byte R, byte A)[] pixels)
    {
        var bytes = new byte[pixels.Length * 4];
        for (var index = 0; index < pixels.Length; index++)
        {
            bytes[(index * 4) + 0] = pixels[index].B;
            bytes[(index * 4) + 1] = pixels[index].G;
            bytes[(index * 4) + 2] = pixels[index].R;
            bytes[(index * 4) + 3] = pixels[index].A;
        }

        return bytes;
    }
}
