using System.Runtime.InteropServices;
using AutoClicker.Core.Models;
using AutoClicker.Input;
using AutoClicker.Input.Win32;

namespace AutoClicker.Input.Tests;

public class HotkeyFormatterTests
{
    [Fact]
    public void Format_Null_ReturnsNotSet()
    {
        Assert.Equal("Not set", HotkeyFormatter.Format(null));
    }

    [Fact]
    public void Format_Keys_And_ModifierOrder()
    {
        Assert.Equal("F6", HotkeyFormatter.Format(HotkeyDefaults.F6));
        Assert.Equal("Mouse Left", HotkeyFormatter.Format(HotkeyDefaults.Mouse(MouseButtonKind.Left)));
        Assert.Equal("Ctrl+F6", HotkeyFormatter.Format(new HotkeyBinding(HotkeyKind.Key, HotkeyDefaults.VkF6, HotkeyModifiers.Control)));
        Assert.Equal(
            "Ctrl+Shift+F6",
            HotkeyFormatter.Format(new HotkeyBinding(HotkeyKind.Key, HotkeyDefaults.VkF6, HotkeyModifiers.Shift | HotkeyModifiers.Control)));
        Assert.Equal(
            "Ctrl+Alt+Shift+Win+F5",
            HotkeyFormatter.Format(new HotkeyBinding(
                HotkeyKind.Key,
                HotkeyDefaults.VkF5,
                HotkeyModifiers.Windows | HotkeyModifiers.Shift | HotkeyModifiers.Alt | HotkeyModifiers.Control)));
    }

    [Fact]
    public void Format_MouseButtons_AllKinds()
    {
        Assert.Equal("Mouse Left", HotkeyFormatter.Format(HotkeyDefaults.Mouse(MouseButtonKind.Left)));
        Assert.Equal("Mouse Right", HotkeyFormatter.Format(HotkeyDefaults.Mouse(MouseButtonKind.Right)));
        Assert.Equal("Mouse Middle", HotkeyFormatter.Format(HotkeyDefaults.Mouse(MouseButtonKind.Middle)));
        Assert.Equal("Mouse X1", HotkeyFormatter.Format(HotkeyDefaults.Mouse(MouseButtonKind.X1)));
        Assert.Equal("Mouse X2", HotkeyFormatter.Format(HotkeyDefaults.Mouse(MouseButtonKind.X2)));
        Assert.Equal(
            "Ctrl+Mouse X1",
            HotkeyFormatter.Format(HotkeyDefaults.Mouse(MouseButtonKind.X1, HotkeyModifiers.Control)));
        Assert.Equal(
            "Alt+Shift+Mouse Right",
            HotkeyFormatter.Format(HotkeyDefaults.Mouse(MouseButtonKind.Right, HotkeyModifiers.Alt | HotkeyModifiers.Shift)));
    }

