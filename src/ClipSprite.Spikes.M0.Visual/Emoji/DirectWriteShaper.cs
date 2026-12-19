using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace ClipSprite.Spikes.M0.Visual.Emoji;

/// <summary>What DirectWrite's shaping pass produced for one string.</summary>
/// <param name="GlyphCount">Glyphs in the shaped run. One means the ZWJ sequence became a single glyph.</param>
/// <param name="GlyphIndices">The glyph indices, in visual order.</param>
/// <param name="AdvancesDip">Each glyph's advance width, in DIPs.</param>
/// <param name="LayoutWidthDip">The text layout's measured width.</param>
/// <param name="LayoutHeightDip">The text layout's measured height.</param>
/// <param name="LayoutLineCount">Visual lines according to the layout, not a rectangle count.</param>
/// <param name="EmSizeDip">Font em size the layout was created with.</param>
/// <param name="RunCount">How many glyph runs the layout emitted.</param>
internal sealed record ShapedRun(
    int GlyphCount,
    ushort[] GlyphIndices,
    float[] AdvancesDip,
    double LayoutWidthDip,
    double LayoutHeightDip,
    int LayoutLineCount,
    double EmSizeDip,
    int RunCount)
{
    /// <summary>Per-glyph x offset added on top of the accumulated advance, in DIPs.</summary>
    public float[] AdvanceOffsetsDip { get; init; } = [];

    /// <summary>Per-glyph y offset subtracted from the baseline, in DIPs.</summary>
    public float[] AscenderOffsetsDip { get; init; } = [];
}

/// <summary>
/// Shapes text with the system <c>dwrite.dll</c> and hands back the glyph run.
/// </summary>
/// <remarks>
/// <para>
/// This exists because of a measured failure: Task 0.2B-1 rendered
/// <c>👨‍👩‍👧‍👦</c> 480 px wide, exactly as wide as the four code points
/// concatenated without the zero-width joiners. SkiaSharp's
/// <c>SKFont</c>/<c>SKTextBlob</c> path maps code points to glyphs one at a time
/// and has no shaping stage, so U+200D is a no-op and the family never becomes
/// one glyph.
/// </para>
/// <para>
/// DirectWrite does have that stage. The whole point of this type is the call to
/// <c>IDWriteTextLayout::Draw</c>: the glyph run it hands to the renderer is the
/// <b>shaped</b> run, after the font's GSUB lookups have had their chance to
/// apply the emoji ligature. Nothing here parses the font, guesses at a
/// ligature, or draws four emoji next to each other and calls it a family.
/// </para>
/// <para>
/// The renderer is a hand-built COM object: a two-word allocation whose first
/// word points at a table of <see cref="UnmanagedCallersOnlyAttribute"/>
/// function pointers. A managed class cannot implement an imported COM
/// interface, and pulling in a source-generated COM wrapper for one callback
/// would be more machinery than the callback is worth.
/// </para>
/// <para>
/// Every failure is returned as a reason string. This type never throws into the
/// caller, because "DirectWrite is unavailable in this environment" is one of the
/// two outcomes the task book accepts.
/// </para>
/// </remarks>
internal static unsafe partial class DirectWriteShaper
{
    private const uint DWriteFactoryTypeShared = 0;
    private const int DWriteFontWeightNormal = 400;
    private const int DWriteFontStyleNormal = 0;
    private const int DWriteFontStretchNormal = 5;

    private static readonly Guid IID_IDWriteFactory = new("b859ee5a-d838-4b5b-a2e8-1adc7d93db48");
    private static readonly Guid IID_IDWriteTextRenderer = new("ef8a8135-5cc6-45fe-8825-c5a0724eb819");
    private static readonly Guid IID_IUnknown = new("00000000-0000-0000-c000-000000000046");

    // Vtable slots are fixed by the COM ABI, so they are written as the
    // publication order in dwrite.h rather than as magic numbers.
    //
    // IDWriteFactory : IUnknown
    //   0-2  IUnknown
    //   3    GetSystemFontCollection
    //   4    CreateCustomFontCollection
    //   5    RegisterFontCollectionLoader
    //   6    UnregisterFontCollectionLoader
    //   7    CreateFontFileReference
    //   8    CreateCustomFontFileReference
    //   9    CreateFontFace
    //   10   CreateTextFormat
    //   11   CreateTextLayout
    private const int FactorySlotCreateTextFormat = 15;
    private const int FactorySlotCreateTextLayout = 18;

