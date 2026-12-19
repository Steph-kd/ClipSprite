namespace ClipSprite.Sprites.Render;

/// <summary>
/// The alpha profile of every halo style, in the demo's own units.
/// </summary>
/// <remarks>
/// <para>
/// This is the single source of truth for "how strong is the halo at this
/// distance", expressed in physical pixels rather than a normalised 0..1 band:
/// the reference demo works in pixels and the screenshot checks measure pixels,
/// so a normalised curve would only add a conversion both sides could get wrong.
/// The renderer paints the same numbers; nothing else may invent a curve.
/// </para>
/// <para>
/// Task M2-4J gives the two soft terms separate jobs. The near term is the
/// bright core and its width is a function of the <em>thickness</em> setting;
/// the far term is the tail and its length is a function of the <em>spread</em>
/// setting. Before M2-4J both were functions of spread alone, which is why the
/// Owner could drag the thickness slider and see no difference.
/// </para>
/// <para>
/// Two directions exist because the two scopes look inward from different
/// places. A selection halo grows outward from the text; a whole-window halo
/// grows inward from the window frame. <see cref="Outward"/> and
/// <see cref="Inward"/> are therefore separate functions, not one function with
/// a sign flag.
/// </para>
/// </remarks>
public static class HaloProfile
{
    /// <summary>Lowest intensity the settings accept, in percent (task M2-4H H-5: 0 %).</summary>
    public const int MinIntensityPercent = 0;

    /// <summary>Highest intensity the settings accept, in percent.</summary>
    public const int MaxIntensityPercent = 100;

    /// <summary>Corner radius of the whole-window outline, in physical pixels.</summary>
    public const int WindowCornerRadiusPx = 12;

    /// <summary>Corner radius of the selection outline, in physical pixels.</summary>
    public const int SelectionCornerRadiusPx = 6;

    /// <summary>Fraction of the soft falloff carried by the near (core) term.</summary>
    public const double SoftCoreWeight = 0.55;

    /// <summary>Fraction of the soft falloff carried by the far (tail) term.</summary>
    public const double SoftTailWeight = 0.45;

    /// <summary>Smallest core width, so a thin band still has a lit core.</summary>
    public const double MinCoreWidthPx = 1.6;

    /// <summary>Core width as a fraction of the thickness setting (task M2-4J F-5).</summary>
    public const double CoreWidthPerThickness = 0.52;

    /// <summary>Tail length as a fraction of the spread setting (task M2-4J F-5).</summary>
    public const double TailWidthPerSpread = 1.05;

    /// <summary>The tail is always at least this many times the core width.</summary>
    public const double TailToCoreRatio = 2.0;

    /// <summary>Smallest edge-ramp length, so a soft halo fades in over a few pixels.</summary>
    public const double MinRampPx = 3.0;

    /// <summary>Ramp length as a fraction of the thickness setting (task M2-4J F-6).</summary>
    public const double RampPerThickness = 0.42;

    /// <summary>Peak factor, <c>intensity / 100</c>, clamped to the allowed band.</summary>
    public static double Peak(int intensityPercent) =>
        Math.Clamp(intensityPercent, MinIntensityPercent, MaxIntensityPercent) / 100.0;

    /// <summary>
    /// The bright core's falloff width: <c>max(1.6, thickness * 0.52)</c>
    /// (task M2-4J F-5). The thickness slider moves this width, so a thicker
    /// band carries its light further out from the edge.
    /// </summary>
    public static double CoreWidth(int thicknessPx) =>
        Math.Max(MinCoreWidthPx, Math.Max(0, thicknessPx) * CoreWidthPerThickness);

    /// <summary>
    /// The tail's falloff width: <c>max(core * 2, spread * 1.05)</c>
    /// (task M2-4J F-5). The spread slider moves this length, so a wider spread
    /// leaves a longer, dimmer trail behind the core.
    /// </summary>
    public static double TailWidth(int spreadPx, int thicknessPx) =>
        Math.Max(CoreWidth(thicknessPx) * TailToCoreRatio, Math.Max(0, spreadPx) * TailWidthPerSpread);

