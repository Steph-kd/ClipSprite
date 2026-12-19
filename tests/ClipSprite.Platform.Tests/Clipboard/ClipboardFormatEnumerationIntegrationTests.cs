using ClipSprite.Platform.Windows.Clipboard;
using Xunit;

namespace ClipSprite.Platform.Tests.Clipboard;

/// <summary>
/// N-2 regression, real clipboard: the privacy marker must still be seen when
/// it sits after the 64th format. The old enumeration stopped at 64 ids and
/// would have read the text despite the marker.
/// </summary>
[Collection("Clipboard integration")]
public sealed class ClipboardFormatEnumerationIntegrationTests
{
    [Fact]
    public async Task MarkerAtPositionSixtyFive_IsStillSeen()
    {
        var backup = TestClipboardWriter.Backup();
        try
        {
            var marker = TestClipboardWriter.RegisterFormat("ExcludeClipboardContentFromMonitorProcessing");

            // Mark the marker last so it lands past the 64-format boundary in
            // both plausible enumeration orders (by id and by insertion).
            var formats = new List<uint>();
            for (var i = 0; i < 64; i++)
            {
                formats.Add(TestClipboardWriter.RegisterFormat("ClipSpriteM1_1Benign" + i));
            }

            formats.Add(marker);
            TestClipboardWriter.WriteMany("clipsprite-m1-1-n2-repro", formats);

            var reader = new ClipboardReader(static milliseconds => Task.Delay(milliseconds));
            var read = await reader.ReadTextWithPrivacyAsync(IntPtr.Zero);

            Assert.True(read.Completed);
            Assert.Contains("ExcludeFromMonitor", read.Formats);
            Assert.False(read.Decision.Allow);
            Assert.Null(read.Text);
            Assert.False(read.TextReadAttempted);
        }
        finally
        {
            // RestoreLog.DefaultPath, not this task's frozen M1-1 evidence file:
            // naming an audit path here made every run of this suite request a
            // write into another task's evidence (debt-2).
            TestClipboardWriter.Restore(backup, nameof(MarkerAtPositionSixtyFive_IsStillSeen));
        }
    }
}
