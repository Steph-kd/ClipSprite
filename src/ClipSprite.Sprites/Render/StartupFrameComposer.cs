using ClipSprite.Sprites.Motion;
using SkiaSharp;

namespace ClipSprite.Sprites.Render;

/// <summary>Everything a composed start-up frame needs to know at time t.</summary>
public readonly record struct StartupFrameState(
    double LogoOpacity,
    double LogoScale,
    double OffsetX,
    double OffsetY,
    double ParticleOpacity,
    double RingOpacity,
    double FrameOpacity);

/// <summary>Per-layer pixel counts and the logo's footprint (diagnostics).</summary>
public readonly record struct StartupFrameStats(
    int LogoPixels,
    int ParticlePixels,
    int RingPixels,
    int LogoLeft,
    int LogoTop,
    int LogoWidth,
    int LogoHeight);

/// <summary>
/// Composes the start-up animation frame: particles converge, the app icon
/// fades in, a ring pulses once, then the icon shrinks towards the tray icon
/// (task M2-4F-R2 amendment 1, §2.6).
/// </summary>
/// <remarks>
/// <para>
/// Timeline (t = elapsed / 1200, the same denominator as
/// <see cref="StartupParticleSampler.DurationMs"/>):
/// 0.00-0.40 particles converge with easeOutCubic; 0.40-0.50 logo fades in and
/// grows 0.90→1.00; 0.50-0.60 particles fade out; 0.50-0.85 the ring pulses
/// once; 0.85-1.00 the logo shrinks to 0.45 and travels to the exit target
/// with easeInCubic while the whole frame fades.
/// </para>
/// <para>
/// Output is premultiplied BGRA, the layout the layered overlay expects.
/// </para>
/// </remarks>
public static class StartupFrameComposer
{
    /// <summary>Particles collapse into the centre by this normalised time.</summary>
    public const double ConvergeEnd = 0.40;

    /// <summary>The logo is fully opaque from here on.</summary>
    public const double LogoFull = 0.50;

    /// <summary>Last particle alpha is zero from here on.</summary>
    public const double ParticlesGone = 0.60;

    /// <summary>The ring pulse ends here.</summary>
    public const double RingEnd = 0.85;

    /// <summary>Logo side as a fraction of the canvas's short side at scale 1.</summary>
    private const double LogoBoxFraction = 0.46;

    /// <summary>Ring radius as a fraction of the logo box.</summary>
    private const double RingRadiusFraction = 0.72;

    /// <summary>Time-dependent state, without the pixel exit offset.</summary>
    public static StartupFrameState StateAt(double t) => StateAt(t, 0, 0);

