using SkiaSharp;

namespace ClipSprite.Sprites.Render;

/// <summary>
/// Builds the tray highlight icon at run time from the app logo and the
/// current accent colour (task M2-4F-R2 amendment 1, §3).
/// </summary>
/// <remarks>
/// <para>
/// The output is a multi-image ICO whose entries carry PNG payloads (Vista and
/// later accept that), one entry per requested size, so <c>LoadImageW</c> can
/// pick the right one for the display's scale.
/// </para>
/// <para>
/// Deterministic: no timestamps, no randomness, so the same logo and accent
/// always produce byte-identical output and the cache file can be compared by
/// SHA-256.
/// </para>
/// </remarks>
public static class TrayHighlightIcon
{
    /// <summary>Multi-image ICO (PNG payloads), one entry per requested size.</summary>
    public static byte[] Create(
        ReadOnlySpan<byte> logoPng,
        uint accentArgb,
        IReadOnlyList<int> sizes)
    {
        ArgumentNullException.ThrowIfNull(sizes);
        if (sizes.Count == 0)
        {
            return [];
        }

        var accent = new SKColor(
            (byte)((accentArgb >> 16) & 0xFF),
            (byte)((accentArgb >> 8) & 0xFF),
            (byte)(accentArgb & 0xFF));

        using SKBitmap? logo = logoPng.IsEmpty ? null : SKBitmap.Decode(logoPng.ToArray());

        var payloads = new List<(int Size, byte[] Png)>(sizes.Count);
        foreach (var size in sizes)
        {
            if (size <= 0)
            {
                continue;
            }

            using var surface = SKSurface.Create(new SKImageInfo(size, size, SKColorType.Bgra8888, SKAlphaType.Premul));
            var canvas = surface.Canvas;
            canvas.Clear(SKColors.Transparent);

            // Ring first, logo on top: a 1 px inset on the stroke keeps it
            // inside the canvas instead of clipping on the edge.
            var stroke = Math.Max(1.5f, size / 12f);
            var radius = size / 4f;
            using var ring = new SKPaint
            {
                Style = SKPaintStyle.Stroke,
                StrokeWidth = stroke,
                IsAntialias = true,
                Color = accent,
            };
            var inset = stroke / 2f;
            canvas.DrawRoundRect(
                new SKRect(inset, inset, size - inset, size - inset),
                radius,
                radius,
                ring);

            if (logo is not null)
            {
                var pad = Math.Max(1, size / 16);
                var side = size - (pad * 2);
                if (side > 0)
                {
                    using var paint = new SKPaint { IsAntialias = true, Color = SKColors.White };
                    var dst = new SKRect(pad, pad, pad + side, pad + side);
                    canvas.DrawBitmap(logo, dst, new SKSamplingOptions(SKFilterMode.Linear), paint);
                }
            }

            using var image = surface.Snapshot();
            using var data = image.Encode(SKEncodedImageFormat.Png, 100);
            payloads.Add((size, data.ToArray()));
        }

        return BuildIco(payloads);
    }

    /// <summary>ICONDIR (6 B) + ICONDIRENTRY (16 B each) + PNG payloads.</summary>
    private static byte[] BuildIco(IReadOnlyList<(int Size, byte[] Png)> entries)
    {
        const int headerSize = 6;
        const int entrySize = 16;
        var offset = headerSize + (entrySize * entries.Count);
        var total = offset;
        foreach (var entry in entries)
        {
            total += entry.Png.Length;
        }

        var buffer = new byte[total];
        var span = buffer.AsSpan();
        WriteUInt16(span, 0, 0);                   // reserved
        WriteUInt16(span, 2, 1);                   // type: icon
        WriteUInt16(span, 4, (ushort)entries.Count);

        for (var i = 0; i < entries.Count; i++)
        {
            var (size, png) = entries[i];
            var at = headerSize + (entrySize * i);
            span[at] = (byte)(size >= 256 ? 0 : size);     // width
            span[at + 1] = (byte)(size >= 256 ? 0 : size); // height
            span[at + 2] = 0;                              // palette
            span[at + 3] = 0;                              // reserved
            WriteUInt16(span, at + 4, 1);                  // planes
            WriteUInt16(span, at + 6, 32);                 // bits per pixel
            WriteUInt32(span, at + 8, (uint)png.Length);
            WriteUInt32(span, at + 12, (uint)offset);
            png.CopyTo(span[offset..]);
            offset += png.Length;
        }

        return buffer;
    }

    private static void WriteUInt16(Span<byte> span, int at, ushort value)
    {
        span[at] = (byte)(value & 0xFF);
        span[at + 1] = (byte)((value >> 8) & 0xFF);
    }

    private static void WriteUInt32(Span<byte> span, int at, uint value)
    {
        span[at] = (byte)(value & 0xFF);
        span[at + 1] = (byte)((value >> 8) & 0xFF);
        span[at + 2] = (byte)((value >> 16) & 0xFF);
        span[at + 3] = (byte)((value >> 24) & 0xFF);
    }
}
