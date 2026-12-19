namespace ClipSprite.Sprites.Motion;

/// <summary>
/// One sampled instant of a feedback animation.
/// </summary>
/// <param name="Opacity">Layer opacity in <c>[0,1]</c>.</param>
/// <param name="Scale">Uniform scale about the sprite centre; always positive.</param>
/// <param name="OffsetYPx">Vertical offset in physical pixels; positive is downward.</param>
/// <remarks>
/// Deliberately positional-only: the three numbers are the whole contract the
/// renderer and the Win32 overlay consume, so a preset can be exercised in a
/// unit test without a window, a device or a clock.
/// </remarks>
public readonly record struct MotionFrame(double Opacity, double Scale, double OffsetYPx);
