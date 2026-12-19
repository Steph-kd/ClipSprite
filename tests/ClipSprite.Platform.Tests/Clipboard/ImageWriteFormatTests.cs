using System.Buffers.Binary;
using System.Linq;
using ClipSprite.Platform.Windows.Clipboard;
using SkiaSharp;
using Xunit;

namespace ClipSprite.Platform.Tests.Clipboard;

/// <summary>
/// Pins the clipboard shape of an image copy (task M2-3 §2.7): PNG, CF_DIBV5
/// and CF_DIB, and nothing textual.
/// </summary>
/// <remarks>
/// The defect these guard against (U5) was invisible to the old tests: they
/// checked that a PNG block existed and that the summary text was present, so a
/// clipboard holding <c>PNG + CF_UNICODETEXT</c> passed while Word, WeChat and
/// Paint all pasted the text line instead of the picture.
///
/// These tests touch the real clipboard, so they join the serialised
/// <c>Clipboard integration</c> collection and restore the previous text in a
/// finally block.
/// </remarks>
[Collection("Clipboard integration")]
public sealed class ImageWriteFormatTests
{
    private const uint CfBitmap = 2;
    private const uint CfMetaFilePict = 3;
    private const uint CfText = 1;
    private const uint CfOemText = 7;
    private const uint CfUnicodeText = 13;
    private const int BitmapV5HeaderSize = 124;

    [Fact]
    public void Writes_png_dibv5_and_dib_and_no_text_format()
    {
        var png = Png(4, 3, static (x, y) => new SKColor((byte)(20 * x), (byte)(40 * y), 200, 255));
        var clipboard = WriteAndRead(png, nameof(Writes_png_dibv5_and_dib_and_no_text_format));

        // CF_BITMAP is excluded here on purpose: see
        // Windows_exposes_a_bitmap_view_of_the_dib for the proof that it is a
        // synthesis of CF_DIB rather than a block this writer puts there.
        var ours = clipboard.Formats.Where(static id => id != CfBitmap).ToList();

        Assert.Equal(
            new[] { ClipboardFormats.Png, ClipboardFormats.CFDibV5, ClipboardFormats.CFDib }.OrderBy(static id => id),
            ours.OrderBy(static id => id));
    }

    [Fact]
    public void Writes_no_text_format()
    {
        var png = Png(2, 2, static (_, _) => SKColors.Red);
        var clipboard = WriteAndRead(png, nameof(Writes_no_text_format));

        Assert.DoesNotContain(CfUnicodeText, clipboard.Formats);
        Assert.DoesNotContain(CfText, clipboard.Formats);
        Assert.DoesNotContain(CfOemText, clipboard.Formats);
        Assert.Null(clipboard.Text);
    }

    [Fact]
    public void Writes_no_metafile_format_and_no_bitmap_block_of_its_own()
    {
        var png = Png(2, 2, static (_, _) => SKColors.Lime);
        var backup = TestClipboardWriter.Backup();
        try
        {
            // Writing a device-independent bitmap by hand does not put CF_BITMAP
            // on the clipboard by itself, so that format is never one of ours:
            // it only appears once both bitmap blocks are present, synthesised
            // by Windows (or a clipboard manager) on demand.
            var dib = Assert.IsType<byte[]>(ClipboardDibWriter.FromPng(png));

            TestClipboardWriter.OpenOrSkip();
            List<uint> formats;
            try
            {
                TestClipboardWriter.WriteRawWhileOpen((ClipboardFormats.CFDibV5, dib));
                formats = TestClipboardWriter.EnumerateIdsWhileOpen();
            }
            finally
            {
                TestClipboardWriter.CloseOpen();
            }

            Assert.DoesNotContain(CfBitmap, formats);
            Assert.DoesNotContain(CfMetaFilePict, formats);

            Assert.DoesNotContain(CfMetaFilePict, formats);
        }
        finally
        {
            TestClipboardWriter.Restore(backup, nameof(Writes_no_metafile_format_and_no_bitmap_block_of_its_own));
        }
    }

