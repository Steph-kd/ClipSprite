using System.IO;
using System.Text;
using System.Windows.Input;
using ClipSprite.App;
using ClipSprite.App.Views;
using ClipSprite.Shell.Settings;
using ClipSprite.Sprites;
using Xunit;

namespace ClipSprite.Shell.Tests.App;

/// <summary>
/// M2-4B §6.4 / F2: deleting a custom sprite asks first, and the safe answer is
/// the default. A refusal must leave the data root and the draft untouched.
/// </summary>
public sealed class SpriteDeleteConfirmTests
{
    private const string CustomId = "custom-0123456789abcdef0123456789abcdef";
    private const string CustomName = "lake-orb.png";

    [Fact]
    public void DecliningThePrompt_deletesNothing()
    {
        using var scratch = new TempDirectory("sprite-confirm-cancel");
        Seed(scratch.Path);

        var state = StaUi.Run(() =>
        {
            var deleted = new List<string>();
            var window = CreateWindow(scratch.Path, deleted, confirm: _ => false);

            var result = window.DeleteSprite(CustomId, CustomName);

            return (result, calls: deleted.Count, entries: CustomSpriteStore.ReadManifest(scratch.Path).Entries.Count);
        });

        Assert.False(state.result);
        Assert.Equal(0, state.calls);
        Assert.Equal(1, state.entries);
        Assert.True(File.Exists(Path.Combine(scratch.Path, "sprites", "custom", "blob.png")));
    }

    [Fact]
    public void ConfirmingThePrompt_deletesTheSpriteOnce()
    {
        using var scratch = new TempDirectory("sprite-confirm-yes");
        Seed(scratch.Path);

        var state = StaUi.Run(() =>
        {
            var deleted = new List<string>();
            var window = CreateWindow(scratch.Path, deleted, confirm: _ => true);

            var result = window.DeleteSprite(CustomId, CustomName);

            return (result, deleted, entries: CustomSpriteStore.ReadManifest(scratch.Path).Entries.Count);
        });

        Assert.True(state.result);
        Assert.Equal([CustomId], state.deleted);
        Assert.Equal(0, state.entries);
    }

    [Fact]
    public void TheQuestion_namesTheSprite_andSaysItCannotBeUndone()
    {
        var question = MainWindow.SpriteDeleteQuestion(CustomName);

        Assert.Equal($"删除「{CustomName}」后无法恢复，确定删除吗？", question);
    }

    [Fact]
    public void DecliningThePrompt_asksAboutThatSprite_beforeAnythingIsDeleted()
    {
        using var scratch = new TempDirectory("sprite-confirm-question");
        Seed(scratch.Path);

        var asked = StaUi.Run(() =>
        {
            var names = new List<string>();
            var window = CreateWindow(scratch.Path, [], confirm: name =>
            {
                names.Add(name);
                return false;
            });

            window.DeleteSprite(CustomId, CustomName);
            return names;
        });

        Assert.Equal([CustomName], asked);
    }

    [Fact]
    public void DeletingTheSelectedSprite_fallsBackToTheDefaultSprite()
    {
        using var scratch = new TempDirectory("sprite-confirm-selected");
        Seed(scratch.Path);

        var spriteId = StaUi.Run(() =>
        {
            var window = CreateWindow(scratch.Path, [], confirm: _ => true, selectedId: CustomId);
            window.DeleteSprite(CustomId, CustomName);
            return window.CurrentSettings.Feedback.SpriteId;
        });

        Assert.Equal(SettingsDefaults.DefaultSpriteId, spriteId);
    }

    [Fact]
    public void TheConfirmDialog_defaultsToCancel_andEnterAndEscapeCancel()
    {
        Assert.Equal(ConfirmDialogFocus.Cancel, ConfirmDialog.DefaultFocus);
        Assert.Equal(ConfirmChoice.Cancelled, ConfirmDialog.ResolveKey(Key.Enter));
        Assert.Equal(ConfirmChoice.Cancelled, ConfirmDialog.ResolveKey(Key.Escape));
        Assert.Equal(ConfirmChoice.None, ConfirmDialog.ResolveKey(Key.Space));
        Assert.NotEqual(ConfirmChoice.Confirmed, ConfirmDialog.ResolveKey(Key.Enter));
    }

    private static MainWindow CreateWindow(
        string dataRoot,
        List<string> deleted,
        Func<string, bool> confirm,
        string? selectedId = null)
    {
        var settings = SettingsDefaults.Current;
        if (selectedId is not null)
        {
            settings = settings with { Feedback = settings.Feedback with { SpriteId = selectedId } };
        }

        var window = new MainWindow { SpriteDeleteConfirmOverride = confirm };
        window.Bind(
            settings,
            dataRoot,
            _ => null,
            () => { },
            _ => throw new InvalidOperationException("No sprite import in this test."),
            (id, selected) =>
            {
                deleted.Add(id);
                return CustomSpriteStore.Delete(dataRoot, id, selected);
            });

        return window;
    }

    /// <summary>Writes one manifest row plus its blob so the sprite is listed.</summary>
    private static void Seed(string dataRoot)
    {
        var directory = Path.Combine(dataRoot, "sprites", "custom");
        Directory.CreateDirectory(directory);
        File.WriteAllBytes(Path.Combine(directory, "blob.png"), [1, 2, 3, 4]);

        const string manifest = """
        {
          "schemaVersion": 1,
          "entries": [
            {
              "id": "custom-0123456789abcdef0123456789abcdef",
              "fileName": "blob.png",
              "sourceName": "lake-orb.png",
              "importedAtUtc": "2026-11-15T00:00:00+00:00",
              "sha256": "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef",
              "width": 64,
              "height": 64,
              "frameCount": 1
            }
          ]
        }
        """;

        File.WriteAllText(
            Path.Combine(directory, "manifest.json"),
            manifest,
            new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
    }
}
