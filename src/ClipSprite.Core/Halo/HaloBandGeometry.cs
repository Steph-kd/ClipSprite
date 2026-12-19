namespace ClipSprite.Core.Halo;

/// <summary>
/// Builds the four bands a window-scoped halo is drawn in.
/// </summary>
/// <remarks>
/// <para>
/// Every band spans the window's full height or width (task M2-4H H-5): the
/// left and right bands are as tall as the window, not just the gap between the
/// top and bottom bands. Shortening them made the vertical edges visibly shrink
/// as the thickness grew, which is exactly what the thickness control must not
/// do.
/// </para>
/// <para>
/// The bands therefore overlap in the four corners. That is intentional:
/// <see cref="HaloRaster.RenderBands"/> composites overlapping bands with
/// <c>max</c>, so a corner takes the stronger of the two bands instead of their
/// sum, and a semi-transparent halo still never doubles its alpha there.
/// </para>
/// <para>Every coordinate is integer physical pixels.</para>
/// </remarks>
public static class HaloBandGeometry
{
    /// <summary>Smallest depth the settings accept.</summary>
    public const int MinDepthPx = 1;

    /// <summary>
    /// Largest depth relative to the window's shorter side. Half, which is the
    /// prototype's own cap (task M2-4K): at a quarter the band stopped well
    /// short of the depth the settings asked for on a small window.
    /// </summary>
    public const int MaxDepthDivisor = 2;

    /// <summary>
    /// Turns <see cref="HaloEdgeMask.None"/> and unknown bits into
    /// <see cref="HaloEdgeMask.All"/>.
    /// </summary>
    public static HaloEdgeMask Normalize(HaloEdgeMask edges)
    {
        var known = edges & HaloEdgeMask.All;
        return known == HaloEdgeMask.None ? HaloEdgeMask.All : known;
    }

    /// <summary>
    /// Builds the bands, in top, bottom, left, right order.
    /// </summary>
    /// <param name="window">Window rectangle in physical screen pixels.</param>
    /// <param name="edges">Selected edges; <see cref="HaloEdgeMask.None"/> means all.</param>
    /// <param name="depthPx">Band depth, clamped to [1, min(width, height) / 2].</param>
    /// <returns>
    /// Zero to four non-overlapping rectangles. A window too small to hold a
    /// one-pixel band (either side below two) yields none.
    /// </returns>
    public static IReadOnlyList<PixelRect> Build(PixelRect window, HaloEdgeMask edges, int depthPx)
    {
        edges = Normalize(edges);

        if (window.IsEmpty)
        {
            return [];
        }

        var smaller = Math.Min(window.Width, window.Height);
        var maxDepth = smaller / MaxDepthDivisor;
        if (maxDepth < MinDepthPx)
        {
            return [];
        }

        var depth = Math.Clamp(depthPx, MinDepthPx, maxDepth);
        var bands = new List<PixelRect>(4);

        if (edges.HasFlag(HaloEdgeMask.Top))
        {
            bands.Add(new PixelRect(window.Left, window.Top, window.Width, depth));
        }

        if (edges.HasFlag(HaloEdgeMask.Bottom))
        {
            bands.Add(new PixelRect(window.Left, window.Bottom - depth, window.Width, depth));
        }

        // H-5: full height, corners included. RenderBands composites the
        // overlap with max, so the corner is never the sum of two alphas and
        // the vertical edges never get shorter as the thickness grows.
        if (window.Height > 0)
        {
            if (edges.HasFlag(HaloEdgeMask.Left))
            {
                bands.Add(new PixelRect(window.Left, window.Top, depth, window.Height));
            }

            if (edges.HasFlag(HaloEdgeMask.Right))
            {
                bands.Add(new PixelRect(window.Right - depth, window.Top, depth, window.Height));
            }
        }

        return bands;
    }
}