    /// <summary>
    /// The soft style's two-term falloff at <paramref name="distance"/>, before
    /// the edge ramp: <c>0.55 e^(-d/core) + 0.45 e^(-d/tail)</c>.
    /// </summary>
    /// <remarks>
    /// Exposed on its own so a test can measure the core's reaction to the
    /// thickness setting without the edge ramp, which is a separate effect
    /// (F-6) and damps every distance shorter than the ramp length.
    /// </remarks>
    public static double SoftCore(double distance, int spreadPx, int thicknessPx)
    {
        var d = double.IsNaN(distance) ? 0.0 : Math.Max(0.0, distance);
        return (SoftCoreWeight * Math.Exp(-d / CoreWidth(thicknessPx)))
               + (SoftTailWeight * Math.Exp(-d / TailWidth(spreadPx, thicknessPx)));
    }

    /// <summary>
    /// The edge softening (task M2-4J F-6): 0 on the outline itself, reaching 1
    /// after <c>max(3, thickness * 0.42)</c> pixels. Without it the soft style
    /// lays a hard ring of near-peak light along the edge.
    /// </summary>
    public static double EdgeRamp(double distance, int thicknessPx)
    {
        var d = double.IsNaN(distance) ? 0.0 : Math.Max(0.0, distance);
        var ramp = Math.Min(1.0, d / Math.Max(MinRampPx, Math.Max(0, thicknessPx) * RampPerThickness));
        return ramp * ramp * (3.0 - (2.0 * ramp));
    }

    /// <summary>
    /// The one depth formula a window halo uses (task M2-4J F-3):
    /// <c>ceil(max(thickness, spread * 2.2 + thickness))</c>, clamped to half the
    /// smaller window side so the band can never meet itself across the window.
    /// The renderer's band table reads its reach from here too, so the painted
    /// band and the measured band are always the same width.
    /// </summary>
    /// <param name="thicknessPx">Halo thickness setting, in pixels.</param>
    /// <param name="spreadPx">Halo spread setting, in pixels.</param>
    /// <param name="windowWidth">Window width, or 0 when the caller has no window to clamp against.</param>
    /// <param name="windowHeight">Window height, or 0 when the caller has no window to clamp against.</param>
    public static int BandDepth(int thicknessPx, int spreadPx, double windowWidth = 0, double windowHeight = 0)
    {
        var thickness = Math.Max(0, thicknessPx);
        var depth = (int)Math.Ceiling(Math.Max(thickness, (Math.Max(0, spreadPx) * 2.2) + thickness));

        if (windowWidth > 0 && windowHeight > 0)
        {
            depth = Math.Min(depth, (int)Math.Floor(Math.Min(windowWidth, windowHeight) / 2.0));
        }

        return Math.Max(1, depth);
    }

    /// <summary>
    /// How far the halo reaches past the target:
    /// <c>max(18, spread * 2.4 + thickness)</c>, so the window always has room
    /// for the glow and never shrinks below an 18 px margin.
    /// </summary>
    public static int Pad(int spreadPx, int thicknessPx) =>
        (int)Math.Ceiling(Math.Max(18.0, (Math.Max(0, spreadPx) * 2.4) + Math.Max(0, thicknessPx)));

    /// <summary>The corner radius for a scope: 12 for a whole window, 6 for a selection.</summary>
    public static int CornerRadiusPx(bool wholeWindow) =>
        wholeWindow ? WindowCornerRadiusPx : SelectionCornerRadiusPx;

    /// <summary>
    /// The alpha a style paints for a profile weight, i.e. the compositing rule
    /// the prototype uses: soft and inner are laid down twice
    /// (<c>1 - (1 - w)^2</c>), solid once. Painting twice is where the glow's
    /// density comes from; a single layer of the same curve reads as a thin
    /// wash even at full intensity.
    /// </summary>
    /// <param name="kind">Style being composited.</param>
    /// <param name="weight">The profile's 0..1 weight at this pixel.</param>
    public static double Composite(HaloStyleKind kind, double weight)
    {
        var w = Math.Clamp(weight, 0.0, 1.0);

        return kind == HaloStyleKind.Solid ? w : 1.0 - ((1.0 - w) * (1.0 - w));
    }