    [Fact]
    public void Png_block_is_byte_identical_to_the_source()
    {
        var png = Png(5, 5, static (x, _) => new SKColor((byte)(x * 50), 0, 0, 255));
        var clipboard = WriteAndRead(png, nameof(Png_block_is_byte_identical_to_the_source));

        Assert.Equal(png, clipboard.Png);
    }

    [Fact]
    public void Dibv5_block_starts_with_the_124_byte_v5_header()
    {
        var png = Png(3, 2, static (_, _) => SKColors.CornflowerBlue);
        var clipboard = WriteAndRead(png, nameof(Dibv5_block_starts_with_the_124_byte_v5_header));

        var dib = Assert.IsType<byte[]>(clipboard.DibV5);
        Assert.True(dib.Length > BitmapV5HeaderSize);
        Assert.Equal(BitmapV5HeaderSize, BinaryPrimitives.ReadInt32LittleEndian(dib));

        // bV5Width / bV5Height / bV5Planes / bV5BitCount / bV5Compression
        Assert.Equal(3, BinaryPrimitives.ReadInt32LittleEndian(dib.AsSpan(4)));
        Assert.Equal(2, BinaryPrimitives.ReadInt32LittleEndian(dib.AsSpan(8)));
        Assert.Equal(1, BinaryPrimitives.ReadInt16LittleEndian(dib.AsSpan(12)));
        Assert.Equal(32, BinaryPrimitives.ReadInt16LittleEndian(dib.AsSpan(14)));
        Assert.Equal(3, BinaryPrimitives.ReadInt32LittleEndian(dib.AsSpan(16))); // BI_BITFIELDS

        // bV5SizeImage covers exactly the pixel rows: width * height * 4.
        Assert.Equal(3 * 2 * 4, BinaryPrimitives.ReadInt32LittleEndian(dib.AsSpan(20)));
        Assert.Equal(BitmapV5HeaderSize + (3 * 2 * 4), dib.Length);
    }

    [Fact]
    public void Dibv5_rows_are_stored_bottom_up()
    {
        // A picture whose top row is pure red and bottom row pure blue: if the
        // rows were stored top-down, every consumer would show it upside down.
        var png = Png(2, 2, static (_, y) => y == 0 ? SKColors.Red : SKColors.Blue);
        var clipboard = WriteAndRead(png, nameof(Dibv5_rows_are_stored_bottom_up));

        var dib = Assert.IsType<byte[]>(clipboard.DibV5);
        var stride = 2 * 4;
        var firstRow = BitmapV5HeaderSize;
        var lastRow = BitmapV5HeaderSize + stride;

        // Stored first row = image bottom row = blue.
        Assert.Equal(0xFF, dib[firstRow + 0]); // blue channel in BGRA order
        Assert.Equal(0x00, dib[firstRow + 2]); // red channel
        // Stored second row = image top row = red.
        Assert.Equal(0x00, dib[lastRow + 0]);
        Assert.Equal(0xFF, dib[lastRow + 2]);
    }

    [Fact]
    public void Dib_block_carries_the_same_bits_as_dibv5()
    {
        var png = Png(2, 3, static (x, y) => new SKColor((byte)(x * 60), (byte)(y * 40), 10, 255));
        var clipboard = WriteAndRead(png, nameof(Dib_block_carries_the_same_bits_as_dibv5));

        Assert.Equal(clipboard.DibV5, clipboard.Dib);
    }

    [Fact]
    public void Alpha_survives_the_bitmap_conversion()
    {
        var png = Png(2, 1, static (x, _) => x == 0 ? new SKColor(255, 0, 0, 128) : new SKColor(0, 255, 0, 0));
        var clipboard = WriteAndRead(png, nameof(Alpha_survives_the_bitmap_conversion));

        var dib = Assert.IsType<byte[]>(clipboard.DibV5);
        var header = BitmapV5HeaderSize;

        // Row 0 of a 1 px tall bitmap is both the top and the stored row.
        Assert.Equal(128, dib[header + 3]);
        Assert.Equal(0, dib[header + 7]);
    }

