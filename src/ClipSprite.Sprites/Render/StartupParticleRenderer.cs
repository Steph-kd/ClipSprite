using ClipSprite.Sprites.Motion;

namespace ClipSprite.Sprites.Render;

/// <summary>
/// Draws start-up particles in the accent colour (task M2-4F-R2 amendment 1).
/// </summary>
/// <remarks>
/// <para>
/// One implementation for both the run-time overlay and the <c>--diagnose
/// startup-animation</c> frames, so the audit compares the same pixels the
/// user sees.
/// </para>
/// <para>
/// The output is premultiplied BGRA in the order <c>LayeredOverlayWindow.Show</c>
/// expects. The accent's alpha channel is ignored: particles are always opaque
/// and their mask alone decides coverage.
/// </para>
/// </remarks>
public static class StartupParticleRenderer
{
    /// <summary>Fallback accent (matches <c>SettingsDefaults.DefaultAccentColor</c>).</summary>
    public const uint DefaultAccentArgb = 0xFF4FA9EB;

    /// <summary>Premultiplied BGRA frame, width*height*4 bytes.</summary>
    public static byte[] Render(
        IReadOnlyList<StartupParticle> particles,
        int width,
        int height,
        uint accentArgb)
    {
        ArgumentNullException.ThrowIfNull(particles);
        if (width <= 0 || height <= 0)
        {
            return [];
        }

        var buffer = new byte[width * height * 4];
        var accentB = (byte)(accentArgb & 0xFF);
        var accentG = (byte)((accentArgb >> 8) & 0xFF);
        var accentR = (byte)((accentArgb >> 16) & 0xFF);

        var minSide = Math.Min(width, height);
        foreach (var p in particles)
        {
            if (p.Alpha <= 0f)
            {
                continue;
            }

            var cx = p.X * width;
            var cy = p.Y * height;
            var radius = Math.Max(1.0f, p.Radius * minSide);
            var x0 = Math.Max(0, (int)MathF.Floor(cx - radius));
            var x1 = Math.Min(width - 1, (int)MathF.Ceiling(cx + radius));
            var y0 = Math.Max(0, (int)MathF.Floor(cy - radius));
            var y1 = Math.Min(height - 1, (int)MathF.Ceiling(cy + radius));

            for (var y = y0; y <= y1; y++)
            {
                for (var x = x0; x <= x1; x++)
                {
                    var dx = (x + 0.5f) - cx;
                    var dy = (y + 0.5f) - cy;
                    var distance = MathF.Sqrt((dx * dx) + (dy * dy));
                    if (distance > radius)
                    {
                        continue;
                    }

                    var edge = 1f - (distance / radius);
                    var glow = edge * (0.45f + (0.55f * edge));
                    var contribution = p.Alpha * glow;
                    var o = ((y * width) + x) * 4;
                    var alpha = Math.Min(255, buffer[o + 3] + (int)(contribution * 255f));
                    var premultiplied = alpha / 255f;
                    buffer[o] = (byte)Math.Round(accentB * premultiplied);
                    buffer[o + 1] = (byte)Math.Round(accentG * premultiplied);
                    buffer[o + 2] = (byte)Math.Round(accentR * premultiplied);
                    buffer[o + 3] = (byte)alpha;
                }
            }
        }

        return buffer;
    }
}
