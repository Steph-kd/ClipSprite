namespace ClipSprite.Platform.Windows.Overlay;

/// <summary>
/// A rectangle in physical (device) pixels.
/// </summary>
/// <remarks>
/// Deliberately not <see cref="System.Windows.Rect"/>: WPF geometry is in
/// device-independent pixels, which are only equal to physical pixels at 100%
/// scaling. Overlay windows are positioned against the virtual screen, whose
/// origin is negative as soon as a monitor sits left of or above the primary
/// one, so the whole placement path works in <see cref="int"/> physical pixels
/// and never in unsigned or clamped space.
/// </remarks>
public readonly record struct PhysicalRect(int Left, int Top, int Width, int Height)
{
    /// <summary>Exclusive right edge (<see cref="Left"/> + <see cref="Width"/>).</summary>
    public int Right => Left + Width;

    /// <summary>Exclusive bottom edge (<see cref="Top"/> + <see cref="Height"/>).</summary>
    public int Bottom => Top + Height;

    /// <summary>True when the rectangle covers no pixel at all.</summary>
    public bool IsEmpty => Width <= 0 || Height <= 0;

    /// <summary>Pixel count as a <see cref="long"/>, so 4K rectangles cannot overflow.</summary>
    public long Area => (long)Width * Height;

    public override string ToString() =>
        string.Create(
            System.Globalization.CultureInfo.InvariantCulture,
            $"({Left},{Top} {Width}x{Height})");
}