    /// <summary>
    /// One style's factor at a non-negative distance from the outline, before
    /// the intensity peak is applied. <see cref="Peak"/> multiplies this.
    /// </summary>
    public static double Sample(
        HaloStyleKind kind,
        double distance,
        int spreadPx,
        int thicknessPx,
        int intensityPercent)
    {
        var peak = Peak(intensityPercent);
        var d = double.IsNaN(distance) ? 0.0 : Math.Max(0.0, distance);
        var thickness = Math.Max(1, thicknessPx);

        return kind switch
        {
            // Soft: thick core, long tail, softened at the edge (F-5 + F-6).
            HaloStyleKind.Soft =>
                peak * SoftCore(d, spreadPx, thicknessPx) * EdgeRamp(d, thicknessPx),

            // Inner: the body inside the band, dying with the 1.6 exponent.
            HaloStyleKind.Inner => peak * InnerBody(d, thickness),

            // Solid: a 2.5 px lit core and then a short, faint skirt.
            _ => peak * SolidBody(d, thickness),
        };
    }

    /// <summary>
    /// The intensity factor outside the target, at a signed distance from its
    /// rounded outline (<paramref name="signedDistance"/> &gt; 0 is outside).
    /// </summary>
    /// <param name="kind">Style whose shape is sampled.</param>
    /// <param name="signedDistance">Pixels outside the outline; 0 is the edge.</param>
    /// <param name="spreadPx">Soft falloff reach, in pixels.</param>
    /// <param name="thicknessPx">Band thickness, in pixels.</param>
    /// <param name="intensityPercent">Peak strength, clamped to 0-100.</param>
    public static double Outward(
        HaloStyleKind kind,
        double signedDistance,
        int spreadPx,
        int thicknessPx,
        int intensityPercent)
    {
        var distance = double.IsNaN(signedDistance) ? 0.0 : signedDistance;

        // Task M2-4K: the prototype paints nothing at or inside the outline
        // (`if (sd <= 0) continue`), so neither does this. A glow that also
        // tinted the selected text was the difference the Owner could see
        // between the sample and the prototype.
        if (distance <= 0.0)
        {
            return 0.0;
        }

        return Sample(kind, distance, spreadPx, thicknessPx, intensityPercent);
    }

    /// <summary>
    /// The intensity factor inside the target, at a distance from its outline
    /// (<paramref name="inwardDistance"/> &gt; 0 is inside).
    /// </summary>
    /// <param name="kind">Style whose shape is sampled.</param>
    /// <param name="inwardDistance">Pixels inside the outline; 0 is the edge.</param>
    /// <param name="spreadPx">Soft falloff reach, in pixels.</param>
    /// <param name="thicknessPx">Band thickness, in pixels.</param>
    /// <param name="intensityPercent">Peak strength, clamped to 0-100.</param>
    public static double Inward(
        HaloStyleKind kind,
        double inwardDistance,
        int spreadPx,
        int thicknessPx,
        int intensityPercent) =>
        Sample(
            kind,
            double.IsNaN(inwardDistance) ? 0.0 : Math.Max(0.0, inwardDistance),
            spreadPx,
            thicknessPx,
            intensityPercent);

    /// <summary>
    /// The extra outward skirt a solid whole-window halo keeps outside the
    /// frame: <c>peak * 0.30 * (1 - sd / 6)</c> for the first six pixels.
    /// </summary>
    public static double SolidOuterSkirt(double signedDistance, int intensityPercent)
    {
        if (double.IsNaN(signedDistance) || signedDistance < 0.0 || signedDistance >= 6.0)
        {
            return 0.0;
        }

        return Peak(intensityPercent) * 0.30 * (1.0 - (signedDistance / 6.0));
    }

    /// <summary>The inner style's body, unit-scaled (task M2-4J F-5).</summary>
    private static double InnerBody(double distance, int thicknessPx)
    {
        var body = distance <= thicknessPx
            ? Math.Pow(1.0 - (distance / thicknessPx), 1.6)
            : 0.0;

        // The first pixel and a half are guaranteed lit: without this floor the
        // window frame reads as a gap at the very edge.
        return distance <= 1.5 ? Math.Max(body, 0.5) : body;
    }

    /// <summary>The solid style's body, unit-scaled (task M2-4J F-5).</summary>
    private static double SolidBody(double distance, int thicknessPx)
    {
        if (distance <= 2.5)
        {
            return 0.95;
        }

        return distance <= thicknessPx
            ? 0.22 * Math.Pow(1.0 - ((distance - 2.5) / thicknessPx), 1.4)
            : 0.0;
    }
}