using ClipSprite.Core.Clipboard;
using ClipSprite.Platform.Windows.Clipboard;
using Xunit;

namespace ClipSprite.Platform.Tests.Clipboard;

/// <summary>
/// Drives the real clipboard through the privacy gate.
/// </summary>
/// <remarks>
/// These tests touch the user's clipboard. They run one at a time
/// (<see cref="ClipboardIntegrationCollection"/>) and put the previous text
/// back in a finally block; the restore outcome is appended to
/// `artifacts\audits\task-m1-0\logs\clipboard-restore.log`, and a clipboard
/// that also held images or file lists is reported as `restored-text-only`,
/// never as a full restore.
/// </remarks>
[Collection("Clipboard integration")]
public sealed class ClipboardPrivacyIntegrationTests
{
    private const string MarkerText = "clipsprite-m1-0-secret-do-not-store";

    private readonly ClipboardReader _reader = new(static milliseconds => Task.Delay(milliseconds));

    [Fact]
    public async Task Excluded_by_monitor_marker_never_reads_text()
    {
        var marker = TestClipboardWriter.RegisterFormat("ExcludeClipboardContentFromMonitorProcessing");
        var backup = TestClipboardWriter.Backup();
        try
        {
            TestClipboardWriter.Write(MarkerText, marker, flagOnly: true);

            var read = await _reader.ReadTextWithPrivacyAsync(IntPtr.Zero);

            Assert.True(read.Completed);
            Assert.False(read.Decision.Allow);
            Assert.Equal(SensitiveClipboardPolicy.ReasonExcludeFromMonitor, read.Decision.ReasonCode);
            Assert.Null(read.Text);
            Assert.False(read.TextReadAttempted);

            // The flag is marked with SetClipboardData(id, NULL), so this also
            // proves the inspector does not require a readable data handle.
            Assert.Contains(ClipboardFormats.Describe(marker), read.Formats);
            Assert.Equal(SensitivityMarker.Present, read.Privacy.ExcludeFromMonitor);
        }
        finally
        {
            TestClipboardWriter.Restore(backup, nameof(Excluded_by_monitor_marker_never_reads_text));
        }
    }

    [Fact]
    public async Task Excluded_by_can_include_zero_never_reads_text()
    {
        var marker = TestClipboardWriter.RegisterFormat("CanIncludeInClipboardHistory");
        var backup = TestClipboardWriter.Backup();
        try
        {
            TestClipboardWriter.Write(MarkerText, marker, [0, 0, 0, 0]);

            var read = await _reader.ReadTextWithPrivacyAsync(IntPtr.Zero);

            Assert.True(read.Completed);
            Assert.False(read.Decision.Allow);
            Assert.Equal(SensitiveClipboardPolicy.ReasonCanIncludeZero, read.Decision.ReasonCode);
            Assert.Null(read.Text);
            Assert.False(read.TextReadAttempted);

            Assert.Contains(ClipboardFormats.Describe(marker), read.Formats);
            Assert.Equal(SensitivityMarker.Present, read.Privacy.CanIncludeInHistory);
            Assert.Equal(0, read.Privacy.CanIncludeInHistoryValue);
        }
        finally
        {
            TestClipboardWriter.Restore(backup, nameof(Excluded_by_can_include_zero_never_reads_text));
        }
    }

    [Fact]
    public async Task Unreadable_marker_is_excluded_conservatively()
    {
        var marker = TestClipboardWriter.RegisterFormat("CanIncludeInClipboardHistory");
        var backup = TestClipboardWriter.Backup();
        try
        {
            // One byte is a present format whose DWORD cannot be read.
            TestClipboardWriter.Write(MarkerText, marker, [0x01]);

            var read = await _reader.ReadTextWithPrivacyAsync(IntPtr.Zero);

            Assert.True(read.Completed);
            Assert.False(read.Decision.Allow);
            Assert.Equal(SensitiveClipboardPolicy.ReasonMarkerUnavailable, read.Decision.ReasonCode);
            Assert.Null(read.Text);
            Assert.False(read.TextReadAttempted);

            Assert.Contains(ClipboardFormats.Describe(marker), read.Formats);
            Assert.Equal(SensitivityMarker.Unreadable, read.Privacy.CanIncludeInHistory);
        }
        finally
        {
            TestClipboardWriter.Restore(backup, nameof(Unreadable_marker_is_excluded_conservatively));
        }
    }

    [Fact]
    public async Task Plain_text_without_markers_is_read()
    {
        var backup = TestClipboardWriter.Backup();
        try
        {
            TestClipboardWriter.Write(MarkerText);

            var read = await _reader.ReadTextWithPrivacyAsync(IntPtr.Zero);

            Assert.True(read.Completed);
            Assert.True(read.Decision.Allow);
            Assert.Equal(SensitiveClipboardPolicy.ReasonAllow, read.Decision.ReasonCode);
            Assert.True(read.TextReadAttempted);
            Assert.Equal(MarkerText, read.Text);
            Assert.Contains("UnicodeText", read.Formats);

            // Id and name enumeration must describe the same clipboard view.
            TestClipboardWriter.OpenOrSkip();
            try
            {
                var ids = TestClipboardWriter.EnumerateIdsWhileOpen();
                var names = ClipboardFormats.EnumerateNamesWhileOpen();
                Assert.Equal(ids.Count, names.Count);
            }
            finally
            {
                TestClipboardWriter.CloseOpen();
            }
        }
        finally
        {
            TestClipboardWriter.Restore(backup, nameof(Plain_text_without_markers_is_read));
        }
    }
}

/// <summary>One clipboard test at a time: the clipboard is a single global resource.</summary>
[CollectionDefinition("Clipboard integration", DisableParallelization = true)]
public sealed class ClipboardIntegrationCollection
{
}