    [Theory]
    [InlineData(0x70, "F1")]
    [InlineData(0x75, "F6")]
    [InlineData(0x78, "F9")]
    [InlineData(0x87, "F24")]
    [InlineData(0x41, "A")]
    [InlineData(0x46, "F")]
    [InlineData(0x5A, "Z")]
    [InlineData(0x30, "0")]
    [InlineData(0x39, "9")]
    [InlineData(0x20, "Space")]
    [InlineData(0x0D, "Enter")]
    [InlineData(0x1B, "Esc")]
    [InlineData(0x09, "Tab")]
    [InlineData(0x08, "Backspace")]
    [InlineData(0x2D, "Insert")]
    [InlineData(0x2E, "Delete")]
    [InlineData(0x24, "Home")]
    [InlineData(0x23, "End")]
    [InlineData(0x21, "Page Up")]
    [InlineData(0x22, "Page Down")]
    [InlineData(0x25, "Left Arrow")]
    [InlineData(0x26, "Up Arrow")]
    [InlineData(0x27, "Right Arrow")]
    [InlineData(0x28, "Down Arrow")]
    [InlineData(0xA0, "Left Shift")]
    [InlineData(0xA1, "Right Shift")]
    [InlineData(0xA2, "Left Ctrl")]
    [InlineData(0xA3, "Right Ctrl")]
    [InlineData(0xA4, "Left Alt")]
    [InlineData(0xA5, "Right Alt")]
    [InlineData(0x5B, "LWin")]
    [InlineData(0x5C, "RWin")]
    [InlineData(0x14, "Caps Lock")]
    [InlineData(0x90, "Num Lock")]
    [InlineData(0x91, "Scroll Lock")]
    [InlineData(0x13, "Pause")]
    [InlineData(0x2C, "Print Screen")]
    [InlineData(0x60, "NumPad 0")]
    [InlineData(0x69, "NumPad 9")]
    [InlineData(0x6A, "NumPad Multiply")]
    [InlineData(0x6B, "NumPad Add")]
    [InlineData(0x6D, "NumPad Subtract")]
    [InlineData(0x6E, "NumPad Decimal")]
    [InlineData(0x6F, "NumPad Divide")]
    [InlineData(0xBA, ";")]
    [InlineData(0xBB, "=")]
    [InlineData(0xBC, ",")]
    [InlineData(0xBD, "-")]
    [InlineData(0xBE, ".")]
    [InlineData(0xBF, "/")]
    [InlineData(0xC0, "`")]
    [InlineData(0xDB, "[")]
    [InlineData(0xDC, "\\")]
    [InlineData(0xDD, "]")]
    [InlineData(0xDE, "'")]
    [InlineData(0x07, "VK 0x07")]
    [InlineData(0xE8, "VK 0xE8")]
    public void FormatKey_ReturnsReadableNames_AndFallback(int vk, string expected)
    {
        Assert.Equal(expected, HotkeyFormatter.FormatKey(vk));
    }

    [Fact]
    public void FormatMouseButton_FollowsDocumentedLabels()
    {
        Assert.Equal("Left mouse", HotkeyFormatter.FormatMouseButton(MouseButtonKind.Left));
        Assert.Equal("Right mouse", HotkeyFormatter.FormatMouseButton(MouseButtonKind.Right));
        Assert.Equal("Middle mouse", HotkeyFormatter.FormatMouseButton(MouseButtonKind.Middle));
        Assert.Equal("Mouse X1", HotkeyFormatter.FormatMouseButton(MouseButtonKind.X1));
        Assert.Equal("Mouse X2", HotkeyFormatter.FormatMouseButton(MouseButtonKind.X2));
    }

    [Fact]
    public void GetScanCode_MapsKnownKeys_AndReturnsZeroWhenUnavailable()
    {
        Assert.Equal(HotkeyDefaults.ScanF5, HotkeyFormatter.GetScanCode(HotkeyDefaults.VkF5));
        Assert.Equal(HotkeyDefaults.ScanF6, HotkeyFormatter.GetScanCode(HotkeyDefaults.VkF6));
        Assert.Equal(HotkeyDefaults.ScanA, HotkeyFormatter.GetScanCode(HotkeyDefaults.VkA));
        Assert.Equal(HotkeyDefaults.ScanSpace, HotkeyFormatter.GetScanCode(HotkeyDefaults.VkSpace));
        Assert.Equal(0, HotkeyFormatter.GetScanCode(0));
        Assert.Equal(0, HotkeyFormatter.GetScanCode(-1));
        Assert.Equal(0, HotkeyFormatter.GetScanCode(0xFFFF));
    }

    [Fact]
    public void NativeInputStructLayout_MatchesWindowsX64()
    {
        if (IntPtr.Size != 8)
        {
            return;
        }

        Assert.Equal(40, Marshal.SizeOf<NativeMethods.INPUT>());
        Assert.Equal(32, Marshal.SizeOf<NativeMethods.MOUSEINPUT>());
        Assert.Equal(24, Marshal.SizeOf<NativeMethods.KEYBDINPUT>());
    }
}