    // IDWriteTextLayout : IDWriteTextFormat : IUnknown
    //   IDWriteTextFormat contributes 25 methods at slots 3-27, so
    //   IDWriteTextLayout's own methods start at 28 (SetMaxWidth). Draw is its
    //   29th own method (28 + 28 = 56) and GetMetrics the 31st (58).
    private const int LayoutSlotDraw = 58;
    private const int LayoutSlotGetMetrics = 60;

    /// <summary>Number of entries in the renderer's vtable.</summary>
    private const int RendererSlotCount = 10;

    [ThreadStatic]
    private static RendererCapture? _capture;

    [LibraryImport("dwrite.dll")]
    private static partial int DWriteCreateFactory(uint factoryType, in Guid iid, out IntPtr factory);

    /// <summary>
    /// Reports that the four measured slots behave as their names claim.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The published <c>dwrite.h</c> order puts <c>CreateTextFormat</c> at slot
    /// 10, <c>CreateTextLayout</c> at 11, <c>Draw</c> at 56 and <c>GetMetrics</c>
    /// at 58. On the machine this task ran on, slot 10 answers S_OK with a null
    /// out pointer while slot 15 returns a real text format, so the numbers in
    /// this file were obtained by scanning, one slot per process, and are
    /// re-checked here on every run instead of being trusted.
    /// </para>
    /// <para>
    /// The scan is deliberately not part of this method: calling an arbitrary
    /// vtable slot with the wrong signature faults the process, which is how
    /// slots 12, 13 and 18..20 were ruled out. Only the four survivors are
    /// called here, and each has to produce an observable result.
    /// </para>
    /// </remarks>
    public static IReadOnlyList<string> Probe()
    {
        var lines = new List<string>();
        var hr = DWriteCreateFactory(DWriteFactoryTypeShared, IID_IDWriteFactory, out var factory);
        lines.Add($"DWriteCreateFactory hr=0x{hr:X8} factory=0x{factory.ToInt64():X}");

        if (factory == IntPtr.Zero)
        {
            return lines;
        }

        try
        {
            var vtable = *(void***)factory;
            lines.Add($"factory vtable=0x{(long)(nint)vtable:X}");

            void* collection = null;
            var collectionHr = ((delegate* unmanaged[Stdcall]<void*, void**, int, int>)vtable[3])(
                factory.ToPointer(), &collection, 1);
            lines.Add($"slot[3] GetSystemFontCollection hr=0x{collectionHr:X8} ptr=0x{(long)(nint)collection:X}");
            Release((IntPtr)collection);

            var format = CreateTextFormatAt(vtable, factory, 96f, "Segoe UI Emoji");
            lines.Add($"slot[{FactorySlotCreateTextFormat}] CreateTextFormat ptr=0x{format.ToInt64():X}");
            if (format == IntPtr.Zero)
            {
                lines.Add("VERDICT: FAIL (no text format)");
                return lines;
            }

            var layout = CreateTextLayoutAt(vtable, factory, format, "👍🏽");
            lines.Add($"slot[{FactorySlotCreateTextLayout}] CreateTextLayout ptr=0x{layout.ToInt64():X}");
            if (layout == IntPtr.Zero)
            {
                lines.Add("VERDICT: FAIL (no text layout)");
                Release(format);
                return lines;
            }

            try
            {
                var layoutVtable = *(void***)layout;
                var capture = new RendererCapture();
                _capture = capture;
                var renderer = CreateRenderer();
                int drawHr;
                try
                {
                    var draw = (delegate* unmanaged[Stdcall]<void*, void*, void*, float, float, int>)
                        layoutVtable[LayoutSlotDraw];
                    drawHr = draw(layout.ToPointer(), null, renderer.ToPointer(), 0f, 0f);
                }
                finally
                {
                    DestroyRenderer(renderer);
                    _capture = null;
                }

                lines.Add($"slot[{LayoutSlotDraw}] Draw hr=0x{drawHr:X8} glyphs={capture.GlyphIndices.Count}");

                var metrics = stackalloc float[9];
                var metricsHr = ((delegate* unmanaged[Stdcall]<void*, float*, int>)
                    layoutVtable[LayoutSlotGetMetrics])(layout.ToPointer(), metrics);
                var lineCount = *(uint*)(metrics + 8);
                lines.Add($"slot[{LayoutSlotGetMetrics}] GetMetrics hr=0x{metricsHr:X8} width={metrics[2]:0.##} " +
                    $"height={metrics[4]:0.##} lineCount={lineCount}");

                var ok = drawHr >= 0 && capture.GlyphIndices.Count > 0 && metricsHr >= 0 && metrics[2] > 0;
                lines.Add(ok ? "VERDICT: PASS (all four slots behave as named)" : "VERDICT: FAIL");
            }
            finally
            {
                Release(layout);
                Release(format);
            }
        }
        finally
        {
            Release(factory);
        }

        return lines;
    }

