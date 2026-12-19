using System.Globalization;
using System.IO;
using System.Text;
using ClipSprite.Spikes.M0.Visual.Cli;
using SkiaSharp;

namespace ClipSprite.Spikes.M0.Visual.Emoji;

/// <summary>
/// Step 4 evidence: does DirectWrite actually shape the sequences Skia could not?
/// </summary>
/// <remarks>
/// <para>
/// Task 0.2B-1 rendered <c>👨‍👩‍👧‍👦</c> 480 px wide - exactly the width of the
/// four separate pictograms - because SkiaSharp's text path maps code points to
/// glyphs one at a time and U+200D has no glyph of its own. Shaping is a
/// different job, and DirectWrite is the component that does it: it applies the
/// font's GSUB lookups and answers with one glyph run.
/// </para>
/// <para>
/// This scenario asks DirectWrite for that run and judges the answer on pixels,
/// not on the absence of an exception. The three criteria are all about width,
/// because width is the one thing an unshaped run cannot fake: a ligature is
/// one pictogram wide, four glyphs are four pictograms wide.
/// </para>
/// <para>
/// Two outcomes are allowed by the task book, and both are honest results:
/// <c>A</c> DirectWrite shapes the run and the sprite set may contain these
/// sequences; <c>B</c> it does not, in which case <c>zwj-supported</c> is
/// <c>false</c>, the built-in sprite set excludes every ZWJ sequence, and the
/// report says so in those words rather than pretending the glyph is fine.
/// </para>
/// </remarks>
internal static class ZwjScenario
{
    private const string FontFamily = "Segoe UI Emoji";

    /// <summary>The family sequence, and the four emoji it is built from.</summary>
    private const string FamilySequence = "👨‍👩‍👧‍👦";

    private static readonly string[] FamilyParts = ["👨", "👩", "👧", "👦"];

    /// <summary>❤️ is U+2764 + VS16; 👍🏽 is U+1F44D + a skin-tone modifier.</summary>
    private static readonly (string Label, string Text, string Plain, string Note)[] Sequences =
    [
        (
            "heart-vs16",
            "❤️",
            "❤",
            "U+2764 U+FE0F: the variation selector asks for the emoji presentation; "
            + "the plain form without it is monochrome text."),
        (
            "thumbs-medium",
            "\U0001F44D\U0001F3FD",
            "\U0001F44D",
            "U+1F44D U+1F3FD: a skin-tone modifier; shaped, it is one glyph with the "
            + "tone baked in, not a hand followed by a colour swatch."),
    ];

