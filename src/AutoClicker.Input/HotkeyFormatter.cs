using AutoClicker.Core.Models;
using AutoClicker.Input.Win32;

namespace AutoClicker.Input;

/// <summary>Formats hotkeys, keys, and mouse buttons for display in the UI.</summary>
public static class HotkeyFormatter
{
    private const int VkBack = 0x08;
    private const int VkTab = 0x09;
    private const int VkReturn = 0x0D;
    private const int VkShift = 0x10;
    private const int VkControl = 0x11;
    private const int VkMenu = 0x12;
    private const int VkPause = 0x13;
    private const int VkCapital = 0x14;
    private const int VkEscape = 0x1B;
    private const int VkSpace = 0x20;
    private const int VkPrior = 0x21;
    private const int VkNext = 0x22;
    private const int VkEnd = 0x23;
    private const int VkHome = 0x24;
    private const int VkLeft = 0x25;
    private const int VkUp = 0x26;
    private const int VkRight = 0x27;
    private const int VkDown = 0x28;
    private const int VkSnapshot = 0x2C;
    private const int VkInsert = 0x2D;
    private const int VkDelete = 0x2E;
    private const int VkLWin = 0x5B;
    private const int VkRWin = 0x5C;
    private const int VkApps = 0x5D;
    private const int VkNumPad0 = 0x60;
    private const int VkNumPad9 = 0x69;
    private const int VkMultiply = 0x6A;
    private const int VkAdd = 0x6B;
    private const int VkSeparator = 0x6C;
    private const int VkSubtract = 0x6D;
    private const int VkDecimal = 0x6E;
    private const int VkDivide = 0x6F;
    private const int VkF1 = 0x70;
    private const int VkF24 = 0x87;
    private const int VkNumLock = 0x90;
    private const int VkScroll = 0x91;
    private const int VkLShift = 0xA0;
    private const int VkRShift = 0xA1;
    private const int VkLControl = 0xA2;
    private const int VkRControl = 0xA3;
    private const int VkLMenu = 0xA4;
    private const int VkRMenu = 0xA5;
    private const int VkOem1 = 0xBA;      // ;:
    private const int VkOemPlus = 0xBB;   // =+
    private const int VkOemComma = 0xBC;  // ,<
    private const int VkOemMinus = 0xBD;  // -_
    private const int VkOemPeriod = 0xBE; // .>
    private const int VkOem2 = 0xBF;      // /?
    private const int VkOem3 = 0xC0;      // `~
    private const int VkOem4 = 0xDB;      // [{
    private const int VkOem5 = 0xDC;      // \|
    private const int VkOem6 = 0xDD;      // ]}
    private const int VkOem7 = 0xDE;      // '"

    /// <summary>Returns a compact label such as "F6", "Ctrl+Shift+F6", "Mouse Left", or "Not set".</summary>
    public static string Format(HotkeyBinding? binding)
    {
        if (binding is null)
        {
            return "Not set";
        }

        var parts = new List<string>(5);
        var modifiers = binding.Modifiers;
        if (modifiers.HasFlag(HotkeyModifiers.Control))
        {
            parts.Add("Ctrl");
        }

        if (modifiers.HasFlag(HotkeyModifiers.Alt))
        {
            parts.Add("Alt");
        }

        if (modifiers.HasFlag(HotkeyModifiers.Shift))
        {
            parts.Add("Shift");
        }

        if (modifiers.HasFlag(HotkeyModifiers.Windows))
        {
            parts.Add("Win");
        }

        parts.Add(binding.Kind == HotkeyKind.MouseButton
            ? FormatMouseHotkeyPart(binding.Code)
            : FormatKey(binding.Code));

        return string.Join("+", parts);
    }

