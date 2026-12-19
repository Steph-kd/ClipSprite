using System.Runtime.InteropServices;
using System.Security.Cryptography;
using SkiaSharp;

namespace ClipSprite.Sprites;

/// <summary>
/// Turns encoded image bytes into premultiplied BGRA frames.
/// </summary>
/// <remarks>
/// <para>
/// Decoding goes through <see cref="SKCodec"/> and not <c>SKBitmap.Decode</c>
/// because only the codec exposes per-frame durations, the repetition count and
/// each frame's dependency on an earlier frame - the three things an animated
/// sprite needs and none of which a single-bitmap decode reports.
/// </para>
/// <para>
/// GIF frames are frequently partial: a frame draws only the changed rectangle
/// over whatever the previous frame left behind. Skia composites that correctly
/// only when it is told which frame's pixels are already in the destination, so
/// the working buffer is seeded from <see cref="SKCodecFrameInfo.RequiredFrame"/>
/// before each decode.
/// </para>
/// </remarks>
public static class SpriteDecoder
{
    /// <summary>Largest accepted width or height, per PROJECT_PLAN 6.3.</summary>
    public const int DefaultMaxSidePx = 4096;

    /// <summary>Largest accepted encoded size, per PROJECT_PLAN 6.3 (10 MB).</summary>
    public const long DefaultMaxBytes = 10L * 1024 * 1024;

    /// <summary>Decodes the encoded image in <paramref name="bytes"/>.</summary>
    /// <param name="bytes">The encoded file content.</param>
    /// <param name="maxSidePx">Reject images wider or taller than this.</param>
    /// <param name="maxBytes">Reject encoded payloads larger than this.</param>
    /// <exception cref="SpriteDecodeException">
    /// The payload is empty, too large, too big in pixels, or not decodable.
    /// </exception>
    public static DecodedSprite Decode(
        ReadOnlySpan<byte> bytes,
        int maxSidePx = DefaultMaxSidePx,
        long maxBytes = DefaultMaxBytes)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxSidePx);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxBytes);

        if (bytes.IsEmpty)
        {
            throw new SpriteDecodeException("The image payload is empty.");
        }

        if (bytes.Length > maxBytes)
        {
            throw new SpriteDecodeException(
                $"The image payload is {bytes.Length} bytes, which exceeds the {maxBytes} byte limit.");
        }

        var contentHash = Convert.ToHexStringLower(SHA256.HashData(bytes));

        using var data = SKData.CreateCopy(bytes.ToArray());
        using var codec = SKCodec.Create(data)
            ?? throw new SpriteDecodeException("The payload is not an image this build can decode.");

        var source = codec.Info;
        if (source.Width <= 0 || source.Height <= 0)
        {
            throw new SpriteDecodeException(
                $"The codec reported a {source.Width}x{source.Height} image, which cannot be decoded.");
        }

        if (source.Width > maxSidePx || source.Height > maxSidePx)
        {
            throw new SpriteDecodeException(
                $"The image is {source.Width}x{source.Height}, which exceeds the {maxSidePx} px side limit.");
        }

        var target = new SKImageInfo(source.Width, source.Height, SKColorType.Bgra8888, SKAlphaType.Premul);
        var frameInfo = codec.FrameInfo ?? [];
        var frameCount = Math.Max(1, codec.FrameCount);

        var frames = new List<SpriteFrame>(frameCount);
        using var canvas = new SKBitmap(target);

        for (var index = 0; index < frameCount; index++)
        {
            var prior = index < frameInfo.Length ? frameInfo[index].RequiredFrame : -1;

            if (prior >= 0 && prior < frames.Count)
            {
                Marshal.Copy(frames[prior].BgraPremultiplied, 0, canvas.GetPixels(), target.BytesSize);
            }
            else
            {
                prior = -1;

                // No dependency: start from nothing. Not clearing here is the
                // classic cause of a frame inheriting the previous frame's
                // pixels around its edges.
                canvas.Erase(SKColors.Transparent);
            }

            var result = codec.GetPixels(target, canvas.GetPixels(), new SKCodecOptions(index, prior));
            if (result is not (SKCodecResult.Success or SKCodecResult.IncompleteInput))
            {
                throw new SpriteDecodeException(
                    $"Frame {index} of {frameCount} failed to decode: {result}.");
            }

            var frameBytes = new byte[target.BytesSize];
            Marshal.Copy(canvas.GetPixels(), frameBytes, 0, target.BytesSize);

            var duration = index < frameInfo.Length
                ? TimeSpan.FromMilliseconds(frameInfo[index].Duration)
                : TimeSpan.Zero;

            frames.Add(new SpriteFrame(frameBytes, target.Width, target.Height, duration));
        }

        return new DecodedSprite(frames, codec.RepetitionCount, Classify(codec.EncodedFormat), contentHash);
    }

    /// <summary>Maps the codec's format code onto the project's own enum.</summary>
    internal static SpriteFormat Classify(SKEncodedImageFormat format) => format switch
    {
        SKEncodedImageFormat.Png => SpriteFormat.Png,
        SKEncodedImageFormat.Jpeg => SpriteFormat.Jpeg,
        SKEncodedImageFormat.Gif => SpriteFormat.Gif,
        SKEncodedImageFormat.Webp => SpriteFormat.Webp,
        SKEncodedImageFormat.Bmp => SpriteFormat.Bmp,
        _ => SpriteFormat.Unknown,
    };
}
