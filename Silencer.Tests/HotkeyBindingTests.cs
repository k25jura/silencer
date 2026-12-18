using Silencer.Models;
using Xunit;

namespace Silencer.Tests;

public sealed class HotkeyBindingTests
{
    [Theory]
    [InlineData("Ctrl+Shift+M", HotkeyModifiers.Control | HotkeyModifiers.Shift, 'M', "Ctrl+Shift+M", "Ctrl + Shift + M")]
    [InlineData("alt+f9", HotkeyModifiers.Alt, 0x78, "Alt+F9", "Alt + F9")]
    [InlineData("F10", HotkeyModifiers.None, 0x79, "F10", "F10")]
    [InlineData("Ctrl+Up", HotkeyModifiers.Control, 0x26, "Ctrl+Up", "Ctrl + Up")]
    [InlineData("Ctrl+Down", HotkeyModifiers.Control, 0x28, "Ctrl+Down", "Ctrl + Down")]
    [InlineData("Shift+F2", HotkeyModifiers.Shift, 0x71, "Shift+F2", "Shift + F2")]
    public void TryParse_ValidChords_RoundTripCleanly(
        string input,
        HotkeyModifiers expectedMods,
        int expectedVk,
        string expectedConfig,
        string expectedDisplay)
    {
        Assert.True(HotkeyBinding.TryParse(input, out var binding));
        Assert.NotNull(binding);
        Assert.Equal(expectedMods, binding!.Modifiers);
        Assert.Equal(expectedVk, binding.VirtualKey);
        Assert.Equal(expectedConfig, binding.ToConfigString());
        Assert.Equal(expectedDisplay, binding.ToDisplayString());

        Assert.True(HotkeyBinding.TryParse(expectedConfig, out var reparsed));
        Assert.Equal(binding, reparsed);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("A")]
    [InlineData("Shift+A")]
    [InlineData("Ctrl+Escape")]
    [InlineData("Ctrl")]
    [InlineData("InvalidKeyName")]
    [InlineData("Foo+M")]
    public void TryParse_RejectsInvalidOrUnsafeChords(string input)
    {
        Assert.False(HotkeyBinding.TryParse(input, out var binding));
        Assert.Null(binding);
    }
}
