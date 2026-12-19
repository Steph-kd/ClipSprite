using ClipSprite.Platform.Windows.Clipboard;
using Xunit;

namespace ClipSprite.Platform.Tests;

/// <summary>
/// The format names end up in the JSONL evidence, so they are part of the
/// spike's contract: a trace that says "format-49161" instead of "PNG" would
/// make the evidence unreadable a week later.
/// </summary>
public sealed class ClipboardFormatsTests
{
    [Fact]
    public void Describe_UnicodeText_UsesTraceName()
    {
        Assert.Equal("UnicodeText", ClipboardFormats.Describe(ClipboardFormats.CFUnicodeText));
    }

    [Theory]
    [InlineData(ClipboardFormats.CFText, "Text")]
    [InlineData(ClipboardFormats.CFOemText, "OEMText")]
    [InlineData(ClipboardFormats.CFLocale, "Locale")]
    [InlineData(ClipboardFormats.CFBitmap, "Bitmap")]
    [InlineData(ClipboardFormats.CFDibV5, "DIBV5")]
    [InlineData(ClipboardFormats.CFHdrop, "HDrop")]
    public void Describe_StandardFormats_UseTraceName(uint format, string expected)
    {
        Assert.Equal(expected, ClipboardFormats.Describe(format));
    }

    [Fact]
    public void Describe_UnknownFormat_FallsBackToNumber()
    {
        // 4000 is below the 0xC000 range the system hands out to registered
        // formats, so this id cannot collide with a real registration.
        Assert.Equal("format-4000", ClipboardFormats.Describe(4000));
    }

    [Fact]
    public void Describe_AllNamedFormats_AreDistinct()
    {
        uint[] formats =
        [
            ClipboardFormats.CFText,
            ClipboardFormats.CFBitmap,
            ClipboardFormats.CFMetaFilePict,
            ClipboardFormats.CFSYLk,
            ClipboardFormats.CFTiff,
            ClipboardFormats.CFOemText,
            ClipboardFormats.CFDib,
            ClipboardFormats.CFUnicodeText,
            ClipboardFormats.CFHdrop,
            ClipboardFormats.CFLocale,
            ClipboardFormats.CFDibV5,
            ClipboardFormats.CFPalette,
        ];

        var names = formats.Select(ClipboardFormats.Describe).ToArray();

        Assert.All(names, name => Assert.False(name.StartsWith("format-", StringComparison.Ordinal), name));
        Assert.Equal(names.Length, names.Distinct(StringComparer.Ordinal).Count());
    }

    [Fact]
    public void Describe_Zero_Is_Never_A_Sensitive_Format()
    {
        // The registered ids are 0 when RegisterClipboardFormat failed. Without
        // the "format != 0" guard the trace would label empty data as a privacy
        // marker and hide the failure.
        var name = ClipboardFormats.Describe(0);

        Assert.Equal("format-0", name);
        Assert.DoesNotContain("ExcludeFromMonitor", name, StringComparison.Ordinal);
        Assert.DoesNotContain("CanIncludeInHistory", name, StringComparison.Ordinal);
        Assert.DoesNotContain("ViewerIgnore", name, StringComparison.Ordinal);
    }

    [Fact]
    public void Describe_Sensitive_Formats_Are_Distinct_And_Named()
    {
        uint[] ids =
        [
            ClipboardFormats.ExcludeClipboardContentFromMonitorProcessing,
            ClipboardFormats.CanIncludeInClipboardHistory,
            ClipboardFormats.ViewerIgnore,
        ];

        if (ids.Any(id => id == 0))
        {
            // xUnit 2.9 cannot report a dynamic skip; UNCOVERED must not look
            // like a pass, so it fails loudly and is listed in RESULTS.md.
            Assert.Fail("UNCOVERED: a privacy marker format could not be registered on this machine");
        }

        var names = ids.Select(ClipboardFormats.Describe).ToArray();

        Assert.All(names, name => Assert.False(name.StartsWith("format-", StringComparison.Ordinal), name));
        Assert.Equal(3, names.Distinct(StringComparer.Ordinal).Count());
    }

    [Fact]
    public void Describe_UnknownFormat_FiveThousand_FallsBackToNumber()
    {
        Assert.Equal("format-5000", ClipboardFormats.Describe(5000));
    }

    [Fact]
    public void EnumerateCore_Returns_All_SixtyFive_Unique_Ids()
    {
        // A fixed 64-format cap would drop the 65th id. Enumeration must only
        // end when the platform returns 0.
        var formats = ClipboardFormats.EnumerateCore(format => format < 65 ? format + 1 : 0u);

        Assert.Equal(65, formats.Count);
        Assert.Equal(Enumerable.Range(1, 65).Select(value => (uint)value), formats);
    }

    [Fact]
    public void EnumerateCore_Stops_When_An_Id_Repeats()
    {
        // A clipboard that repeats an id never advances; the guard must stop
        // instead of spinning, and must not list the repeated id twice.
        uint Next(uint format) => format switch
        {
            0 => 10,
            10 => 20,
            20 => 30,
            30 => 20,
            _ => 40,
        };

        var formats = ClipboardFormats.EnumerateCore(Next);

        Assert.Equal([10u, 20u, 30u], formats);
    }
}
