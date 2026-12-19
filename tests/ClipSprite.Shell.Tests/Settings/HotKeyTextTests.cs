using ClipSprite.Shell.Settings;
using Xunit;

namespace ClipSprite.Shell.Tests.Settings;

/// <summary>Task M2-4F S3: hot-key parsing, formatting, validation and registry.</summary>
public sealed class HotKeyTextTests
{
    [Fact]
    public void ParsesWinAltV()
    {
        var (ok, spec, reason) = HotKeyText.Parse("Win+Alt+V");
        Assert.True(ok, reason);
        Assert.True(spec.Win);
        Assert.True(spec.Alt);
        Assert.False(spec.Ctrl);
        Assert.Equal("V", spec.Key);
    }

    [Fact]
    public void RejectsModifierOnly()
    {
        var (ok, _, _) = HotKeyText.Parse("Ctrl+Alt+Shift");
        Assert.False(ok);
    }

    [Fact]
    public void RejectsKeyOnly()
    {
        var (ok, _, reason) = HotKeyText.Parse("V");
        Assert.False(ok);
        Assert.Contains("modifier", reason);
    }

    [Fact]
    public void RejectsReservedCombination()
    {
        foreach (var reserved in new[] { "Ctrl+Alt+Del", "Ctrl+Alt+Delete", "Ctrl+Shift+Esc", "Alt+Tab", "Alt+Esc", "Win+L", "Win+Tab" })
        {
            var (ok, _, reason) = HotKeyText.Parse(reserved);
            Assert.False(ok, reserved + " must be rejected");
            Assert.Contains("reserved", reason);
        }
    }

    [Fact]
    public void FormatsRoundTrip()
    {
        var (ok, spec, reason) = HotKeyText.Parse("Win+Alt+V");
        Assert.True(ok, reason);
        Assert.Equal("Win+Alt+V", HotKeyText.Format(spec));
    }

    [Fact]
    public void IgnoresCase()
    {
        var (ok1, s1, _) = HotKeyText.Parse("win+alt+v");
        var (ok2, s2, _) = HotKeyText.Parse("WIN+ALT+V");
        Assert.True(ok1);
        Assert.True(ok2);
        Assert.Equal(s1, s2);
    }

    [Fact]
    public void ClearsOnEmpty()
    {
        var (ok, spec, _) = HotKeyText.Parse("");
        Assert.True(ok);
        Assert.Equal(default, spec);
        Assert.Equal(string.Empty, HotKeyText.Format(spec));
    }

    [Fact]
    public void RejectsUnknownKey()
    {
        var (ok, _, reason) = HotKeyText.Parse("Ctrl+F24");
        Assert.False(ok);
        Assert.Contains("unknown-key:", reason);
    }

    [Fact]
    public void ReportsConflictOn1409()
    {
        var registry = new TrayHotKeyRegistry(
            (uint mods, ushort vk, out string error) =>
            {
                error = ClipSprite.Platform.Windows.Input.Win32HotKey.ConflictMessage;
                return false;
            },
            () => { });

        var (_, spec, _) = HotKeyText.Parse("Win+Alt+V");
        Assert.False(registry.TryRegister(spec, out var error));
        Assert.Equal("这个组合已被其他程序占用", error);
    }

    [Fact]
    public void KeepsOldHotKeyWhenNewOneFails()
    {
        var calls = 0;
        var registry = new TrayHotKeyRegistry(
            (uint mods, ushort vk, out string error) =>
            {
                error = string.Empty;
                calls++;
                // First register succeeds; second fails with a conflict.
                return calls == 1;
            },
            () => { });

        var (_, oldSpec, _) = HotKeyText.Parse("Win+Alt+V");
        Assert.True(registry.TryRegister(oldSpec, out _));
        Assert.Equal(oldSpec, registry.Current);

        var (_, newSpec, _) = HotKeyText.Parse("Ctrl+Shift+A");
        Assert.False(registry.TryRegister(newSpec, out _));
        Assert.Equal(oldSpec, registry.Current); // old combination preserved
    }

    [Fact]
    public void HotKeyRoundTripsThroughSettings()
    {
        var settings = SettingsDefaults.Current with
        {
            App = SettingsDefaults.Current.App with { HotKey = "Win+Alt+V" },
        };

        var text = settings.App.HotKey;
        var (ok, spec, reason) = HotKeyText.Parse(text);
        Assert.True(ok, reason);
        var updated = settings with { App = settings.App with { HotKey = HotKeyText.Format(spec) } };
        Assert.Equal("Win+Alt+V", updated.App.HotKey);
    }

    [Fact]
    public void EmptyDisablesRegistration()
    {
        var unregistered = false;
        var registry = new TrayHotKeyRegistry(
            (uint mods, ushort vk, out string error) => { error = string.Empty; return true; },
            () => unregistered = true);

        Assert.True(registry.TryRegister(default, out _));
        Assert.True(unregistered);
        Assert.Equal(default, registry.Current);
    }
}