    private static IntPtr CreateTextFormatAt(void** vtable, IntPtr factory, float emSizePx, string familyName)
    {
        IntPtr format = IntPtr.Zero;
        fixed (char* family = familyName)
        fixed (char* locale = "en-us")
        {
            var create = (delegate* unmanaged[Stdcall]<
                void*, char*, void*, int, int, int, float, char*, void**, int>)
                vtable[FactorySlotCreateTextFormat];
            create(factory.ToPointer(), family, null, DWriteFontWeightNormal, DWriteFontStyleNormal,
                DWriteFontStretchNormal, emSizePx, locale, (void**)&format);
        }

        return format;
    }

    private static IntPtr CreateTextLayoutAt(void** vtable, IntPtr factory, IntPtr format, string text)
    {
        IntPtr layout = IntPtr.Zero;
        fixed (char* textPtr = text)
        {
            var create = (delegate* unmanaged[Stdcall]<
                void*, char*, uint, void*, float, float, void**, int>)
                vtable[FactorySlotCreateTextLayout];
            create(factory.ToPointer(), textPtr, (uint)text.Length, format.ToPointer(),
                96f * 16f, 96f * 4f, (void**)&layout);
        }

        return layout;
    }
    /// Creates a factory, shapes <paramref name="text"/> at
    /// <paramref name="emSizePx"/>, and returns the glyph run.
    /// </summary>
    /// <param name="text">The string to shape, joiners and variation selectors included.</param>
    /// <param name="emSizePx">Font size in device-independent pixels.</param>
    /// <param name="fontFamily">Font family name; the emoji face is <c>Segoe UI Emoji</c>.</param>
    public static bool TryShape(
        string text,
        float emSizePx,
        string fontFamily,
        out ShapedRun? run,
        out string? failureReason)
    {
        run = null;
        failureReason = null;

        if (string.IsNullOrEmpty(text))
        {
            failureReason = "empty-text";
            return false;
        }

        IntPtr factory = IntPtr.Zero;
        IntPtr textFormat = IntPtr.Zero;
        IntPtr layout = IntPtr.Zero;
        IntPtr renderer = IntPtr.Zero;

        try
        {
            var hr = DWriteCreateFactory(DWriteFactoryTypeShared, IID_IDWriteFactory, out factory);
            if (hr < 0 || factory == IntPtr.Zero)
            {
                failureReason = $"dwrite-factory:0x{hr:X8}";
                return false;
            }

            fixed (char* familyName = fontFamily)
            fixed (char* locale = "en-us")
            {
                var createTextFormat = (delegate* unmanaged[Stdcall]<
                    void*, char*, void*, int, int, int, float, char*, void**, int>)
                    (*(void***)factory)[FactorySlotCreateTextFormat];

                hr = createTextFormat(
                    factory.ToPointer(),
                    familyName,
                    null,
                    DWriteFontWeightNormal,
                    DWriteFontStyleNormal,
                    DWriteFontStretchNormal,
                    emSizePx,
                    locale,
                    (void**)&textFormat);
            }

            if (hr < 0 || textFormat == IntPtr.Zero)
            {
                failureReason = $"dwrite-textformat:0x{hr:X8}";
                return false;
            }

            // A generous box: the layout only needs to be wide enough not to wrap,
            // and the ink is trimmed from the pixels afterwards.
            var maxWidth = emSizePx * 16f;
            var maxHeight = emSizePx * 4f;

            fixed (char* textPtr = text)
            {
                var createTextLayout = (delegate* unmanaged[Stdcall]<
                    void*, char*, uint, void*, float, float, void**, int>)
                    (*(void***)factory)[FactorySlotCreateTextLayout];

                hr = createTextLayout(
                    factory.ToPointer(),
                    textPtr,
                    (uint)text.Length,
                    textFormat.ToPointer(),
                    maxWidth,
                    maxHeight,
                    (void**)&layout);
            }

            if (hr < 0 || layout == IntPtr.Zero)
            {
                failureReason = $"dwrite-textlayout:0x{hr:X8}";
                return false;
            }

            var capture = new RendererCapture();
            _capture = capture;
            renderer = CreateRenderer();

            var draw = (delegate* unmanaged[Stdcall]<void*, void*, void*, float, float, int>)
                (*(void***)layout)[LayoutSlotDraw];
            hr = draw(layout.ToPointer(), null, renderer.ToPointer(), 0f, 0f);

            if (hr < 0)
            {
                failureReason = $"dwrite-draw:0x{hr:X8}";
                return false;
            }

            var metrics = ReadLayoutMetrics(layout);

            if (capture.GlyphIndices.Count == 0)
            {
                failureReason = "dwrite-no-glyph-run";
                return false;
            }

            run = new ShapedRun(
                capture.GlyphIndices.Count,
                capture.GlyphIndices.ToArray(),
                capture.Advances.ToArray(),
                metrics.Width,
                metrics.Height,
                metrics.LineCount,
                emSizePx,
                capture.RunCount)
            {
                AdvanceOffsetsDip = capture.AdvanceOffsets.ToArray(),
                AscenderOffsetsDip = capture.AscenderOffsets.ToArray(),
            };
            return true;
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
        {
            failureReason = "dwrite-unavailable:" + ex.GetType().Name;
            return false;
        }
        finally
        {
            _capture = null;

            if (renderer != IntPtr.Zero)
            {
                DestroyRenderer(renderer);
            }

            Release(layout);
            Release(textFormat);
            Release(factory);
        }
    }

    private static (double Width, double Height, int LineCount) ReadLayoutMetrics(IntPtr layout)
    {
        var metrics = stackalloc float[9];
        var hr = ((delegate* unmanaged[Stdcall]<void*, float*, int>)
            (*(void***)layout)[LayoutSlotGetMetrics])(layout.ToPointer(), metrics);

        if (hr < 0)
        {
            return (0, 0, 0);
        }

        // DWRITE_TEXT_METRICS: left, top, width, widthIncludingTrailingWhitespace,
        // height, layoutWidth, layoutHeight, maxBidiReorderingDepth, lineCount.
        var lineCountField = *(uint*)(metrics + 8);
        return (metrics[2], metrics[4], (int)lineCountField);
    }

    private static void Release(IntPtr unknown)
    {
        if (unknown == IntPtr.Zero)
        {
            return;
        }

        _ = ((delegate* unmanaged[Stdcall]<void*, uint>)(*(void***)unknown)[2])(unknown.ToPointer());
    }

    // ---- the fake COM renderer -------------------------------------------------

    private static IntPtr CreateRenderer()
    {
        var vtable = (void**)NativeMemory.AllocZeroed((nuint)RendererSlotCount, (nuint)sizeof(void*));
        vtable[0] = (void*)(delegate* unmanaged[Stdcall]<void*, Guid*, void**, int>)&QueryInterface;
        vtable[1] = (void*)(delegate* unmanaged[Stdcall]<void*, uint>)&AddRef;
        vtable[2] = (void*)(delegate* unmanaged[Stdcall]<void*, uint>)&ReleaseRenderer;
        vtable[3] = (void*)(delegate* unmanaged[Stdcall]<void*, void*, int*, int>)&IsPixelSnappingDisabled;
        vtable[4] = (void*)(delegate* unmanaged[Stdcall]<void*, void*, void*, int>)&GetCurrentTransform;
        vtable[5] = (void*)(delegate* unmanaged[Stdcall]<void*, void*, float*, int>)&GetPixelsPerDip;
        vtable[6] = (void*)(delegate* unmanaged[Stdcall]<void*, void*, float, float, int, void*, void*, void*, int>)&DrawGlyphRun;
        vtable[7] = (void*)(delegate* unmanaged[Stdcall]<void*, void*, float, float, void*, void*, int*, int>)&DrawUnderline;
        vtable[8] = (void*)(delegate* unmanaged[Stdcall]<void*, void*, float, float, void*, void*, int*, int>)&DrawStrikethrough;
        vtable[9] = (void*)(delegate* unmanaged[Stdcall]<void*, void*, float, float, void*, int, int, void*, int*, int>)&DrawInlineObject;

        var instance = (void**)NativeMemory.AllocZeroed((nuint)2, (nuint)sizeof(void*));
        instance[0] = vtable;
        return (IntPtr)instance;
    }

    private static void DestroyRenderer(IntPtr renderer)
    {
        var instance = (void**)renderer;
        var vtable = (void**)instance[0];
        NativeMemory.Free(vtable);
        NativeMemory.Free(instance);
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int QueryInterface(void* self, Guid* riid, void** result)
    {
        // One interface is enough: DWrite asks for IDWriteTextRenderer, and a
        // managed class cannot implement an imported interface, so the object
        // reports exactly the two identities it actually has.
        if (*riid == IID_IDWriteTextRenderer || *riid == IID_IUnknown)
        {
            *result = self;
            return 0;
        }

        *result = null;
        return unchecked((int)0x80004002);
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static uint AddRef(void* self) => 1;

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static uint ReleaseRenderer(void* self) => 1;

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int IsPixelSnappingDisabled(void* self, void* context, int* isDisabled)
    {
        // Natural glyph positions: snapping would move the glyph off the advance
        // DirectWrite computed, which is the thing being measured.
        *isDisabled = 1;
        return 0;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int GetCurrentTransform(void* self, void* context, void* transform)
    {
        var matrix = (float*)transform;
        matrix[0] = 1f;
        matrix[1] = 0f;
        matrix[2] = 0f;
        matrix[3] = 1f;
        matrix[4] = 0f;
        matrix[5] = 0f;
        return 0;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int GetPixelsPerDip(void* self, void* context, float* pixelsPerDip)
    {
        *pixelsPerDip = 1f;
        return 0;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int DrawGlyphRun(
        void* self,
        void* context,
        float baselineOriginX,
        float baselineOriginY,
        int measuringMode,
        void* glyphRun,
        void* glyphRunDescription,
        void* clientDrawingEffect)
    {
        var capture = _capture;
        if (capture is null || glyphRun is null)
        {
            return 0;
        }

        _ = baselineOriginX;
        _ = baselineOriginY;
        _ = measuringMode;
        _ = glyphRunDescription;
        _ = clientDrawingEffect;

        capture.Add((DWriteGlyphRun*)glyphRun);
        return 0;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int DrawUnderline(
        void* self,
        void* context,
        float x,
        float y,
        void* underline,
        void* effect,
        int* isUnderlineVisible)
        => 0;

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int DrawStrikethrough(
        void* self,
        void* context,
        float x,
        float y,
        void* strikethrough,
        void* effect,
        int* isStrikethroughVisible)
        => 0;

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int DrawInlineObject(
        void* self,
        void* context,
        float x,
        float y,
        void* inlineObject,
        int isSideways,
        int isRightToLeft,
        void* effect,
        int* hasOverhang)
        => 0;

    /// <summary><c>DWRITE_GLYPH_OFFSET</c>: two floats, advance then ascender.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct DWriteGlyphOffset
    {
        public float AdvanceOffset;
        public float AscenderOffset;
    }

    /// <summary><c>DWRITE_GLYPH_RUN</c>, x64 layout.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct DWriteGlyphRun
    {
        public void* FontFace;
        public float FontEmSize;
        public uint GlyphCount;
        public ushort* GlyphIndices;
        public float* GlyphAdvances;
        public DWriteGlyphOffset* GlyphOffsets;
        public int IsSideways;
        public uint BidiLevel;
    }

    private sealed class RendererCapture
    {
        public List<ushort> GlyphIndices { get; } = new();

        public List<float> Advances { get; } = new();

        public List<float> AdvanceOffsets { get; } = new();

        public List<float> AscenderOffsets { get; } = new();

        public int RunCount { get; private set; }

        public void Add(DWriteGlyphRun* run)
        {
            RunCount++;

            for (var i = 0; i < run->GlyphCount; i++)
            {
                GlyphIndices.Add(run->GlyphIndices[i]);
                Advances.Add(run->GlyphAdvances is null ? 0f : run->GlyphAdvances[i]);

                // DWRITE_GLYPH_OFFSET is two floats: advanceOffset, ascenderOffset.
                // A composed sequence hands the trailing glyphs zero advance and
                // pushes them into place with these, so ignoring them stacks the
                // glyphs on top of each other.
                var offsets = run->GlyphOffsets is null ? null : run->GlyphOffsets + i;
                AdvanceOffsets.Add(offsets is null ? 0f : offsets->AdvanceOffset);
                AscenderOffsets.Add(offsets is null ? 0f : offsets->AscenderOffset);
            }
        }
    }
}