    public static int Run(CommandLineOptions options)
    {
        var outDir = options.Get("out", Path.Combine("artifacts", "audits", "task-0.2B-2", "zwj"));
        Directory.CreateDirectory(outDir);
        var size = (float)options.GetInt("size", 96);

        var family = RenderInk(FamilySequence, size, outDir, "zwj-family.png");
        var familyPlain = RenderInk(string.Concat(FamilyParts), size, outDir, "zwj-family-nozwj.png");

        var partWidths = new List<int>(FamilyParts.Length);
        var partReports = new List<object>(FamilyParts.Length);
        foreach (var part in FamilyParts)
        {
            var ink = RenderInk(part, size, outDir, $"part-{DescribeCodePoints(part).Replace(" ", "-", StringComparison.Ordinal)}.png");
            partWidths.Add(ink?.InkWidth ?? 0);
            partReports.Add(new
            {
                text = part,
                codePoints = DescribeCodePoints(part),
                inkWidth = ink?.InkWidth ?? 0,
                inkHeight = ink?.InkHeight ?? 0,
                glyphCount = ink?.Shape?.GlyphCount ?? 0,
                nonTransparentPixels = ink?.Colour.NonTransparentPixels ?? 0,
                hueBins = ink?.Colour.HueBins ?? [],
                significantBins = ink?.Colour.SignificantBins ?? 0,
                isColour = ink?.Colour.IsColour ?? false,
            });
        }

        var sequenceReports = new List<object>(Sequences.Length);
        var sequencesColour = new List<bool>(Sequences.Length);
        foreach (var (label, text, plain, note) in Sequences)
        {
            var shaped = RenderInk(text, size, outDir, $"zwj-{label}.png");
            var unshaped = RenderInk(plain, size, outDir, $"plain-{label}.png");
            sequencesColour.Add(shaped?.Colour.IsColour ?? false);

            sequenceReports.Add(new
            {
                label,
                text,
                plain,
                note,
                codePoints = DescribeCodePoints(text),
                plainCodePoints = DescribeCodePoints(plain),
                png = Path.GetFullPath(Path.Combine(outDir, $"zwj-{label}.png")),
                plainPng = Path.GetFullPath(Path.Combine(outDir, $"plain-{label}.png")),
                shaped = Describe(shaped),
                unshaped = Describe(unshaped),
                inkWidthDeltaPx = (shaped?.InkWidth ?? 0) - (unshaped?.InkWidth ?? 0),
                shapedIsColour = shaped?.Colour.IsColour ?? false,
                shapedHueBins = shaped?.Colour.HueBins ?? [],
                shapedSignificantBins = shaped?.Colour.SignificantBins ?? 0,
            });
        }

        // ---- the three criteria from the task book ----------------------------
        var familyInkWidth = family?.InkWidth ?? 0;
        var sumOfParts = partWidths.Sum();
        var plainSequenceWidth = familyPlain?.InkWidth ?? 0;

        var ratioToParts = sumOfParts == 0 ? 1d : (double)familyInkWidth / sumOfParts;
        var ratioToPlain = plainSequenceWidth == 0 ? 1d : (double)familyInkWidth / plainSequenceWidth;

        const double PartsThreshold = 0.60;
        const double PlainThreshold = 0.90;
        const int RequiredHueBins = 2;

        var narrowerThanParts = ratioToParts < PartsThreshold;
        var narrowerThanPlain = ratioToPlain < PlainThreshold;
        var familyHasColour = family?.Colour.IsColour ?? false;
        var familyBins = family?.Colour.HueBins ?? new int[HueAnalysis.BinCount];
        var familySignificantBins = family?.Colour.SignificantBins ?? 0;
        var familyHueOk = familyHasColour && familySignificantBins >= RequiredHueBins;

        var familyShaped = narrowerThanParts && narrowerThanPlain && familyHueOk;
        var allSequencesColour = sequencesColour.Count > 0 && sequencesColour.All(c => c);

        var zwjSupported = familyShaped && allSequencesColour;
        var verdict = zwjSupported ? "A" : "B";

        var metrics = new
        {
            generatedAt = DateTimeOffset.Now.ToString("O", CultureInfo.InvariantCulture),
            task = "0.2B-2",
            outDir = Path.GetFullPath(outDir),
            requestedFamily = FontFamily,
            emSizePx = size,
            renderer = "DirectWrite shaping (IDWriteTextLayout.Draw -> IDWriteTextRenderer.DrawGlyphRun) "
                + "then SkiaSharp rasterisation of the shaped glyph indices",
            criteria = new
            {
                familyInkWidthBelowFractionOfPartsSum = PartsThreshold,
                familyInkWidthBelowFractionOfPlainSequence = PlainThreshold,
                requiredHueBins = RequiredHueBins,
                saturationThreshold = HueAnalysis.SaturationThreshold,
                hueBinDegrees = 360 / HueAnalysis.BinCount,
            },
            family = new
            {
                text = FamilySequence,
                codePoints = DescribeCodePoints(FamilySequence),
                png = Path.GetFullPath(Path.Combine(outDir, "zwj-family.png")),
                plainPng = Path.GetFullPath(Path.Combine(outDir, "zwj-family-nozwj.png")),
                shaped = Describe(family),
                plainSequenceInkWidthPx = plainSequenceWidth,
                partInkWidthsPx = partWidths,
                sumOfPartsInkWidthPx = sumOfParts,
                familyInkWidthPx = familyInkWidth,
                ratioToPartsSum = Math.Round(ratioToParts, 4),
                ratioToPlainSequence = Math.Round(ratioToPlain, 4),
                parts = partReports,
                narrowerThanParts = narrowerThanParts,
                narrowerThanPlain = narrowerThanPlain,
                hueBins = familyBins,
                significantHueBins = familySignificantBins,
                isColour = familyHasColour,
                colourCriterionMet = familyHueOk,
                shapedAsOnePictogram = familyShaped,
            },
            sequences = sequenceReports,
            allSequencesColour,
            zwjSupported,
            verdict = verdict == "A" ? "A: DirectWrite shapes ZWJ sequences" : "B: ZWJ 未支持",
            conclusion = zwjSupported
                ? "DirectWrite returns a shaped run for every tested sequence, and the family "
                    + "sequence is one pictogram wide. The built-in sprite set may contain ZWJ sequences."
                : "At least one criterion failed, so the built-in sprite set excludes every ZWJ "
                    + "sequence and the product reports \"ZWJ 未支持\" instead of drawing a stretched glyph.",
        };

        JsonOut.Write(Path.Combine(outDir, "metrics.json"), metrics);

        Console.WriteLine($"  family ink     : {familyInkWidth}px vs sum {sumOfParts}px (ratio {ratioToParts:0.000}, "
            + $"threshold {PartsThreshold:0.00}) -> {narrowerThanParts}");
        Console.WriteLine($"  family vs plain: {familyInkWidth}px vs {plainSequenceWidth}px (ratio {ratioToPlain:0.000}, "
            + $"threshold {PlainThreshold:0.00}) -> {narrowerThanPlain}");
        Console.WriteLine($"  family colour  : {familyHasColour}, significant bins {familySignificantBins} "
            + $"[{string.Join(",", familyBins)}] -> {familyHueOk}");
        Console.WriteLine($"  verdict        : {verdict} ({metrics.verdict})");

        return 0;
    }

