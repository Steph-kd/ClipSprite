using System.Globalization;
using System.IO;
using System.Text;
using ClipSprite.Spikes.M0.Visual.Cli;
using SkiaSharp;

namespace ClipSprite.Spikes.M0.Visual.Emoji;

/// <summary>Step 6 evidence: does the system emoji font come out in colour through Skia?</summary>
/// <remarks>
/// The colour verdict is <see cref="HueAnalysis"/>'s, never a look at the PNG.
/// A white monochrome fallback and a colour emoji are both "a glyph on a
/// transparent background"; only the pixel statistics separate them.
/// </remarks>
internal static class EmojiScenario
{
    private const string FontFamily = "Segoe UI Emoji";

    private static readonly (string Label, string Text)[] Samples =
    [
        ("grinning-face", "😄"),
        ("thumbs-up", "👍"),
        ("party-popper", "🎉"),
    ];

    /// <summary>The ZWJ family sequence, and the four emoji it is built from.</summary>
    private const string FamilySequence = "👨‍👩‍👧‍👦";

    private static readonly string[] FamilyParts = ["👨", "👩", "👧", "👦"];

    public static int Run(CommandLineOptions options)
    {
        var outDir = options.Get("out", Path.Combine("artifacts", "audits", "task-0.2B-1", "emoji"));
        Directory.CreateDirectory(outDir);
        var size = options.GetInt("size", 96);

        using var typeface = SKTypeface.FromFamilyName(FontFamily, SKFontStyle.Normal);
        if (typeface is null)
        {
            JsonOut.Write(Path.Combine(outDir, "emoji.json"), new
            {
                error = $"SKTypeface.FromFamilyName(\"{FontFamily}\") returned null.",
                color = "MONOCHROME",
            });
            return 1;
        }

        var attempts = new List<object>();
        var attemptLines = new List<string>();
        var chosen = EmojiRenderMode.FontDrawText;
        var chosenResults = Array.Empty<EmojiColourResult>();
        var chosenBitmaps = Array.Empty<SKBitmap>();

        foreach (var mode in new[] { EmojiRenderMode.FontDrawText, EmojiRenderMode.TextBlob, EmojiRenderMode.TextBlobSubpixel })
        {
            var bitmaps = Samples.Select(s => EmojiRenderer.Render(s.Text, typeface, size, mode)).ToArray();
            var results = bitmaps.Select(HueAnalysis.Analyze).ToArray();
            var allColour = results.All(r => r.IsColour);

            attempts.Add(new
            {
                mode = mode.ToString(),
                allColour,
                bins = results.Select(r => r.HueBins).ToArray(),
                saturatedPixels = results.Select(r => r.SaturatedPixels).ToArray(),
            });

            attemptLines.Add(string.Create(
                CultureInfo.InvariantCulture,
                $"    {mode,-17} allColour={allColour,-5} saturated={string.Join(",", results.Select(r => r.SaturatedPixels))} " +
                $"bins={string.Join(" | ", results.Select(r => string.Join(",", r.HueBins)))}"));

            if (allColour || mode == EmojiRenderMode.TextBlobSubpixel)
            {
                chosen = mode;
                chosenResults = results;
                chosenBitmaps = bitmaps;
                break;
            }

            foreach (var bitmap in bitmaps)
            {
                bitmap.Dispose();
            }
        }

        var sampleReports = new List<object>(Samples.Length);
        for (var i = 0; i < Samples.Length; i++)
        {
            var (label, text) = Samples[i];
            var bitmap = chosenBitmaps[i];
            var result = chosenResults[i];
            var pngPath = Path.Combine(outDir, $"{label}.png");
            EmojiRenderer.SavePng(bitmap, pngPath);
            var ink = InkBounds(bitmap);

            sampleReports.Add(new
            {
                label,
                text,
                codePoints = DescribeCodePoints(text),
                png = Path.GetFullPath(pngPath),
                bitmapWidth = bitmap.Width,
                bitmapHeight = bitmap.Height,
                inkWidth = ink?.Width ?? 0,
                inkHeight = ink?.Height ?? 0,
                nonTransparentPixels = result.NonTransparentPixels,
                saturatedPixels = result.SaturatedPixels,
                saturationThreshold = HueAnalysis.SaturationThreshold,
                hueBins = result.HueBins,
                hueBinShares = result.HueBins.Select(b => result.SaturatedPixels == 0
                    ? 0
                    : Math.Round((double)b / result.SaturatedPixels, 4)).ToArray(),
                binsWithPixels = result.HueBins.Count(b => b > 0),
                significantBins = result.SignificantBins,
                dominantHueDegrees = result.DominantHueDegrees,
                meanSaturation = Math.Round(result.MeanSaturation, 4),
                verdict = result.IsColour ? "COLOR" : "MONOCHROME",
            });
        }

        var zwj = MeasureZwj(typeface, size, chosen, outDir);

        var allColourFinal = chosenResults.All(r => r.IsColour);

        JsonOut.Write(Path.Combine(outDir, "emoji.json"), new
        {
            generatedAt = DateTimeOffset.Now.ToString("O", CultureInfo.InvariantCulture),
            outDir = Path.GetFullPath(outDir),
            requestedFamily = FontFamily,
            resolvedFamily = typeface.FamilyName,
            typefaceFallback = !string.Equals(typeface.FamilyName, FontFamily, StringComparison.OrdinalIgnoreCase),
            size,
            colourCriterion =
                "unpremultiplied HSV saturation > 0.2; six 60-degree hue bins; COLOR requires >= 2 non-empty bins",
            attempts,
            chosenMode = chosen.ToString(),
            fallbackNeeded = chosen != EmojiRenderMode.FontDrawText,
            color = allColourFinal ? "COLOR" : "MONOCHROME",
            samples = sampleReports,
            zwj,
        });

        Console.WriteLine($"  colour verdict : {(allColourFinal ? "COLOR" : "MONOCHROME")} (mode {chosen})");
        foreach (var line in attemptLines)
        {
            Console.WriteLine(line);
        }

        Console.WriteLine(
            $"  zwj family     : width {zwj.SequenceInkWidth}px vs sum {zwj.PartsInkWidthSum}px, ratio {zwj.Ratio:0.000}, oneGlyph={zwj.RendersAsOneGlyph}");

        return 0;
    }