    /// <summary>Time-dependent state; the exit offset is applied with easeInCubic.</summary>
    public static StartupFrameState StateAt(double t, double exitOffsetX, double exitOffsetY)
    {
        var clamped = Math.Clamp(t, 0.0, 1.0);

        // Particles: opaque until half way, gone at 0.60.
        var particleOpacity = clamped >= ParticlesGone
            ? 0.0
            : clamped <= LogoFull ? 1.0 : 1.0 - ((clamped - LogoFull) / (ParticlesGone - LogoFull));

        // Logo: fades in smoothly over [0.40, 0.50] with a subtle spring-settle.
        double logoOpacity;
        double logoScale;
        if (clamped < ConvergeEnd)
        {
            logoOpacity = 0.0;
            logoScale = 0.80;
        }
        else if (clamped < LogoFull)
        {
            var k = (clamped - ConvergeEnd) / (LogoFull - ConvergeEnd);
            logoOpacity = EaseOutCubic(k);
            logoScale = 0.80 + (0.24 * EaseOutCubic(k));
        }
        else if (clamped < RingEnd)
        {
            // Gentle settle from 1.04 back to 1.00 right after landing.
            var settle = Math.Clamp((clamped - LogoFull) / 0.14, 0.0, 1.0);
            logoOpacity = 1.0;
            logoScale = 1.04 - (0.04 * EaseOutCubic(settle));
        }
        else
        {
            // The shrink leads the travel: eased out, so at t = 0.95 the icon
            // is already below 60 % of its full size (§2.6 acceptance).
            logoOpacity = 1.0;
            logoScale = 1.0 - (0.58 * EaseOutCubic((clamped - RingEnd) / (1.0 - RingEnd)));
        }

        // Ring: one smooth expanding ripple pulse, zero at both ends of [0.50, 0.85].
        var ringOpacity = clamped <= LogoFull || clamped >= RingEnd
            ? 0.0
            : 0.52 * Math.Pow(Math.Sin(Math.PI * (clamped - LogoFull) / (RingEnd - LogoFull)), 1.6);

        // The whole frame fades out over the last 15 %.
        var frameOpacity = clamped <= RingEnd
            ? 1.0
            : 1.0 - Math.Pow((clamped - RingEnd) / (1.0 - RingEnd), 1.35);

        // Travel towards the exit target along a subtle arc over [0.85, 1.00].
        double offsetX = 0;
        double offsetY = 0;
        if (clamped > RingEnd)
        {
            var k = (clamped - RingEnd) / (1.0 - RingEnd);
            var eased = k * k * k;
            var arc = Math.Sin(Math.PI * k) * 0.045;
            offsetX = (exitOffsetX * eased) + (Math.Abs(exitOffsetY) * arc);
            offsetY = (exitOffsetY * eased) - (Math.Abs(exitOffsetX) * arc * 0.55);
        }

        return new StartupFrameState(
            logoOpacity,
            logoScale,
            offsetX,
            offsetY,
            particleOpacity,
            ringOpacity,
            frameOpacity);
    }

    /// <summary>Composes one frame; premultiplied BGRA, width*height*4 bytes.</summary>
    /// <param name="exitOffsetX">
    /// Pixels from the canvas centre to the tray icon centre at t = 1
    /// (the amendment's "grid" offset; the composer applies the easing).
    /// </param>
    public static byte[] Compose(
        ReadOnlySpan<byte> logoPng,
        IReadOnlyList<StartupParticle> particles,
        int width,
        int height,
        uint accentArgb,
        double t,
        double exitOffsetX = 0,
        double exitOffsetY = 0)
    {
        var (pixels, _) = ComposeDetailed(logoPng, particles, width, height, accentArgb, t, exitOffsetX, exitOffsetY);
        return pixels;
    }

