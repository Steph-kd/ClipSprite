using System.Runtime.InteropServices;
using ClipSprite.Core.Halo;
using System.Runtime.CompilerServices;
using SkiaSharp;

namespace ClipSprite.Sprites.Render;

/// <summary>
/// Composites one sprite frame into a premultiplied BGRA bitmap the overlay can
/// blit.
/// </summary>
/// <remarks>
/// <para>
/// Built-in sprites are drawn from the platform Emoji font; custom sprites are
/// read from their file and decoded through the M0 decoder, so an animated GIF
/// or WebP is scheduled by its own frame delays. Everything after that point is
/// identical, which is why a custom sprite and a built-in one scale and fade the
/// same way.
/// </para>
/// <para>
/// The result is a full-size buffer rather than a delta. The overlay uploads the
/// whole window with <c>UpdateLayeredWindow</c> anyway, so a partial buffer
/// would only add bookkeeping; <see cref="RenderResult.DirtyRect"/> exists for
/// callers that composite further.
/// </para>
/// </remarks>
public sealed class SkiaSpriteRenderer
{
    private readonly CustomSpriteFrameCache? _frameCache;

    /// <summary>
    /// How many times this renderer decoded a custom sprite from disk since it
    /// was created (task M2-4I J-2). With the frame cache enabled and one file
    /// version, twenty renders answer one.
    /// </summary>
    public int DecodeCount { get; private set; }

    /// <summary>Creates a renderer; custom sprites are re-read and re-decoded per frame.</summary>
    public SkiaSpriteRenderer()
        : this(enableCustomFrameCache: false)
    {
    }

    /// <summary>
    /// Creates a renderer; <paramref name="enableCustomFrameCache"/> keeps up to
    /// <see cref="CustomSpriteFrameCache.MaxEntries"/> decoded custom sprites,
    /// keyed by the file's identity, so one file version decodes once. Built-in
    /// emoji rendering is unaffected either way.
    /// </summary>
    public SkiaSpriteRenderer(bool enableCustomFrameCache)
    {
        _frameCache = enableCustomFrameCache ? new CustomSpriteFrameCache() : null;
    }

    /// <summary>Opacity applied when a caller passes an unusable value.</summary>
    public const double FallbackOpacity = 1.0;

    /// <summary>
    /// The scale a sprite starts at, inside the anchor it belongs to. Kept as an
    /// alias of <see cref="SpriteEmergence.StartScale"/> so existing callers and
    /// tests keep reading one number.
    /// </summary>
    public const double EmergenceScale = SpriteEmergence.StartScale;

    /// <summary>How far the anchor is erased beyond its own edge, in pixels.</summary>
    public const int MaskOutsetPx = 2;

