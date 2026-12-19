using SkiaSharp;

namespace ClipSprite.Sprites.Render;

/// <summary>
/// Works out how large a sprite is drawn.
/// </summary>
/// <remarks>
/// The sprite is fitted by its height and keeps its aspect ratio, so a wide
/// picture stays wide. Stretching a 200x100 source into a square would make
/// every custom sprite look wrong in the same way, and the task book rules it
/// out explicitly.
/// </remarks>
public static class SpriteSizing
{
    /// <summary>Smallest sprite the product will draw, in pixels.</summary>
    public const int MinSidePx = 1;

    /// <summary>Largest sprite the product will draw, in pixels.</summary>
    public const int MaxSidePx = 4096;

    /// <summary>
    /// The size to draw a <paramref name="sourceWidth"/> x
    /// <paramref name="sourceHeight"/> sprite at, given a target height.
    /// </summary>
    /// <remarks>
    /// A source with no usable size falls back to a square, because there is no
    /// aspect ratio to preserve; the caller has already failed to decode at that
    /// point and a square is the least surprising placeholder.
    /// </remarks>
    public static SKSizeI FitToHeight(
        int sourceWidth,
        int sourceHeight,
        int targetHeightPx,
        bool preserveAspectRatio = true)
    {
        var height = Math.Clamp(targetHeightPx, MinSidePx, MaxSidePx);

        if (!preserveAspectRatio || sourceWidth <= 0 || sourceHeight <= 0)
        {
            return new SKSizeI(height, height);
        }

        var width = (int)Math.Round(
            sourceWidth * ((double)height / sourceHeight),
            MidpointRounding.AwayFromZero);

        return new SKSizeI(Math.Clamp(width, MinSidePx, MaxSidePx), height);
    }
}
