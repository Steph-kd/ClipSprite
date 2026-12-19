using System.IO;
using ClipSprite.Shell.Tray;
using Xunit;

namespace ClipSprite.Shell.Tests.Tray;

/// <summary>
/// B-02 (task M2-4F-R2): the tray highlight really swaps the icon and really
/// puts it back. The Win32 calls are injected, so no window, no tray thread and
/// no Explorer are involved - what is asserted is the state machine the tray
/// runs (load once, NIM_MODIFY, schedule restore, restore, destroy).
/// </summary>
public sealed class TrayHighlightControllerTests : IDisposable
{
    private static readonly IntPtr Original = new(0x1001);
    private static readonly IntPtr Highlight = new(0x2002);

    private readonly string _root = Path.Combine(
        Path.GetTempPath(),
        "cshighlight-" + Guid.NewGuid().ToString("N"));

    public TrayHighlightControllerTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch (IOException)
        {
            // best effort
        }
    }

    [Fact]
    public void FlashHighlight_without_asset_logs_and_does_not_claim_success()
    {
        var log = new List<string>();
        var applied = new List<IntPtr>();
        var loaded = 0;
        var controller = new TrayHighlightController(
            Path.Combine(_root, "missing.ico"),
            Original,
            applied.Add,
            _ =>
            {
                loaded++;
                return Highlight;
            },
            _ => { },
            log.Add);

        var ok = controller.Highlight(250, _ => { });

        Assert.False(ok);
        Assert.False(controller.IsActive);
        Assert.Empty(applied);
        Assert.Equal(0, loaded);
        Assert.Contains(log, line => line.StartsWith(TrayHighlightController.LoadFailedLog, StringComparison.Ordinal));
    }

    [Fact]
    public void FlashHighlight_schedules_a_restore_timer()
    {
        var path = CreateIco();
        var applied = new List<IntPtr>();
        var scheduled = new List<int>();
        var controller = new TrayHighlightController(
            path,
            Original,
            applied.Add,
            _ => Highlight,
            _ => { });

        var ok = controller.Highlight(250, scheduled.Add);

        Assert.True(ok);
        Assert.True(controller.IsActive);
        Assert.Equal(new[] { 250 }, scheduled);
        Assert.Equal(new[] { Highlight }, applied);
    }

    [Fact]
    public void Highlight_restore_uses_the_original_icon()
    {
        var path = CreateIco();
        var applied = new List<IntPtr>();
        Action? restore = null;
        var controller = new TrayHighlightController(
            path,
            Original,
            applied.Add,
            _ => Highlight,
            _ => { });

        Assert.True(controller.Highlight(250, _ => restore = controller.Restore));
        Assert.NotNull(restore);

        restore!();

        Assert.False(controller.IsActive);
        Assert.Equal(new[] { Highlight, Original }, applied);
    }

    [Fact]
    public void Highlight_icon_is_destroyed_on_dispose()
    {
        var path = CreateIco();
        var destroyed = new List<IntPtr>();
        var controller = new TrayHighlightController(
            path,
            Original,
            _ => { },
            _ => Highlight,
            destroyed.Add);

        Assert.True(controller.Highlight(250, _ => { }));
        controller.Dispose();
        controller.Dispose();

        Assert.Equal(new[] { Highlight }, destroyed);
    }

    private string CreateIco()
    {
        var path = Path.Combine(_root, "icon-tray-highlight.ico");
        if (!File.Exists(path))
        {
            // The controller only checks that the file exists; the loader is
            // injected, so a placeholder is enough here.
            File.WriteAllBytes(path, [0, 0, 1, 0, 0, 0]);
        }

        return path;
    }
}