    /// <summary>Same as <see cref="Compose"/>, plus the per-layer counts.</summary>
    public static (byte[] Pixels, StartupFrameStats Stats) ComposeDetailed(
        ReadOnlySpan<byte> logoPng,
        IReadOnlyList<StartupParticle> particles,
        int width,
        int height,
        uint accentArgb,
        double t,
        double exitOffsetX = 0,
        double exitOffsetY = 0)
    {
        ArgumentNullException.ThrowIfNull(particles);
        if (width <= 0 || height <= 0)
        {
            return ([], default);
        }

        var state = StateAt(t, exitOffsetX, exitOffsetY);
        var frame = new byte[width * height * 4];

        // --- particles: converged towards the centre, faded by ParticleOpacity
        // The collapse follows easeInCubic: the particles keep their spread for
        // most of the window and rush in at the end, which is what makes the
        // convergence readable on screen (an eased-out collapse has already
        // finished by t = 0.15 and leaves a single dot for the rest).
        var converge = state.ParticleOpacity <= 0
            ? 1.0
            : 1.0 - EaseInCubic(Math.Clamp(t / ConvergeEnd, 0.0, 1.0));
        var scaled = new StartupParticle[particles.Count];
        for (var i = 0; i < particles.Count; i++)
        {
            var p = particles[i];
            var x = 0.5 + ((p.X - 0.5) * converge);
            var y = 0.5 + ((p.Y - 0.5) * converge);
            scaled[i] = new StartupParticle((float)x, (float)y, p.Radius, (float)(p.Alpha * state.ParticleOpacity));
        }

        var particleLayer = StartupParticleRenderer.Render(scaled, width, height, accentArgb);
        var particlePixels = CountInk(particleLayer);
        Blend(frame, particleLayer);

        // --- logo + ring, drawn with Skia so the icon keeps its own colours
        var logoLayer = DrawLogo(logoPng, width, height, state);
        var logoPixels = CountInk(logoLayer);
        var (left, top, lw, lh) = InkBounds(logoLayer, width, height);
        Blend(frame, logoLayer);

        var ringLayer = DrawRing(width, height, accentArgb, state, clampedT: Math.Clamp(t, 0.0, 1.0));
        var ringPixels = CountInk(ringLayer);
        Blend(frame, ringLayer);

        // --- the whole frame's fade-out
        if (state.FrameOpacity < 1.0)
        {
            var k = (byte)Math.Round(Math.Clamp(state.FrameOpacity, 0.0, 1.0) * 255);
            for (var i = 0; i < frame.Length; i += 4)
            {
                frame[i] = (byte)((frame[i] * k) / 255);
                frame[i + 1] = (byte)((frame[i + 1] * k) / 255);
                frame[i + 2] = (byte)((frame[i + 2] * k) / 255);
                frame[i + 3] = (byte)((frame[i + 3] * k) / 255);
            }
        }

        return (frame, new StartupFrameStats(logoPixels, particlePixels, ringPixels, left, top, lw, lh));
    }

    private static byte[] DrawLogo(ReadOnlySpan<byte> logoPng, int width, int height, StartupFrameState state)
    {
        var layer = new byte[width * height * 4];
        if (logoPng.IsEmpty || state.LogoOpacity <= 0)
        {
            return layer;
        }

        using var bitmap = SKBitmap.Decode(logoPng.ToArray());
        if (bitmap is null)
        {
            return layer;
        }

        using var surface = SKSurface.Create(new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Premul));
        var canvas = surface.Canvas;
        canvas.Clear(SKColors.Transparent);

        var side = Math.Min(width, height) * LogoBoxFraction * state.LogoScale;
        var cx = (width / 2.0) + state.OffsetX;
        var cy = (height / 2.0) + state.OffsetY;
        var rect = new SKRect((float)(cx - (side / 2)), (float)(cy - (side / 2)), (float)(cx + (side / 2)), (float)(cy + (side / 2)));
        using var paint = new SKPaint
        {
            IsAntialias = true,
            Color = SKColors.White.WithAlpha((byte)Math.Round(Math.Clamp(state.LogoOpacity, 0.0, 1.0) * 255)),
        };
        canvas.DrawBitmap(bitmap, rect, new SKSamplingOptions(SKFilterMode.Linear), paint);