    private sealed record ZwjMeasurement(
        string Text,
        string CodePoints,
        int[] PartWidths,
        int SequenceInkWidth,
        int PartsInkWidthSum,
        double Ratio,
        double Threshold,
        bool RendersAsOneGlyph,
        int PlainSequenceInkWidth,
        double RatioToPlainSequence,
        string Note);

    private static ZwjMeasurement MeasureZwj(SKTypeface typeface, int size, EmojiRenderMode mode, string outDir)
    {
        using var sequence = EmojiRenderer.Render(FamilySequence, typeface, size, mode);
        EmojiRenderer.SavePng(sequence, Path.Combine(outDir, "zwj-family.png"));
        var sequenceInk = InkBounds(sequence);

        var partWidths = new List<int>(FamilyParts.Length);
        foreach (var part in FamilyParts)
        {
            using var bitmap = EmojiRenderer.Render(part, typeface, size, mode);
            partWidths.Add(InkBounds(bitmap)?.Width ?? 0);
        }

        var sequenceWidth = sequenceInk?.Width ?? 0;
        var sum = partWidths.Sum();
        var ratio = sum == 0 ? 0 : (double)sequenceWidth / sum;

        // The same four emoji with the zero-width joiners removed. If the ZWJ
        // form is no narrower than this, the joiners are being drawn as glyphs
        // rather than shaping the run into one pictogram.
        var plainSequence = string.Concat(FamilyParts);
        using var plain = EmojiRenderer.Render(plainSequence, typeface, size, mode);
        EmojiRenderer.SavePng(plain, Path.Combine(outDir, "zwj-family-nozwj.png"));
        var plainWidth = InkBounds(plain)?.Width ?? 0;
        var plainRatio = plainWidth == 0 ? 0 : (double)sequenceWidth / plainWidth;

        return new ZwjMeasurement(
            FamilySequence,
            DescribeCodePoints(FamilySequence),
            [.. partWidths],
            sequenceWidth,
            sum,
            Math.Round(ratio, 4),
            0.6,
            ratio < 0.6,
            plainWidth,
            Math.Round(plainRatio, 4),
            "A ligature-rendered ZWJ sequence is one pictogram wide; four separate " +
            "glyphs would make the sequence ink box roughly as wide as the sum.");
    }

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

    private sealed record InkBox(int Left, int Top, int Width, int Height);
}
