using ClipSprite.Core.Clipboard;
using ClipSprite.Platform.Windows.Clipboard;
using Xunit;

namespace ClipSprite.Platform.Tests;

/// <summary>
/// The write ladder is exercised through the injectable write seam, because a
/// failing real write needs another process holding the clipboard open.
/// </summary>
public sealed class ClipboardWriterRetryTests
{
    private static ClipboardWriteResult Failure() =>
        new(false, 10, 10, 0, 5); // ERROR_ACCESS_DENIED

    private static ClipboardWriteResult Success() =>
        new(true, 10, 15, 42, 0);

    [Fact]
    public void WriteTextWithRetry_ReturnsFirstAttempt_WhenItSucceeds()
    {
        var calls = 0;

        var (result, attempts) = ClipboardWriter.WriteTextWithRetry(
            "text",
            IntPtr.Zero,
            (_, _) =>
            {
                calls++;
                return Success();
            });

        Assert.True(result.Success);
        Assert.Equal(1, attempts);
        Assert.Equal(1, calls);
    }

    [Fact]
    public void WriteTextWithRetry_KeepsTryingAndReportsTheAttemptCount()
    {
        var calls = 0;

        var (result, attempts) = ClipboardWriter.WriteTextWithRetry(
            "text",
            IntPtr.Zero,
            (_, _) =>
            {
                calls++;
                return calls < 3 ? Failure() : Success();
            });

        Assert.True(result.Success);
        Assert.Equal(3, attempts);
        Assert.Equal(3, calls);
    }

    [Fact]
    public void WriteTextWithRetry_GivesUpAfterTheWholeLadder()
    {
        var calls = 0;

        var (result, attempts) = ClipboardWriter.WriteTextWithRetry(
            "text",
            IntPtr.Zero,
            (_, _) =>
            {
                calls++;
                return Failure();
            });

        Assert.False(result.Success);
        Assert.Equal(5, result.Error);

        // One attempt plus one per ladder step: the budget cannot be exceeded by
        // retrying more often than the policy allows.
        Assert.Equal(ClipboardRetryPolicy.DelaysMilliseconds.Length + 1, attempts);
        Assert.Equal(attempts, calls);
    }

    [Fact]
    public void WriteTextWithRetry_RejectsNullArguments()
    {
        Assert.Throws<ArgumentNullException>(() =>
            ClipboardWriter.WriteTextWithRetry(null!, IntPtr.Zero, static (_, _) => Success()));

        Assert.Throws<ArgumentNullException>(() =>
            ClipboardWriter.WriteTextWithRetry("text", IntPtr.Zero, null!));
    }

    [Fact]
    public void WriteTextWithRetry_PassesTheTextAndOwnerThrough()
    {
        string? seenText = null;
        var seenHandle = new IntPtr(1);

        _ = ClipboardWriter.WriteTextWithRetry(
            "clip",
            new IntPtr(0x1234),
            (text, handle) =>
            {
                seenText = text;
                seenHandle = handle;
                return Success();
            });

        Assert.Equal("clip", seenText);
        Assert.Equal(new IntPtr(0x1234), seenHandle);
    }
}