    private sealed record InkMeasurement(
        string Text,
        int InkWidth,
        int InkHeight,
        ShapedRun? Shape,
        EmojiColourResult Colour,
        string? FailureReason);

    private static InkMeasurement? RenderInk(string text, float size, string outDir, string fileName)
    {
        var image = DirectWriteEmojiRenderer.Render(text, size, FontFamily, out var failureReason);
        if (image is null)
        {
            Console.WriteLine($"  render failed  : '{text}' -> {failureReason}");
            return null;
        }

        using (image)
        {
            EmojiRenderer.SavePng(image.Bitmap, Path.Combine(outDir, fileName));
            var ink = InkBounds(image.Bitmap);
            return new InkMeasurement(
                text,
                ink?.Width ?? 0,
                ink?.Height ?? 0,
                image.Shape,
                image.Colour,
                failureReason);
        }
    }

    private static object? Describe(InkMeasurement? ink) => ink is null
        ? null
        : new
        {
            glyphCount = ink.Shape?.GlyphCount ?? 0,
            runCount = ink.Shape?.RunCount ?? 0,
            layoutWidthDip = Math.Round(ink.Shape?.LayoutWidthDip ?? 0, 3),
            layoutHeightDip = Math.Round(ink.Shape?.LayoutHeightDip ?? 0, 3),
            glyphIndices = ink.Shape?.GlyphIndices ?? [],
            advancesDip = (ink.Shape?.AdvancesDip ?? []).Select(a => Math.Round(a, 3)).ToArray(),
            advanceSumDip = Math.Round((ink.Shape?.AdvancesDip ?? []).Sum(), 3),
            inkWidth = ink.InkWidth,
            inkHeight = ink.InkHeight,
            nonTransparentPixels = ink.Colour.NonTransparentPixels,
            saturatedPixels = ink.Colour.SaturatedPixels,
            hueBins = ink.Colour.HueBins,
            significantBins = ink.Colour.SignificantBins,
            meanSaturation = Math.Round(ink.Colour.MeanSaturation, 4),
            isColour = ink.Colour.IsColour,
            failureReason = ink.FailureReason,
        };

    private static string DescribeCodePoints(string text)
    {
        var builder = new StringBuilder();
        foreach (var rune in text.EnumerateRunes())
        {
            if (builder.Length > 0)
            {
                builder.Append(' ');
            }

            builder.Append(CultureInfo.InvariantCulture, $"U+{rune.Value:X4}");
        }

        return builder.ToString();
    }

    private sealed record InkBox(int Left, int Top, int Width, int Height);

    /// <summary>Ink box of the non-transparent pixels, or null when nothing was drawn.</summary>
    private static InkBox? InkBounds(SKBitmap bitmap)
    {
        var left = int.MaxValue;
        var top = int.MaxValue;
        var right = int.MinValue;
        var bottom = int.MinValue;

        for (var y = 0; y < bitmap.Height; y++)
        {
            for (var x = 0; x < bitmap.Width; x++)
            {
                if (bitmap.GetPixel(x, y).Alpha == 0)
                {
                    continue;
                }

                left = Math.Min(left, x);
                top = Math.Min(top, y);
                right = Math.Max(right, x);
                bottom = Math.Max(bottom, y);
            }
        }

        return right < left ? null : new InkBox(left, top, right - left + 1, bottom - top + 1);
    }
}
