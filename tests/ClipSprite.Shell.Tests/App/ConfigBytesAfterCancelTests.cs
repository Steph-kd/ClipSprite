using System.IO;
using System.Security.Cryptography;
using ClipSprite.App;
using ClipSprite.Shell.Settings;
using ClipSprite.Sprites;
using ClipSprite.Sprites.Render;
using Xunit;

namespace ClipSprite.Shell.Tests.App;

/// <summary>
/// M2-4B §13.6: cancelling must leave <c>config.json</c> byte-for-byte and
/// timestamp-for-timestamp unchanged.
/// </summary>
/// <remarks>
/// The other save-bar tests prove the save delegate is never invoked; this one
/// proves the same thing at the level the task book actually names - a real
/// file on disk, compared by hash and by last-write time before and after the
/// cancel. A no-op delegate would make the byte comparison vacuous, so the
/// delegate here is a real <see cref="JsonSettingsStore.Save"/>: if any code
/// path reached it, the file would change.
/// </remarks>
public sealed class ConfigBytesAfterCancelTests : IDisposable
{
    private readonly TempDirectory _directory = new("cancel-config");

    private string ConfigPath => Path.Combine(_directory.Path, "config.json");

    [Fact]
    public void CancellingADraft_leavesConfigJson_byteIdentical_andUntouched()
    {
        var store = new JsonSettingsStore(ConfigPath);
        store.Save(SettingsDefaults.Current);

        var before = Snapshot(ConfigPath);
        Assert.True(before.Bytes.Length > 0);

        StaUi.Run(() =>
        {
            var window = new MainWindow();
            window.Bind(
                SettingsDefaults.Current,
                _directory.Path,
                settings =>
                {
                    // Exactly what App.SaveSettings does. Reaching this line
                    // during a cancel is the bug this test exists to catch.
                    store.Save(settings);
                    return null;
                },
                () => { },
                _ => throw new InvalidOperationException("No sprite import in this test."),
                (_, _) => new SpriteDeleteResult(false, "not-found", false));

            ((System.Windows.Controls.Primitives.ToggleButton)window.FindName("HaloToggle")).IsChecked = false;
            var cancel = (System.Windows.Controls.Button)window.FindName("CancelButton");
            cancel.RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent, cancel));
            return 0;
        });

        var after = Snapshot(ConfigPath);

        Assert.Equal(before.Hash, after.Hash);
        Assert.Equal(before.Bytes, after.Bytes);
        Assert.Equal(before.LastWriteUtc, after.LastWriteUtc);
        Assert.False(File.Exists(ConfigPath + JsonSettingsStore.TempSuffix));
    }

    [Fact]
    public void SavingADraft_doesChangeConfigJson()
    {
        // The mirror image: without this, the test above would also pass if the
        // window simply could not save at all.
        var store = new JsonSettingsStore(ConfigPath);
        store.Save(SettingsDefaults.Current);
        var before = Snapshot(ConfigPath);

        StaUi.Run(() =>
        {
            var window = new MainWindow();
            window.Bind(
                SettingsDefaults.Current,
                _directory.Path,
                settings =>
                {
                    store.Save(settings);
                    return null;
                },
                () => { },
                _ => throw new InvalidOperationException("No sprite import in this test."),
                (_, _) => new SpriteDeleteResult(false, "not-found", false));

            ((System.Windows.Controls.Primitives.ToggleButton)window.FindName("HaloToggle")).IsChecked = false;
            var save = (System.Windows.Controls.Button)window.FindName("SaveButton");
            save.RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent, save));
            return 0;
        });

        var after = Snapshot(ConfigPath);

        Assert.NotEqual(before.Hash, after.Hash);
        Assert.False(new JsonSettingsStore(ConfigPath).Load().Feedback.HaloEnabled);
    }

    private static (byte[] Bytes, string Hash, DateTime LastWriteUtc) Snapshot(string path)
    {
        var bytes = File.ReadAllBytes(path);
        return (bytes, Convert.ToHexString(SHA256.HashData(bytes)), File.GetLastWriteTimeUtc(path));
    }

    public void Dispose() => _directory.Dispose();
}