    /// <summary>Returns a readable key name for a Windows virtual-key code, such as "F6", "F", "Space", or "Left Shift".</summary>
    public static string FormatKey(int virtualKey)
    {
        if (virtualKey >= VkF1 && virtualKey <= VkF24)
        {
            return "F" + (virtualKey - VkF1 + 1);
        }

        if (virtualKey is >= 0x41 and <= 0x5A)
        {
            return ((char)virtualKey).ToString();
        }

        if (virtualKey is >= 0x30 and <= 0x39)
        {
            return ((char)virtualKey).ToString();
        }

        if (virtualKey >= VkNumPad0 && virtualKey <= VkNumPad9)
        {
            return "NumPad " + (virtualKey - VkNumPad0);
        }

        switch (virtualKey)
        {
            case VkBack: return "Backspace";
            case VkTab: return "Tab";
            case VkReturn: return "Enter";
            case VkShift: return "Shift";
            case VkControl: return "Ctrl";
            case VkMenu: return "Alt";
            case VkPause: return "Pause";
            case VkCapital: return "Caps Lock";
            case VkEscape: return "Esc";
            case VkSpace: return "Space";
            case VkPrior: return "Page Up";
            case VkNext: return "Page Down";
            case VkEnd: return "End";
            case VkHome: return "Home";
            case VkLeft: return "Left Arrow";
            case VkUp: return "Up Arrow";
            case VkRight: return "Right Arrow";
            case VkDown: return "Down Arrow";
            case VkSnapshot: return "Print Screen";
            case VkInsert: return "Insert";
            case VkDelete: return "Delete";
            case VkLWin: return "LWin";
            case VkRWin: return "RWin";
            case VkApps: return "Menu";
            case VkMultiply: return "NumPad Multiply";
            case VkAdd: return "NumPad Add";
            case VkSeparator: return "NumPad Separator";
            case VkSubtract: return "NumPad Subtract";
            case VkDecimal: return "NumPad Decimal";
            case VkDivide: return "NumPad Divide";
            case VkNumLock: return "Num Lock";
            case VkScroll: return "Scroll Lock";
            case VkLShift: return "Left Shift";
            case VkRShift: return "Right Shift";
            case VkLControl: return "Left Ctrl";
            case VkRControl: return "Right Ctrl";
            case VkLMenu: return "Left Alt";
            case VkRMenu: return "Right Alt";
            case VkOem1: return ";";
            case VkOemPlus: return "=";
            case VkOemComma: return ",";
            case VkOemMinus: return "-";
            case VkOemPeriod: return ".";
            case VkOem2: return "/";
            case VkOem3: return "`";
            case VkOem4: return "[";
            case VkOem5: return "\\";
            case VkOem6: return "]";
            case VkOem7: return "'";
            default:
                return "VK 0x" + virtualKey.ToString("X2");
        }
    }

    /// <summary>Returns "Left mouse", "Right mouse", "Middle mouse", "Mouse X1", or "Mouse X2".</summary>
    public static string FormatMouseButton(MouseButtonKind button) => button switch
    {
        MouseButtonKind.Left => "Left mouse",
        MouseButtonKind.Right => "Right mouse",
        MouseButtonKind.Middle => "Middle mouse",
        MouseButtonKind.X1 => "Mouse X1",
        MouseButtonKind.X2 => "Mouse X2",
        _ => "Mouse " + button,
    };

    /// <summary>Maps a Windows virtual-key code to its hardware scan code (set 1), or 0 when unavailable.</summary>
    public static int GetScanCode(int virtualKey)
    {
        if (virtualKey <= 0 || virtualKey > 0xFF)
        {
            return 0;
        }

        try
        {
            uint scan = NativeMethods.MapVirtualKeyW((uint)virtualKey, NativeMethods.MAPVK_VK_TO_VSC);
            return scan is > 0 and <= 0xFF ? (int)scan : 0;
        }
        catch
        {
            return 0;
        }
    }

    private static string FormatMouseHotkeyPart(int code) => code switch
    {
        (int)MouseButtonKind.Left => "Mouse Left",
        (int)MouseButtonKind.Right => "Mouse Right",
        (int)MouseButtonKind.Middle => "Mouse Middle",
        (int)MouseButtonKind.X1 => "Mouse X1",
        (int)MouseButtonKind.X2 => "Mouse X2",
        _ => "Mouse " + code,
    };
}