        return CopyPixels(surface, width, height);
    }

    private static byte[] DrawRing(int width, int height, uint accentArgb, StartupFrameState state, double clampedT)
    {
        var layer = new byte[width * height * 4];
        if (state.RingOpacity <= 0)
        {
            return layer;
        }

        using var surface = SKSurface.Create(new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Premul));
        var canvas = surface.Canvas;
        canvas.Clear(SKColors.Transparent);

        var progress = Math.Clamp((clampedT - LogoFull) / (RingEnd - LogoFull), 0.0, 1.0);
        var easedProgress = EaseOutCubic(progress);
        var shortSide = Math.Min(width, height);
        var baseRadius = shortSide * LogoBoxFraction * RingRadiusFraction * state.LogoScale;
        var radius = (float)(baseRadius * (0.76 + (0.48 * easedProgress)));
        var stroke = (float)(Math.Max(1.6f, shortSide / 46f) * (1.0 - (0.45 * easedProgress)));
        var cx = (float)((width / 2.0) + state.OffsetX);
        var cy = (float)((height / 2.0) + state.OffsetY);
        var r = (byte)((accentArgb >> 16) & 0xFF);
        var g = (byte)((accentArgb >> 8) & 0xFF);
        var b = (byte)(accentArgb & 0xFF);

        // Soft outer radial bloom for a frosted-halo feel.
        using (var haloPaint = new SKPaint
        {
            Style = SKPaintStyle.Fill,
            IsAntialias = true,
            Shader = SKShader.CreateRadialGradient(
                new SKPoint(cx, cy),
                radius,
                [new SKColor(r, g, b, (byte)Math.Round(state.RingOpacity * 48)), new SKColor(r, g, b, 0)],
                [0.25f, 1.0f],
                SKShaderTileMode.Clamp),
        })
        {
            canvas.DrawCircle(cx, cy, radius, haloPaint);
        }

        // Crisp expanding ripple ring that thins gently as it spreads outward.
        using var paint = new SKPaint
        {
            Style = SKPaintStyle.Stroke,
            StrokeWidth = stroke,
            IsAntialias = true,
            Color = new SKColor(r, g, b, (byte)Math.Round(Math.Clamp(state.RingOpacity, 0.0, 1.0) * 255)),
        };
        canvas.DrawCircle(cx, cy, radius, paint);

        return CopyPixels(surface, width, height);
    }

    private static byte[] CopyPixels(SKSurface surface, int width, int height)
    {
        using var image = surface.Snapshot();
        using var bitmap = SKBitmap.FromImage(image);
        var pixels = new byte[width * height * 4];
        System.Runtime.InteropServices.Marshal.Copy(bitmap.GetPixels(), pixels, 0, pixels.Length);
        return pixels;
    }

    /// <summary>Premultiplied "source over destination".</summary>
    private static void Blend(byte[] destination, byte[] source)
    {
        if (source.Length != destination.Length)
        {
            return;
        }

        for (var i = 0; i < source.Length; i += 4)
        {
            var alpha = source[i + 3];
            if (alpha == 0)
            {
                continue;
            }

            var inverse = 255 - alpha;
            destination[i + 3] = (byte)Math.Min(255, alpha + ((destination[i + 3] * inverse) / 255));
            destination[i] = (byte)Math.Min(255, source[i] + ((destination[i] * inverse) / 255));
            destination[i + 1] = (byte)Math.Min(255, source[i + 1] + ((destination[i + 1] * inverse) / 255));
            destination[i + 2] = (byte)Math.Min(255, source[i + 2] + ((destination[i + 2] * inverse) / 255));
        }
    }

    private static int CountInk(byte[] pixels)
    {
        var count = 0;
        for (var i = 3; i < pixels.Length; i += 4)
        {
            if (pixels[i] != 0)
            {
                count++;
            }
        }

        return count;
    }

    private static (int Left, int Top, int Width, int Height) InkBounds(byte[] pixels, int width, int height)
    {
        var minX = int.MaxValue;
        var minY = int.MaxValue;
        var maxX = -1;
        var maxY = -1;
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                if (pixels[(((y * width) + x) * 4) + 3] == 0)
                {
                    continue;
                }

                if (x < minX)
                {
                    minX = x;
                }

                if (x > maxX)
                {
                    maxX = x;
                }

                if (y < minY)
                {
                    minY = y;
                }

                if (y > maxY)
                {
                    maxY = y;
                }
            }
        }

        return maxX < 0
            ? (0, 0, 0, 0)
            : (minX, minY, maxX - minX + 1, maxY - minY + 1);
    }

    private static double EaseOutCubic(double x) => 1.0 - Math.Pow(1.0 - Math.Clamp(x, 0.0, 1.0), 3.0);

    private static double EaseInCubic(double x) => Math.Pow(Math.Clamp(x, 0.0, 1.0), 3.0);
}
