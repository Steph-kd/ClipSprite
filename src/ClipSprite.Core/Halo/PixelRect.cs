namespace ClipSprite.Core.Halo;

/// <summary>
/// A rectangle in physical screen pixels. Negative origins are valid because a
/// monitor can sit left of or above the primary one.
/// </summary>
public readonly record struct PixelRect(int Left, int Top, int Width, int Height)
{
    /// <summary>Exclusive right edge.</summary>
    public int Right => Left + Width;

    /// <summary>Exclusive bottom edge.</summary>
    public int Bottom => Top + Height;

    /// <summary>True when the rectangle covers no pixel.</summary>
    public bool IsEmpty => Width <= 0 || Height <= 0;

    /// <summary>Pixel count as a <see cref="long"/>.</summary>
    public long Area => (long)Width * Height;

    /// <summary>Returns the shared area with <paramref name="other"/>.</summary>
    public PixelRect Intersect(PixelRect other)
    {
        var left = Math.Max(Left, other.Left);
        var top = Math.Max(Top, other.Top);
        var right = Math.Min(Right, other.Right);
        var bottom = Math.Min(Bottom, other.Bottom);

        return right <= left || bottom <= top
            ? new PixelRect(left, top, 0, 0)
            : new PixelRect(left, top, right - left, bottom - top);
    }

    /// <summary>Returns the smallest rectangle containing both inputs.</summary>
    public PixelRect Union(PixelRect other)
    {
        if (IsEmpty)
        {
            return other;
        }

        if (other.IsEmpty)
        {
            return this;
        }

        var left = Math.Min(Left, other.Left);
        var top = Math.Min(Top, other.Top);
        var right = Math.Max(Right, other.Right);
        var bottom = Math.Max(Bottom, other.Bottom);

        return new PixelRect(left, top, right - left, bottom - top);
    }
}