    /// <summary>
    /// Renders <paramref name="sprite"/> at <paramref name="elapsedMs"/> into the
    /// animation.
    /// </summary>
    /// <exception cref="SpriteRenderException">
    /// The sprite has no glyph, its file is missing or unreadable, or its bytes
    /// are not a picture this build can decode.
    /// </exception>
    public RenderResult RenderFrame(SpriteDefinition sprite, SpriteRenderOptions options, long elapsedMs)
    {
        ArgumentNullException.ThrowIfNull(sprite);
        ArgumentNullException.ThrowIfNull(options);

        var opacity = double.IsNaN(options.Opacity)
            ? FallbackOpacity
            : Math.Clamp(options.Opacity, 0.0, 1.0);

        var (source, owned, frameIndex) = LoadSource(sprite, options.TargetHeightPx, elapsedMs);

        try
        {
            var size = SpriteSizing.FitToHeight(
                source.Width,
                source.Height,
                options.TargetHeightPx,
                options.PreserveAspectRatio);

            var info = new SKImageInfo(size.Width, size.Height, SKColorType.Bgra8888, SKAlphaType.Premul);
            using var output = new SKBitmap(info);

            using (var canvas = new SKCanvas(output))
            {
                canvas.Clear(SKColors.Transparent);

                // The paint's alpha multiplies the bitmap's own alpha, which is
                // how a fade is applied without touching the source pixels.
                var alpha = (byte)Math.Round(opacity * 255.0, MidpointRounding.AwayFromZero);
                using var paint = new SKPaint
                {
                    Color = new SKColor(255, 255, 255, alpha),
                    IsAntialias = true,
                };

                canvas.DrawBitmap(
                    source,
                    new SKRect(0, 0, size.Width, size.Height),
                    new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.None),
                    paint);
                canvas.Flush();
            }

            var pixels = new byte[info.BytesSize];
            Marshal.Copy(output.GetPixels(), pixels, 0, pixels.Length);

            return new RenderResult(
                pixels,
                size.Width,
                size.Height,
                new SKRectI(0, 0, size.Width, size.Height),
                frameIndex,
                sprite.Kind);
        }
        finally
        {
            // A built-in glyph comes from the renderer's cache and is shared; only
            // a bitmap decoded here belongs to this call.
            if (owned)
            {
                source.Dispose();
            }
        }
    }

    /// <summary>
    /// Renders one whole overlay frame - halo, sprite or both - into a buffer
    /// the layered window can blit.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The halo is painted per pixel from <see cref="HaloProfile"/> by
    /// <see cref="HaloRaster"/>, because that is the only way to reproduce the
    /// demo's falloff exactly. The sprite is then drawn on top, and any
    /// <see cref="OverlayFrameRequest.MaskRect"/> is erased afterwards so the
    /// anchor stays free of sprite pixels.
    /// </para>
    /// <para>
    /// <see cref="RenderResult.Source"/> is only meaningful when a sprite was
    /// drawn; a halo-only frame reports the system-emoji kind because there is
    /// no sprite origin to report.
    /// </para>
    /// </remarks>
    /// <exception cref="SpriteRenderException">The sprite could not be drawn.</exception>
    public RenderResult ComposeOverlayFrame(OverlayFrameRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (request.Width <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(request), request.Width, "width must be positive");
        }

        if (request.Height <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(request), request.Height, "height must be positive");
        }

        var opacity = double.IsNaN(request.Opacity)
            ? FallbackOpacity
            : Math.Clamp(request.Opacity, 0.0, 1.0);

        var scale = double.IsFinite(request.Scale) && request.Scale > 0 ? request.Scale : 1.0;
        var offsetY = double.IsFinite(request.OffsetYPx) ? request.OffsetYPx : 0.0;

        var info = new SKImageInfo(request.Width, request.Height, SKColorType.Bgra8888, SKAlphaType.Premul);
        using var output = new SKBitmap(info);

        // The halo is painted straight into a byte array (see HaloRaster), then
        // installed as the bitmap's pixel store so the sprite pass Skia has to
        // do lands on the same buffer instead of copying it twice.
        var pixels = PaintHalo(request, opacity);
        Marshal.Copy(pixels, 0, output.GetPixels(), pixels.Length);

        var frameIndex = 0;
        var source = SpriteSourceKind.SystemEmoji;

        if (request.Sprite is { } sprite)
        {
            var (bitmap, owned, index) = LoadSource(
                sprite,
                request.SpriteOptions.TargetHeightPx,
                request.ElapsedMs);

            try
            {
                frameIndex = index;
                source = sprite.Kind;

                using var canvas = new SKCanvas(output);
                DrawSprite(canvas, bitmap, request, opacity, scale, offsetY);
                canvas.Flush();
            }
            finally
            {
                if (owned)
                {
                    bitmap.Dispose();
                }
            }
        }

        var result = new byte[info.BytesSize];
        Marshal.Copy(output.GetPixels(), result, 0, result.Length);

        if (request.Sprite is not null)
        {
            EraseMask(result, request);
        }

        return new RenderResult(
            result,
            request.Width,
            request.Height,
            new SKRectI(0, 0, request.Width, request.Height),
            frameIndex,
            source);
    }

    /// <summary>
    /// The halo layer, as a premultiplied BGRA buffer the size of the request.
    /// </summary>
    private static byte[] PaintHalo(OverlayFrameRequest request, double opacity)
    {
        if (!request.Halo.Enabled)
        {
            return new byte[request.Width * request.Height * 4];
        }

        var baseAlpha = (byte)Math.Round(
            ((request.Halo.Argb >> 24) & 0xFF) * opacity * Math.Clamp(request.Halo.Opacity, 0.0, 1.0),
            MidpointRounding.AwayFromZero);

        if (baseAlpha == 0)
        {
            return new byte[request.Width * request.Height * 4];
        }

        if (request.HaloBands is { Count: > 0 } bands)
        {
            return HaloRaster.RenderBands(
                request.Width,
                request.Height,
                bands,
                request.Halo,
                baseAlpha,
                HaloBandFade.FadeLengthPx(request.Width, request.Height));
        }

        var content = new SKRect(
            request.ContentRect.Left,
            request.ContentRect.Top,
            request.ContentRect.Right,
            request.ContentRect.Bottom);

        return request.HaloInward
            ? HaloRaster.RenderInward(request.Width, request.Height, content, request.Halo, baseAlpha)
            : HaloRaster.RenderOutward(request.Width, request.Height, content, request.Halo, baseAlpha);
    }

    private static readonly ConditionalWeakTable<SKBitmap, TrimmedBounds> TrimmedBoundsCache = new();

    private sealed class TrimmedBounds(SKRectI rect)
    {
        public SKRectI Rect { get; } = rect;
    }

    private static SKRectI GetOpaqueBounds(SKBitmap bitmap)
    {
        if (TrimmedBoundsCache.TryGetValue(bitmap, out var cached))
        {
            return cached.Rect;
        }

        var w = bitmap.Width;
        var h = bitmap.Height;
        var full = new SKRectI(0, 0, w, h);
        if (w <= 0 || h <= 0 || bitmap.ColorType != SKColorType.Bgra8888 && bitmap.ColorType != SKColorType.Rgba8888)
        {
            return full;
        }

        var span = bitmap.GetPixelSpan();
        if (span.Length < w * h * 4)
        {
            return full;
        }

        var rowBytes = bitmap.RowBytes;
        int minX = w, minY = h, maxX = -1, maxY = -1;
        const byte alphaThreshold = 8;

        for (var y = 0; y < h; y++)
        {
            var row = span.Slice(y * rowBytes, w * 4);
            for (var x = 0; x < w; x++)
            {
                if (row[(x * 4) + 3] > alphaThreshold)
                {
                    if (x < minX) minX = x;
                    if (x > maxX) maxX = x;
                    if (y < minY) minY = y;
                    if (y > maxY) maxY = y;
                }
            }
        }

        var result = maxX >= minX && maxY >= minY
            ? new SKRectI(minX, minY, maxX + 1, maxY + 1)
            : full;

        TrimmedBoundsCache.Add(bitmap, new TrimmedBounds(result));
        return result;
    }

    private static void DrawSprite(
        SKCanvas canvas,
        SKBitmap bitmap,
        OverlayFrameRequest request,
        double opacity,
        double scale,
        double offsetY)
    {
        var options = request.SpriteOptions;
        var srcBounds = GetOpaqueBounds(bitmap);
        var srcW = Math.Max(1, srcBounds.Width);
        var srcH = Math.Max(1, srcBounds.Height);

        var fit = SpriteSizing.FitToHeight(
            srcW,
            srcH,
            options.TargetHeightPx,
            options.PreserveAspectRatio);

        var box = request.SpriteBox ?? new SKRectI(
            request.ContentRect.MidX - (fit.Width / 2),
            request.ContentRect.MidY - (fit.Height / 2),
            request.ContentRect.MidX + (fit.Width / 2),
            request.ContentRect.MidY + (fit.Height / 2));

        // Preserve trimmed artwork aspect ratio inside the resting box so
        // removing transparent padding never stretches wide/tall sprites.
        var boxRatio = (double)srcW / srcH;
        var targetW = (double)box.Width;
        var targetH = (double)box.Height;
        double drawW;
        double drawH;
        if (options.PreserveAspectRatio && targetW / Math.Max(1.0, targetH) > boxRatio)
        {
            drawH = targetH;
            drawW = targetH * boxRatio;
        }
        else if (options.PreserveAspectRatio)
        {
            drawW = targetW;
            drawH = targetW / boxRatio;
        }
        else
        {
            drawW = targetW;
            drawH = targetH;
        }

        var width = Math.Max(1.0, drawW * scale);
        var height = Math.Max(1.0, drawH * scale);

        // The emergence: at EmergenceScale the sprite sits on the anchor's own
        // centre, and it slides to its resting box as it grows.
        var progress = SpriteEmergence.Progress(scale);

        var anchorX = request.ContentRect.MidX;
        var anchorY = request.ContentRect.MidY;
        var restX = box.MidX;
        var restY = box.MidY;

        var centerX = anchorX + ((restX - anchorX) * progress);
        var centerY = anchorY + ((restY - anchorY) * progress) + offsetY;

        var alpha = (byte)Math.Round(
            opacity * Math.Clamp(double.IsNaN(options.Opacity) ? FallbackOpacity : options.Opacity, 0.0, 1.0) * 255.0,
            MidpointRounding.AwayFromZero);

        using var paint = new SKPaint
        {
            Color = new SKColor(255, 255, 255, alpha),
            IsAntialias = true,
        };

        canvas.DrawBitmap(
            bitmap,
            new SKRect(srcBounds.Left, srcBounds.Top, srcBounds.Right, srcBounds.Bottom),
            new SKRect(
                (float)(centerX - (width / 2.0)),
                (float)(centerY - (height / 2.0)),
                (float)(centerX + (width / 2.0)),
                (float)(centerY + (height / 2.0))),
            new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.None),
            paint);
    }

    /// <summary>
    /// Erases the anchor after the sprite is drawn. The sprite window always
    /// contains part of the anchor while the sprite is still emerging; clearing
    /// it here is what guarantees the text is never covered.
    /// </summary>
    /// <summary>
    /// Zeroes every pixel over the anchor, so the selected text is never
    /// covered (task M2-3 §2.3).
    /// </summary>
    /// <remarks>
    /// Written straight into the frame buffer rather than drawn as a
    /// <c>BlendMode.Clear</c> path: an antialiased clear leaves partial alpha
    /// behind, and the acceptance criterion is a total alpha of exactly zero
    /// across the whole anchor. The area is the anchor rectangle inflated by
    /// <see cref="MaskOutsetPx"/> — the corners are cleared too, because the
    /// halo's rounded outline must not leave a few pixels of glow on the text.
    /// </remarks>
    private static void EraseMask(byte[] pixels, OverlayFrameRequest request)
    {
        if (request.MaskRect is not { } mask || mask.Width <= 0 || mask.Height <= 0)
        {
            return;
        }

        var left = mask.Left - MaskOutsetPx;
        var top = mask.Top - MaskOutsetPx;
        var right = mask.Right + MaskOutsetPx;
        var bottom = mask.Bottom + MaskOutsetPx;

        var firstX = Math.Max(0, left);
        var lastX = Math.Min(request.Width, right);
        var firstY = Math.Max(0, top);
        var lastY = Math.Min(request.Height, bottom);

        for (var y = firstY; y < lastY; y++)
        {
            var row = y * request.Width;
            for (var x = firstX; x < lastX; x++)
            {
                var index = (row + x) * 4;
                pixels[index] = 0;
                pixels[index + 1] = 0;
                pixels[index + 2] = 0;
                pixels[index + 3] = 0;
            }
        }
    }

    private (SKBitmap Bitmap, bool Owned, int FrameIndex) LoadSource(
        SpriteDefinition sprite,
        int targetHeightPx,
        long elapsedMs)
    {
        if (sprite.IsBuiltInImage)
        {
            var builtInKey = "builtin:" + sprite.Id;
            if (_frameCache is not null && _frameCache.TryGet(builtInKey, out var cachedBuiltIn))
            {
                return DecodeToBitmap(cachedBuiltIn, elapsedMs);
            }

            var builtInBytes = SpriteCatalog.ReadBuiltInImageBytes(sprite.PayloadPath);
            if (builtInBytes is null || builtInBytes.Length == 0)
            {
                throw new SpriteRenderException(
                    "sprite-resource-missing",
                    "the built-in image sprite resource is missing: " + sprite.PayloadPath);
            }

            DecodedSprite decodedBuiltIn;
            try
            {
                decodedBuiltIn = SpriteDecoder.Decode(builtInBytes);
            }
            catch (SpriteDecodeException error)
            {
                throw new SpriteRenderException("sprite-decode-failed", error.Message, error);
            }

            DecodeCount++;
            _frameCache?.Put(builtInKey, decodedBuiltIn);
            return DecodeToBitmap(decodedBuiltIn, elapsedMs);
        }

        if (sprite.IsBuiltIn)
        {
            if (string.IsNullOrWhiteSpace(sprite.PayloadPath))
            {
                throw new SpriteRenderException(
                    "sprite-glyph-missing",
                    "the built-in sprite has no glyph to draw");
            }

            var glyph = EmojiSpriteRenderer.Render(sprite.PayloadPath, targetHeightPx);
            return (glyph, Owned: false, FrameIndex: 0);
        }

        if (string.IsNullOrWhiteSpace(sprite.PayloadPath) || !File.Exists(sprite.PayloadPath))
        {
            throw new SpriteRenderException(
                "sprite-file-missing",
                "the custom sprite file is no longer there: " + sprite.PayloadPath);
        }

        // J-2: the cache key is the file's identity, so a replaced or edited
        // file changes the key and can never serve a stale decode. A hit skips
        // both the read and the decode; the decoded frames stay immutable and
        // the bitmap below is always a fresh copy.
        string? cacheKey = null;
        if (_frameCache is not null)
        {
            var info = new FileInfo(sprite.PayloadPath);
            cacheKey = CustomSpriteFrameCache.Key(sprite.PayloadPath, info.LastWriteTimeUtc.Ticks, info.Length);
            if (_frameCache.TryGet(cacheKey, out var cached))
            {
                return DecodeToBitmap(cached, elapsedMs);
            }
        }

        byte[] bytes;
        try
        {
            bytes = File.ReadAllBytes(sprite.PayloadPath);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            throw new SpriteRenderException(
                "sprite-file-unreadable",
                "the custom sprite file could not be read: " + error.GetType().Name,
                error);
        }

        DecodedSprite decoded;
        try
        {
            decoded = SpriteDecoder.Decode(bytes);
        }
        catch (SpriteDecodeException error)
        {
            throw new SpriteRenderException("sprite-decode-failed", error.Message, error);
        }

        DecodeCount++;
        _frameCache?.Put(cacheKey!, decoded);

        return DecodeToBitmap(decoded, elapsedMs);
    }

    private static (SKBitmap Bitmap, bool Owned, int FrameIndex) DecodeToBitmap(
        DecodedSprite decoded,
        long elapsedMs)
    {
        var frameIndex = FrameScheduler.FrameIndexAt(decoded.Frames, decoded.RepetitionCount, elapsedMs);
        var frame = decoded.Frames[frameIndex];
        var info = new SKImageInfo(frame.Width, frame.Height, SKColorType.Bgra8888, SKAlphaType.Premul);
        var bitmap = new SKBitmap(info);

        Marshal.Copy(frame.BgraPremultiplied, 0, bitmap.GetPixels(), frame.BgraPremultiplied.Length);

        return (bitmap, Owned: true, frameIndex);
    }
}
