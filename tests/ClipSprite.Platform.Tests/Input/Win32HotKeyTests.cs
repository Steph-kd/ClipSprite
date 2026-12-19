using ClipSprite.Platform.Windows.Input;
using Xunit;

namespace ClipSprite.Platform.Tests.Input;

/// <summary>Task M2-4F S3: the Win32 hot-key primitives used by the registry.</summary>
public sealed class Win32HotKeyTests
{
    [Theory]
    [InlineData("A", 0x41)]
    [InlineData("Z", 0x5A)]
    [InlineData("0", 0x30)]
    [InlineData("9", 0x39)]
    [InlineData("F1", 0x70)]
    [InlineData("F12", 0x7B)]
    [InlineData("Space", 0x20)]
    [InlineData("Enter", 0x0D)]
    [InlineData("Tab", 0x09)]
    [InlineData("Esc", 0x1B)]
    [InlineData("Delete", 0x2E)]
    [InlineData("Up", 0x26)]
    [InlineData("Left", 0x25)]
    [InlineData("OemPlus", 0xBB)]
    [InlineData("Tilde", 0xC0)]
    public void VirtualKeyMapsKnownNames(string key, int expected)
    {
        Assert.Equal((ushort)expected, Win32HotKey.VirtualKey(key));
    }

    [Theory]
    [InlineData("")]
    [InlineData("F13")]
    [InlineData("Ctrl")]
    [InlineData("Nonsense")]
    public void VirtualKeyReturnsZeroForUnknown(string key)
    {
        Assert.Equal(0, Win32HotKey.VirtualKey(key));
    }

    [Theory]
    [InlineData(true, false, false, false, 0x0002u)]
    [InlineData(false, true, false, false, 0x0001u)]
    [InlineData(false, false, true, false, 0x0004u)]
    [InlineData(false, false, false, true, 0x0008u)]
    [InlineData(true, true, true, true, 0x000Fu)]
    [InlineData(false, false, false, false, 0x0000u)]
    public void ModifiersBuildsTheBitmask(bool ctrl, bool alt, bool shift, bool win, uint expected)
    {
        Assert.Equal(expected, Win32HotKey.Modifiers(ctrl, alt, shift, win));
    }

    [Fact]
    public void ConflictMessageAndConstantMatchTheContract()
    {
        Assert.Equal(1409, Win32HotKey.ErrorHotKeyAlreadyRegistered);
        Assert.Equal("这个组合已被其他程序占用", Win32HotKey.ConflictMessage);
        Assert.Equal(0x0312u, Win32HotKey.WmHotKey);
    }
}
