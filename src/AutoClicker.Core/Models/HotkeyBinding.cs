namespace AutoClicker.Core.Models;

/// <summary>
/// A global hotkey. For <see cref="HotkeyKind.Key"/>, <see cref="Code"/> is a Windows virtual-key code.
/// For <see cref="HotkeyKind.MouseButton"/>, <see cref="Code"/> is a cast <see cref="MouseButtonKind"/> value.
/// </summary>
public sealed record HotkeyBinding(HotkeyKind Kind, int Code, HotkeyModifiers Modifiers = HotkeyModifiers.None);

public static class HotkeyDefaults
{
    public const int VkPause = 0x13;
    public const int VkReturn = 0x0D;
    public const int VkEscape = 0x1B;
    public const int VkSpace = 0x20;
    public const int VkA = 0x41;
    public const int VkB = 0x42;
    public const int VkE = 0x45;
    public const int VkF = 0x46;
    public const int VkQ = 0x51;
    public const int VkR = 0x52;
    public const int VkF5 = 0x74;
    public const int VkF6 = 0x75;
    public const int VkF7 = 0x76;
    public const int VkF8 = 0x77;
    public const int VkF9 = 0x78;
    public const int VkLShift = 0xA0;

    public const int ScanA = 0x1E;
    public const int ScanB = 0x30;
    public const int ScanE = 0x12;
    public const int ScanF = 0x21;
    public const int ScanQ = 0x10;
    public const int ScanR = 0x13;
    public const int ScanSpace = 0x39;
    public const int ScanF5 = 0x3F;
    public const int ScanF6 = 0x40;
    public const int ScanF7 = 0x41;
    public const int ScanF8 = 0x42;
    public const int ScanF9 = 0x43;
    public const int ScanPause = 0x45;
    public const int ScanLShift = 0x2A;

    public static HotkeyBinding F5 => new(HotkeyKind.Key, VkF5);
    public static HotkeyBinding F6 => new(HotkeyKind.Key, VkF6);
    public static HotkeyBinding F7 => new(HotkeyKind.Key, VkF7);
    public static HotkeyBinding F8 => new(HotkeyKind.Key, VkF8);
    public static HotkeyBinding F9 => new(HotkeyKind.Key, VkF9);
    public static HotkeyBinding Pause => new(HotkeyKind.Key, VkPause);

    public static HotkeyBinding Key(int virtualKey, HotkeyModifiers modifiers = HotkeyModifiers.None) =>
        new(HotkeyKind.Key, virtualKey, modifiers);

    public static HotkeyBinding Mouse(MouseButtonKind button, HotkeyModifiers modifiers = HotkeyModifiers.None) =>
        new(HotkeyKind.MouseButton, (int)button, modifiers);
}