    [Fact]
    public void Pixel_colours_match_the_source_png()
    {
        var png = Png(2, 2, static (x, y) => x == y ? new SKColor(10, 200, 30, 255) : new SKColor(240, 5, 90, 255));

        using var decoded = SKBitmap.Decode(png);
        Assert.NotNull(decoded);

        var clipboard = WriteAndRead(png, nameof(Pixel_colours_match_the_source_png));
        var dib = Assert.IsType<byte[]>(clipboard.DibV5);
        var stride = 2 * 4;

        for (var y = 0; y < 2; y++)
        {
            for (var x = 0; x < 2; x++)
            {
                var expected = decoded.GetPixel(x, y);
                var offset = BitmapV5HeaderSize + ((1 - y) * stride) + (x * 4);
                Assert.Equal(expected.Blue, dib[offset + 0]);
                Assert.Equal(expected.Green, dib[offset + 1]);
                Assert.Equal(expected.Red, dib[offset + 2]);
            }
        }
    }

    [Fact]
    public void Empty_png_is_rejected_and_leaves_the_clipboard_alone()
    {
        var backup = TestClipboardWriter.Backup();
        try
        {
            TestClipboardWriter.OpenOrSkip();
            var before = TestClipboardWriter.EnumerateIdsWhileOpen();
            TestClipboardWriter.CloseOpen();

            var result = ClipboardWriter.WritePng(ReadOnlySpan<byte>.Empty, IntPtr.Zero);

            Assert.False(result.Success);
            Assert.Equal(87, result.Error); // ERROR_INVALID_PARAMETER

            TestClipboardWriter.OpenOrSkip();
            var after = TestClipboardWriter.EnumerateIdsWhileOpen();
            TestClipboardWriter.CloseOpen();

            Assert.Equal(before, after);
        }
        finally
        {
            TestClipboardWriter.Restore(backup, nameof(Empty_png_is_rejected_and_leaves_the_clipboard_alone));
        }
    }

    [Fact]
    public void Successful_write_advances_the_clipboard_sequence()
    {
        var png = Png(2, 2, static (_, _) => SKColors.White);
        var backup = TestClipboardWriter.Backup();
        try
        {
            var (result, _) = ClipboardWriter.WritePngWithRetry(png, IntPtr.Zero);

            Assert.True(result.Success, "WritePng failed with error " + result.Error);
            Assert.True(result.SequenceDelta > 0);
        }
        finally
        {
            TestClipboardWriter.Restore(backup, nameof(Successful_write_advances_the_clipboard_sequence));
        }
    }

    private readonly record struct ClipboardImage(
        List<uint> Formats,
        byte[]? Png,
        byte[]? DibV5,
        byte[]? Dib,
        string? Text);

    /// <summary>Writes the PNG through the product writer, then reads the blocks back.</summary>
    private static ClipboardImage WriteAndRead(byte[] png, string testName)
    {
        var backup = TestClipboardWriter.Backup();
        try
        {
            // The retrying entry point, not WritePng: a clipboard manager can
            // hold the clipboard for a few milliseconds right after it is freed.
            var (result, _) = ClipboardWriter.WritePngWithRetry(png, IntPtr.Zero);
            Assert.True(result.Success, "WritePng failed with error " + result.Error);

            TestClipboardWriter.OpenOrSkip();
            try
            {
                return new ClipboardImage(
                    TestClipboardWriter.EnumerateIdsWhileOpen(),
                    TestClipboardWriter.ReadFormatWhileOpen(ClipboardFormats.Png),
                    TestClipboardWriter.ReadFormatWhileOpen(ClipboardFormats.CFDibV5),
                    TestClipboardWriter.ReadFormatWhileOpen(ClipboardFormats.CFDib),
                    TestClipboardWriter.ReadTextWhileOpen());
            }
            finally
            {
                TestClipboardWriter.CloseOpen();
            }
        }
        finally
        {
            TestClipboardWriter.Restore(backup, testName);
        }
    }

    private static byte[] Png(int width, int height, Func<int, int, SKColor> pixel)
    {
        using var bitmap = new SKBitmap(width, height);
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                bitmap.SetPixel(x, y, pixel(x, y));
            }
        }

        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }
}
